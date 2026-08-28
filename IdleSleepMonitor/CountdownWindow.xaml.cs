using System;
using System.Windows;
using System.Windows.Threading;

namespace IdleSleepMonitor
{
    public partial class CountdownWindow : Window
    {
        private DispatcherTimer _timer = null!;
        private DispatcherTimer _inputCheckTimer = null!;
        private int _remainingSeconds;
        private bool _soundEnabled;

        public CountdownWindow(int durationSeconds = 20, bool soundEnabled = true)
        {
            InitializeComponent();
            _remainingSeconds = durationSeconds;
            _soundEnabled = soundEnabled;
            // Add direct input listeners to the window as backup
            this.PreviewKeyDown += (s, e) => OnUserActivity();
            this.PreviewMouseMove += (s, e) => OnUserActivity();
            this.MouseDown += (s, e) => OnUserActivity();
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

        private async Task LogBlockingRequestsAsync()
        {
            string result = await Task.Run(() => PowerManager.GetBlockingRequestsLog());
            NetworkHelper.Log($"Power requests snapshot at countdown start:\n{result}");
        }

        private void OnUserActivity()
        {
             CloseWindowAndCancel();
        }

        private void InputCheckTimer_Tick(object? sender, EventArgs e)
        {
            if (IdleDetector.GetIdleTime().TotalSeconds < 1)
            {
                // User activity detected (idle time reset)
                CloseWindowAndCancel();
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
            NetworkHelper.Log("Countdown finished. Requesting system sleep...");
            bool ok = PowerManager.Sleep();
            if (!ok)
            {
                string requests = PowerManager.GetBlockingRequestsLog();
                NetworkHelper.Log($"Sleep FAILED (SetSuspendState returned false). Power requests snapshot:\n{requests}");
            }
            Close();
        }

        private void CloseWindowAndCancel()
        {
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
