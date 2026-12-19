using System;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace IdleSleepMonitor
{
    public static class PowerManager
    {
        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

        /// <summary>
        /// Puts the system into sleep (suspend) mode.
        /// </summary>
        /// <param name="hibernate">If true, hibernate; else suspend (sleep).</param>
        /// <returns>true if the suspend request was granted.</returns>
        public static bool Sleep(bool hibernate = false)
        {
            // forceCritical 传 false：让驱动有机会完成电源转换准备（传 true 会跳过通知，
            // 在显示驱动/PCIe 链路上更容易出现唤醒后设备无法恢复的问题）。
            return SetSuspendState(hibernate, false, false);
        }

        /// <summary>
        /// Queries which processes currently hold power requests (DISPLAY/SYSTEM/AWAYMODE)
        /// that can prevent the system from sleeping. Requires the process to run as
        /// administrator; otherwise returns an explanatory hint.
        /// </summary>
        public static string GetBlockingRequestsLog()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    bool isAdmin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
                    if (!isAdmin)
                    {
                        return "Skipped: process is not elevated. Run the app as administrator to record which programs block sleep (powercfg /requests needs elevation).";
                    }
                }

                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "powercfg",
                    Arguments = "/requests",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using (var process = new System.Diagnostics.Process { StartInfo = psi })
                {
                    process.Start();
                    Task<string> output = process.StandardOutput.ReadToEndAsync();
                    Task<string> err = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(10000))
                    {
                        try { process.Kill(); } catch { }
                        return "powercfg /requests timed out.";
                    }
                    string result = output.Result;
                    string error = err.Result;
                    return string.IsNullOrWhiteSpace(error) ? result : result + "\n" + error;
                }
            }
            catch (Exception ex)
            {
                return $"powercfg /requests failed: {ex.Message}";
            }
        }
    }
}
