using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed class GuideOverlay : IDisposable
    {
        private readonly Window main;
        private readonly InputRouter input;
        private readonly GamePauser pauser;
        private readonly Func<GuideTarget> current;
        private readonly DispatcherTimer check;
        private IDisposable listener;
        private GuideSession session;
        private Window panel;
        private GuideTarget target;
        private Window previous;
        private bool opened;
        private GuideVisit visit;
        private GuideAchievements achievements;
        private GuideCaptures captures;
        private readonly MotionPublisher motion;
        private readonly Func<string> profile;
        private readonly Func<ButtonStyle?> style;
        private readonly Playnite.SDK.IPlayniteAPI api;
        private readonly TrophyStore trophies;
        private readonly DiscordScreen discord;
        private readonly SteamAccount steam;

        public GuideOverlay(Window main, InputRouter input, GamePauser pauser, Func<GuideTarget> current,
            MotionPublisher motion, Func<string> profile, Func<ButtonStyle?> style, Playnite.SDK.IPlayniteAPI api,
            TrophyStore trophies, DiscordScreen discord, SteamAccount steam)
        {
            this.motion = motion;
            this.profile = profile;
            this.style = style;
            this.api = api;
            this.trophies = trophies;
            this.discord = discord;
            this.steam = steam;
            this.main = main;
            this.input = input;
            this.pauser = pauser;
            this.current = current;
            check = new DispatcherTimer(DispatcherPriority.Input, main.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(40)
            };
            check.Tick += Check;
            handoff = new DispatcherTimer(DispatcherPriority.Input, main.Dispatcher);
            handoff.Tick += FinishPress;
        }

        public bool IsOpen => session != null;
        public Func<ImageSource> Avatar { get; set; }

        internal GuideTarget ActiveTarget => session == null ? null : target;

        public void GameStarted(Guid game)
        {
            ClearGameData();
            if (!NagiCorePlugin.Settings.Current.InGameGuide) return;
            PrepareGameData(game);
            _ = achievements?.Refresh();
            _ = captures?.Refresh();
        }

        public void ClearGameData()
        {
            achievements?.Dispose();
            achievements = null;
            ClearCaptures();
        }

        public void ClearCaptures()
        {
            captures?.Dispose();
            captures = null;
        }

        private void PrepareGameData(Guid game)
        {
            var settings = NagiCorePlugin.Settings;
            var path = settings.FilePath;
            var account = steam?.SignedIn == true ? steam.Connection.SteamId : 0;
            var cards = new GuideDraft(settings).Layout.Cards;
            if (achievements != null && !achievements.Matches(game, path)) ClearGameData();
            if (achievements == null && trophies != null && cards.Any(c => c.Id == GuideSection.Achievements && c.Enabled))
                achievements = new GuideAchievements(game, path, id => Task.Run(() => trophies.Read(id)));

            if (captures != null && !captures.Matches(game, path, account)) ClearCaptures();
            if (captures != null || !cards.Any(c => c.Id == GuideSection.Captures && c.Enabled)) return;
            try
            {
                var title = api?.Database.Games.Get(game);
                if (title != null)
                    captures = new GuideCaptures(game, path, account, CaptureIndex.Reader(api, title, SteamRules.AccountId(account)));
            }
            catch (Exception e) { NagiLog.Error("Guide capture sources", e); }
        }

        private GuideTarget pending;
        private bool released;
        private bool restoreFocusSetting;
        private PlayniteSettingsSource playnite;
        private readonly DispatcherTimer handoff;
        private const string FocusSetting = "Fullscreen.GuideButtonFocusOnlyWhenNoGameRunning";

        // Playnite restores its main window on Guide release, before the plugin callback.
        // Scope the in-memory preference to this press. Never save a change to Playnite settings.
        private void ClaimPress()
        {
            handoff.Stop();
            released = false;
            handoff.Interval = TimeSpan.FromSeconds(5);
            handoff.Start();
            try
            {
                if (playnite == null) playnite = PlayniteSettingsSource.Find();
                if (playnite.TypeOf(FocusSetting) == typeof(bool) && !playnite.Read<bool>(FocusSetting))
                {
                    restoreFocusSetting = true;
                    playnite.Write(FocusSetting, true);
                }
            }
            catch (Exception error) { NagiLog.Error("Guide: could not claim shortcut", error); }
        }

        private void ReleasePress()
        {
            released = true;
            handoff.Stop();
            handoff.Interval = TimeSpan.FromMilliseconds(140);
            handoff.Start();
        }

        private void ResetPress()
        {
            handoff.Stop();
            pending = null;
            released = false;
            if (!restoreFocusSetting) return;
            restoreFocusSetting = false;
            try { playnite.Write(FocusSetting, false); }
            catch (Exception error) { NagiLog.Error("Guide: could not restore shortcut", error); }
        }

        internal bool Shortcut(NagiInput value)
        {
            if (pending != null)
            {
                if (value.Kind == InputKind.Release && !released) ReleasePress();
                return true;
            }
            if (value.Kind != InputKind.Press || IsOpen || input.InputWindow != null) return false;
            var game = current();
            if (game == null || !game.CanPresent(GetForegroundWindow())) return false;
            pending = game;
            ClaimPress();
            return true;
        }

        private void FinishPress(object sender, EventArgs args)
        {
            var game = released ? pending : null;
            ResetPress();
            if (game == null || IsOpen || GetForegroundWindow() != game.Window) return;
            var reason = "handoff failed";
            try
            {
                if (!game.SameGame(current())) return;
                if (TryOpen(game, api?.Database.Games.Get(game.Game)?.Name ?? "", out reason)) return;
            }
            catch (Exception error) { NagiLog.Error("Guide: handoff failed", error); }
            if (GetForegroundWindow() == game.Window && GameWindow.ProcessOf(game.Window) == game.ProcessId)
            {
                NagiLog.Info($"Guide: returning to Home ({reason})");
                ForegroundWindow.BringToFront(new WindowInteropHelper(main).Handle,
                    () => GetForegroundWindow() == game.Window);
            }
        }

        internal static bool CanCover(IntPtr window)
        {
            const int exclusiveFullscreen = 3;
            return IsWindowVisible(window) && !IsIconic(window) && !IsHungAppWindow(window) &&
                SHQueryUserNotificationState(out var state) == 0 && state != exclusiveFullscreen;
        }

        private bool TryOpen(GuideTarget game, string title, out string reason)
        {
            reason = "busy or game window unavailable";
            if (IsOpen || pauser.State != PauseState.None || input.InputWindow != null || input.IsTyping ||
                main.Dispatcher.HasShutdownStarted || !Visible(game) || !GetWindowRect(game.Window, out var bounds))
                return false;
            var template = main.TryFindResource("NagiGuideTemplate") as DataTemplate;
            try
            {
                var path = GamePause.ExecutableOf(game.ProcessId);
                if (template == null || path == null)
                {
                    reason = template == null ? "Guide template missing" : "game executable unavailable";
                    return false;
                }
                var family = GamePause.WithChildren(game.ProcessId);
                var protectedGame = GamePause.HasAntiCheat(path, unknown: true);
                var owner = GamePause.InternetOwner(family);
                if (!pauser.PrepareGuide(game, protectedGame, owner))
                {
                    reason = protectedGame ? "protected or inaccessible game" : GamePauser.ConnectionBlock(game.ProcessId, owner);
                    return false;
                }
                reason = "game window changed or overlay could not be positioned";
                if (GetForegroundWindow() != game.Window) return false;
                target = game;
                previous = input.InputWindow;
                session = new GuideSession(game, input.ControllerSample);
                listener = input.Listen(Handle);
                var view = new ContentControl { ContentTemplate = template, Focusable = true, FocusVisualStyle = null };
                int height = bounds.Bottom - bounds.Top;
                int screen = bounds.Right - bounds.Left;
                if (height <= 0 || screen <= 0) { Dispose(); return false; }
                int logicalHeight = Math.Min(1080, (int)(1920.0 * height / screen));
                string last = null;
                PrepareGameData(game.Game);
                visit = new GuideVisit(game, title, profile(), style(), NagiCorePlugin.Settings, api, achievements, discord, steam,
                    model =>
                    {
                        model.Avatar = Avatar?.Invoke();
                        view.Content = model;
                        var selected = model.Rows.Find(r => r.Selected)?.Id;
                        GuideView.RevealRow(view, selected == last ? null : motion);
                        last = selected;
                    }, () => opened && panel.IsActive && session.Interactive && pauser.CanControlGuide(game),
                    () => session.Input(PadButton.B, InputKind.Press), current, logicalHeight, captures);
                int width = screen * visit.Layout.Width / 100;
                int x = visit.Layout.Left ? bounds.Left + screen / 35 : bounds.Right - width - screen / 35;
                var surface = new Grid { Width = visit.Layout.Width * 19.2, Height = Math.Max(440, logicalHeight) };
                view.VerticalAlignment = VerticalAlignment.Center;
                surface.Children.Add(view);
                panel = new Window
                {
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                    ShowInTaskbar = false, AllowsTransparency = true, Background = Brushes.Transparent,
                    Topmost = true, Content = new Viewbox { Child = surface }, WindowStartupLocation = WindowStartupLocation.Manual,
                    Width = width, Height = height
                };
                var handle = new WindowInteropHelper(panel).EnsureHandle();
                if (!SetWindowPos(handle, IntPtr.Zero, x, bounds.Top, width, height, 0x14))
                {
                    Dispose();
                    return false;
                }
                panel.Closed += Closed;
                panel.Deactivated += Deactivated;
                main.Closed += Closed;
                input.InputWindow = panel;
                if (GetForegroundWindow() != game.Window) { Dispose(); return false; }
                panel.Show();
                if (GetForegroundWindow() == game.Window)
                    ForegroundWindow.BringToFront(handle, () => GetForegroundWindow() == game.Window && !IsHungAppWindow(game.Window));
                view.Focus();
                reason = game.Live ? "Live Guide could not retain focus" : "overlay could not retain focus or safely pause the game";
                // Do not suspend a foreground window or attach input to a frozen UI thread.
                if (panel == null || !panel.IsActive || GetForegroundWindow() != handle || !Visible(game) ||
                    !pauser.TryEnterGuide(game, family, game.Live ? owner : GamePause.InternetOwner(family),
                        protectedGame, () => GamePause.PauseForGuide(game, handle)) ||
                    !session.CanStay(current(), input.ControllerSample) || GetForegroundWindow() != handle)
                {
                    Dispose();
                    return false;
                }
                session.Input(PadButton.Guide, InputKind.Release);
                opened = true;
                visit.Tick();
                motion?.Reveal(view);
                check.Start();
                NagiLog.Info(game.Live ? "Guide: Live Guide opened with game and audio running" : "Guide: paused game and opened overlay");
                return true;
            }
            catch (Exception error)
            {
                reason = "overlay error";
                NagiLog.Error("Guide: opening failed", error);
                Dispose();
                return false;
            }
        }

        internal bool Handle(NagiInput value)
        {
            if (!IsOpen) return false;
            try
            {
                if (value.Button == PadButton.Guide && value.Source == InputSource.Controller)
                {
                    if (value.Kind == InputKind.Press) ClaimPress();
                    if (value.Kind == InputKind.Release) ReleasePress();
                }
                if (!session.Interactive) session.Input(value.Button, value.Kind);
                else if (value.Kind == InputKind.Press || value.Kind == InputKind.Repeat)
                    visit?.Input(value.Button, value.Kind == InputKind.Repeat);
            }
            catch (Exception error)
            {
                NagiLog.Error("Guide input failed", error);
                Dispose();
            }
            return true;
        }

        private void Check(object sender, EventArgs e)
        {
            if (session == null) return;
            try
            {
                var sample = input.ControllerSample;
                if (!panel.IsActive || !visit.Valid || !pauser.CanControlGuide(target) || !session.CanStay(current(), sample) ||
                    !Visible(target))
                {
                    Dispose();
                    return;
                }
                visit.Tick();
                if (handoff.IsEnabled || !session.ReadyToReturn(input.HasHeldButtons || Mouse.LeftButton == MouseButtonState.Pressed,
                    sample)) return;
                if (visit.GoingHome)
                {
                    opened = false;
                    pauser.TransferGuideToHome();
                    try
                    {
                        if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
                        main.Activate();
                    }
                    finally
                    {
                        if (!main.IsActive) pauser.Resume("Home could not take focus");
                        Dispose();
                    }
                    return;
                }
                var game = target.Window;
                var process = target.ProcessId;
                var overlay = new WindowInteropHelper(panel).Handle;
                Dispose();
                var front = GetForegroundWindow();
                if (GameWindow.ProcessOf(game) == process &&
                    (front == overlay || front == IntPtr.Zero || front == new WindowInteropHelper(main).Handle))
                    SetForegroundWindow(game);
            }
            catch (Exception error)
            {
                NagiLog.Error("Guide: lost session", error);
                Dispose();
            }
        }

        private void Deactivated(object sender, EventArgs e)
        {
            if (opened) Dispose();
        }

        private void Closed(object sender, EventArgs e)
        {
            if (sender == panel)
            {
                if (input.InputWindow == panel) input.InputWindow = previous;
                panel = null;
            }
            Dispose();
        }

        public void Dispose()
        {
            ResetPress();
            if (session == null || !session.Close()) return;
            check.Stop();
            // Closing a topmost panel can synchronously activate the underlying game.
            pauser.LeaveGuide(main.IsActive);
            visit?.Dispose();
            visit = null;
            main.Closed -= Closed;
            listener?.Dispose();
            listener = null;
            if (input.InputWindow == panel) input.InputWindow = previous;
            input.Forget();
            var closing = panel;
            panel = null;
            session = null;
            opened = false;
            if (closing != null)
            {
                closing.Closed -= Closed;
                closing.Deactivated -= Deactivated;
                closing.Close();
            }
            NagiLog.Info("Guide: released session");
        }

        [DllImport("shell32.dll")]
        private static extern int SHQueryUserNotificationState(out int state);

        [DllImport("user32.dll")]
        private static extern bool IsHungAppWindow(IntPtr window);

        private static bool Visible(GuideTarget game) =>
            IsWindowVisible(game.Window) && !IsIconic(game.Window) && GameWindow.ProcessOf(game.Window) == game.ProcessId;

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);

        [StructLayout(LayoutKind.Sequential)]
        private struct Bounds { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out Bounds bounds);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    }
}
