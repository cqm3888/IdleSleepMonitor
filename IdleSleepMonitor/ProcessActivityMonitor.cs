using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace IdleSleepMonitor
{
    /// <summary>
    /// 监控白名单进程（如 ZCode 等）的 CPU 活动状态。
    /// 当白名单进程正在执行远程操控或任务（CPU 持续消耗）时，视为用户/后台正在活跃使用，避免进入休眠。
    /// </summary>
    public class ProcessActivityMonitor
    {
        private readonly Dictionary<int, (TimeSpan CpuTime, DateTime SampleTime)> _lastSamples = new();
        private DateTime _lastCleanup = DateTime.Now;

        /// <summary>
        /// 检查配置的白名单进程中是否有任意一个处于“忙碌/活跃”状态。
        /// </summary>
        /// <param name="processNamesConfig">逗号分隔的进程名列表，如 "ZCode,ffmpeg"</param>
        /// <param name="cpuThresholdPercent">判定为忙碌的 CPU 使用率阈值（默认为 1.0%）</param>
        /// <param name="busyProcessName">输出当前忙碌的进程名与 CPU 使用率</param>
        /// <returns>若有白名单进程活跃则返回 true</returns>
        public bool IsAnyProcessBusy(string processNamesConfig, double cpuThresholdPercent, out string busyProcessName)
        {
            busyProcessName = string.Empty;
            if (string.IsNullOrWhiteSpace(processNamesConfig))
            {
                return false;
            }

            var targetNames = processNamesConfig
                .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p.Substring(0, p.Length - 4) : p)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (targetNames.Count == 0)
            {
                return false;
            }

            DateTime now = DateTime.Now;
            bool foundBusy = false;
            var currentPids = new HashSet<int>();
            int processorCount = Math.Max(1, Environment.ProcessorCount);

            try
            {
                var allProcesses = Process.GetProcesses();
                foreach (var proc in allProcesses)
                {
                    try
                    {
                        if (!targetNames.Contains(proc.ProcessName))
                        {
                            proc.Dispose();
                            continue;
                        }

                        int pid = proc.Id;
                        currentPids.Add(pid);
                        TimeSpan currentCpu = proc.TotalProcessorTime;

                        if (_lastSamples.TryGetValue(pid, out var last))
                        {
                            double elapsedSeconds = (now - last.SampleTime).TotalSeconds;
                            if (elapsedSeconds > 0.3) // 至少间隔 300ms 采样以保证计算稳定
                            {
                                double cpuUsedSeconds = (currentCpu - last.CpuTime).TotalSeconds;
                                if (cpuUsedSeconds > 0)
                                {
                                    // 计算此进程占单核/整机的有效 CPU 百分比
                                    double cpuPercent = (cpuUsedSeconds / (elapsedSeconds * processorCount)) * 100.0;
                                    
                                    // 过滤掉 Electron/Chromium 后台待机心跳（通常为 0.2%~0.8%、CPU 消耗仅十几毫秒）
                                    // 只有当 CPU 占用达到配置阈值（默认 2.5%）且在采样窗口内实际消耗超过 0.15 秒 CPU 时，才视为真正的对话/任务处理
                                    if (cpuPercent >= cpuThresholdPercent && cpuUsedSeconds >= 0.15)
                                    {
                                        foundBusy = true;
                                        busyProcessName = $"{proc.ProcessName} (PID:{pid}, CPU:{cpuPercent:F1}%)";
                                    }
                                }
                                _lastSamples[pid] = (currentCpu, now);
                            }
                        }
                        else
                        {
                            _lastSamples[pid] = (currentCpu, now);
                        }

                        proc.Dispose();
                    }
                    catch
                    {
                        // 忽略权限受限或已退出的子进程
                        try { proc.Dispose(); } catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error checking process activity: {ex.Message}");
            }

            // 定期清理已退出的 PID 记录
            if ((now - _lastCleanup).TotalMinutes > 2)
            {
                var deadPids = _lastSamples.Keys.Where(id => !currentPids.Contains(id)).ToList();
                foreach (var id in deadPids)
                {
                    _lastSamples.Remove(id);
                }
                _lastCleanup = now;
            }

            return foundBusy;
        }
    }
}
