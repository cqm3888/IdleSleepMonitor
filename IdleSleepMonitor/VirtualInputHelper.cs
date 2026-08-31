using System;
using System.Runtime.InteropServices;

namespace IdleSleepMonitor
{
    /// <summary>
    /// 提供系统级无感虚拟输入模拟。
    /// 当检测到与 ZCode 对话/活动时，发送无副作用的按键（如 VK_F24），
    /// 直接刷新 Windows 系统底层的 GetLastInputInfo 时间戳，让整个系统与监控器立即归零闲置时间。
    /// </summary>
    public static class VirtualInputHelper
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        private const byte VK_F24 = 0x87; // F24 键：无界面副作用，但能有效重置 Windows GetLastInputInfo
        private const uint KEYEVENTF_KEYUP = 0x0002;

        /// <summary>
        /// 模拟一次无副作用的键盘击键动作，刷新系统级最后输入时间。
        /// </summary>
        public static void SimulateActivity()
        {
            try
            {
                // 发送 F24 按下与释放事件
                keybd_event(VK_F24, 0, 0, UIntPtr.Zero);
                keybd_event(VK_F24, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"SimulateActivity error: {ex.Message}");
            }
        }
    }
}
