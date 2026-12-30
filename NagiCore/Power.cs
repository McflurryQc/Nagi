using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Nagi.Core
{
    public static class Power
    {
        // False when hibernation is disabled (powercfg /h off) or the hardware has no hibernate state.
        public static bool CanHibernate()
        {
            try
            {
                return IsPwrHibernateAllowed();
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException)
            {
                NagiLog.Info("Power: hibernate support could not be read (" + e.GetType().Name + ")");
                return false;
            }
        }

        public static void Run(QuickAction action)
        {
            try
            {
                switch (action)
                {
                    case QuickAction.Sleep:
                        if (!SetSuspendState(false, false, false)) NagiLog.Info("Power: sleep was refused, error " + Marshal.GetLastWin32Error());
                        break;
                    case QuickAction.Hibernate:
                        if (!SetSuspendState(true, false, false)) NagiLog.Info("Power: hibernate was refused, error " + Marshal.GetLastWin32Error());
                        break;
                    case QuickAction.Restart:
                        Shutdown("/r /t 0");
                        break;
                    case QuickAction.ShutDown:
                        Shutdown("/s /t 0");
                        break;
                }
            }
            catch (Exception e) when (e is Win32Exception || e is InvalidOperationException)
            {
                NagiLog.Error("Power: " + action + " failed", e);
            }
        }

        private static void Shutdown(string arguments)
        {
            using (Process.Start(new ProcessStartInfo("shutdown.exe", arguments) { CreateNoWindow = true, UseShellExecute = false }))
            {
            }
        }

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

        [DllImport("powrprof.dll")]
        private static extern bool IsPwrHibernateAllowed();
    }
}
