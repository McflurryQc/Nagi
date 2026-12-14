using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

        // The window to put in front of the launch screen now: the game's own at once, any other once it has waited.
        public static SeenWindow InFrontNow(IEnumerable<SeenWindow> shown, DateTime now) =>
            shown.FirstOrDefault(w => w.FromGame) ?? shown.FirstOrDefault(w => now - w.Since >= Wait);
    }

    // One press of Play, from Playnite's OnGameStarting until the game runs, stops or the player cancels. Playnite cannot
    // take back a start it has begun, so a cancel closes what opens from the game's folder afterwards. While the game
    // starts Playnite's window is held above the others, so a launcher's short pop-up stays under the launch screen; the
    // game's window, or a launcher window left waiting, comes in front of it.
    public sealed class LaunchWatch
    {
        private static readonly TimeSpan WindowTick = TimeSpan.FromMilliseconds(250);
        private static readonly TimeSpan HoldLimit = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan CancelLimit = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan CancelQuiet = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan KillAfter = TimeSpan.FromSeconds(1.5);

        private readonly IPlayniteAPI api;
        private readonly Dispatcher dispatcher;
        private readonly int ownProcess = Process.GetCurrentProcess().Id;
        private Attempt current;

        public LaunchWatch(IPlayniteAPI api, Dispatcher dispatcher)
        {
            this.api = api;
            this.dispatcher = dispatcher;
        }

        public string SourceFor(Guid gameId) => current != null && current.GameId == gameId ? current.Source : null;

        public bool WasCancelled(Guid gameId) => current != null && current.GameId == gameId && current.Cancelled;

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

        public void Started(Guid gameId) => dispatcher.BeginInvoke(new Action(() =>
        {
            if (current == null || current.GameId != gameId) return;
            current.Started = true;
            current.StopWatchingWindows("the game started");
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
            public bool Started { get; set; }
            public bool Cancelled { get; private set; }

            public void WatchWindows()
            {
                Hold();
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
                if (Started || Cancelled) return;
                var now = DateTime.Now;
                var shown = new HashSet<IntPtr>(Win32.TopLevel(watch.ownProcess).Where(h => !windowsBefore.Contains(h)));
                foreach (var gone in windowsSeen.Keys.Where(h => !shown.Contains(h)).ToList()) windowsSeen.Remove(gone);
                foreach (var handle in shown)
                {
                    if (!windowsSeen.ContainsKey(handle))
                        windowsSeen[handle] = new SeenWindow(handle, now, LaunchFolder.Contains(folder, Win32.ImagePath(Win32.ProcessId(handle))));
                }

                if (holding && now - heldSince >= HoldLimit) Release($"still starting after {HoldLimit.TotalSeconds:0} s", Win32.Foreground);
                var front = LaunchWindows.InFrontNow(windowsSeen.Values.Where(w => !windowsRaised.Contains(w.Handle)), now);
                if (front == null || !holding && Win32.Foreground != watch.MainHandle) return;
                var name = Win32.ProcessName(front.Handle);
                Release(front.FromGame ? "the game's window " + name + " showed" : name + " has waited " + LaunchWindows.Wait.TotalSeconds.ToString("0") + " s", front.Handle);
                windowsRaised.Add(front.Handle);
                Win32.BringForward(front.Handle);
                NagiLog.Info($"Launch: {name} brought in front of the launch screen");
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

        private static class Win32
        {
            private const int OwnerWindow = 4;
            private const int ExtendedStyle = -20;
            private const long ToolWindow = 0x80;
            private const int RestoreCommand = 9;
            private const uint QueryLimited = 0x1000;
            private const uint NoSize = 0x1;
            private const uint NoMove = 0x2;
            private const uint NoActivate = 0x10;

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

            [DllImport("kernel32.dll")]
            private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
            private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);

            [DllImport("kernel32.dll")]
            private static extern bool CloseHandle(IntPtr handle);
        }
    }
}
