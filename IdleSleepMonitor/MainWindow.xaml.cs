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
        private ProcessActivityMonitor _processActivityMonitor = new();
        private long _lastProcessBusyTick = 0;
        private long _keepAwakeUntilTick = 0; // 唤醒宽限期截止（TickCount64）：唤醒后至少保持清醒 N 分钟

        public MainWindow()
        {
            InitializeComponent();
            _config = AppConfig.Load();
            ResetWakeState("Startup");
            StartMonitoring();
            StartTestWolTimer();
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            CheckAndWake();
            StartSmbReconnect();
        }

        private void ResetWakeState(string source)
        {
            _lastWakeTick = Environment.TickCount64;
            _lastCheckTick = _lastWakeTick;
            _hasUserInteractedPostWake = false;
            if (SystemKeepAwakeHelper.IsLocked)
            {
                SystemKeepAwakeHelper.ReleaseSystemLock();
            }
            // 唤醒宽限期：无论 ZCode 是否活跃，唤醒后至少保持清醒 N 分钟（对抗 Windows 无人值守 2 分钟重睡）
            _keepAwakeUntilTick = Environment.TickCount64 + (long)_config.MinAwakeMinutesAfterWake * 60_000;
            NetworkHelper.Log($"Wake state reset ({source}). Wake grace: at least {_config.MinAwakeMinutesAfterWake} min awake.");
        }

        private bool _smbReconnectRunning = false;

        private async void StartSmbReconnect()
        {
            if (!_config.SmbReconnectEnabled || _smbReconnectRunning) return;
            _smbReconnectRunning = true;
            try
            {
                await SmbReconnectHelper.ReconnectAfterWakeAsync(_config.SmbReconnectTimeoutSeconds);
            }
            finally
            {
                _smbReconnectRunning = false;
            }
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
                    // 睡眠时释放保活锁，避免残留锁影响下次唤醒行为
                    SystemKeepAwakeHelper.ReleaseSystemLock();
                    NetworkHelper.Log($"System suspending (sleep) at {DateTime.Now:yyyy-MM-dd HH:mm:ss}...");
                }
                else if (powerEvent == PBT_APMRESUMESUSPEND || powerEvent == PBT_APMRESUMEAUTOMATIC)
                {
                    string type = powerEvent == PBT_APMRESUMEAUTOMATIC ? "Automatic" : "Suspend";
                    NetworkHelper.Log($"System woke up (Resume {type}) at {DateTime.Now:yyyy-MM-dd HH:mm:ss} (Idle was {IdleDetector.GetIdleTime().TotalSeconds}s)");
                    ResetWakeState($"Resume {type}");
                    CheckAndWake();
                    StartSmbReconnect();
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
            if (!_config.WolEnabled) return;

            string targetIp = _config.TargetHostIp;
            string targetMac = _config.TargetMacAddress;
            
            bool isOnline = await NetworkHelper.PingHost(targetIp);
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
                StartSmbReconnect();
            }
        }

        private async void CheckAndWake()
        {
            if (!_config.WolEnabled) return;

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
                NetworkHelper.Log($"Time jump detected ({currentTick - _lastCheckTick}ms, likely system slept); treating as wake and resetting wake time.");
                ResetWakeState("Time jump");
                StartSmbReconnect();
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

            // 4. 检查白名单进程（如 ZCode 等）是否活跃
            bool isProcessBusy = _processActivityMonitor.IsAnyProcessBusy(
                _config.WatchProcesses,
                _config.BusyCpuThresholdPercent,
                out string busyInfo);

            if (isProcessBusy)
            {
                _lastProcessBusyTick = currentTick;
            }

            // 5. 持锁判定：ZCode 活跃 或 处于唤醒宽限期内，都持有持续防休眠锁
            bool inWakeGrace = currentTick < _keepAwakeUntilTick;
            if ((isProcessBusy || inWakeGrace) && !SystemKeepAwakeHelper.IsLocked)
            {
                SystemKeepAwakeHelper.AcquireSystemLock();
                NetworkHelper.Log(inWakeGrace
                    ? $"Wake grace active: system kept awake for at least {_config.MinAwakeMinutesAfterWake} min after wake (display sleep unaffected)."
                    : $"Watched process activity detected: {busyInfo}. Acquired continuous system awake lock (display sleep unaffected).");
            }
            else if (!inWakeGrace && SystemKeepAwakeHelper.IsLocked && (currentTick - _lastProcessBusyTick > 60000))
            {
                // 宽限期已过且 ZCode 静默超过 60 秒，释放锁，交还常规闲置计时
                SystemKeepAwakeHelper.ReleaseSystemLock();
                NetworkHelper.Log("Wake grace ended and watched process idle for 60s. Released continuous system awake lock; standard idle countdown resumed.");
            }

            if (isProcessBusy)
            {
                // 标记远程交互已发生
                _hasUserInteractedPostWake = true;
            }

            // 如果白名单进程最近刚活跃过，有效空闲时间按最近活跃时间计算（即从停止工作后重新开始计满 20 分钟）
            TimeSpan timeSinceLastProcessBusy = _lastProcessBusyTick == 0
                ? TimeSpan.MaxValue
                : TimeSpan.FromMilliseconds(Math.Max(0, currentTick - _lastProcessBusyTick));

            bool isWakeIdle = !_hasUserInteractedPostWake;
            TimeSpan baseIdle = isWakeIdle ? timeSinceWake : systemIdle;
            TimeSpan effectiveIdle = timeSinceLastProcessBusy < baseIdle ? timeSinceLastProcessBusy : baseIdle;
            TimeSpan currentThreshold = isWakeIdle 
                ? TimeSpan.FromMinutes(_config.WakeIdleTimeoutMinutes) 
                : TimeSpan.FromMinutes(_config.IdleTimeoutMinutes);

            if (IsPaused)
            {
                if (_pauseUntilTick.HasValue && _pauseUntilTick.Value != long.MaxValue)
                {
                    // 用 TickCount64 计时：睡眠期间暂停，不会被 DateTime.Now 跳变提前唤醒
                    long remainingMs = _pauseUntilTick.Value - currentTick;
                    if (remainingMs <= 0)
                    {
                        SetPause(null); // Auto resume
                        IdleTimeText.Text = $"Idle: {effectiveIdle:hh\\:mm\\:ss} / {currentThreshold:hh\\:mm\\:ss}";
                    }
                    else
                    {
                        TimeSpan remaining = TimeSpan.FromMilliseconds(remainingMs);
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

            // 宽限期内禁止触发倒计时，保证唤醒后至少 N 分钟不睡眠
            bool thresholdMet = !_isCountdownOpen && effectiveIdle >= currentThreshold && !IsPaused;
            if (thresholdMet && currentTick < _keepAwakeUntilTick)
            {
                if (!_graceSuppressLogged)
                {
                    NetworkHelper.Log($"Threshold met during wake grace; countdown suppressed until grace ends. EffectiveIdle={effectiveIdle:hh\\:mm\\:ss}");
                    _graceSuppressLogged = true;
                }
            }
            else
            {
                _graceSuppressLogged = false;
                if (thresholdMet)
                {
                    NetworkHelper.Log($"Threshold met. EffectiveIdle={effectiveIdle}, IsWakeIdle={isWakeIdle}");
                    TriggerCountdown();
                }
                else if (IsPaused && effectiveIdle >= currentThreshold && !_loggedPauseSkip)
                {
                    // 空闲已达阈值但未进入睡眠的原因记录：处于暂停状态
                    NetworkHelper.Log($"Idle threshold reached ({effectiveIdle:hh\\:mm\\:ss}) but monitor is paused; no countdown.");
                    _loggedPauseSkip = true;
                }
            }
            if (!IsPaused || effectiveIdle < currentThreshold)
            {
                _loggedPauseSkip = false;
            }
        }

        private long? _pauseUntilTick = null; // long.MaxValue 表示无限期暂停
        private bool _loggedPauseSkip = false;
        private bool _graceSuppressLogged = false;

        public bool IsPaused => _pauseUntilTick.HasValue;

        public void SetPause(TimeSpan? duration)
        {
            if (duration == null)
            {
                _pauseUntilTick = null;
                NetworkHelper.Log("Sleep monitor resumed.");
            }
            else if (duration == TimeSpan.MaxValue)
            {
                _pauseUntilTick = long.MaxValue;
                NetworkHelper.Log("Sleep monitor paused indefinitely.");
            }
            else
            {
                _pauseUntilTick = Environment.TickCount64 + (long)duration.Value.TotalMilliseconds;
                NetworkHelper.Log($"Sleep monitor paused for {duration.Value.TotalMinutes} minutes.");
            }
        }

        private void TriggerCountdown()
        {
            _isCountdownOpen = true;
            // Pass config values to countdown window
            CountdownWindow countdown = new CountdownWindow(_config.CountdownSeconds, _config.SoundEnabled, _config.UseHibernate);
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

        private bool _realExit = false;

        /// <summary>
        /// 应用退出时调用，允许窗口真正关闭（默认关闭按钮只是隐藏到托盘）。
        /// </summary>
        public void RequestRealClose() => _realExit = true;

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!_realExit)
            {
                // Intercept close button to hide window to tray instead of exiting
                e.Cancel = true;
                this.Hide();
                return;
            }
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            base.OnClosed(e);
        }
    }
}