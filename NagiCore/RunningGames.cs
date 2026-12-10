using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Runtime.InteropServices;

namespace Nagi.Core
{
    // Resume and Close act on the process Playnite started for the game. A launcher that hands the game to another
    // process leaves nothing to act on, and they then do nothing.
    public sealed class RunningGames
    {
        private const int RestoreWindow = 9;
        private const int CloseGraceMs = 5000;

        private readonly Dictionary<Guid, int> processes = new Dictionary<Guid, int>();

        private readonly ConcurrentDictionary<Guid, DateTime> starts = new ConcurrentDictionary<Guid, DateTime>();

        // Asked before Nagi brings the game up or closes it, so a paused game is given back first.
        public Action<Guid> BeforeTouch { get; set; }

        // The game that started last and still runs.
        public Guid? Current { get; private set; }

        public TimeSpan? Elapsed(Guid gameId) => starts.TryGetValue(gameId, out var start)
            ? TimeSpan.FromSeconds(Math.Max(0, (DateTime.UtcNow - start).TotalSeconds)) : (TimeSpan?)null;

        public void Started(Guid gameId, int processId)
        {
            starts[gameId] = DateTime.UtcNow;
            Current = gameId;
            if (processId > 0) processes[gameId] = processId;
        }

        public void Stopped(Guid gameId)
        {
            processes.Remove(gameId);
            starts.TryRemove(gameId, out _);
            if (Current == gameId) Current = null;
        }

        public int ProcessWithWindow(Guid gameId)
        {
            if (!processes.TryGetValue(gameId, out var processId)) return 0;
            try
            {
                using (var process = Process.GetProcessById(processId)) return process.MainWindowHandle != IntPtr.Zero ? processId : 0;
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
            {
                return 0;
            }
        }

        public bool Resume(Guid gameId)
        {
            BeforeTouch?.Invoke(gameId);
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

        public bool CanResume(Guid gameId)
        {
            if (!processes.TryGetValue(gameId, out var processId)) return false;
            try
            {
                using (var process = Process.GetProcessById(processId)) return process.MainWindowHandle != IntPtr.Zero;
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
            {
                return false;
            }
        }

        // Asks the game's window to close as Alt+F4 would, and ends the process if it is still there after a grace period.
        public bool Close(Guid gameId)
        {
            BeforeTouch?.Invoke(gameId);
            if (!processes.TryGetValue(gameId, out var processId)) return Missing(gameId, "no process was reported");
            try
            {
                var process = Process.GetProcessById(processId);
                process.CloseMainWindow();
                Task.Run(() =>
                {
                    using (process)
                    {
                        if (process.WaitForExit(CloseGraceMs)) return;
                        try
                        {
                            process.Kill();
                            NagiLog.Info("Games: ended process " + processId + " of " + gameId);
                        }
                        catch (Exception e) when (e is Win32Exception || e is InvalidOperationException)
                        {
                            NagiLog.Error("Games: could not end process " + processId, e);
                        }
                    }
                });
                NagiLog.Info("Games: closing " + gameId + " in process " + processId);
                return true;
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
