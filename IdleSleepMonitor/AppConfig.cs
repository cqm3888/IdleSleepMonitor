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
        public int CountdownSeconds { get; set; } = 20;
        public bool SoundEnabled { get; set; } = true;
        public string V2RayNPath { get; set; } = @"C:\Program Files\v2rayN\v2rayN.exe";
        
        // Net Configs
        public string WiredAdapterName { get; set; } = "以太网";
        public string WiredStaticIP { get; set; } = "192.168.1.100";
        public string WiredSubnetMask { get; set; } = "255.255.255.0";
        public string WiredGateway { get; set; } = "192.168.1.1";
        public string WiredDNS { get; set; } = "192.168.1.1";
        
        public string WirelessAdapterName { get; set; } = "WLAN";
        public string WirelessStaticIP { get; set; } = "192.168.1.101";
        public string WirelessSubnetMask { get; set; } = "255.255.255.0";
        public string WirelessGateway { get; set; } = "192.168.1.1";
        public string WirelessDNS { get; set; } = "192.168.1.1";

        // WOL / Remote Host Monitoring Configs
        public string TargetHostIp { get; set; } = "192.168.1.50";
        public string TargetMacAddress { get; set; } = "00:11:22:33:44:55";
        public int TargetSshPort { get; set; } = 22;
        public string TargetSshUser { get; set; } = "root";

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
                        case nameof(CountdownSeconds):
                            if (int.TryParse(value, out int cs)) config.CountdownSeconds = cs;
                            break;
                        case nameof(SoundEnabled):
                            if (bool.TryParse(value, out bool se)) config.SoundEnabled = se;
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
                        case nameof(TargetSshPort):
                            if (int.TryParse(value, out int tsp)) config.TargetSshPort = tsp;
                            break;
                        case nameof(TargetSshUser):
                            config.TargetSshUser = value;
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
                    $"{nameof(CountdownSeconds)}={CountdownSeconds}",
                    $"{nameof(SoundEnabled)}={SoundEnabled}",
                    $"{nameof(V2RayNPath)}={V2RayNPath}",
                    $"{nameof(WiredAdapterName)}={WiredAdapterName}",
                    $"{nameof(WiredStaticIP)}={WiredStaticIP}",
                    $"{nameof(WiredSubnetMask)}={WiredSubnetMask}",
                    $"{nameof(WiredGateway)}={WiredGateway}",
                    $"{nameof(WiredDNS)}={WiredDNS}",
                    $"{nameof(WirelessAdapterName)}={WirelessAdapterName}",
                    $"{nameof(WirelessStaticIP)}={WirelessStaticIP}",
                    $"{nameof(WirelessSubnetMask)}={WirelessSubnetMask}",
                    $"{nameof(WirelessGateway)}={WirelessGateway}",
                    $"{nameof(WirelessDNS)}={WirelessDNS}",
                    $"{nameof(TargetHostIp)}={TargetHostIp}",
                    $"{nameof(TargetMacAddress)}={TargetMacAddress}",
                    $"{nameof(TargetSshPort)}={TargetSshPort}",
                    $"{nameof(TargetSshUser)}={TargetSshUser}"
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
