using System;
using System.IO;

namespace IdleSleepSimple
{
    public class SimpleConfig
    {
        private const string FileName = "config.ini";

        public int IdleTimeoutMinutes { get; set; } = 20;          // 闲置超过该时间无条件休眠
        public bool OverrideBlockers { get; set; } = true;         // 将阻止休眠的设备/进程改为不得阻止
        public bool AutoStart { get; set; } = true;                // 开机自启动

        public static SimpleConfig Load()
        {
            var config = new SimpleConfig();
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);
            if (!File.Exists(path))
            {
                config.Save();
                return config;
            }
            try
            {
                foreach (var line in File.ReadAllLines(path))
                {
                    var parts = line.Split(new[] { '=' }, 2);
                    if (parts.Length != 2) continue;
                    string key = parts[0].Trim(), value = parts[1].Trim();
                    switch (key)
                    {
                        case nameof(IdleTimeoutMinutes):
                            if (int.TryParse(value, out int itm)) config.IdleTimeoutMinutes = Math.Max(1, itm);
                            break;
                        case nameof(OverrideBlockers):
                            if (bool.TryParse(value, out bool ob)) config.OverrideBlockers = ob;
                            break;
                        case nameof(AutoStart):
                            if (bool.TryParse(value, out bool a)) config.AutoStart = a;
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                SimpleLog.Write($"Error loading config: {ex.Message}");
            }
            return config;
        }

        public void Save()
        {
            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);
                File.WriteAllLines(path, new[]
                {
                    $"{nameof(IdleTimeoutMinutes)}={IdleTimeoutMinutes}",
                    $"{nameof(OverrideBlockers)}={OverrideBlockers}",
                    $"{nameof(AutoStart)}={AutoStart}"
                });
            }
            catch (Exception ex)
            {
                SimpleLog.Write($"Error saving config: {ex.Message}");
            }
        }
    }

    public static class SimpleLog
    {
        private static readonly string LogPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "simple.log");
        private static readonly object Lock = new object();
        private const long MaxLogBytes = 1024 * 1024;

        public static void Write(string message)
        {
            try
            {
                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}: {message}\n";
                lock (Lock)
                {
                    if (File.Exists(LogPath) && new FileInfo(LogPath).Length > MaxLogBytes)
                    {
                        string[] lines = File.ReadAllLines(LogPath);
                        File.WriteAllLines(LogPath, lines.Skip(lines.Length / 2));
                    }
                    File.AppendAllText(LogPath, line);
                }
            }
            catch { }
        }
    }

}
