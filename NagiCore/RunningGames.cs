using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Nagi.Core
{
    // Resume brings back the window of the process Playnite started for the game. A launcher that hands the game to
    // another process leaves nothing to bring back, and Resume then does nothing.
    public sealed class RunningGames
    {
        private const int RestoreWindow = 9;

        private readonly Dictionary<Guid, int> processes = new Dictionary<Guid, int>();

        public void Started(Guid gameId, int processId)
        {
            if (processId > 0) processes[gameId] = processId;
        }

        public void Stopped(Guid gameId) => processes.Remove(gameId);

        public bool Resume(Guid gameId)
        {
            if (!processes.TryGetValue(gameId, out var processId)) return Missing(gameId, "no process was reported");
            try
            {
                using (var process = Process.GetProcessById(processId))
                {
                    var window = process.MainWindowHandle;
                    if (window == IntPtr.Zero) return Missing(gameId, "process " + processId + " has no window");
                    if (IsIconic(window)) ShowWindow(window, RestoreWindow);
                    SetForegroundWindow(window);
                    NagiLog.Info("Home: resumed " + gameId + " in process " + processId);
                    return true;
                }
            }
            catch (ArgumentException)
            {
                processes.Remove(gameId);
                return Missing(gameId, "process " + processId + " has ended");
            }
        }

        private static bool Missing(Guid gameId, string why)
        {
            NagiLog.Info("Home: cannot resume " + gameId + ": " + why);
            return false;
        }

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);
    }
}
