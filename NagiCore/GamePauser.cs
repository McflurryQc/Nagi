using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace Nagi.Core
{
    // A running game paused while Nagi is in front of it: muted, and frozen unless it plays online. Every way back to the
    // game, its end and Playnite's exit give it back.
    public sealed class GamePauser
    {
        // A game's first seconds: launchers and splash windows come and go, and Playnite may come back in front.
        private static readonly TimeSpan StartingTime = TimeSpan.FromSeconds(5);

        private readonly RunningGames running;
        private readonly Func<bool> enabled;
        private readonly Func<Guid, string> installFolder;
        private readonly AppMute mute = new AppMute();
        private readonly int self = Process.GetCurrentProcess().Id;
        private WinEventProc foregroundChanged;
        private IntPtr hook;
        private int lastForeground;
        private Guid pausedGame;
        private int frozen;

        public GamePauser(RunningGames running, Func<bool> enabled, Func<Guid, string> installFolder)
        {
            this.running = running;
            this.enabled = enabled;
            this.installFolder = installFolder;
            running.BeforeTouch = gameId => Resume("Nagi acts on the game");
        }

        public PauseState State { get; private set; }

        public event Action Changed;

        public void Attach(Window window)
        {
            window.Activated += (s, e) => Pause();
            window.Deactivated += (s, e) => Resume("Playnite left the front");
            foregroundChanged = (hookHandle, kind, shown, objectId, childId, thread, time) =>
            {
                GetWindowThreadProcessId(shown, out var owner);
                if (owner != 0 && owner != self) lastForeground = owner;
            };
            hook = SetWinEventHook(ForegroundEvent, ForegroundEvent, IntPtr.Zero, foregroundChanged, 0, 0, OutOfContext);
        }

        public void Pause()
        {
            if (State != PauseState.None || !enabled()) return;
            var game = running.Current;
            if (game == null || running.Elapsed(game.Value) < StartingTime) return;
            var process = Target(game.Value);
            if (process == 0)
            {
                NagiLog.Info("Pause: no window of " + game + " to pause");
                return;
            }

            var family = GamePause.WithChildren(process);
            var executable = GamePause.ExecutableOf(process);
            var why = executable != null && GamePause.HasAntiCheat(executable) ? "anti-cheat next to it"
                : GamePause.IsOnline(family) ? "it is online" : null;
            mute.Mute(family);
            if (why == null)
            {
                if (GamePause.Suspend(process)) frozen = process;
                else why = "Windows would not let Nagi freeze it";
            }

            pausedGame = game.Value;
            State = frozen != 0 ? PauseState.Paused : PauseState.Muted;
            NagiLog.Info($"Pause: {Path.GetFileName(executable ?? process.ToString())} " +
                         (frozen != 0 ? "frozen" : "only muted, " + why) + $", {mute.Count} sound sessions muted");
            Changed?.Invoke();
        }

        public void Resume(string reason)
        {
            if (State == PauseState.None) return;
            if (frozen != 0 && !GamePause.Resume(frozen)) NagiLog.Info("Pause: could not unfreeze process " + frozen);
            frozen = 0;
            mute.Restore();
            pausedGame = Guid.Empty;
            State = PauseState.None;
            NagiLog.Info("Pause: game given back, " + reason);
            Changed?.Invoke();
        }

        public void Stopped(Guid gameId)
        {
            if (gameId == pausedGame) Resume("the game ended");
        }

        public void Stop()
        {
            Resume("Playnite is closing");
            if (hook != IntPtr.Zero) UnhookWinEvent(hook);
            hook = IntPtr.Zero;
        }

        // The process Playnite reported when it has a window; otherwise the window in front before Playnite, when it
        // belongs to the game's install folder (a launcher reported instead of the game).
        private int Target(Guid gameId)
        {
            var reported = running.ProcessWithWindow(gameId);
            if (reported != 0) return reported;
            var candidate = lastForeground;
            var folder = installFolder(gameId);
            if (candidate == 0 || string.IsNullOrEmpty(folder)) return 0;
            var executable = GamePause.ExecutableOf(candidate);
            return IsInside(executable, folder) ? candidate : 0;
        }

        public static bool IsInside(string file, string folder)
        {
            if (string.IsNullOrEmpty(file) || string.IsNullOrEmpty(folder)) return false;
            try
            {
                var root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
                return Path.GetFullPath(file).StartsWith(root, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
            {
                return false;
            }
        }

        private const uint ForegroundEvent = 3;
        private const uint OutOfContext = 0;

        private delegate void WinEventProc(IntPtr hook, uint kind, IntPtr window, int objectId, int childId, uint thread, uint time);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hook);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);
    }
}
