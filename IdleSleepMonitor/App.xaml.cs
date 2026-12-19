using System;
using System.Threading;
using System.Windows;
using System.Drawing; // For Icon
using Forms = System.Windows.Forms;

namespace IdleSleepMonitor
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : System.Windows.Application
    {
        private Forms.NotifyIcon? _notifyIcon;
        private MainWindow? _mainWindow;
        private Forms.ToolStripMenuItem? _modeV2RayAItem;
        private Forms.ToolStripMenuItem? _modeV2RayAWiredItem;
        private Forms.ToolStripMenuItem? _modeTunItem;
        private Forms.ToolStripMenuItem? _modeDomesticItem;
        private string _currentNetMode = "";
        private static Mutex? _singleInstanceMutex;

        /// <summary>
        /// 单实例保护：注册表自启与看门狗计划任务可能同时拉起两份进程，
        /// 导致双托盘图标、双倍 WOL/日志与互相抢休眠逻辑。
        /// 返回 false 表示已有实例在运行，调用方应立即退出。
        /// 托盘"重启程序"会先启动新进程再退出旧进程，新进程需等待旧进程释放互斥量，
        /// 因此这里带短暂重试窗口，避免重启后一个实例都不剩。
        /// </summary>
        private static bool TryAcquireSingleInstance()
        {
            const int attempts = 12;
            const int waitMs = 500;
            for (int i = 0; i < attempts; i++)
            {
                try
                {
                    _singleInstanceMutex = new Mutex(true, @"Global\IdleSleepMonitorSingleInstance", out bool createdNew);
                    if (createdNew) return true;
                    _singleInstanceMutex.Dispose();
                    _singleInstanceMutex = null;
                }
                catch (UnauthorizedAccessException)
                {
                    // Global\ 命名空间在部分权限配置下不可用，退化为会话级互斥量
                    try
                    {
                        _singleInstanceMutex = new Mutex(true, "IdleSleepMonitorSingleInstance", out bool createdLocal);
                        if (createdLocal) return true;
                        _singleInstanceMutex.Dispose();
                        _singleInstanceMutex = null;
                    }
                    catch (Exception ex)
                    {
                        NetworkHelper.Log($"Single-instance check failed (continuing): {ex.Message}");
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    NetworkHelper.Log($"Single-instance check failed (continuing): {ex.Message}");
                    return true;
                }
                Thread.Sleep(waitMs);
            }
            NetworkHelper.Log("Another instance is already running. Exiting duplicate instance.");
            return false;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            if (!TryAcquireSingleInstance())
            {
                Shutdown();
                return;
            }

            Forms.Application.ThreadException += (s, ev) => 
                NetworkHelper.Log($"WinForms ThreadException: {ev.Exception.Message}\n{ev.Exception.StackTrace}");
            AppDomain.CurrentDomain.UnhandledException += (s, ev) => 
                NetworkHelper.Log($"UnhandledException: {ev.ExceptionObject}");
            AppDomain.CurrentDomain.ProcessExit += (s, ev) => 
                NetworkHelper.Log($"AppDomain.ProcessExit called\n{Environment.StackTrace}");
            DispatcherUnhandledException += (s, ev) => 
            {
                NetworkHelper.Log($"DispatcherUnhandledException: {ev.Exception.Message}\n{ev.Exception.StackTrace}");
                ev.Handled = true;
            };

            _mainWindow = new MainWindow();
            _mainWindow.Show(); // Ensure handle is created for WndProc hooks
            // Window is Hidden by XAML settings, but we instantiate it so the timer starts.
            
            _notifyIcon = new Forms.NotifyIcon();
            _notifyIcon.Icon = CreateSleepIcon();
            _notifyIcon.Visible = true;
            _notifyIcon.Text = "Idle Sleep Monitor";
            _notifyIcon.DoubleClick += (s, e) => ShowMainWindow();

            var contextMenu = new Forms.ContextMenuStrip();
            
            contextMenu.Items.Add("显示主窗口", null, (s, e) => ShowMainWindow());
            contextMenu.Items.Add(new Forms.ToolStripSeparator());

            var pauseMenu = new Forms.ToolStripMenuItem("暂停进入睡眠");
            
            var pauseSub30 = new Forms.ToolStripMenuItem("30 分钟", null, (s, e) => _mainWindow?.SetPause(TimeSpan.FromMinutes(30)));
            var pauseSub60 = new Forms.ToolStripMenuItem("1 小时", null, (s, e) => _mainWindow?.SetPause(TimeSpan.FromHours(1)));
            var pauseSub120 = new Forms.ToolStripMenuItem("2 小时", null, (s, e) => _mainWindow?.SetPause(TimeSpan.FromHours(2)));
            var pauseSubInf = new Forms.ToolStripMenuItem("一直暂停", null, (s, e) => _mainWindow?.SetPause(TimeSpan.MaxValue));
            var pauseSubResume = new Forms.ToolStripMenuItem("取消暂停 (恢复)", null, (s, e) => _mainWindow?.SetPause(null));

            pauseMenu.DropDownItems.AddRange(new Forms.ToolStripItem[] { 
                pauseSub30, pauseSub60, pauseSub120, pauseSubInf, new Forms.ToolStripSeparator(), pauseSubResume 
            });

            contextMenu.Items.Add(pauseMenu);
            
            contextMenu.Items.Add("Edit Config", null, OnEditConfig);
            contextMenu.Items.Add("查看日志", null, OnViewLog);
            contextMenu.Items.Add("重启程序", null, OnRestartApp);
            contextMenu.Items.Add(new Forms.ToolStripSeparator());
            var netMenu = new Forms.ToolStripMenuItem("网络设置");

            _modeV2RayAItem = new Forms.ToolStripMenuItem("【V2RAYA 模式】");
            _modeV2RayAItem.Click += OnModeV2RayA;
            _modeV2RayAWiredItem = new Forms.ToolStripMenuItem("【V2RAYA 有线】");
            _modeV2RayAWiredItem.Click += OnModeV2RayAWired;
            _modeTunItem = new Forms.ToolStripMenuItem("【TUN 模式】");
            _modeTunItem.Click += OnModeTun;
            _modeDomesticItem = new Forms.ToolStripMenuItem("【国内模式】");
            _modeDomesticItem.Click += OnModeDomestic;
            netMenu.DropDownItems.Add(_modeV2RayAItem);
            netMenu.DropDownItems.Add(_modeV2RayAWiredItem);
            netMenu.DropDownItems.Add(_modeTunItem);
            netMenu.DropDownItems.Add(_modeDomesticItem);
            netMenu.DropDownItems.Add(new Forms.ToolStripSeparator());

            UpdateModeChecks();

            netMenu.DropDownItems.Add("WLAN: 自动获取 IP (DHCP)", null, OnWirelessDhcp);
            netMenu.DropDownItems.Add("WLAN: 应用静态 IP", null, OnWirelessStatic);
            netMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
            netMenu.DropDownItems.Add("有线: 自动获取 IP (DHCP)", null, OnWiredDhcp);
            netMenu.DropDownItems.Add("有线: 应用静态 IP", null, OnWiredStatic);
            netMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
            netMenu.DropDownItems.Add("诊断: 全部恢复 DHCP", null, OnAllDhcp);
            contextMenu.Items.Add(netMenu);

            contextMenu.Items.Add(new Forms.ToolStripSeparator());
            contextMenu.Items.Add("Exit", null, OnExitApp);

            _notifyIcon.ContextMenuStrip = contextMenu;
        }

        private void ShowMainWindow()
        {
            if (_mainWindow != null)
            {
                _mainWindow.Show();
                _mainWindow.WindowState = WindowState.Normal;
                _mainWindow.Activate();
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private System.Drawing.Icon CreateSleepIcon()
        {
            Bitmap bmp = new Bitmap(16, 16, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (var path = new System.Drawing.Drawing2D.GraphicsPath())
                {
                    path.AddEllipse(1, 1, 14, 14);
                    using (var cutPath = new System.Drawing.Drawing2D.GraphicsPath())
                    {
                        cutPath.AddEllipse(5, 0, 11, 11);
                        using (var region = new Region(path))
                        {
                            region.Exclude(cutPath);
                            using (var brush = new SolidBrush(Color.FromArgb(255, 240, 190, 20))) // Bright Gold
                            {
                                g.FillRegion(brush, region);
                            }
                        }
                    }
                }
            }
            IntPtr hIcon = bmp.GetHicon();
            Icon icon = (Icon)Icon.FromHandle(hIcon).Clone();
            DestroyIcon(hIcon);
            bmp.Dispose();
            return icon;
        }

        private void OnEditConfig(object? sender, EventArgs e)
        {
            try
            {
                // Open config.ini in default editor
                var path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.ini");
                if (!System.IO.File.Exists(path))
                {
                    // Ensure it exists by saving default from config
                    AppConfig.Load().Save(); 
                }
                
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Error opening config: {ex.Message}");
            }
        }

        private void OnExitApp(object? sender, EventArgs e)
        {
            Shutdown();
        }

        private void OnViewLog(object? sender, EventArgs e)
        {
            try
            {
                var path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "debug.log");
                if (!System.IO.File.Exists(path))
                {
                    NetworkHelper.Log("Log viewer opened."); // 确保文件存在
                }
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Error opening log: {ex.Message}");
            }
        }

        private void OnRestartApp(object? sender, EventArgs e)
        {
            NetworkHelper.Log("Restart requested from tray menu.");
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath))
            {
                NetworkHelper.Log("Restart failed: cannot resolve process path.");
                return;
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true
            });
            Shutdown();
        }

        private void UpdateModeChecks()
        {
            if (_modeV2RayAItem != null) _modeV2RayAItem.Checked = _currentNetMode == "V2RayA";
            if (_modeV2RayAWiredItem != null) _modeV2RayAWiredItem.Checked = _currentNetMode == "V2RayAWired";
            if (_modeTunItem != null) _modeTunItem.Checked = _currentNetMode == "Tun";
            if (_modeDomesticItem != null) _modeDomesticItem.Checked = _currentNetMode == "Domestic";
        }

        private void SetNetMode(string mode)
        {
            _currentNetMode = mode;
            NetworkHelper.Log($"Network mode set to {mode}.");
            UpdateModeChecks();
        }

        private void ApplyWired(AppConfig config, Action<string> action)
        {
            string? name = NetworkConfigurator.ResolveAdapterName(config.WiredAdapterName,
                System.Net.NetworkInformation.NetworkInterfaceType.Ethernet, config.AutoDetectAdapters);
            if (name != null) action(name);
        }

        private void ApplyWireless(AppConfig config, Action<string> action)
        {
            string? name = NetworkConfigurator.ResolveAdapterName(config.WirelessAdapterName,
                System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211, config.AutoDetectAdapters);
            if (name != null) action(name);
        }

        private void OnWirelessDhcp(object? sender, EventArgs e)
        {
            ApplyWireless(AppConfig.Load(), NetworkConfigurator.SetDhcp);
        }

        private void OnWirelessStatic(object? sender, EventArgs e)
        {
            var config = AppConfig.Load();
            ApplyWireless(config, name => NetworkConfigurator.SetStaticIP(name, config.WirelessStaticIP, config.WirelessSubnetMask, config.WirelessGateway, config.WirelessDNS));
        }

        private void OnWiredDhcp(object? sender, EventArgs e)
        {
            ApplyWired(AppConfig.Load(), NetworkConfigurator.SetDhcp);
        }

        private void OnWiredStatic(object? sender, EventArgs e)
        {
            var config = AppConfig.Load();
            ApplyWired(config, name => NetworkConfigurator.SetStaticIP(name, config.WiredStaticIP, config.WiredSubnetMask, config.WiredGateway, config.WiredDNS));
        }

        private void OnAllDhcp(object? sender, EventArgs e)
        {
            var config = AppConfig.Load();
            ApplyWired(config, NetworkConfigurator.SetDhcp);
            ApplyWireless(config, NetworkConfigurator.SetDhcp);
        }

        private void OnModeV2RayA(object? sender, EventArgs e)
        {
            SetNetMode("V2RayA");
            var config = AppConfig.Load();
            NetworkHelper.Log("Switching to V2RAYA Mode...");
            NetworkConfigurator.EnsureProcessStopped(config.V2RayNPath);
            NetworkConfigurator.ClearSystemProxy();
            ApplyWireless(config, name => NetworkConfigurator.SetInterfaceEnabled(name, true));
            ApplyWired(config, NetworkConfigurator.SetDhcp);
            ApplyWireless(config, name => NetworkConfigurator.SetStaticIP(name, config.WirelessStaticIP, config.WirelessSubnetMask, config.WirelessGateway, config.WirelessDNS));
        }

        private void OnModeV2RayAWired(object? sender, EventArgs e)
        {
            SetNetMode("V2RayAWired");
            var config = AppConfig.Load();
            NetworkHelper.Log("Switching to V2RAYA Wired Mode (Configure Wired First, then Disable WiFi)...");
            NetworkConfigurator.EnsureProcessStopped(config.V2RayNPath);
            NetworkConfigurator.ClearSystemProxy();

            // 解析网卡名（auto-detect 含 Disabled 状态，可找到被禁用的网卡）
            string? wiredName = NetworkConfigurator.ResolveAdapterName(config.WiredAdapterName,
                System.Net.NetworkInformation.NetworkInterfaceType.Ethernet, config.AutoDetectAdapters);
            string? wirelessName = NetworkConfigurator.ResolveAdapterName(config.WirelessAdapterName,
                System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211, config.AutoDetectAdapters);

            if (wiredName == null)
            {
                NetworkHelper.Log("V2RayA Wired mode aborted: no wired adapter found.");
                return;
            }

            // 单次提权批处理：先启用并配好有线（静态 IP + 主/次 DNS），成功后才禁用 WiFi，最后刷新 DNS
            bool ok = NetworkConfigurator.ApplyV2RayAWired(
                wiredName,
                config.WiredStaticIP, config.WiredSubnetMask, config.WiredGateway,
                config.WiredDNS, config.WiredSecondaryDNS,
                wirelessName ?? "");

            if (ok)
            {
                NetworkConfigurator.FlushDns();
            }
        }

        private void OnModeTun(object? sender, EventArgs e)
        {
            SetNetMode("Tun");
            var config = AppConfig.Load();
            NetworkHelper.Log("Switching to TUN Mode...");
            ApplyWireless(config, name => NetworkConfigurator.SetInterfaceEnabled(name, true));
            ApplyWired(config, name => NetworkConfigurator.SetInterfaceEnabled(name, true));
            ApplyWired(config, NetworkConfigurator.SetDhcp);
            ApplyWireless(config, NetworkConfigurator.SetDhcp);
            NetworkConfigurator.EnsureProcessRunning(config.V2RayNPath, true);
        }

        private void OnModeDomestic(object? sender, EventArgs e)
        {
            SetNetMode("Domestic");
            var config = AppConfig.Load();
            NetworkHelper.Log("Switching to Domestic Mode...");
            NetworkConfigurator.EnsureProcessStopped(config.V2RayNPath);
            NetworkConfigurator.ClearSystemProxy();
            ApplyWireless(config, name => NetworkConfigurator.SetInterfaceEnabled(name, true));
            ApplyWired(config, name => NetworkConfigurator.SetInterfaceEnabled(name, true));
            ApplyWired(config, NetworkConfigurator.SetDhcp);
            ApplyWireless(config, NetworkConfigurator.SetDhcp);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            NetworkHelper.Log($"App.OnExit called with ExitCode: {e.ApplicationExitCode}\n{Environment.StackTrace}");
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
            if (_mainWindow != null)
            {
                _mainWindow.RequestRealClose();
                _mainWindow.Close();
            }
            base.OnExit(e);
        }
    }
}
