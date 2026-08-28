using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace IdleSleepMonitor
{
    public static class NetworkHelper
    {
        private static readonly string LogPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "debug.log");
        private static readonly object LogLock = new object();
        private const long MaxLogBytes = 1024 * 1024; // 1 MB, 超过后截断保留一半

        public static void Log(string message)
        {
            try
            {
                var newLog = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}: {message}\n";
                lock (LogLock)
                {
                    // 追加写入，代替整文件读写；超限时从尾部截断一半
                    if (System.IO.File.Exists(LogPath) && new System.IO.FileInfo(LogPath).Length > MaxLogBytes)
                    {
                        string[] lines = System.IO.File.ReadAllLines(LogPath);
                        System.IO.File.WriteAllLines(LogPath, lines.Skip(lines.Length / 2));
                    }
                    System.IO.File.AppendAllText(LogPath, newLog);
                }
            }
            catch { }
        }

        public static async Task<bool> PingHost(string ipAddress, int port = 22, string user = "root")
        {
            // 优先 ICMP 探测（毫秒级、无进程开销），不通时再用 SSH 确认
            try
            {
                using (var ping = new Ping())
                {
                    var reply = await ping.SendPingAsync(ipAddress, 2000);
                    if (reply.Status == IPStatus.Success)
                        return true;
                }
            }
            catch { }

            return await SshProbe(ipAddress, port, user);
        }

        private static async Task<bool> SshProbe(string ipAddress, int port, string user)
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
                    var exitTask = process.WaitForExitAsync();
                    var completed = await Task.WhenAny(exitTask, Task.Delay(5000)) == exitTask;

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
                byte[] packet = BuildMagicPacket(macAddress);
                Log($"Sending WOL to {macAddress} via {broadcastAddress} (x3)...");

                // 广播包在局域网中可能丢失，连发 3 次提高成功率
                using (var client = new UdpClient())
                {
                    client.EnableBroadcast = true;
                    IPEndPoint endpoint = new IPEndPoint(IPAddress.Parse(broadcastAddress), 9);
                    for (int i = 0; i < 3; i++)
                    {
                        await client.SendAsync(packet, packet.Length, endpoint);
                        await Task.Delay(100);
                    }
                }
                Log($"WOL packet sent successfully to {broadcastAddress}");
            }
            catch (Exception ex)
            {
                Log($"WOL Error: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"WOL Error: {ex.Message}");
            }
        }

        private static byte[] BuildMagicPacket(string macAddress)
        {
            // Parse MAC address - remove all non-hex characters
            var cleanMac = System.Text.RegularExpressions.Regex.Replace(macAddress, "[^0-9A-Fa-f]", "");
            if (cleanMac.Length != 12)
                throw new ArgumentException("Invalid MAC address");

            byte[] macBytes = new byte[6];
            for (int i = 0; i < 6; i++)
            {
                macBytes[i] = Convert.ToByte(cleanMac.Substring(i * 2, 2), 16);
            }

            // Magic Packet: 6 bytes of 0xFF + 16 repetitions of MAC
            byte[] packet = new byte[102]; // 6 + 16*6
            for (int i = 0; i < 6; i++)
            {
                packet[i] = 0xFF;
            }
            for (int i = 0; i < 16; i++)
            {
                Array.Copy(macBytes, 0, packet, 6 + i * 6, 6);
            }
            return packet;
        }
    }
}
