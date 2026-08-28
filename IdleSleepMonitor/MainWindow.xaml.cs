using System;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Interop;
using Microsoft.Win32;

namespace IdleSleepMonitor
{
    public partial class MainWindow : Window
    {
        private DispatcherTimer _monitorTimer = null!;
        private DispatcherTimer _testWolTimer = null!;
        private bool _isCountdownOpen = false;
        private long _lastWakeTick = 0;
        private long _lastCheckTick = 0;
        private bool _hasUserInteractedPostWake = false;
        private AppConfig _config;

        public MainWindow()
        {
            InitializeComponent();
            _config = AppConfig.Load();
            ResetWakeState("Startup");
            StartMonitoring();
            StartTestWolTimer();
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            CheckAndWake();
        }

        private void ResetWakeState(string source)
        {
            _lastWakeTick = Environment.TickCount64;
            _lastCheckTick = _lastWakeTick;
            _hasUserInteractedPostWake = false;
            NetworkHelper.Log($"Wake state reset ({source}).");
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HwndSource? source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source?.AddHook(WndProc);
            NetworkHelper.Log("WndProc Hooked.");
            this.Hide();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_POWERBROADCAST = 0x0218;
            const int PBT_APMSUSPEND = 0x0004;
            const int PBT_APMRESUMESUSPEND = 0x0007;
            const int PBT_APMRESUMEAUTOMATIC = 0x0012;

            if (msg == WM_POWERBROADCAST)
            {
                int powerEvent = wParam.ToInt32();
                if (powerEvent == PBT_APMSUSPEND)
                {
                    NetworkHelper.Log("Power Message: Suspending system...");
                }
                else if (powerEvent == PBT_APMRESUMESUSPEND || powerEvent == PBT_APMRESUMEAUTOMATIC)
                {
                    string type = powerEvent == PBT_APMRESUMEAUTOMATIC ? "Automatic" : "Suspend";
                    NetworkHelper.Log($"Power Message: Resume {type} (Idle was {IdleDetector.GetIdleTime().TotalSeconds}s)");
                    ResetWakeState($"Resume {type}");
                    CheckAndWake();
                }
            }
            return IntPtr.Zero;
        }

        private void StartMonitoring()
        {
            _monitorTimer = new DispatcherTimer();
            _monitorTimer.Interval = TimeSpan.FromSeconds(1);
            _monitorTimer.Tick += MonitorTimer_Tick;
            _monitorTimer.Start();
        }

        private void StartTestWolTimer()
        {
            _testWolTimer = new DispatcherTimer();
            _testWolTimer.Interval = TimeSpan.FromMinutes(1);
            _testWolTimer.Tick += TestWolTimer_Tick;
            _testWolTimer.Start();
        }

        private async void TestWolTimer_Tick(object? sender, EventArgs e)
        {
            string targetIp = _config.TargetHostIp;
            string targetMac = _config.TargetMacAddress;
            
            bool isOnline = await NetworkHelper.PingHost(targetIp, _config.TargetSshPort, _config.TargetSshUser);
            if (!isOnline)
            {
                NetworkHelper.Log($"{targetIp} is offline, sending WOL...");
                await NetworkHelper.WakeOnLan(targetMac);
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                NetworkHelper.Log("PowerModeChanged: Resume");
                ResetWakeState("PowerModeChanged Resume");
                CheckAndWake();
            }
        }

        private async void CheckAndWake()
        {
            try
            {
                string targetMac = _config.TargetMacAddress;
                NetworkHelper.Log("System startup/resume: sending WOL...");
                await NetworkHelper.WakeOnLan(targetMac);
            }
            catch (Exception ex)
            {
                NetworkHelper.Log($"CheckAndWake Exception: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"CheckAndWake Error: {ex.Message}");
            }
        }

        private void MonitorTimer_Tick(object? sender, EventArgs e)
        {
            long currentTick = Environment.TickCount64;
            TimeSpan systemIdle = IdleDetector.GetIdleTime();
            
            // 1. Check for time jump (Backup wake detection)
            // If more than 5 seconds passed since last tick (which is 1s interval), 
            // the system was likely suspended.
            if (currentTick - _lastCheckTick > 5000)
            {
                NetworkHelper.Log($"Time jump detected: {currentTick - _lastCheckTick}ms. Resetting wake time.");
                ResetWakeState("Time jump");
            }
            _lastCheckTick = currentTick;

            // 2. Calculate time since last known wake
            TimeSpan timeSinceWake = TimeSpan.FromMilliseconds(Math.Max(0, currentTick - _lastWakeTick));

            // 3. Determine if user has interacted post wake
            if (!_hasUserInteractedPostWake)
            {
                if (systemIdle < timeSinceWake)
                {
                    _hasUserInteractedPostWake = true;
                    NetworkHelper.Log("Post-wake user input detected! Switched to normal idle timeout.");
                }
            }

            bool isWakeIdle = !_hasUserInteractedPostWake;
            TimeSpan effectiveIdle = isWakeIdle ? timeSinceWake : systemIdle;
            TimeSpan currentThreshold = isWakeIdle 
                ? TimeSpan.FromMinutes(_config.WakeIdleTimeoutMinutes) 
                : TimeSpan.FromMinutes(_config.IdleTimeoutMinutes);

            if (IsPaused)
            {
                if (_pauseUntil.HasValue && _pauseUntil.Value != DateTime.MaxValue)
                {
                    TimeSpan remaining = _pauseUntil.Value - DateTime.Now;
                    if (remaining <= TimeSpan.Zero)
                    {
                        SetPause(null); // Auto resume
                        IdleTimeText.Text = $"Idle: {effectiveIdle:hh\\:mm\\:ss} / {currentThreshold:hh\\:mm\\:ss}";
                    }
                    else
                    {
                        IdleTimeText.Text = $"Idle: {effectiveIdle:hh\\:mm\\:ss} (暂停中, 剩余 {remaining:mm\\:ss})";
                    }
                }
                else
                {
                    IdleTimeText.Text = $"Idle: {effectiveIdle:hh\\:mm\\:ss} (已暂停)";
                }
            }
            else
            {
                IdleTimeText.Text = $"Idle: {effectiveIdle:hh\\:mm\\:ss} / {currentThreshold:hh\\:mm\\:ss}";
            }

            if (!_isCountdownOpen && effectiveIdle >= currentThreshold && !IsPaused)
            {
                NetworkHelper.Log($"Threshold met. EffectiveIdle={effectiveIdle}, IsWakeIdle={isWakeIdle}");
                TriggerCountdown();
            }
        }

        private DateTime? _pauseUntil = null;

        public bool IsPaused => _pauseUntil.HasValue;

        public void SetPause(TimeSpan? duration)
        {
            if (duration == null)
            {
                _pauseUntil = null;
                NetworkHelper.Log("Sleep monitor resumed.");
            }
            else if (duration == TimeSpan.MaxValue)
            {
                _pauseUntil = DateTime.MaxValue;
                NetworkHelper.Log("Sleep monitor paused indefinitely.");
            }
            else
            {
                _pauseUntil = DateTime.Now.Add(duration.Value);
                NetworkHelper.Log($"Sleep monitor paused for {duration.Value.TotalMinutes} minutes.");
            }
        }

        private void TriggerCountdown()
        {
            _isCountdownOpen = true;
            // Pass config values to countdown window
            CountdownWindow countdown = new CountdownWindow(_config.CountdownSeconds, _config.SoundEnabled);
            countdown.Closed += (s, e) => 
            {
                _isCountdownOpen = false;
                // Double insurance: user closed countdown or sleep occurred/aborted.
                // Mark user interaction as true so it uses normal IdleTimeout instead of WakeIdle.
                _hasUserInteractedPostWake = true;
                _lastWakeTick = Environment.TickCount64;
                _lastCheckTick = _lastWakeTick;
            };
            countdown.Show();
        }

        private void TestSleep_Click(object sender, RoutedEventArgs e)
        {
           // For debugging, simulate threshold met
           TriggerCountdown();
        }

        protected override void OnContentRendered(EventArgs e)
        {
            base.OnContentRendered(e);
            this.Hide();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // Intercept close button to hide window to tray instead of exiting
            e.Cancel = true;
            this.Hide();
        }

        protected override void OnClosed(EventArgs e)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            base.OnClosed(e);
        }
    }
}