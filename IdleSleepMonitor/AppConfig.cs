using System;
using System.Collections.Generic;
using System.IO;

namespace IdleSleepMonitor
{
    public class AppConfig
    {
        private const string FileName = "config.ini";
        
        public int IdleTimeoutMinutes { get; set; } = 30;
        public int WakeIdleTimeoutMinutes { get; set; } = 2; // Time to sleep if woke up and no interaction
        public int MinAwakeMinutesAfterWake { get; set; } = 10; // 唤醒后至少保持清醒的宽限期（不受 ZCode 活跃影响）
        public int CountdownSeconds { get; set; } = 20;
        public bool SoundEnabled { get; set; } = true;
        // true = 闲置后休眠 (S4，整机断电、唤醒时设备全部重新初始化)；
        // false = 闲置后睡眠 (S3，低功耗恢复)。本机 S3 恢复会导致 GPU 从 PCIe 总线掉线，
        // 因此默认使用休眠。
        public bool UseHibernate { get; set; } = true;
        public string V2RayNPath { get; set; } = @"C:\Program Files\v2rayN\v2rayN.exe";
        
        // Net Configs
        public bool AutoDetectAdapters { get; set; } = true; // 配置的网卡名不存在时按类型自动抓取
        public string WiredAdapterName { get; set; } = "以太网";
        public string WiredStaticIP { get; set; } = "192.168.1.100";
        public string WiredSubnetMask { get; set; } = "255.255.255.0";
        public string WiredGateway { get; set; } = "192.168.1.1";
        public string WiredDNS { get; set; } = "192.168.1.1";
        public string WiredSecondaryDNS { get; set; } = "223.5.5.5"; // 次选 DNS（V2RAYA 有线模式用）
        
        public string WirelessAdapterName { get; set; } = "WLAN";
        public string WirelessStaticIP { get; set; } = "192.168.1.101";
        public string WirelessSubnetMask { get; set; } = "255.255.255.0";
        public string WirelessGateway { get; set; } = "192.168.1.1";
        public string WirelessDNS { get; set; } = "192.168.1.1";

        // WOL / Remote Host Monitoring Configs
        public bool WolEnabled { get; set; } = true; // 不需要远程唤醒的机器可设为 False
        public string TargetHostIp { get; set; } = "192.168.1.50";
        public string TargetMacAddress { get; set; } = "00:11:22:33:44:55";

        // 唤醒后 SMB 映射盘自动重连
        public bool SmbReconnectEnabled { get; set; } = true;
        public int SmbReconnectTimeoutSeconds { get; set; } = 300;

        // 进程活动白名单（逗号分隔）：当白名单内进程 CPU 活跃（在工作）时，自动阻止休眠/推迟空闲计算
        public string WatchProcesses { get; set; } = "ZCode";
        public double BusyCpuThresholdPercent { get; set; } = 2.5; // 判定为真正工作的 CPU 阈值(%)，过滤待机微弱心跳

        public static AppConfig Load()
        {
            var config = new AppConfig();
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);

            if (!File.Exists(path))
            {
                config.Save(); // Create default config file if not exists
                return config;
            }

            try
            {
                var lines = File.ReadAllLines(path);
                foreach (var line in lines)
                {
                    var parts = line.Split(new[] { '=' }, 2);
                    if (parts.Length != 2) continue;

                    string key = parts[0].Trim();
                    string value = parts[1].Trim();

                    switch (key)
                    {
                        case nameof(IdleTimeoutMinutes):
                            if (int.TryParse(value, out int itm)) config.IdleTimeoutMinutes = itm;
                            break;
                        case nameof(WakeIdleTimeoutMinutes):
                            if (int.TryParse(value, out int witm)) config.WakeIdleTimeoutMinutes = witm;
                            break;
                        case nameof(MinAwakeMinutesAfterWake):
                            if (int.TryParse(value, out int maaw)) config.MinAwakeMinutesAfterWake = Math.Max(1, maaw);
                            break;
                        case nameof(CountdownSeconds):
                            if (int.TryParse(value, out int cs)) config.CountdownSeconds = cs;
                            break;
                        case nameof(SoundEnabled):
                            if (bool.TryParse(value, out bool se)) config.SoundEnabled = se;
                            break;
                        case nameof(UseHibernate):
                            if (bool.TryParse(value, out bool uh)) config.UseHibernate = uh;
                            break;
                        case nameof(AutoDetectAdapters):
                            if (bool.TryParse(value, out bool ada)) config.AutoDetectAdapters = ada;
                            break;
                        case nameof(WolEnabled):
                            if (bool.TryParse(value, out bool we)) config.WolEnabled = we;
                            break;
                        case nameof(SmbReconnectEnabled):
                            if (bool.TryParse(value, out bool sre)) config.SmbReconnectEnabled = sre;
                            break;
                        case nameof(SmbReconnectTimeoutSeconds):
                            if (int.TryParse(value, out int srts)) config.SmbReconnectTimeoutSeconds = srts;
                            break;
                        case nameof(WatchProcesses):
                            config.WatchProcesses = value;
                            break;
                        case nameof(BusyCpuThresholdPercent):
                            if (double.TryParse(value, out double bctp)) config.BusyCpuThresholdPercent = bctp;
                            break;
                        case nameof(V2RayNPath):
                            config.V2RayNPath = value;
                            break;
                        case nameof(WiredAdapterName):
                            config.WiredAdapterName = value;
                            break;
                        case nameof(WiredStaticIP):
                            config.WiredStaticIP = value;
                            break;
                        case nameof(WiredSubnetMask):
                            config.WiredSubnetMask = value;
                            break;
                        case nameof(WiredGateway):
                            config.WiredGateway = value;
                            break;
                        case nameof(WiredDNS):
                            config.WiredDNS = value;
                            break;
                        case nameof(WiredSecondaryDNS):
                            config.WiredSecondaryDNS = value;
                            break;
                        case nameof(WirelessAdapterName):
                            config.WirelessAdapterName = value;
                            break;
                        case nameof(WirelessStaticIP):
                            config.WirelessStaticIP = value;
                            break;
                        case nameof(WirelessSubnetMask):
                            config.WirelessSubnetMask = value;
                            break;
                        case nameof(WirelessGateway):
                            config.WirelessGateway = value;
                            break;
                        case nameof(WirelessDNS):
                            config.WirelessDNS = value;
                            break;
                        case nameof(TargetHostIp):
                            config.TargetHostIp = value;
                            break;
                        case nameof(TargetMacAddress):
                            config.TargetMacAddress = value;
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading config: {ex.Message}");
            }

            return config;
        }

        public void Save()
        {
            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);
                var lines = new List<string>
                {
                    $"{nameof(IdleTimeoutMinutes)}={IdleTimeoutMinutes}",
                    $"{nameof(WakeIdleTimeoutMinutes)}={WakeIdleTimeoutMinutes}",
                    $"{nameof(MinAwakeMinutesAfterWake)}={MinAwakeMinutesAfterWake}",
                    $"{nameof(CountdownSeconds)}={CountdownSeconds}",
                    $"{nameof(SoundEnabled)}={SoundEnabled}",
                    $"{nameof(UseHibernate)}={UseHibernate}",
                    $"{nameof(AutoDetectAdapters)}={AutoDetectAdapters}",
                    $"{nameof(WolEnabled)}={WolEnabled}",
                    $"{nameof(SmbReconnectEnabled)}={SmbReconnectEnabled}",
                    $"{nameof(SmbReconnectTimeoutSeconds)}={SmbReconnectTimeoutSeconds}",
                    $"{nameof(V2RayNPath)}={V2RayNPath}",
                    $"{nameof(WiredAdapterName)}={WiredAdapterName}",
                    $"{nameof(WiredStaticIP)}={WiredStaticIP}",
                    $"{nameof(WiredSubnetMask)}={WiredSubnetMask}",
                    $"{nameof(WiredGateway)}={WiredGateway}",
                    $"{nameof(WiredDNS)}={WiredDNS}",
                    $"{nameof(WiredSecondaryDNS)}={WiredSecondaryDNS}",
                    $"{nameof(WirelessAdapterName)}={WirelessAdapterName}",
                    $"{nameof(WirelessStaticIP)}={WirelessStaticIP}",
                    $"{nameof(WirelessSubnetMask)}={WirelessSubnetMask}",
                    $"{nameof(WirelessGateway)}={WirelessGateway}",
                    $"{nameof(WirelessDNS)}={WirelessDNS}",
                    $"{nameof(TargetHostIp)}={TargetHostIp}",
                    $"{nameof(TargetMacAddress)}={TargetMacAddress}",
                    $"{nameof(WatchProcesses)}={WatchProcesses}",
                    $"{nameof(BusyCpuThresholdPercent)}={BusyCpuThresholdPercent}"
                };
                File.WriteAllLines(path, lines);
            }
            catch (Exception ex)
            {
                 System.Diagnostics.Debug.WriteLine($"Error saving config: {ex.Message}");
            }
        }
    }
}
