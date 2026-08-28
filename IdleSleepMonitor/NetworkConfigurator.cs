using System.Diagnostics;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace IdleSleepMonitor
{
    public static class NetworkConfigurator
    {
        [DllImport("wininet.dll")]
        public static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);
        public const int INTERNET_OPTION_SETTINGS_CHANGED = 39;
        public const int INTERNET_OPTION_REFRESH = 37;

        public static void ClearSystemProxy()
        {
            try
            {
                using (RegistryKey registry = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Internet Settings", true))
                {
                    if (registry != null)
                    {
                        registry.SetValue("ProxyEnable", 0);
                    }
                }
                InternetSetOption(IntPtr.Zero, INTERNET_OPTION_SETTINGS_CHANGED, IntPtr.Zero, 0);
                InternetSetOption(IntPtr.Zero, INTERNET_OPTION_REFRESH, IntPtr.Zero, 0);
                NetworkHelper.Log("System proxy cleared successfully.");
            }
            catch (Exception ex)
            {
                NetworkHelper.Log($"Failed to clear system proxy: {ex.Message}");
            }
        }

        public static void SetDhcp(string adapterName)
        {
            // CMD command to set adapter to DHCP via netsh
            string command = $"/c netsh interface ip set address name=\"{adapterName}\" source=dhcp & netsh interface ip set dns name=\"{adapterName}\" source=dhcp";
            NetworkHelper.Log($"Executing DHCP Command: {command}");
            RunCmdElevated(command);
            NetworkHelper.Log($"Requested DHCP for {adapterName}.");
        }

        public static void SetStaticIP(string adapterName, string ipAddress, string prefixLength, string defaultGateway, string dns)
        {
            // Use netsh for static IP assignment
            string command = $"/c netsh interface ip set address name=\"{adapterName}\" static {ipAddress} {prefixLength} {defaultGateway} & netsh interface ip set dns name=\"{adapterName}\" static {dns}";
            NetworkHelper.Log($"Executing Static IP Command: {command}");
            RunCmdElevated(command);
            NetworkHelper.Log($"Requested Static IP for {adapterName}.");
        }

        public static void EnsureProcessRunning(string exePath, bool requestAdmin = false)
        {
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            {
                NetworkHelper.Log($"Cannot start process: file not found or path empty ({exePath})");
                return;
            }

            string exeName = Path.GetFileNameWithoutExtension(exePath);
            if (Process.GetProcessesByName(exeName).Length > 0)
            {
                NetworkHelper.Log($"{exeName} is already running.");
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    WorkingDirectory = Path.GetDirectoryName(exePath),
                    UseShellExecute = true,
                    Verb = requestAdmin ? "runas" : ""
                });
                NetworkHelper.Log($"Started {exeName} (Admin: {requestAdmin}).");
            }
            catch (Exception ex)
            {
                NetworkHelper.Log($"Failed to start {exeName}: {ex.Message}");
            }
        }

        public static void EnsureProcessStopped(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) return;
            string exeName = Path.GetFileNameWithoutExtension(exePath);
            var processes = Process.GetProcessesByName(exeName);
            foreach (var p in processes)
            {
                try
                {
                    p.Kill();
                    NetworkHelper.Log($"Stopped {exeName}.");
                }
                catch (Exception ex)
                {
                    NetworkHelper.Log($"Failed to stop {exeName}: {ex.Message}");
                }
            }
        }

        private static void RunCmdElevated(string arguments)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = arguments,
                    UseShellExecute = true,
                    Verb = "runas", // Request elevation
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                Process process = new Process { StartInfo = psi };
                process.Start();
                // Optionally wait for exit if we want blocking behavior, but we avoid blocking UI
                // process.WaitForExit(); 
            }
            catch (Exception ex)
            {
                NetworkHelper.Log($"Failed to run elevated CMD: {ex.Message}");
                System.Windows.MessageBox.Show($"网络配置更改失败，可能是由于权限不足：{ex.Message}", "IdleSleepMonitor", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }
    }
}
