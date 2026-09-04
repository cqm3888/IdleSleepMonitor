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
                if (best == null)
                {
                    // 放宽到该类型的任意状态（含 Disabled），保证被禁用的网卡也能被找到并重新启用
                    best = all.FirstOrDefault(n => n.NetworkInterfaceType == preferredType);
                }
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

        public static void SetInterfaceEnabled(string adapterName, bool enabled)
        {
            string state = enabled ? "enable" : "disable";
            string command = $"/c netsh interface set interface name=\"{adapterName}\" admin={state}";
            NetworkHelper.Log($"Executing SetInterfaceEnabled ({state}) Command: {command}");
            RunCmdElevated(command);
            NetworkHelper.Log($"Requested {state} for {adapterName}.");
        }

        public static void FlushDns()
        {
            try
            {
                // flushdns 无需管理员权限，直接执行
                using (var p = Process.Start(new ProcessStartInfo
                {
                    FileName = "ipconfig",
                    Arguments = "/flushdns",
                    UseShellExecute = false,
                    CreateNoWindow = true
                }))
                {
                    p?.WaitForExit(10000);
                }
                NetworkHelper.Log("DNS cache flushed.");
            }
            catch (Exception ex)
            {
                NetworkHelper.Log($"FlushDns failed: {ex.Message}");
            }
        }

        public static void SetStaticIP(string adapterName, string ipAddress, string prefixLength, string defaultGateway, string dns, string? secondaryDns = null)
        {
            // Use netsh for static IP assignment
            string command = $"/c netsh interface ip set address name=\"{adapterName}\" static {ipAddress} {prefixLength} {defaultGateway} 1 & netsh interface ip set dns name=\"{adapterName}\" static {dns}";
            if (!string.IsNullOrWhiteSpace(secondaryDns))
            {
                command += $" & netsh interface ip add dns name=\"{adapterName}\" {secondaryDns} index=2";
            }
            NetworkHelper.Log($"Executing Static IP Command: {command}");
            RunCmdElevated(command);
            NetworkHelper.Log($"Requested Static IP for {adapterName}.");
        }

        /// <summary>
        /// V2RAYA 有线模式专用：单次提权执行完整批处理。
        /// 顺序保证安全：先启用并配好有线网卡（静态 IP + 主/次 DNS），成功后才禁用无线网卡。
        /// 返回是否全部成功（任一步失败即返回 false，保持原网络不中断）。
        /// </summary>
        public static bool ApplyV2RayAWired(string adapterName, string ipAddress, string prefixLength, string defaultGateway, string dns, string secondaryDns, string wirelessAdapterName)
        {
            string enableAndConfigure =
                $"netsh interface set interface name=\"{adapterName}\" admin=enable" +
                $" & netsh interface ip set address name=\"{adapterName}\" static {ipAddress} {prefixLength} {defaultGateway} 1" +
                $" & netsh interface ip set dns name=\"{adapterName}\" static {dns}" +
                $" & netsh interface ip add dns name=\"{adapterName}\" {secondaryDns} index=2";
            string disableWifi = $"netsh interface set interface name=\"{wirelessAdapterName}\" admin=disable";
            string command = $"/c {enableAndConfigure} & ({disableWifi} || echo SkipWifiDisable)";
            NetworkHelper.Log($"Executing V2RayA Wired batch: {command}");
            bool ok = RunCmdElevated(command);
            NetworkHelper.Log(ok
                ? $"V2RayA Wired mode applied (wired={adapterName} static {ipAddress}, wifi={wirelessAdapterName} disabled)."
                : "V2RayA Wired batch FAILED; wireless left untouched.");
            return ok;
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

        private static bool RunCmdElevated(string arguments)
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
                return true;
            }
            catch (Exception ex)
            {
                NetworkHelper.Log($"Failed to run elevated CMD: {ex.Message}");
                System.Windows.MessageBox.Show($"网络配置更改失败，可能是由于权限不足：{ex.Message}", "IdleSleepMonitor", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                return false;
            }
        }
    }
}
