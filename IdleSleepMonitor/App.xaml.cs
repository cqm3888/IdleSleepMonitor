using System;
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

        protected override void OnStartup(StartupEventArgs e)
        {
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

            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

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
            
            contextMenu.Items.Add(new Forms.ToolStripSeparator());
            var netMenu = new Forms.ToolStripMenuItem("网络设置");
            
            netMenu.DropDownItems.Add("【V2RAYA 模式】", null, OnModeV2RayA);
            netMenu.DropDownItems.Add("【TUN 模式】", null, OnModeTun);
            netMenu.DropDownItems.Add("【国内模式】", null, OnModeDomestic);
            netMenu.DropDownItems.Add(new Forms.ToolStripSeparator());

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

        private void OnWirelessDhcp(object? sender, EventArgs e)
        {
            var config = AppConfig.Load();
            NetworkConfigurator.SetDhcp(config.WirelessAdapterName);
        }

        private void OnWirelessStatic(object? sender, EventArgs e)
        {
            var config = AppConfig.Load();
            NetworkConfigurator.SetStaticIP(config.WirelessAdapterName, config.WirelessStaticIP, config.WirelessSubnetMask, config.WirelessGateway, config.WirelessDNS);
        }

        private void OnWiredDhcp(object? sender, EventArgs e)
        {
            var config = AppConfig.Load();
            NetworkConfigurator.SetDhcp(config.WiredAdapterName);
        }

        private void OnWiredStatic(object? sender, EventArgs e)
        {
            var config = AppConfig.Load();
            NetworkConfigurator.SetStaticIP(config.WiredAdapterName, config.WiredStaticIP, config.WiredSubnetMask, config.WiredGateway, config.WiredDNS);
        }

        private void OnAllDhcp(object? sender, EventArgs e)
        {
            var config = AppConfig.Load();
            NetworkConfigurator.SetDhcp(config.WiredAdapterName);
            NetworkConfigurator.SetDhcp(config.WirelessAdapterName);
        }

        private void OnModeV2RayA(object? sender, EventArgs e)
        {
            var config = AppConfig.Load();
            NetworkHelper.Log("Switching to V2RAYA Mode...");
            NetworkConfigurator.EnsureProcessStopped(config.V2RayNPath);
            NetworkConfigurator.ClearSystemProxy();
            NetworkConfigurator.SetDhcp(config.WiredAdapterName);
            NetworkConfigurator.SetStaticIP(config.WirelessAdapterName, config.WirelessStaticIP, config.WirelessSubnetMask, config.WirelessGateway, config.WirelessDNS);
        }

        private void OnModeTun(object? sender, EventArgs e)
        {
            var config = AppConfig.Load();
            NetworkHelper.Log("Switching to TUN Mode...");
            NetworkConfigurator.SetDhcp(config.WiredAdapterName);
            NetworkConfigurator.SetDhcp(config.WirelessAdapterName);
            NetworkConfigurator.EnsureProcessRunning(config.V2RayNPath, true);
        }

        private void OnModeDomestic(object? sender, EventArgs e)
        {
            var config = AppConfig.Load();
            NetworkHelper.Log("Switching to Domestic Mode...");
            NetworkConfigurator.EnsureProcessStopped(config.V2RayNPath);
            NetworkConfigurator.ClearSystemProxy();
            NetworkConfigurator.SetDhcp(config.WiredAdapterName);
            NetworkConfigurator.SetDhcp(config.WirelessAdapterName);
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
