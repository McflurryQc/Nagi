using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Runtime.InteropServices;

namespace Nagi.Core
{
    // Resume and Close act on the game's window: the one of the process Playnite reported, of its children, or of a
    // program in the game's folder when a launcher handed the game on.
    public sealed class RunningGames
    {
        private const int RestoreWindow = 9;
        private const int CloseGraceMs = 5000;

        private static readonly int Self = Process.GetCurrentProcess().Id;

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

        // Where the game's install folder is, to find its window when the reported process has none.
        public Func<Guid, string> InstallFolder { get; set; }

        public IntPtr WindowOf(Guid gameId)
        {
            processes.TryGetValue(gameId, out var processId);
            return GameWindow.Find(processId, InstallFolder?.Invoke(gameId), Self);
        }

        internal bool IsGuideProcess(Guid id, int pid, string path)
        {
            if (pid <= 0 || pid == Self || string.IsNullOrEmpty(path)) return false;
            switch (System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant())
            {
                case "steam": case "steamwebhelper": case "epicgameslauncher": case "galaxyclient":
                case "ubisoftconnect": case "upc": case "eadesktop": case "battle.net": case "explorer":
                case "applicationframehost": case "playnite.fullscreenapp": case "playnite.desktopapp":
                    return false;
            }
            return (processes.TryGetValue(id, out var reported) && reported == pid) ||
                GamePauser.IsInside(path, InstallFolder?.Invoke(id));
        }

        public bool Resume(Guid gameId)
        {
            BeforeTouch?.Invoke(gameId);
            var window = WindowOf(gameId);
            if (window == IntPtr.Zero) return Missing(gameId, processes.TryGetValue(gameId, out var reported)
                ? "no window of process " + reported + " or of its folder" : "no process was reported");
            if (IsIconic(window)) ShowWindowAsync(window, RestoreWindow);
            SetForegroundWindow(window);
            NagiLog.Info("Home: resumed " + gameId + " in process " + GameWindow.ProcessOf(window));
            return true;
        }

        public bool CanResume(Guid gameId) => WindowOf(gameId) != IntPtr.Zero;

        // Asks the game's window to close as Alt+F4 would, and ends the process if it is still there after a grace period.
        public bool Close(Guid gameId)
        {
            BeforeTouch?.Invoke(gameId);
            var shown = GameWindow.ProcessOf(WindowOf(gameId));
            if (shown == 0 && !processes.TryGetValue(gameId, out shown)) return Missing(gameId, "no process was reported");
            var processId = shown;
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
        private static extern bool ShowWindowAsync(IntPtr window, int command);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);
    }
}
