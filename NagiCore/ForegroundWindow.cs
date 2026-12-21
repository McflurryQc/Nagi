using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Nagi.Core
{
    internal static class ForegroundWindow
    {
        private const int RestoreCommand = 9;

        internal static IntPtr Current => GetForegroundWindow();

        internal static void TryStartupFocus(IntPtr window, IntPtr previous, CancellationToken cancellation)
        {
            bool StillWaiting() => !cancellation.IsCancellationRequested && Current == previous;
            if (!StillWaiting() || IsHungAppWindow(previous)) return;

            BringToFront(window, StillWaiting);
            // Selene also uses the task switch when ordinary activation is denied.
            if (StillWaiting()) SwitchToThisWindow(window, true);
        }

        internal static void BringToFront(IntPtr window, Func<bool> canActivate = null)
        {
            if (canActivate?.Invoke() == false) return;
            if (IsIconic(window)) ShowWindow(window, RestoreCommand);
            var front = GetWindowThreadProcessId(Current, out _);
            var currentThread = GetCurrentThreadId();
            var attached = front != 0 && front != currentThread && AttachThreadInput(currentThread, front, true);
            try
            {
                if (canActivate?.Invoke() == false) return;
                BringWindowToTop(window);
                SetForegroundWindow(window);
            }
            finally
            {
                if (attached) AttachThreadInput(currentThread, front, false);
            }
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr window);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint thread, uint otherThread, bool attach);
        [DllImport("user32.dll")] private static extern void SwitchToThisWindow(IntPtr window, bool taskSwitch);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    }
}
