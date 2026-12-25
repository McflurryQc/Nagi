using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    // A single opt-in visit. The caller supplies a verified cooperative game, never a title match.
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
        }

        public bool IsOpen => session != null;
        public Func<ImageSource> Avatar { get; set; }

        public bool TryOpen(bool enabled, string title, Func<IDisposable> pause)
        {
            if (IsOpen || pauser.GuideOwnsPause || !enabled || input.InputWindow != null || input.IsTyping || main.Dispatcher.HasShutdownStarted)
                return false;
            var game = current()?.Snapshot();
            if (game == null || game.Route(true, enabled, true, GetForegroundWindow()) != GuideRoute.Overlay ||
                !Visible(game) || !GetWindowRect(game.Window, out var bounds))
                return false;
            var template = main.TryFindResource("NagiGuideTemplate") as DataTemplate;
            try
            {
                var path = GamePause.ExecutableOf(game.ProcessId);
                if (template == null || path == null) return false;
                var family = GamePause.WithChildren(game.ProcessId);
                target = game;
                previous = input.InputWindow;
                session = new GuideSession(game, input.ControllerSample);
                listener = input.Listen(Handle);
                if (!pauser.TryEnterGuide(game, family, GamePause.IsOnline(family), GamePause.HasAntiCheat(path), pause))
                {
                    Dispose();
                    return false;
                }
                if (!session.CanStay(current(), input.ControllerSample) || GetForegroundWindow() != game.Window)
                {
                    Dispose();
                    return false;
                }
                var view = new ContentControl { ContentTemplate = template, Focusable = true, FocusVisualStyle = null };
                int height = bounds.Bottom - bounds.Top;
                int screen = bounds.Right - bounds.Left;
                if (height <= 0 || screen <= 0) { Dispose(); return false; }
                int logicalHeight = Math.Min(1080, (int)(1920.0 * height / screen));
                string last = null;
                visit = new GuideVisit(game, title, profile(), style(), NagiCorePlugin.Settings, api, trophies, discord, steam,
                    model =>
                    {
                        model.Avatar = Avatar?.Invoke();
                        view.Content = model;
                        var selected = model.Rows.Find(r => r.Selected)?.Id;
                        GuideView.RevealRow(view, selected == last ? null : motion);
                        last = selected;
                    }, () => opened && panel.IsActive && session.Interactive && pauser.GuideOwnsPause,
                    () => session.Input(PadButton.B, InputKind.Press), current, logicalHeight);
                visit.Tick();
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
                panel.Show();
                panel.Activate();
                view.Focus();
                if (panel == null || GetForegroundWindow() != handle)
                {
                    Dispose();
                    return false;
                }
                opened = true;
                motion?.Reveal(view);
                check.Start();
                NagiLog.Info("Guide: entered verified session");
                return true;
            }
            catch (Exception error)
            {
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
                if (!panel.IsActive || !visit.Valid || !pauser.GuideOwnsPause || !session.CanStay(current(), sample) ||
                    !Visible(target))
                {
                    Dispose();
                    return;
                }
                visit.Tick();
                if (!session.ReadyToReturn(input.HasHeldButtons || Mouse.LeftButton == MouseButtonState.Pressed,
                    sample)) return;
                var game = target.Window;
                var process = target.ProcessId;
                Dispose();
                if (GameWindow.ProcessOf(game) == process) SetForegroundWindow(game);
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
            if (session == null || !session.Close()) return;
            check.Stop();
            visit?.Dispose();
            visit = null;
            main.Closed -= Closed;
            listener?.Dispose();
            listener = null;
            if (input.InputWindow == panel) input.InputWindow = previous;
            if (opened) input.Forget();
            var closing = panel;
            panel = null;
            session = null;
            opened = false;
            try
            {
                if (closing != null)
                {
                    closing.Closed -= Closed;
                    closing.Deactivated -= Deactivated;
                    closing.Topmost = false;
                    closing.Close();
                }
            }
            finally
            {
                pauser.LeaveGuide(main.IsActive);
                NagiLog.Info("Guide: released session");
            }
        }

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
