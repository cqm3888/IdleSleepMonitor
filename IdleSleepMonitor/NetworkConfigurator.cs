using System.Diagnostics;
using System.Net.NetworkInformation;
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
                using (RegistryKey? registry = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Internet Settings", true))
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

        /// <summary>
        /// 解析实际要操作的网卡名：
        /// 1. 配置的名字真实存在时优先使用（尊重显式配置）；
        /// 2. 否则在 autoDetect 开启时按类型自动抓取（Up 状态，多个候选时优先有网关的）；
        /// 3. 找不到（如单网卡机器上缺另一种网卡）返回 null，由调用方跳过。
        /// </summary>
        public static string? ResolveAdapterName(string configuredName, NetworkInterfaceType preferredType, bool autoDetect)
        {
            try
            {
                var all = NetworkInterface.GetAllNetworkInterfaces();

                var exact = all.FirstOrDefault(n => n.Name.Equals(configuredName, StringComparison.OrdinalIgnoreCase));
                if (exact != null) return exact.Name;

                if (!autoDetect)
                {
                    NetworkHelper.Log($"Adapter '{configuredName}' not found and auto-detect is disabled; skipped.");
                    return null;
                }

                var candidates = all.Where(n => n.OperationalStatus == OperationalStatus.Up
                                             && n.NetworkInterfaceType == preferredType).ToList();
                var best = candidates.FirstOrDefault(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                           ?? candidates.FirstOrDefault();
                if (best != null)
                {
                    NetworkHelper.Log($"Auto-detected {preferredType} adapter: '{best.Name}' (configured '{configuredName}' not found).");
                    return best.Name;
                }

                NetworkHelper.Log($"No {preferredType} adapter found on this machine; skipped (single-NIC or none).");
                return null;
            }
            catch (Exception ex)
            {
                NetworkHelper.Log($"Adapter auto-detect failed: {ex.Message}");
                return null;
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
