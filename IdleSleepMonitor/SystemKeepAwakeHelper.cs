using System;
using System.Runtime.InteropServices;

namespace IdleSleepMonitor
{
    /// <summary>
    /// 提供系统级无感电源保活（防休眠）助手。
    /// 核心逻辑：采用 ES_CONTINUOUS 状态锁，向 Windows 声明当前正在执行关键后台任务。
    /// 效果：
    /// 1. 彻底冻结 Windows 的"无人值守唤醒 2 分钟快速重睡"机制，防止刚醒来几分钟又反复睡着；
    /// 2. 绝不请求显示器常亮 (ES_DISPLAY_REQUIRED)，也不发送虚拟按键，保持 5 分钟屏幕自动熄屏；
    /// 3. 当任务结束并静默一段时间后，释放持续锁，交还给 20 分钟闲置倒计时。
    /// </summary>
    public static class SystemKeepAwakeHelper
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern uint SetThreadExecutionState(uint esFlags);

        private const uint ES_SYSTEM_REQUIRED = 0x00000001;
        private const uint ES_CONTINUOUS      = 0x80000000;
        private const uint ES_AWAYMODE_REQUIRED = 0x00000040;

        private static bool _isLocked = false;

        /// <summary>
        /// 激活持续保活状态锁（锁定系统不休眠，直到显式释放）。
        /// </summary>
        public static void AcquireSystemLock()
        {
            try
            {
                if (!_isLocked)
                {
                    // 传入 ES_CONTINUOUS | ES_SYSTEM_REQUIRED，在 Windows 内核层面注册常驻后台保活
                    SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_AWAYMODE_REQUIRED);
                    _isLocked = true;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"AcquireSystemLock error: {ex.Message}");
            }
        }

        /// <summary>
        /// 释放持续保活状态锁，交还控制权给常规闲置休眠策略。
        /// </summary>
        public static void ReleaseSystemLock()
        {
            try
            {
                if (_isLocked)
                {
                    // 仅传 ES_CONTINUOUS 表示清除之前的保活标志
                    SetThreadExecutionState(ES_CONTINUOUS);
                    _isLocked = false;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"ReleaseSystemLock error: {ex.Message}");
            }
        }

        /// <summary>
        /// 当前是否处于保活锁激活状态。
        /// </summary>
        public static bool IsLocked => _isLocked;
    }
}
