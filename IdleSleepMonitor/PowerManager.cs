using System.Runtime.InteropServices;

namespace IdleSleepMonitor
{
    public static class PowerManager
    {
        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

        /// <summary>
        /// Puts the system into sleep (suspend) mode.
        /// </summary>
        /// <param name="hibernate">If true, hibernate; else suspend (sleep).</param>
        public static void Sleep(bool hibernate = false)
        {
            SetSuspendState(hibernate, true, false);
        }
    }
}
