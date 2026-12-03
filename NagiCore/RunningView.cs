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
    // What the theme's NagiRunning layer binds to.
    public sealed class RunningViewModel : Observable
    {
        public const string ReturnLabel = "Return to game";
        public const string BackLabel = "Back";

        private bool started;
        private bool reachable;

        public RunningViewModel(Guid gameId, string name, ImageSource logo)
        {
            GameId = gameId;
            Name = name;
            Logo = logo;
        }

        public Guid GameId { get; }
        public string Name { get; }
        public ImageSource Logo { get; }
        public bool HasLogo => Logo != null;

        public string Status => started ? "Running" : "Starting…";

        // Return to game needs a running game whose window Nagi can bring forward; a launcher's hand-off leaves none.
        public bool CanReturn => started && reachable;

        public string MainLabel => CanReturn ? ReturnLabel : BackLabel;

        public bool Update(bool isRunning, bool canResume)
        {
            if (isRunning == started && canResume == reachable) return false;
            started = isRunning;
            reachable = canResume;
            Notify(nameof(Status));
            Notify(nameof(CanReturn));
            Notify(nameof(MainLabel));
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
        private static readonly string[] ActionNames = { "NagiRunningMain", "NagiRunningBack" };
        private const int LogoDecodeWidth = 800;
        private const double ZoomedScale = 1.06;
        private static readonly Duration ZoomDuration = new Duration(TimeSpan.FromSeconds(24));
        private static readonly TimeSpan ReachCheckInterval = TimeSpan.FromSeconds(1);

        private readonly IPlayniteAPI api;
        private readonly ResourceDictionary resources;
        private readonly MotionPublisher motion;
        private readonly RunningGames running;
        private readonly Func<bool> overlayOpen;
        private Window window;
        private PlayniteMain playnite;
        private FrameworkElement status;
        private RunningViewModel model;
        private int actionIndex;
        private DispatcherTimer reachCheck;

        public RunningView(IPlayniteAPI api, ResourceDictionary resources, MotionPublisher motion, RunningGames running, Func<bool> overlayOpen)
        {
            this.api = api;
            this.resources = resources;
            this.motion = motion;
            this.running = running;
            this.overlayOpen = overlayOpen;
        }

        public event Action FocusMoved;

        // The view went away: left with B or Back, or the game stopped. Playnite has just put focus in its game list.
        public event Action Left;

        public bool IsOpen => status != null && status.IsVisible && model != null;

        public bool InFront => IsOpen && window.IsActive && !overlayOpen();

        public string ActionLabel => actionIndex == 0 ? model?.MainLabel : RunningViewModel.BackLabel;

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

            resources["NagiRunningVisibility"] = Visibility.Visible;
            resources["NagiRunningPlayniteVisibility"] = Visibility.Collapsed;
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

        // The view takes every button but Guide, so neither the screen behind it nor Playnite acts while it shows.
        public bool Handle(NagiInput input)
        {
            if (!InFront) return false;
            var press = input.Kind == InputKind.Press;
            switch (input.Action)
            {
                case NagiAction.QuickMenu:
                    return false;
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

        public void Focus() => status?.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (IsOpen) FocusAction(actionIndex);
        }), DispatcherPriority.ContextIdle);

        // The game finished starting, or its window may have opened since the view last looked.
        public void Refresh()
        {
            if (!IsOpen) return;
            var game = api.Database.Games.Get(model.GameId);
            var changed = model.Update(game?.IsRunning == true, running.CanResume(model.GameId));
            WatchReach();
            if (!changed) return;
            NagiLog.Info($"Running view: {model.Name} {model.Status}, main action {model.MainLabel}");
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

                model = new RunningViewModel(id, game.Name, ArtLoader.Decode(HomeGame.LogoPathFor(api, game), LogoDecodeWidth));
                model.Update(game.IsRunning, running.CanResume(id));
                var layer = VisualTree.Named<FrameworkElement>(status, LayerName);
                if (layer != null) layer.DataContext = model;
                actionIndex = 0;
                NagiLog.Info($"Running view: {model.Name} {model.Status}, main action {model.MainLabel}, logo {(model.HasLogo ? "yes" : "no")}");
                StartZoom();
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
            Left?.Invoke();
        }

        // A game opens its window a moment after its process starts; until then the view offers Back.
        private void WatchReach()
        {
            if (IsOpen && !model.CanReturn) reachCheck.Start();
            else reachCheck.Stop();
        }

        private void FocusAction(int at)
        {
            if (model == null) return;
            actionIndex = Math.Max(0, Math.Min(model.CanReturn ? ActionNames.Length - 1 : 0, at));
            VisualTree.Named<Control>(status, ActionNames[actionIndex])?.Focus();
            FocusMoved?.Invoke();
        }

        private void Activate(int action)
        {
            if (model == null) return;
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

        // The view's DataContext is Playnite's GameStatusViewModel; its Game is the list entry of the starting game.
        private static Guid? GameIdOf(object statusModel)
        {
            var entry = statusModel?.GetType().GetProperty("Game")?.GetValue(statusModel, null);
            return entry?.GetType().GetProperty("Id")?.GetValue(entry, null) as Guid?;
        }
    }
}
