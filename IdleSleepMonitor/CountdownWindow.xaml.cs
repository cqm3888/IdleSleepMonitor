using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace IdleSleepMonitor
{
    public partial class CountdownWindow : Window
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        private DispatcherTimer _timer = null!;
        private DispatcherTimer _inputCheckTimer = null!;
        private int _remainingSeconds;
        private bool _soundEnabled;
        private bool _useHibernate;

        // 防误触：窗口出现瞬间 WPF 会因激活/悬停重算补发一次合成 MouseMove，
        // 在换显卡、虚拟显示器作主屏等拓扑下尤其容易命中窗口并被误判为"用户操作"。
        // 因此只认「真实新增输入」：系统最后输入时间戳前移，或光标坐标确实变化。
        private TimeSpan _openIdle;
        private POINT _openCursorPos;
        private long _openedTick;
        private const int SyntheticEventGraceMs = 800;

        public CountdownWindow(int durationSeconds = 20, bool soundEnabled = true, bool useHibernate = true)
        {
            InitializeComponent();
            _remainingSeconds = durationSeconds;
            _soundEnabled = soundEnabled;
            _useHibernate = useHibernate;

            _openedTick = Environment.TickCount64;
            _openIdle = IdleDetector.GetIdleTime();
            GetCursorPos(out _openCursorPos);

            this.PreviewKeyDown += (s, e) => OnUserActivity("PreviewKeyDown");
            this.PreviewMouseMove += (s, e) => OnUserActivity("PreviewMouseMove");
            this.MouseDown += (s, e) => OnUserActivity("MouseDown");
            this.Loaded += (s, e) => LogWindowGeometry();
            StartCountdown();
        }

        private void StartCountdown()
        {
            UpdateText();
            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += Timer_Tick;
            _timer.Start();

            // Additional check for immediate input response (polling faster than 1s)
            _inputCheckTimer = new DispatcherTimer();
            _inputCheckTimer.Interval = TimeSpan.FromMilliseconds(200);
            _inputCheckTimer.Tick += InputCheckTimer_Tick;
            _inputCheckTimer.Start();

            // 记录此刻有哪些程序可能阻止睡眠
            _ = LogBlockingRequestsAsync();
        }

        private async System.Threading.Tasks.Task LogBlockingRequestsAsync()
        {
            string result = await System.Threading.Tasks.Task.Run(() => PowerManager.GetBlockingRequestsLog());
            NetworkHelper.Log($"Power requests snapshot at countdown start:\n{result}");
        }

        private void LogWindowGeometry()
        {
            try
            {
                var helper = new System.Windows.Interop.WindowInteropHelper(this);
                if (helper.Handle != IntPtr.Zero && GetWindowRect(helper.Handle, out RECT r))
                {
                    NetworkHelper.Log($"Countdown window shown at rect={r.Left},{r.Top} {r.Right - r.Left}x{r.Bottom - r.Top}px; " +
                                      $"cursor={_openCursorPos.X},{_openCursorPos.Y}; idleAtOpen={_openIdle.TotalSeconds:F1}s");
                }
            }
            catch { }
        }

        /// <summary>窗口打开之后是否真的来了新的键鼠输入。</summary>
        private bool HasNewUserInput()
        {
            // 1) 系统最后输入时间戳前移 => 空闲时间比打开时更短，说明有新输入
            if (IdleDetector.GetIdleTime() < _openIdle) return true;
            // 2) 光标坐标确实变化 => 鼠标真的动了（合成事件不会改坐标）
            if (GetCursorPos(out POINT p) && (p.X != _openCursorPos.X || p.Y != _openCursorPos.Y)) return true;
            return false;
        }

        private void OnUserActivity(string source)
        {
            // 忽略窗口刚出现时的合成事件
            if (Environment.TickCount64 - _openedTick < SyntheticEventGraceMs) return;
            if (!HasNewUserInput()) return;
            CloseWindowAndCancel(source);
        }

        private void InputCheckTimer_Tick(object? sender, EventArgs e)
        {
            if (HasNewUserInput())
            {
                CloseWindowAndCancel("IdleTimeReset");
            }
        }

        private void Timer_Tick(object? sender, EventArgs e)
        {
            _remainingSeconds--;
            UpdateText();

            if (_soundEnabled)
            {
                System.Media.SystemSounds.Exclamation.Play();
            }

            if (_remainingSeconds <= 0)
            {
                StopTimers();
                GoToSleep();
            }
        }

        private void UpdateText()
        {
            CountdownText.Text = _remainingSeconds.ToString();
        }

        private void GoToSleep()
        {
            string mode = _useHibernate ? "hibernate (S4)" : "sleep (S3)";
            NetworkHelper.Log($"Countdown finished. Requesting system {mode}...");
            bool ok = PowerManager.Sleep(_useHibernate);
            if (!ok)
            {
                string requests = PowerManager.GetBlockingRequestsLog();
                NetworkHelper.Log($"Power request FAILED ({mode}, SetSuspendState returned false). Power requests snapshot:\n{requests}");
            }
            Close();
        }

        private void CloseWindowAndCancel(string source)
        {
            NetworkHelper.Log($"Countdown canceled by real user input ({source}).");
            Close(); // OnClosed will stop timers
        }

        protected override void OnClosed(EventArgs e)
        {
            StopTimers();
            base.OnClosed(e);
        }

        private void StopTimers()
        {
            if (_timer != null && _timer.IsEnabled) _timer.Stop();
            if (_inputCheckTimer != null && _inputCheckTimer.IsEnabled) _inputCheckTimer.Stop();
        }
    }
}
