using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace IdleSleepMonitor
{
    /// <summary>
    /// 唤醒后自动恢复 SMB 映射驱动器：
    /// 1. 立即关闭 Explorer 的"还原网络连接"弹窗（PVE 还在唤醒中时弹出）；
    /// 2. 逐个驱动器探测其远程主机 445 端口（SMB），主机上线后验证/重建映射；
    /// 3. 超时未恢复的驱动器记录到日志。
    /// </summary>
    public static class SmbReconnectHelper
    {
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private const uint WM_CLOSE = 0x0010;
        // 实际弹窗标题是"正在还原网络连接"，用包含匹配而不是精确匹配
        private static readonly string[] DialogTitleKeywords = { "还原网络连接", "Restoring Network Connections" };

        private sealed record MappedDrive(string Letter, string RemotePath)
        {
            public string Host => RemotePath.StartsWith("\\\\")
                ? RemotePath.TrimStart('\\').Split('\\')[0]
                : "";
        }

        /// <summary>唤醒后调用。轮询直到所有映射盘恢复或超时。</summary>
        public static async Task ReconnectAfterWakeAsync(int timeoutSeconds)
        {
            try
            {
                var drives = GetMappedDrives();
                if (drives.Count == 0) return;

                NetworkHelper.Log($"SMB reconnect: found {drives.Count} mapped drive(s): {string.Join(", ", drives.Select(d => $"{d.Letter}->{d.RemotePath}"))}");
                CloseReconnectDialogs();

                var restored = new HashSet<string>();
                long deadline = Environment.TickCount64 + timeoutSeconds * 1000L;

                while (Environment.TickCount64 < deadline)
                {
                    foreach (var drive in drives)
                    {
                        if (restored.Contains(drive.Letter)) continue;
                        if (await IsSmbUpAsync(drive.Host) && await EnsureDriveAliveAsync(drive))
                        {
                            restored.Add(drive.Letter);
                            NetworkHelper.Log($"SMB reconnect: {drive.Letter} -> {drive.RemotePath} restored.");
                        }
                    }
                    CloseReconnectDialogs();
                    if (restored.Count == drives.Count) break;
                    await Task.Delay(3000);
                }

                var failed = drives.Where(d => !restored.Contains(d.Letter)).Select(d => d.Letter).ToList();
                NetworkHelper.Log(failed.Count == 0
                    ? "SMB reconnect: all mapped drives restored."
                    : $"SMB reconnect: not restored before timeout: {string.Join(", ", failed)}");
            }
            catch (Exception ex)
            {
                NetworkHelper.Log($"SMB reconnect error: {ex.Message}");
            }
        }

        /// <summary>从 HKCU\Network 枚举当前用户所有映射盘。</summary>
        private static List<MappedDrive> GetMappedDrives()
        {
            var list = new List<MappedDrive>();
            using (var key = Registry.CurrentUser.OpenSubKey("Network"))
            {
                if (key == null) return list;
                foreach (var sub in key.GetSubKeyNames())
                {
                    using (var driveKey = key.OpenSubKey(sub))
                    {
                        var path = driveKey?.GetValue("RemotePath") as string;
                        if (!string.IsNullOrEmpty(path)) list.Add(new MappedDrive(sub + ":", path));
                    }
                }
            }
            return list;
        }

        private static void CloseReconnectDialogs()
        {
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd)) return true;
                var sb = new System.Text.StringBuilder(256);
                GetWindowText(hwnd, sb, 256);
                string title = sb.ToString();
                if (DialogTitleKeywords.Any(title.Contains))
                {
                    PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    NetworkHelper.Log($"SMB reconnect: closed popup '{title}'.");
                }
                return true;
            }, IntPtr.Zero);
        }

        private static async Task<bool> IsSmbUpAsync(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            try
            {
                using (var client = new TcpClient())
                {
                    Task connect = client.ConnectAsync(host, 445);
                    return await Task.WhenAny(connect, Task.Delay(1500)) == connect && client.Connected;
                }
            }
            catch
            {
                return false;
            }
        }

        private static async Task<bool> EnsureDriveAliveAsync(MappedDrive drive)
        {
            // 主机刚上线，稍等 SMB 服务稳定再验证
            await Task.Delay(2000);
            string root = drive.Letter + "\\";
            try
            {
                if (Directory.Exists(root)) return true;
            }
            catch { }

            // 直接访问失败：删除并重建映射（沿用已保存的凭据）
            try
            {
                RunNetUse($"{drive.Letter} /delete /y");
                await Task.Delay(1000);
                if (RunNetUse($"{drive.Letter} {drive.RemotePath} /persistent:yes") == 0 && Directory.Exists(root))
                {
                    NetworkHelper.Log($"SMB reconnect: re-established mapping {drive.Letter} -> {drive.RemotePath}.");
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                NetworkHelper.Log($"SMB reconnect: failed to re-establish {drive.Letter}: {ex.Message}");
                return false;
            }
        }

        private static int RunNetUse(string args)
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "net",
                Arguments = "use " + args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                if (p == null) return -1;
                p.WaitForExit(15000);
                return p.ExitCode;
            }
        }
    }
}
