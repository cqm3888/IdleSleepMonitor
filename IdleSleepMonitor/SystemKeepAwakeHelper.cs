using System;
using System.Runtime.InteropServices;

namespace IdleSleepMonitor
{
    /// <summary>
    /// 提供系统级无感电源保活（防休眠）助手。
    /// 核心逻辑：仅向 Windows 请求系统核心保活 (ES_SYSTEM_REQUIRED)，
    /// 绝不请求显示器常亮 (ES_DISPLAY_REQUIRED)，也不模拟键鼠物理事件。
    /// 效果：手机远程操控 ZCode 时系统不休眠，同时完全不打断电脑物理屏幕 5 分钟自动熄屏。
    /// </summary>
    public static class SystemKeepAwakeHelper
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern uint SetThreadExecutionState(uint esFlags);

        // 仅重置系统空闲倒计时（防休眠），不点亮屏幕
        private const uint ES_SYSTEM_REQUIRED = 0x00000001;

        /// <summary>
        /// 触发一次系统级无感保活请求，重置 Windows 内核休眠倒计时。
        /// </summary>
        public static void KeepSystemAwake()
        {
            try
            {
                SetThreadExecutionState(ES_SYSTEM_REQUIRED);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"SetThreadExecutionState error: {ex.Message}");
            }
        }
    }
}
