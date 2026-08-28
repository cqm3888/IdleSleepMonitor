using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace IdleSleepMonitor
{
    public static class NetworkHelper
    {
        private static string LogPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "debug.log");

        public static void Log(string message)
        {
            try
            {
                const int MaxLines = 500;
                
                // 读取现有日志
                string[] lines = System.IO.File.Exists(LogPath) 
                    ? System.IO.File.ReadAllLines(LogPath) 
                    : new string[0];
                
                // 如果超过最大行数,只保留最新的行
                if (lines.Length >= MaxLines)
                {
                    lines = lines.Skip(lines.Length - MaxLines + 1).ToArray();
                }
                
                // 添加新日志
                var newLog = $"{DateTime.Now}: {message}";
                var updatedLines = lines.Concat(new[] { newLog }).ToArray();
                
                // 写回文件
                System.IO.File.WriteAllLines(LogPath, updatedLines);
            }
            catch {}
        }

        public static async Task<bool> PingHost(string ipAddress, int port = 22, string user = "root")
        {
            try
            {
                var startInfo = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "ssh",
                    Arguments = $"{user}@{ipAddress} -p {port} date",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using (var process = new System.Diagnostics.Process { StartInfo = startInfo })
                {
                    process.Start();
                    
                    // 等待最多 5 秒
                    var completed = await Task.Run(() => process.WaitForExit(5000));
                    
                    if (!completed)
                    {
                        try { process.Kill(); } catch { }
                        return false;
                    }

                    return process.ExitCode == 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public static async Task WakeOnLan(string macAddress, string broadcastAddress = "255.255.255.255")
        {
            try
            {
                Log($"Sending WOL to {macAddress} via {broadcastAddress}...");
                
                // Parse MAC address - remove all non-hex characters
                var cleanMac = System.Text.RegularExpressions.Regex.Replace(macAddress, "[^0-9A-Fa-f]", "");
                if (cleanMac.Length != 12)
                    throw new ArgumentException("Invalid MAC address");

                // Convert to bytes
                byte[] macBytes = new byte[6];
                for (int i = 0; i < 6; i++)
                {
                    macBytes[i] = Convert.ToByte(cleanMac.Substring(i * 2, 2), 16);
                }

                // Construct Magic Packet: 6 bytes of 0xFF + 16 repetitions of MAC
                byte[] packet = new byte[102]; // 6 + 16*6
                
                // Fill first 6 bytes with 0xFF
                for (int i = 0; i < 6; i++)
                {
                    packet[i] = 0xFF;
                }
                
                // Repeat MAC address 16 times
                for (int i = 0; i < 16; i++)
                {
                    Array.Copy(macBytes, 0, packet, 6 + i * 6, 6);
                }

                // Send to specific broadcast address
                using (var client = new UdpClient())
                {
                    client.EnableBroadcast = true;
                    IPEndPoint endpoint = new IPEndPoint(IPAddress.Parse(broadcastAddress), 9);
                    await client.SendAsync(packet, packet.Length, endpoint);
                    Log($"WOL packet sent successfully to {broadcastAddress}");
                }
            }
            catch (Exception ex)
            {
                Log($"WOL Error: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"WOL Error: {ex.Message}");
            }
        }

        private static byte[] ParseMacAddress(string macAddress)
        {
            // Remove all separators and check length
            var str = macAddress.Replace(":", "").Replace("-", "");
            if (str.Length != 12)
                throw new ArgumentException("Invalid MAC address length");

            byte[] bytes = new byte[6];
            for (int i = 0; i < 6; i++)
            {
                bytes[i] = Convert.ToByte(str.Substring(i * 2, 2), 16);
            }
            return bytes;
        }
    }
}
