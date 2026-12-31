using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace Nagi.Core
{
    public static class LaunchText
    {
        public static string Status(bool starting, string source, PauseState pause = PauseState.None)
        {
            if (!starting) return pause == PauseState.Paused ? Words.Say("NagiCoreTextPaused") : pause == PauseState.Muted ? Words.Say("NagiCoreTextMuted") : Words.Say("NagiCoreTextRunning");
            return string.IsNullOrWhiteSpace(source) ? Words.Say("NagiCoreTextStarting") : Words.Say("NagiCoreTextStartingThrough0", source);
        }

        // What a start goes through: the emulator of an emulator action, else the library the game comes from.
        public static string Source(GameAction action, Func<Guid, string> emulatorName, Guid pluginId, Func<Guid, string> libraryName)
        {
            if (action != null && action.Type == GameActionType.Emulator && action.EmulatorId != Guid.Empty)
            {
                var emulator = emulatorName(action.EmulatorId);
                if (!string.IsNullOrWhiteSpace(emulator)) return emulator;
            }

            return pluginId == Guid.Empty ? null : libraryName(pluginId);
        }
    }

    public static class LaunchFolder
    {
        public static string Normalize(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return null;
            try
            {
                return Path.GetFullPath(folder.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
            {
                return null;
            }
        }

        public static bool Contains(string normalizedFolder, string path) =>
            normalizedFolder != null && !string.IsNullOrEmpty(path) && path.StartsWith(normalizedFolder, StringComparison.OrdinalIgnoreCase);
    }

    // A window that showed after Play, as the launch watch sees it.
    public sealed class SeenWindow
    {
        public SeenWindow(IntPtr handle, DateTime since, bool fromGame)
        {
            Handle = handle;
            Since = since;
            FromGame = fromGame;
        }

        public IntPtr Handle { get; }
        public DateTime Since { get; }
        public bool FromGame { get; }
    }

    public static class LaunchWindows
    {
        public static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

        // A launcher's window to put in front of the launch screen now, once it has waited. The game's own windows stay
        // under the launch screen until the hand-off (LaunchReady).
        public static SeenWindow InFrontNow(IEnumerable<SeenWindow> shown, DateTime now) =>
            shown.FirstOrDefault(w => !w.FromGame && now - w.Since >= Wait);
    }

    // What the launch watch sees of the game at one tick. Null times mean "not yet" or "not now".
    public sealed class LaunchSight
    {
        public TimeSpan? SinceStarted { get; set; }
        public TimeSpan? WindowUp { get; set; }
        public bool CoversScreen { get; set; }
        public TimeSpan Settled { get; set; }
        public TimeSpan Sounding { get; set; }
    }

    // When the launch screen hands over to the game. Until then the art stays up over the game's window, which often
    // shows black or a loading screen for seconds. A game is ready when it starts its music or intro; a window that only
    // holds still may still be loading.
    public static class LaunchReady
    {
        public static readonly TimeSpan Heard = TimeSpan.FromSeconds(0.4);
        public static readonly TimeSpan Settle = TimeSpan.FromSeconds(5);
        public static readonly TimeSpan FullScreenLimit = TimeSpan.FromSeconds(15);
        public static readonly TimeSpan WindowLimit = TimeSpan.FromSeconds(8);
        public static readonly TimeSpan NoWindowLimit = TimeSpan.FromSeconds(45);

        public static bool HandOver(LaunchSight sight)
        {
            if (!(sight.WindowUp is TimeSpan up)) return sight.SinceStarted >= NoWindowLimit;
            if (!sight.CoversScreen) return up >= WindowLimit;
            return sight.Sounding >= Heard || sight.Settled >= Settle || up >= FullScreenLimit;
        }

        // Which rule handed over, for the log.
        public static string Reason(LaunchSight sight) =>
            sight.WindowUp == null ? "no window of the game showed"
            : !sight.CoversScreen ? "its window has been up 8 s"
            : sight.Sounding >= Heard ? "the game is making sound"
            : sight.Settled >= Settle ? "its window held still 5 s without sound"
            : "its window has been up 15 s";
    }

    // Playnite marks itself inactive when a game reports started, expecting to be minimized, and only marks itself active
    // again when its window is activated; while inactive it ignores the controller. The launch screen keeps Playnite's
    // window in front past that point, so the controller went dead with the mouse still working. Playnite's flag is
    // put back whenever it says inactive while its window is the active one.
    internal static class PlayniteActive
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static void Follow(Dispatcher dispatcher, Func<Window> mainWindow)
        {
            var app = PlayniteSettingsSource.Application;
            var property = app?.GetType().GetProperty("IsActive", Instance);
            if (!(app is INotifyPropertyChanged observable) || property?.PropertyType != typeof(bool) || !property.CanWrite)
            {
                NagiLog.Info("Launch: Playnite's active state was not found; its controller input is left to Playnite");
                return;
            }

            observable.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName != "IsActive") return;
                dispatcher.BeginInvoke(new Action(() =>
                {
                    var window = mainWindow();
                    if (window == null || !window.IsActive || window.WindowState == WindowState.Minimized || (bool)property.GetValue(app)) return;
                    property.SetValue(app, true);
                    NagiLog.Info("Launch: Playnite marked itself inactive while its window is in front; its controller input is back on");
                }), DispatcherPriority.Background);
            };
        }
    }

    // Playnite's "Minimize when a game starts" minimizes Playnite the moment it reports the game started, which takes the
    // launch screen away before the game draws. Nagi turns it off for the start and applies it itself at the hand-off.
    // A marker file brings the setting back after a crash mid-start, before Playnite could be told.
    internal sealed class MinimizeHold
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private readonly string marker;

        public MinimizeHold(string dataDir)
        {
            marker = string.IsNullOrEmpty(dataDir) ? null : Path.Combine(dataDir, "minimize-held");
        }

        public bool Held { get; private set; }

        public void Hold()
        {
            if (Held || Read() != true) return;
            if (!Write(false)) return;
            Held = true;
            try
            {
                if (marker != null) File.WriteAllText(marker, "");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Info("Launch: could not write the minimize marker: " + e.Message);
            }
            NagiLog.Info("Launch: Playnite's minimize held back until the hand-off");
        }

        public void Restore(string why)
        {
            if (!Held) return;
            Held = false;
            Write(true);
            DeleteMarker();
            NagiLog.Info($"Launch: Playnite's minimize back on ({why})");
        }

        public void RestoreLeftOver()
        {
            if (marker == null || !File.Exists(marker)) return;
            Write(true);
            DeleteMarker();
            NagiLog.Info("Launch: Playnite's minimize back on (left held by an earlier session)");
        }

        private void DeleteMarker()
        {
            try
            {
                if (marker != null) File.Delete(marker);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Info("Launch: could not remove the minimize marker: " + e.Message);
            }
        }

        private static PropertyInfo Setting(out object owner)
        {
            var app = PlayniteSettingsSource.Application;
            var settings = app?.GetType().GetProperty("AppSettings", Instance)?.GetValue(app);
            owner = settings?.GetType().GetProperty("Fullscreen", Instance)?.GetValue(settings);
            var property = owner?.GetType().GetProperty("MinimizeAfterGameStartup", Instance);
            return property?.PropertyType == typeof(bool) && property.CanWrite ? property : null;
        }

        private static bool? Read()
        {
            var property = Setting(out var owner);
            if (property == null) NagiLog.Info("Launch: Playnite's minimize setting was not found; Playnite keeps its own timing");
            return (bool?)property?.GetValue(owner);
        }

        private static bool Write(bool value)
        {
            var property = Setting(out var owner);
            if (property == null) return false;
            property.SetValue(owner, value);
            return true;
        }
    }

    // One press of Play, from Playnite's OnGameStarting until the launch screen hands over to the game, the game stops or
    // the player cancels. Playnite cannot take back a start it has begun, so a cancel closes what opens from the game's
    // folder afterwards. While the game starts Playnite's window is held above the others, so a launcher's short pop-up
    // stays under the launch screen and a launcher window left waiting comes in front of it. The game's window gets the
    // focus under the launch screen, which keeps the art up until the game is showing, then fades to black and steps aside.
    public sealed class LaunchWatch
    {
        private static readonly TimeSpan WindowTick = TimeSpan.FromMilliseconds(250);
        private static readonly TimeSpan HoldLimit = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan CancelLimit = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan CancelQuiet = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan KillAfter = TimeSpan.FromSeconds(1.5);
        private const double ScreenShare = 0.95;
        private const float SoundFloor = 0.01f;
        public static readonly TimeSpan FadeOutTime = TimeSpan.FromMilliseconds(450);

        private readonly IPlayniteAPI api;
        private readonly Dispatcher dispatcher;
        private readonly MinimizeHold minimize;
        private readonly int ownProcess = Process.GetCurrentProcess().Id;
        private Attempt current;
        internal bool IsStarting => current != null && !current.Cancelled && !current.IsHandedOver;

        public LaunchWatch(IPlayniteAPI api, Dispatcher dispatcher, string dataDir)
        {
            this.api = api;
            this.dispatcher = dispatcher;
            minimize = new MinimizeHold(dataDir);
            minimize.RestoreLeftOver();
            PlayniteActive.Follow(dispatcher, () => MainWindow);
        }

        // The game is showing: the launch screen fades to black and hands over FadeOutTime later.
        public event Action<Guid> FadingOut;

        // The launch screen stepped aside for the game.
        public event Action<Guid> HandedOver;

        public string SourceFor(Guid gameId) => current != null && current.GameId == gameId ? current.Source : null;

        public bool WasCancelled(Guid gameId) => current != null && current.GameId == gameId && current.Cancelled;

        // The launch screen is still up for this game: it has not handed over, been cancelled or seen the game stop.
        public bool Waiting(Guid gameId) => current != null && current.GameId == gameId && !current.IsHandedOver && !current.Cancelled;

        public bool WasHandedOver(Guid gameId) => current != null && current.GameId == gameId && current.IsHandedOver;

        // Playnite is closing: its settings are saved next, so the player's minimize choice goes back first.
        public void Shutdown()
        {
            current?.StopWatchingWindows("Playnite is closing");
            minimize.Restore("Playnite is closing");
        }

        public void Starting(Game game, GameAction action)
        {
            if (!dispatcher.CheckAccess())
            {
                dispatcher.Invoke(() => Starting(game, action));
                return;
            }

            current?.StopWatchingWindows("another start");
            var source = LaunchText.Source(action, id => api.Database.Emulators.Get(id)?.Name, game.PluginId,
                id => api.Addons.Plugins.OfType<LibraryPlugin>().FirstOrDefault(p => p.Id == id)?.Name);
            var folder = LaunchFolder.Normalize(string.IsNullOrEmpty(game.InstallDirectory) ? null : api.ExpandGameVariables(game, game.InstallDirectory));
            current = new Attempt(this, game.Id, game.Name, source, folder);
            NagiLog.Info($"Launch: {game.Name} starting through {source ?? "nothing named"}, folder {folder ?? "none"}");
            current.WatchWindows();
        }

        public void Started(Guid gameId, int processId) => dispatcher.BeginInvoke(new Action(() =>
        {
            if (current == null || current.GameId != gameId) return;
            current.MarkStarted(processId);
        }));

        public void Stopped(Guid gameId) => dispatcher.BeginInvoke(new Action(() =>
        {
            if (current == null || current.GameId != gameId || current.Cancelled) return;
            current.StopWatchingWindows("the game stopped");
            current = null;
        }));

        public void Cancel(Guid gameId)
        {
            if (current == null || current.GameId != gameId || current.Cancelled) return;
            current.Cancel();
        }

        private Window MainWindow => Application.Current?.MainWindow;

        private IntPtr MainHandle => MainWindow == null ? IntPtr.Zero : new WindowInteropHelper(MainWindow).Handle;

        private sealed class Attempt
        {
            private readonly LaunchWatch watch;
            private readonly string folder;
            private readonly HashSet<int> processesBefore;
            private readonly HashSet<IntPtr> windowsBefore;
            private readonly Dictionary<IntPtr, SeenWindow> windowsSeen = new Dictionary<IntPtr, SeenWindow>();
            private readonly HashSet<IntPtr> windowsRaised = new HashSet<IntPtr>();
            private readonly Dictionary<int, DateTime> closing = new Dictionary<int, DateTime>();
            private readonly string name;
            private DispatcherTimer windowTimer;
            private DispatcherTimer cancelTimer;
            private DateTime cancelledAt;
            private DateTime lastMatch;
            private DateTime heldSince;
            private bool holding;
            private DateTime? startedAt;
            private int startedProcess;
            private IntPtr gameWindow;
            private IntPtr focusedGameWindow;
            private DateTime gameWindowSince;
            private DateTime? settledSince;
            private Win32.Rect settledRect;
            private string unsettledWhy = "";
            private DateTime? soundSince;
            private bool heardOnce;

            public Attempt(LaunchWatch watch, Guid gameId, string name, string source, string folder)
            {
                this.watch = watch;
                this.name = name;
                this.folder = folder;
                GameId = gameId;
                Source = source;
                processesBefore = Win32.ProcessIds();
                windowsBefore = new HashSet<IntPtr>(Win32.TopLevel(watch.ownProcess));
            }

            public Guid GameId { get; }
            public string Source { get; }
            public bool Cancelled { get; private set; }
            public bool IsHandedOver { get; private set; }

            public void MarkStarted(int processId)
            {
                if (startedAt != null) return;
                startedAt = DateTime.Now;
                startedProcess = processId;
                NagiLog.Info($"Launch: Playnite reports {name} started (process {processId}); the launch screen waits for the game to show");
            }

            public void WatchWindows()
            {
                Hold();
                if (holding) watch.minimize.Hold();
                windowTimer = new DispatcherTimer(DispatcherPriority.Background, watch.dispatcher) { Interval = WindowTick };
                windowTimer.Tick += (s, e) => LookAtWindows();
                windowTimer.Start();
            }

            public void StopWatchingWindows(string why)
            {
                windowTimer?.Stop();
                Release(why, Win32.Foreground);
            }

            // Only a start from Playnite in front: a game started while the player is elsewhere does not cover their window.
            private void Hold()
            {
                var window = watch.MainWindow;
                if (window == null || window.WindowState == WindowState.Minimized || Win32.Foreground != watch.MainHandle) return;
                window.Topmost = true;
                holding = true;
                heldSince = DateTime.Now;
                NagiLog.Info("Launch: launch screen held above other windows");
            }

            // WPF's Topmost off puts Playnite at the top of the ordinary windows; it goes just behind `behind` instead, so
            // the window that has the focus or was brought forward shows.
            private void Release(string why, IntPtr behind)
            {
                watch.minimize.Restore(why);
                if (!holding) return;
                holding = false;
                var window = watch.MainWindow;
                if (window != null) window.Topmost = false;
                var main = watch.MainHandle;
                if (behind != IntPtr.Zero && behind != main && main != IntPtr.Zero) Win32.PlaceBehind(main, behind);
                NagiLog.Info($"Launch: launch screen no longer held ({why})");
            }

            private void LookAtWindows()
            {
                if (IsHandedOver || Cancelled) return;
                var now = DateTime.Now;
                var shown = new HashSet<IntPtr>(Win32.TopLevel(watch.ownProcess).Where(h => !windowsBefore.Contains(h)));
                foreach (var gone in windowsSeen.Keys.Where(h => !shown.Contains(h)).ToList()) windowsSeen.Remove(gone);
                foreach (var handle in shown)
                {
                    if (!windowsSeen.ContainsKey(handle))
                        windowsSeen[handle] = new SeenWindow(handle, now, IsGames(handle));
                }

                if (holding && now - heldSince >= HoldLimit) Release($"still starting after {HoldLimit.TotalSeconds:0} s", Win32.Foreground);
                var mayRaise = holding || Win32.Foreground == watch.MainHandle;
                var front = LaunchWindows.InFrontNow(windowsSeen.Values.Where(w => !windowsRaised.Contains(w.Handle) && !IsGameWindow(w)), now);
                if (front != null && mayRaise)
                {
                    var launcher = Win32.ProcessName(front.Handle);
                    Release(launcher + " has waited " + LaunchWindows.Wait.TotalSeconds.ToString("0") + " s", front.Handle);
                    windowsRaised.Add(front.Handle);
                    Win32.BringForward(front.Handle);
                    NagiLog.Info($"Launch: {launcher} brought in front of the launch screen");
                }

                FollowGame(now, mayRaise);
            }

            private bool IsGames(IntPtr handle)
            {
                var process = Win32.ProcessId(handle);
                return process == startedProcess && startedProcess != 0 || LaunchFolder.Contains(folder, Win32.ImagePath(process));
            }

            // The game's own window: from its folder or its started process, or after Playnite reports the game started, any
            // new window that covers the screen.
            private bool IsGameWindow(SeenWindow seen) =>
                seen.FromGame || startedProcess != 0 && Win32.ProcessId(seen.Handle) == startedProcess
                || startedAt != null && Win32.Bounds(seen.Handle, out var bounds) && Win32.CoversMonitor(seen.Handle, bounds, ScreenShare);

            private void FollowGame(DateTime now, bool mayFocus)
            {
                var games = windowsSeen.Values.Where(IsGameWindow).Select(w => w.Handle).ToList();
                var foreground = Win32.Foreground;
                var fullScreen = games.Where(h => Win32.Bounds(h, out var b) && Win32.CoversMonitor(h, b, ScreenShare)).ToList();
                var game = fullScreen.Contains(foreground) ? foreground : fullScreen.FirstOrDefault();
                if (game == IntPtr.Zero) game = games.Contains(foreground) ? foreground : games.FirstOrDefault();
                if (game != gameWindow)
                {
                    gameWindow = game;
                    gameWindowSince = now;
                    settledSince = null;
                    if (game != IntPtr.Zero) NagiLog.Info($"Launch: the game's window {Win32.ProcessName(game)} showed");
                }

                var covers = false;
                if (game != IntPtr.Zero)
                {
                    if (mayFocus && focusedGameWindow != game)
                    {
                        focusedGameWindow = game;
                        Win32.BringForward(game);
                    }

                    var hasBounds = Win32.Bounds(game, out var bounds);
                    covers = hasBounds && Win32.CoversMonitor(game, bounds, ScreenShare);
                    var unsettled = !hasBounds ? "it has no size yet"
                        : !covers ? $"it is {bounds.Right - bounds.Left} x {bounds.Bottom - bounds.Top}, not full screen"
                        : foreground != game && Win32.ProcessId(foreground) != Win32.ProcessId(game)
                            ? "another window is in front: " + (foreground == watch.MainHandle ? "Playnite" : Win32.ProcessName(foreground))
                        : Win32.IsHung(game) ? "it is not answering Windows"
                        : settledSince != null && !bounds.Equals(settledRect) ? "its size or place changed"
                        : null;
                    if (unsettled != null) settledSince = null;
                    if (settledSince == null && unsettled == null)
                    {
                        settledSince = now;
                        settledRect = bounds;
                    }

                    // Logged only when the reason changes, to show why a game waits for the 8 s fallback.
                    if (unsettled != unsettledWhy)
                    {
                        NagiLog.Info("Launch: the game's window " + (unsettled == null ? "is settled" : "is not settled: " + unsettled));
                        unsettledWhy = unsettled;
                    }
                }

                Listen(covers ? game : IntPtr.Zero, now);
                var sight = new LaunchSight
                {
                    SinceStarted = now - startedAt,
                    WindowUp = game == IntPtr.Zero ? (TimeSpan?)null : now - gameWindowSince,
                    CoversScreen = covers,
                    Settled = settledSince == null ? TimeSpan.Zero : now - settledSince.Value,
                    Sounding = soundSince == null ? TimeSpan.Zero : now - soundSince.Value
                };
                if (LaunchReady.HandOver(sight)) FadeOut(game, LaunchReady.Reason(sight));
            }

            // Only while a full-screen game window is up: reading every audio session costs a little each time.
            private void Listen(IntPtr game, DateTime now)
            {
                if (game == IntPtr.Zero)
                {
                    soundSince = null;
                    return;
                }

                var processes = new HashSet<int> { Win32.ProcessId(game) };
                if (startedProcess != 0) processes.Add(startedProcess);
                foreach (var seen in windowsSeen.Values.Where(IsGameWindow)) processes.Add(Win32.ProcessId(seen.Handle));
                if (AppMute.Peak(processes) < SoundFloor)
                {
                    soundSince = null;
                    return;
                }

                if (soundSince != null) return;
                soundSince = now;
                if (!heardOnce) NagiLog.Info($"Launch: the game is making sound ({(now - gameWindowSince).TotalSeconds:0.0} s after its window showed)");
                heardOnce = true;
            }

            // The art fades to black, then the screen cuts to the game: a cut straight from the art looked abrupt.
            private void FadeOut(IntPtr game, string why)
            {
                windowTimer?.Stop();
                NagiLog.Info($"Launch: launch screen fades to black before the hand-off ({why})");
                watch.FadingOut?.Invoke(GameId);
                var fade = new DispatcherTimer(DispatcherPriority.Normal, watch.dispatcher) { Interval = FadeOutTime };
                fade.Tick += (s, e) =>
                {
                    fade.Stop();
                    if (Cancelled || IsHandedOver || watch.current != this) return;
                    HandOver(game == IntPtr.Zero || Win32.IsWindow(game) ? game : IntPtr.Zero, DateTime.Now);
                };
                fade.Start();
            }

            private void HandOver(IntPtr game, DateTime now)
            {
                IsHandedOver = true;
                var minimize = watch.minimize.Held;
                var why = game == IntPtr.Zero ? "no window of the game showed" : $"{name} is showing";
                Release("handed over: " + why, game == IntPtr.Zero ? Win32.Foreground : game);
                if (game != IntPtr.Zero) Win32.BringForward(game);
                if (minimize)
                {
                    var window = watch.MainWindow;
                    if (window != null) window.WindowState = WindowState.Minimized;
                }

                var since = startedAt == null ? "before Playnite reported it started" : $"{(now - startedAt.Value).TotalSeconds:0.0} s after Playnite reported it started";
                NagiLog.Info($"Launch: handed over to {name} ({why}, {since}){(minimize ? ", Playnite minimized" : "")}");
                watch.HandedOver?.Invoke(GameId);
            }

            public void Cancel()
            {
                Cancelled = true;
                windowTimer?.Stop();
                Release("cancelled", IntPtr.Zero);
                cancelledAt = lastMatch = DateTime.Now;
                if (folder == null)
                {
                    NagiLog.Info($"Launch: {name} cancelled; it has no install folder, so only the view goes");
                    return;
                }

                NagiLog.Info($"Launch: {name} cancelled; closing what opens from {folder}");
                cancelTimer = new DispatcherTimer(DispatcherPriority.Background, watch.dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };
                cancelTimer.Tick += (s, e) => CloseStarted();
                cancelTimer.Start();
            }

            private void CloseStarted()
            {
                var now = DateTime.Now;
                var found = false;
                foreach (var process in Process.GetProcesses())
                {
                    using (process)
                    {
                        if (processesBefore.Contains(process.Id) || process.Id == watch.ownProcess) continue;
                        if (!LaunchFolder.Contains(folder, Win32.ImagePath(process.Id))) continue;
                        found = true;
                        Close(process, now);
                    }
                }

                if (found) lastMatch = now;
                KeepPlayniteShown();
                var game = watch.api.Database.Games.Get(GameId);
                var settled = game == null || !game.IsLaunching && !game.IsRunning;
                if (now - cancelledAt < CancelLimit && !(settled && now - lastMatch >= CancelQuiet)) return;
                cancelTimer.Stop();
                NagiLog.Info($"Launch: cancel of {name} done after {(now - cancelledAt).TotalSeconds:0.0} s, Playnite {(settled ? "no longer starts it" : "still reports it starting or running")}");
            }

            private void Close(Process process, DateTime now)
            {
                try
                {
                    if (!closing.TryGetValue(process.Id, out var since))
                    {
                        closing[process.Id] = now;
                        process.CloseMainWindow();
                        NagiLog.Info($"Launch: closing {process.ProcessName} ({process.Id})");
                    }
                    else if (now - since >= KillAfter && !process.HasExited)
                    {
                        process.Kill();
                        NagiLog.Info($"Launch: ended {process.ProcessName} ({process.Id})");
                    }
                }
                catch (Exception e) when (e is Win32Exception || e is InvalidOperationException)
                {
                    NagiLog.Info($"Launch: could not close process {process.Id}: {e.Message}");
                }
            }

            // Playnite minimizes itself when a game it was starting reports started; after a cancel it stays in front.
            private void KeepPlayniteShown()
            {
                var window = watch.MainWindow;
                if (window == null || window.WindowState != WindowState.Minimized) return;
                Win32.Restore(watch.MainHandle);
                window.Activate();
            }
        }

        internal static bool LooksLikeFullscreenGame(IntPtr handle) =>
            !Win32.HasDesktopFrame(handle) && Win32.Bounds(handle, out var bounds) && Win32.CoversMonitor(handle, bounds, 1);

        private static class Win32
        {
            private const int OwnerWindow = 4;
            private const int WindowStyle = -16;
            private const int ExtendedStyle = -20;
            private const long Caption = 0x00C00000;
            private const long ToolWindow = 0x80;
            private const int RestoreCommand = 9;
            private const uint QueryLimited = 0x1000;
            private const uint NoSize = 0x1;
            private const uint NoMove = 0x2;
            private const uint NoActivate = 0x10;
            private const uint NearestMonitor = 2;

            public static IntPtr Foreground => GetForegroundWindow();

            public static HashSet<int> ProcessIds()
            {
                var ids = new HashSet<int>();
                foreach (var process in Process.GetProcesses())
                {
                    using (process) ids.Add(process.Id);
                }

                return ids;
            }

            public static List<IntPtr> TopLevel(int ownProcess)
            {
                var found = new List<IntPtr>();
                EnumWindows((handle, _) =>
                {
                    if (!IsWindowVisible(handle) || GetWindow(handle, OwnerWindow) != IntPtr.Zero || GetWindowTextLength(handle) == 0) return true;
                    if ((GetWindowLongPtr(handle, ExtendedStyle).ToInt64() & ToolWindow) != 0) return true;
                    GetWindowThreadProcessId(handle, out var process);
                    if (process != ownProcess) found.Add(handle);
                    return true;
                }, IntPtr.Zero);
                return found;
            }

            public static void BringForward(IntPtr handle)
            {
                if (IsIconic(handle)) ShowWindow(handle, RestoreCommand);
                SetForegroundWindow(handle);
            }

            public static void Restore(IntPtr handle)
            {
                if (handle != IntPtr.Zero) ShowWindow(handle, RestoreCommand);
            }

            public static void PlaceBehind(IntPtr handle, IntPtr after) => SetWindowPos(handle, after, 0, 0, 0, 0, NoSize | NoMove | NoActivate);

            public static bool Bounds(IntPtr handle, out Rect bounds) => GetWindowRect(handle, out bounds) && bounds.Right > bounds.Left && bounds.Bottom > bounds.Top;

            public static bool CoversMonitor(IntPtr handle, Rect bounds, double share)
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
                var monitor = MonitorFromWindow(handle, NearestMonitor);
                if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return false;
                var screen = info.Monitor;
                return bounds.Right - bounds.Left >= (screen.Right - screen.Left) * share && bounds.Bottom - bounds.Top >= (screen.Bottom - screen.Top) * share;
            }

            public static bool HasDesktopFrame(IntPtr handle) =>
                IsZoomed(handle) || (GetWindowLongPtr(handle, WindowStyle).ToInt64() & Caption) == Caption;

            public static bool IsHung(IntPtr handle) => IsHungAppWindow(handle);

            public static bool IsWindow(IntPtr handle) => IsWindowHandle(handle);

            [StructLayout(LayoutKind.Sequential)]
            public struct Rect : IEquatable<Rect>
            {
                public int Left;
                public int Top;
                public int Right;
                public int Bottom;

                public bool Equals(Rect other) => Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct MonitorInfo
            {
                public int Size;
                public Rect Monitor;
                public Rect Work;
                public uint Flags;
            }

            public static int ProcessId(IntPtr handle)
            {
                GetWindowThreadProcessId(handle, out var id);
                return id;
            }

            public static string ProcessName(IntPtr handle)
            {
                GetWindowThreadProcessId(handle, out var id);
                try
                {
                    using (var process = Process.GetProcessById(id)) return process.ProcessName;
                }
                catch (ArgumentException)
                {
                    return "a program that has ended";
                }
            }

            // Works on 64-bit processes from 32-bit Playnite, where Process.MainModule does not.
            public static string ImagePath(int processId)
            {
                var handle = OpenProcess(QueryLimited, false, processId);
                if (handle == IntPtr.Zero) return null;
                try
                {
                    var path = new StringBuilder(1024);
                    var size = path.Capacity;
                    return QueryFullProcessImageName(handle, 0, path, ref size) ? path.ToString() : null;
                }
                finally
                {
                    CloseHandle(handle);
                }
            }

            private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

            [DllImport("user32.dll")]
            private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

            [DllImport("user32.dll")]
            private static extern bool IsWindowVisible(IntPtr handle);

            [DllImport("user32.dll")]
            private static extern IntPtr GetWindow(IntPtr handle, int command);

            [DllImport("user32.dll")]
            private static extern int GetWindowTextLength(IntPtr handle);

            [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
            private static extern IntPtr GetWindowLongPtr(IntPtr handle, int index);

            [DllImport("user32.dll")]
            private static extern uint GetWindowThreadProcessId(IntPtr handle, out int processId);

            [DllImport("user32.dll")]
            private static extern IntPtr GetForegroundWindow();

            [DllImport("user32.dll")]
            private static extern bool SetForegroundWindow(IntPtr handle);

            [DllImport("user32.dll")]
            private static extern bool ShowWindow(IntPtr handle, int command);

            [DllImport("user32.dll")]
            private static extern bool IsIconic(IntPtr handle);

            [DllImport("user32.dll")]
            private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);

            [DllImport("user32.dll")]
            private static extern bool GetWindowRect(IntPtr handle, out Rect bounds);

            [DllImport("user32.dll")]
            private static extern IntPtr MonitorFromWindow(IntPtr handle, uint flags);

            [DllImport("user32.dll")]
            private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

            [DllImport("user32.dll")]
            private static extern bool IsHungAppWindow(IntPtr handle);

            [DllImport("user32.dll")]
            private static extern bool IsZoomed(IntPtr handle);

            [DllImport("user32.dll", EntryPoint = "IsWindow")]
            private static extern bool IsWindowHandle(IntPtr handle);

            [DllImport("kernel32.dll")]
            private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
            private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);

            [DllImport("kernel32.dll")]
            private static extern bool CloseHandle(IntPtr handle);
        }
    }
}
