using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace IdleSleepSimple
{
    public static class IdleDetector
    {
        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        public static TimeSpan GetIdleTime()
        {
            var info = new LASTINPUTINFO();
            info.cbSize = (uint)Marshal.SizeOf(info);
            if (GetLastInputInfo(ref info))
            {
                // uint 减法按 2^32 取模，天然处理 TickCount 回绕
                uint idleTicks = (uint)Environment.TickCount - info.dwTime;
                return TimeSpan.FromMilliseconds(idleTicks);
            }
            return TimeSpan.Zero;
        }
    }

    public static class SimplePower
    {
        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

        public static bool Sleep() => SetSuspendState(false, true, false);

        public static bool IsAdmin()
        {
            using (var identity = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        private static string RunPowercfg(string args)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powercfg",
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var p = Process.Start(psi)!)
            {
                var output = p.StandardOutput.ReadToEndAsync();
                var err = p.StandardError.ReadToEndAsync();
                p.WaitForExit(15000);
                string result = output.Result;
                string error = err.Result;
                return string.IsNullOrWhiteSpace(error) ? result : result + "\n" + error;
            }
        }

        private static readonly HashSet<string> Overridden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool _adminHintLogged = false;

        /// <summary>
        /// 查询当前阻止休眠的电源请求，把其中的 DRIVER 类调用者改为"不得阻止"。
        /// 需要管理员权限；普通权限下仅记录提示。
        /// </summary>
        public static void ApplyBlockerOverrides()
        {
            try
            {
                if (!IsAdmin())
                {
                    if (!_adminHintLogged)
                    {
                        SimpleLog.Write("Override skipped: not running as administrator. Run as admin to force USB devices 'must not block sleep'.");
                        _adminHintLogged = true;
                    }
                    return;
                }

                foreach (var (name, types) in ParseBlockers(RunPowercfg("/requests")))
                {
                    if (!Overridden.Add(name)) continue;
                    RunPowercfg($"-requestsoverride DRIVER \"{name}\" {types}");
                    SimpleLog.Write($"Request override applied: DRIVER '{name}' -> {types} (must not block sleep)");
                }
            }
            catch (Exception ex)
            {
                SimpleLog.Write($"ApplyBlockerOverrides error: {ex.Message}");
            }
        }

        /// <summary>解析 powercfg /requests 输出，返回 [DRIVER] 类调用者及其持有的请求类型。</summary>
        private static List<(string Name, string Types)> ParseBlockers(string output)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string section = "";
            foreach (var raw in output.Split('\n'))
            {
                var line = raw.Trim();
                if (line.EndsWith(":") && line.Length < 20)
                {
                    section = line.TrimEnd(':').ToUpperInvariant();
                    continue;
                }
                if ((section == "SYSTEM" || section == "DISPLAY" || section == "AWAYMODE") &&
                    line.StartsWith("[DRIVER]", StringComparison.OrdinalIgnoreCase))
                {
                    string name = line.Substring("[DRIVER]".Length).Trim();
                    // \Device\ 形式的内核路径无法用 requestsoverridge 指定，跳过并记录
                    if (name.Length == 0 || name.StartsWith("\\")) continue;
                    if (!result.TryGetValue(name, out var types)) result[name] = section;
                    else result[name] = types + " " + section;
                }
            }
            return result.Select(kv => (kv.Key, kv.Value)).ToList();
        }
    }

    public partial class App : System.Windows.Application
    {
        private Forms.NotifyIcon? _notifyIcon;
        private DispatcherTimer? _monitorTimer;
        private SimpleConfig _config = new SimpleConfig();

        // 休眠后防止立刻再次触发：等待用户输入或宽限期结束
        private DateTime _suppressUntil = DateTime.MinValue;
        private const int OverrideIntervalMinutes = 10;

        protected override void OnStartup(StartupEventArgs e)
        {
            DispatcherUnhandledException += (s, ev) =>
            {
                SimpleLog.Write($"Unhandled: {ev.Exception.Message}\n{ev.Exception.StackTrace}");
                ev.Handled = true;
            };

            base.OnStartup(e);
            _config = SimpleConfig.Load();
            SimpleLog.Write($"IdleSleepSimple started (IdleTimeout={_config.IdleTimeoutMinutes}min, OverrideBlockers={_config.OverrideBlockers}, Admin={SimplePower.IsAdmin()})");

            EnsureAutoStart();

            _notifyIcon = new Forms.NotifyIcon
            {
                Icon = CreateIcon(),
                Visible = true,
                Text = $"Idle Sleep Simple ({_config.IdleTimeoutMinutes}min)"
            };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("立即休眠", null, (s, ev) => DoSleep("tray menu"));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出", null, (s, ev) => Shutdown());
            _notifyIcon.ContextMenuStrip = menu;

            _monitorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _monitorTimer.Tick += MonitorTick;
            _monitorTimer.Start();

            // 启动时先做一次覆盖，之后定时刷新（捕捉新插入的 USB 设备）
            if (_config.OverrideBlockers)
            {
                Task.Run(() => SimplePower.ApplyBlockerOverrides());
                var overrideTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(OverrideIntervalMinutes) };
                overrideTimer.Tick += (s, ev) => Task.Run(() => SimplePower.ApplyBlockerOverrides());
                overrideTimer.Start();
            }
        }

        private void MonitorTick(object? sender, EventArgs e)
        {
            TimeSpan idle = IdleDetector.GetIdleTime();

            // 休眠返回后（即被唤醒）：等待用户输入或宽限期结束，避免醒来瞬间再次休眠
            if (DateTime.Now < _suppressUntil && idle > TimeSpan.FromSeconds(30))
                return;

            TimeSpan threshold = TimeSpan.FromMinutes(_config.IdleTimeoutMinutes);
            if (idle < threshold) return;

            DoSleep($"idle {idle:hh\\:mm\\:ss} >= {threshold:hh\\:mm\\:ss}");
        }

        private void DoSleep(string reason)
        {
            SimpleLog.Write($"Idle threshold reached ({reason}); requesting sleep now.");
            if (_config.OverrideBlockers) SimplePower.ApplyBlockerOverrides();
            bool ok = SimplePower.Sleep();
            SimpleLog.Write(ok ? "Sleep request granted (SetSuspendState returned true)." : "Sleep request FAILED (SetSuspendState returned false).");
            _suppressUntil = DateTime.Now.AddMinutes(3);
        }

        private void EnsureAutoStart()
        {
            const string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
            const string valueName = "IdleSleepSimple";
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(runKey, true))
                {
                    if (key == null) return;
                    string? exePath = Environment.ProcessPath;
                    if (string.IsNullOrEmpty(exePath)) return;

                    string? current = key.GetValue(valueName) as string;
                    if (_config.AutoStart)
                    {
                        if (current != exePath)
                        {
                            key.SetValue(valueName, $"\"{exePath}\"");
                            SimpleLog.Write($"AutoStart registered: {exePath}");
                        }
                    }
                    else if (current != null)
                    {
                        key.DeleteValue(valueName, false);
                        SimpleLog.Write("AutoStart removed.");
                    }
                }
            }
            catch (Exception ex)
            {
                SimpleLog.Write($"EnsureAutoStart error: {ex.Message}");
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
            base.OnExit(e);
        }

        private static Icon CreateIcon()
        {
            using (var bmp = new Bitmap(16, 16, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                using (var brush = new SolidBrush(Color.FromArgb(255, 70, 170, 240))) // 蓝
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.FillEllipse(brush, 1, 1, 14, 14);
                    using (var font = new Font("Segoe UI", 7f, System.Drawing.FontStyle.Bold))
                    {
                        var size = g.MeasureString("Z", font);
                        g.DrawString("Z", font, Brushes.White, 8 - size.Width / 2, 8 - size.Height / 2);
                    }
                }
                IntPtr hIcon = bmp.GetHicon();
                Icon icon = (Icon)Icon.FromHandle(hIcon).Clone();
                DestroyIcon(hIcon);
                return icon;
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);
    }
}
