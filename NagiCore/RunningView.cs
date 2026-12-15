using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Playnite.SDK;

namespace Nagi.Core
{
    // What the theme's NagiRunning layer binds to. While the game starts the view is the launch screen: no actions, B
    // cancels; once it runs it offers Return to game and Back.
    public sealed class RunningViewModel : Observable
    {
        private PauseState pause;
        public const string ReturnLabel = "NagiCoreTextReturnToGame";
        public const string BackLabel = "NagiCoreTextBack";
        public const string CancelLabel = "NagiCoreTextCancel";

        private bool started;
        private bool reachable;

        public RunningViewModel(Guid gameId, string name, ImageSource logo, string source = null)
        {
            GameId = gameId;
            Name = name;
            Logo = logo;
            Source = source;
        }

        public Guid GameId { get; }
        public string Name { get; }
        public ImageSource Logo { get; }
        public bool HasLogo => Logo != null;

        // The library or emulator the start goes through, when there is one to name.
        public string Source { get; }

        public bool IsStarting => !started;

        public string Status => LaunchText.Status(!started, Source, Pause);

        public PauseState Pause
        {
            get => pause;
            set
            {
                Set(ref pause, value);
                Notify(nameof(Status));
            }
        }

        // Return to game needs a running game whose window Nagi can bring forward; a launcher's hand-off leaves none.
        public bool CanReturn => started && reachable;

        internal string MainLabelKey => !started ? CancelLabel : CanReturn ? ReturnLabel : BackLabel;

        public string MainLabel => Words.English(MainLabelKey);
        public string MainText => Words.Say(MainLabelKey);

        public bool Update(bool isRunning, bool canResume)
        {
            // Once running it stays running: a stopped game must not flash the launch screen before the view closes.
            isRunning |= started;
            if (isRunning == started && canResume == reachable) return false;
            started = isRunning;
            reachable = canResume;
            Notify(nameof(IsStarting));
            Notify(nameof(Status));
            Notify(nameof(CanReturn));
            Notify(nameof(MainLabel));
            Notify(nameof(MainText));
            return true;
        }
    }

    // Playnite's "game is running" view (PART_ElemGameStatus) with the theme's NagiRunning layer. Playnite shows it when a
    // game starts and hides it when the game stops or its Close command runs; Nagi fills the layer and takes the buttons.
    public sealed class RunningView
    {
        public const string StatusName = "PART_ElemGameStatus";
        public const string LayerName = "NagiRunning";
        public const string ArtName = "NagiRunningArt";
        public const string ProgressName = "NagiRunningProgress";
        private static readonly string[] ActionNames = { "NagiRunningMain", "NagiRunningBack" };
        private const double ZoomedScale = 1.06;
        private const double ProgressTrack = 320;
        private const double ProgressSegment = 128;
        private static readonly Duration ZoomDuration = new Duration(TimeSpan.FromSeconds(24));
        private static readonly Duration ProgressSweep = new Duration(TimeSpan.FromSeconds(1.6));
        private static readonly Duration ProgressPulse = new Duration(TimeSpan.FromSeconds(0.9));
        private static readonly TimeSpan ReachCheckInterval = TimeSpan.FromSeconds(1);

        private readonly IPlayniteAPI api;
        private readonly LiveState live;
        private readonly MotionPublisher motion;
        private readonly RunningGames running;
        private readonly LaunchWatch launch;
        private readonly Func<bool> overlayOpen;
        private Window window;
        private PlayniteMain playnite;
        private FrameworkElement status;
        private RunningViewModel model;
        private int actionIndex;
        private DispatcherTimer reachCheck;

        public RunningView(IPlayniteAPI api, LiveState live, MotionPublisher motion, RunningGames running, LaunchWatch launch,
            Func<bool> overlayOpen)
        {
            this.api = api;
            this.live = live;
            this.motion = motion;
            this.running = running;
            this.launch = launch;
            this.overlayOpen = overlayOpen;
        }

        public event Action FocusMoved;

        // The view went away: left with B or Back, cancelled, or the game stopped. Playnite has just put focus in its game list.
        public event Action Left;

        public bool IsOpen => status != null && status.IsVisible && model != null;

        public bool InFront => IsOpen && window.IsActive && !overlayOpen();

        public string ActionLabel => model == null ? null : model.IsStarting || actionIndex == 0 ? model.MainLabelKey : RunningViewModel.BackLabel;

        public bool Attach(Window mainWindow, PlayniteMain playniteMain)
        {
            window = mainWindow;
            playnite = playniteMain;
            status = VisualTree.Named<FrameworkElement>(window, StatusName);
            if (status == null || playnite == null || !playnite.CanCloseRunningView)
            {
                NagiLog.Info("Running view: " + (status == null ? "the theme has no " + StatusName : "Playnite's close command was not found") + "; it stays Playnite's");
                return false;
            }

            live.RunningVisibility = Visibility.Visible;
            live.RunningPlayniteVisibility = Visibility.Collapsed;
            status.IsVisibleChanged += (s, e) =>
            {
                if ((bool)e.NewValue) status.Dispatcher.BeginInvoke(new Action(Opened), DispatcherPriority.Loaded);
                else Closed();
            };
            status.DataContextChanged += (s, e) =>
            {
                if (status.IsVisible) status.Dispatcher.BeginInvoke(new Action(Opened), DispatcherPriority.Loaded);
            };
            status.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnClicked));
            window.Activated += (s, e) =>
            {
                if (!IsOpen) return;
                Refresh();
                Focus();
            };
            if (status.IsVisible) status.Dispatcher.BeginInvoke(new Action(Opened), DispatcherPriority.Loaded);
            reachCheck = new DispatcherTimer(DispatcherPriority.Background, status.Dispatcher) { Interval = ReachCheckInterval };
            reachCheck.Tick += (s, e) => Refresh();
            return true;
        }

        public bool Owns(PadButton button) => InFront && button != PadButton.Guide;

        // The view takes every button but Guide, so neither the screen behind it nor Playnite acts while it shows. While the
        // game starts only B does something, so a second press of Play cannot leave or undo the start.
        public bool Handle(NagiInput input)
        {
            if (!InFront) return false;
            var press = input.Kind == InputKind.Press;
            if (input.Action == NagiAction.QuickMenu) return false;
            if (model.IsStarting)
            {
                if (input.Action == NagiAction.Back && press) CancelStart();
                return true;
            }

            switch (input.Action)
            {
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    if (press || input.Kind == InputKind.Repeat) FocusAction(actionIndex + (input.Action == NagiAction.MoveRight ? 1 : -1));
                    break;
                case NagiAction.Confirm:
                    if (press) Activate(actionIndex);
                    break;
                case NagiAction.Back:
                    if (press) Leave();
                    break;
            }

            return true;
        }

        // B read from the controller directly. While Playnite's window is active its own B comes through Handle instead,
        // and with the Quick menu or settings over the view B belongs to them.
        public void PadBack()
        {
            if (!IsOpen || !model.IsStarting || window.IsActive || overlayOpen()) return;
            NagiLog.Info("Running view: B from the controller while another window has the focus");
            CancelStart();
        }

        public void Focus() => status?.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (IsOpen) FocusAction(actionIndex);
        }), DispatcherPriority.ContextIdle);

        // The game finished starting, or its window may have opened since the view last looked.
        public GamePauser Pauser { get; set; }

        public bool IsStarting => IsOpen && model != null && model.IsStarting;

        public void Refresh()
        {
            if (!IsOpen) return;
            model.Pause = Pauser?.State ?? PauseState.None;
            var game = api.Database.Games.Get(model.GameId);
            var wasStarting = model.IsStarting;
            var changed = model.Update(game?.IsRunning == true, running.CanResume(model.GameId));
            WatchReach();
            if (!changed) return;
            if (wasStarting != model.IsStarting) ShowProgress();
            NagiLog.Info($"Running view: {model.Name} {model.Status}, main action {model.MainLabel}, logo {(model.HasLogo ? "yes" : "no")}");
            if (window.IsActive && !overlayOpen()) FocusAction(model.CanReturn ? actionIndex : 0);
            else FocusMoved?.Invoke();
        }

        private void Opened()
        {
            if (!status.IsVisible || !(GameIdOf(status.DataContext) is Guid id)) return;
            if (model?.GameId != id)
            {
                var game = api.Database.Games.Get(id);
                if (game == null)
                {
                    NagiLog.Info("Running view: no game " + id);
                    return;
                }

                model = new RunningViewModel(id, game.Name, ArtLoader.DecodeLogo(HomeGame.LogoPathFor(api, game)), launch.SourceFor(id));
                model.Update(game.IsRunning, running.CanResume(id));
                model.Pause = Pauser?.State ?? PauseState.None;
                var layer = VisualTree.Named<FrameworkElement>(status, LayerName);
                if (layer != null) layer.DataContext = model;
                motion.Reveal(status, opacity: 0.55, duration: motion.Profile.Move);
                actionIndex = 0;
                NagiLog.Info($"Running view: {model.Name} {model.Status}, main action {model.MainLabel}");
                StartZoom();
                ShowProgress();
                WatchReach();
            }

            if (window.IsActive && !overlayOpen()) FocusAction(actionIndex);
            else FocusMoved?.Invoke();
        }

        private void Closed()
        {
            if (model == null) return;
            NagiLog.Info("Running view: closed for " + model.Name);
            model = null;
            reachCheck.Stop();
            StopZoom();
            ShowProgress();
            Left?.Invoke();
        }

        // A game opens its window a moment after its process starts; until then the view offers Back.
        private void WatchReach()
        {
            if (IsOpen && !model.CanReturn) reachCheck.Start();
            else reachCheck.Stop();
        }

        // While starting there is nothing to pick: the layer itself holds focus so Playnite's controller keys reach the window.
        private void FocusAction(int at)
        {
            if (model == null) return;
            if (model.IsStarting)
            {
                actionIndex = 0;
                VisualTree.Named<FrameworkElement>(status, LayerName)?.Focus();
            }
            else
            {
                actionIndex = Math.Max(0, Math.Min(model.CanReturn ? ActionNames.Length - 1 : 0, at));
                VisualTree.Named<Control>(status, ActionNames[actionIndex])?.Focus();
            }

            FocusMoved?.Invoke();
        }

        private void Activate(int action)
        {
            if (model == null || model.IsStarting) return;
            if (action == 0 && model.CanReturn)
            {
                NagiLog.Info("Running view: return to " + model.Name);
                running.Resume(model.GameId);
                return;
            }

            Leave();
        }

        private void Leave()
        {
            NagiLog.Info("Running view: back from " + model?.Name);
            playnite.CloseRunningView();
        }

        private void CancelStart()
        {
            NagiLog.Info("Running view: start of " + model.Name + " cancelled");
            launch.Cancel(model.GameId);
            playnite.CloseRunningView();
        }

        private void OnClicked(object sender, RoutedEventArgs e)
        {
            if (!(e.OriginalSource is FrameworkElement element)) return;
            var at = Array.IndexOf(ActionNames, element.Name);
            if (at < 0) return;
            actionIndex = at;
            Activate(at);
        }

        private void StartZoom()
        {
            if (!(VisualTree.Named<FrameworkElement>(status, ArtName) is FrameworkElement art))
            {
                NagiLog.Info("Running view: the theme has no " + ArtName + "; the art stays still");
                return;
            }

            var scale = new ScaleTransform(1, 1);
            art.RenderTransformOrigin = new Point(0.5, 0.5);
            art.RenderTransform = scale;
            if (!motion.Profile.Zoom) return;
            var zoom = motion.Paced(new DoubleAnimation(1, ZoomedScale, ZoomDuration) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, zoom);
        }

        private void StopZoom()
        {
            if (VisualTree.Named<FrameworkElement>(status, ArtName)?.RenderTransform is ScaleTransform scale)
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            }
        }

        // The segment sweeps along its track while the game starts; with Reduced motion it pulses where it is.
        private void ShowProgress()
        {
            if (!(VisualTree.Named<FrameworkElement>(status, ProgressName) is FrameworkElement segment)) return;
            var shift = new TranslateTransform((ProgressTrack - ProgressSegment) / 2, 0);
            segment.RenderTransform = shift;
            segment.BeginAnimation(UIElement.OpacityProperty, null);
            segment.Opacity = 1;
            if (model == null || !model.IsStarting) return;
            if (motion.Profile.Slide)
            {
                var sweep = motion.Paced(new DoubleAnimation(-ProgressSegment, ProgressTrack, ProgressSweep) { RepeatBehavior = RepeatBehavior.Forever });
                shift.BeginAnimation(TranslateTransform.XProperty, sweep);
            }
            else
            {
                var pulse = motion.Paced(new DoubleAnimation(1, 0.35, ProgressPulse) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
                segment.BeginAnimation(UIElement.OpacityProperty, pulse);
            }
        }

        // The view's DataContext is Playnite's GameStatusViewModel; its Game is the list entry of the starting game.
        private static Guid? GameIdOf(object statusModel)
        {
            var entry = statusModel?.GetType().GetProperty("Game")?.GetValue(statusModel, null);
            return entry?.GetType().GetProperty("Id")?.GetValue(entry, null) as Guid?;
        }
    }
}
