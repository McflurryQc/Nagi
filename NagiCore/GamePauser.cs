using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Nagi.Core
{
    // A running game paused while Nagi is in front of it: muted, and frozen unless it plays online. Every way back to the
    // game, its end and Playnite's exit give it back.
    public sealed class GamePauser
    {
        // A game's first seconds: launchers and splash windows come and go, and Playnite may come back in front.
        private static readonly TimeSpan StartingTime = TimeSpan.FromSeconds(5);

        // Playnite coming up over a game often loses the front for a moment and takes it back: nothing is paused until it
        // has stayed in front.
        private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(300);

        // A frozen window that Windows still talks to (in front, being activated) hangs whoever talks to it, Playnite
        // included: the game is minimized first and frozen only once it is.
        private static readonly TimeSpan Parking = TimeSpan.FromMilliseconds(450);

        private readonly RunningGames running;
        private readonly LaunchWatch launch;
        private readonly Func<bool> enabled;
        private readonly AppMute mute = new AppMute();
        private IntPtr playniteWindow;
        private DispatcherTimer settle;
        private DispatcherTimer parking;
        private int parked;
        private IntPtr parkedWindow;
        private Guid pausedGame;
        private int frozen;

        public GamePauser(RunningGames running, LaunchWatch launch, Func<bool> enabled)
        {
            this.running = running;
            this.launch = launch;
            this.enabled = enabled;
            running.BeforeTouch = gameId => Resume("Nagi acts on the game");
        }

        public PauseState State { get; private set; }

        public event Action Changed;

        public void Attach(Window window)
        {
            playniteWindow = new WindowInteropHelper(window).Handle;
            settle = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = Settle };
            settle.Tick += (s, e) =>
            {
                settle.Stop();
                if (window.IsActive) Pause();
            };
            parking = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = Parking };
            parking.Tick += (s, e) =>
            {
                parking.Stop();
                Freeze();
            };
            window.Activated += (s, e) => settle.Start();
            window.Deactivated += (s, e) =>
            {
                settle.Stop();
                if (State != PauseState.None) NagiLog.Info("Pause: front taken by " + Describe(GetForegroundWindow()));
                Resume("Playnite left the front");
            };
        }

        // The launch screen can outlast the startup grace period. Restoring a frozen window
        // during hand-off would block Playnite's UI thread until the game is resumed.
        internal static bool CanPause(TimeSpan? elapsed, bool waitingForLaunch) =>
            !waitingForLaunch && elapsed >= StartingTime;

        public void Pause()
        {
            if (State != PauseState.None || !enabled()) return;
            var game = running.Current;
            if (game == null || !CanPause(running.Elapsed(game.Value), launch.Waiting(game.Value))) return;
            var window = running.WindowOf(game.Value);
            var process = GameWindow.ProcessOf(window);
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
            pausedGame = game.Value;
            State = PauseState.Muted;
            NagiLog.Info($"Pause: {Path.GetFileName(executable ?? process.ToString())} muted, {mute.Count} sound sessions" +
                         (why != null ? ", not frozen: " + why : ", minimizing it"));
            if (why == null)
            {
                parked = process;
                parkedWindow = window;
                ShowWindowAsync(window, MinimizeWithoutActivating);
                parking.Start();
            }

            Changed?.Invoke();
        }

        private void Freeze()
        {
            if (State != PauseState.Muted || parked == 0) return;
            var process = parked;
            parked = 0;
            var front = GetForegroundWindow();
            if (!IsIconic(parkedWindow) || front != playniteWindow)
            {
                NagiLog.Info("Pause: not frozen, " + (IsIconic(parkedWindow) ? "Playnite is not in front: " + Describe(front) : "the game did not stay minimized"));
                return;
            }

            if (!GamePause.Suspend(process))
            {
                NagiLog.Info("Pause: not frozen, Windows would not let Nagi freeze it");
                return;
            }

            frozen = process;
            State = PauseState.Paused;
            NagiLog.Info("Pause: frozen");
            Changed?.Invoke();
        }

        private static string Describe(IntPtr window)
        {
            if (window == IntPtr.Zero) return "no window";
            var owner = GameWindow.ProcessOf(window);
            return Path.GetFileName(GamePause.ExecutableOf(owner) ?? "process " + owner);
        }

        public void Resume(string reason)
        {
            settle?.Stop();
            parking?.Stop();
            parked = 0;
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

        private const int MinimizeWithoutActivating = 7;

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr window, int command);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
    }
}
