using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK;

namespace Nagi.Core
{
    public sealed class ActivityShelf : Observable
    {
        private Visibility visibility = Visibility.Collapsed;
        private IReadOnlyList<ActivityTile> tiles = Array.Empty<ActivityTile>();

        internal ActivityShelf(string title) => Title = title;

        public string Title { get; }
        public IReadOnlyList<ActivityTile> Tiles { get => tiles; internal set => Set(ref tiles, value); }
        public Visibility Visibility { get => visibility; internal set => Set(ref visibility, value); }

        internal ListBox List { get; set; }
        internal int Index { get; set; }
        internal double? TileOffset { get; set; }
        private Duration? slideDuration;
        internal ActivityTile Selected => Tiles.ElementAtOrDefault(Index);

        internal ScrollViewer Scroll { get; set; }
        internal TranslateTransform Slide { get; } = new TranslateTransform();
        internal double Stride => Tiles.Count > 0 && Scroll != null ? Scroll.ExtentWidth / Tiles.Count : 0;

        internal void SaveScroll()
        {
            if (TileOffset.HasValue || List?.SelectedItem == null) return;
            var scroll = Scroll;
            if (scroll != null && Stride > 0) TileOffset = List.SelectedIndex * Stride - scroll.HorizontalOffset;
        }

        internal void Position(MotionPublisher motion, bool animate, bool repeating)
        {
            var scroll = Scroll;
            var stride = Stride;
            if (scroll == null || stride <= 0) return;
            var target = Math.Max(0, Math.Min(scroll.ScrollableWidth, Index * stride - (TileOffset ?? stride)));
            TileOffset = null;
            slideDuration = null;
            if (Math.Abs(target - scroll.HorizontalOffset) < 0.5) return;
            if (animate && motion.Profile.Slide)
                slideDuration = repeating ? new Duration(TimeSpan.FromTicks(motion.Profile.Focus.TimeSpan.Ticks / 2)) : motion.Profile.Move;
            scroll.ScrollToHorizontalOffset(target);
        }

        internal void Scrolled(double distance, MotionPublisher motion)
        {
            if (distance == 0) return;
            var duration = slideDuration;
            slideDuration = null;
            var from = Slide.X + distance;
            Slide.BeginAnimation(TranslateTransform.XProperty, null);
            if (!duration.HasValue || !motion.Profile.Slide || Math.Abs(distance) > Scroll.ViewportWidth) return;
            // Compensate for the new virtualized viewport, then ease the track back into position.
            Slide.BeginAnimation(TranslateTransform.XProperty, motion.Paced(new DoubleAnimation(from, 0, duration.Value)
            {
                EasingFunction = motion.MoveEase
            }));
        }

        internal void Update(IReadOnlyList<ActivityTile> contents)
        {
            var previous = Selected;
            Tiles = contents ?? Array.Empty<ActivityTile>();
            if (previous != null)
            {
                for (var index = 0; index < Tiles.Count; index++)
                {
                    if (!previous.SameTile(Tiles[index])) continue;
                    Index = index;
                    return;
                }
            }

            Index = Math.Max(0, Math.Min(Index, Tiles.Count - 1));
        }
    }

    public sealed class ActivityModel : Observable
    {
        private ActivityHistory history;
        private string note;
        private string openError;
        private ActivityTile focused;

        public string Title => Words.Say("Activity");
        public string HistorySource => Words.Say("Recorded by GameActivity");
        public string WeekLabel => Words.Say("Last 7 days");
        public string MonthLabel => Words.Say("Last 30 days");
        public IReadOnlyList<ActivityShelf> Shelves { get; } = new[]
        {
            new ActivityShelf(Words.Say("Most played · Last 30 days")), new ActivityShelf(Words.Say("Most played · All time")), new ActivityShelf(Words.Say("Recent sessions")),
            new ActivityShelf(Words.Say("Pick up again")), new ActivityShelf(Words.Say("Longest sessions"))
        };
        internal ActivityShelf[] Available { get; private set; } = Array.Empty<ActivityShelf>();
        public string Week => Duration(history?.Week ?? 0);
        public string Month => Duration(history?.Month ?? 0);
        public IReadOnlyList<ActivitySession> Sessions => history?.Sessions ?? Array.Empty<ActivitySession>();
        public Visibility TotalsVisibility => history?.State == ActivityHistoryState.Ready || history?.State == ActivityHistoryState.Incomplete
            ? Visibility.Visible : Visibility.Collapsed;
        public Visibility SessionsVisibility => Available.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        public string Note => note == null ? openError : openError == null ? note : note + " " + openError;
        public Visibility NoteVisibility => string.IsNullOrEmpty(Note) ? Visibility.Collapsed : Visibility.Visible;

        public ActivityTile Focused
        {
            get => focused;
            set => Set(ref focused, value);
        }

        public void Show(ActivityHistory snapshot)
        {
            history = snapshot;
            Shelves[0].Update(snapshot?.MostPlayed);
            Shelves[1].Update(snapshot?.AllTime);
            Shelves[2].Update(snapshot?.Recent);
            Shelves[3].Update(snapshot?.PickUpAgain);
            Shelves[4].Update(snapshot?.Longest);
            Available = Shelves.Where(shelf => shelf.Tiles.Count > 0).ToArray();
            openError = null;
            switch (snapshot?.State)
            {
                case ActivityHistoryState.MissingAddon: note = Words.Say("Install GameActivity to see your session history."); break;
                case ActivityHistoryState.Unreadable: note = Words.Say("Could not read your session history."); break;
                case ActivityHistoryState.Incomplete: note = Words.Say("Some session history could not be read."); break;
                case ActivityHistoryState.Ready: note = Sessions.Count == 0 ? Words.Say("No sessions in the last 30 days.") : null; break;
                default: note = Words.Say("Reading session history…"); break;
            }

            Notify(null);
        }

        public void OpenFailed()
        {
            openError = Words.Say("Could not open this game's page.");
            Notify(nameof(Note));
            Notify(nameof(NoteVisibility));
        }

        private static string Duration(ulong seconds) => seconds == 0 ? Words.Say("{0} min", 0) : MetaText.Duration(seconds);
    }

    public sealed class ActivityScreen : IDisposable
    {
        public const string HostName = "NagiActivityHost";

        private readonly IPlayniteAPI api;
        private readonly ResourceDictionary resources;
        private readonly ActivityModel model = new ActivityModel();
        private ContentControl host;
        private ItemsControl shelves;
        private ActivityShelf active;
        private int firstVisible;
        private readonly TranslateTransform shelfShift = new TranslateTransform();
        private FrameworkElement rowSlot;
        private ActivityRefresh refresh;
        private DispatcherTimer artDelay;
        private Guid? artGame;
        private bool shown;
        private readonly MotionPublisher motion;
        private readonly TextEntrance entrance;
        private FrameworkElement preview;
        private Image backgroundArt;
        private Image previousArt;
        private ActivityTile wanted;
        private int artRevision;
        private Guid? displayedGame;

        public ActivityScreen(IPlayniteAPI api, ResourceDictionary resources, MotionPublisher motion)
        {
            this.api = api;
            this.resources = resources;
            this.motion = motion;
            entrance = new TextEntrance(motion);
            active = model.Shelves[0];
        }

        public Func<Guid, bool> OpenGame { get; set; }
        public Func<bool> CanFocus { get; set; }
        public event Action FocusMoved;
        public event Action FocusEmpty;

        public bool AtTop => !HasGames || active == model.Available[0];
        public bool HasGames => model.Available.Length > 0;

        public void Attach(Window window)
        {
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null) return;
            model.Show(null);
            host.Content = model;
            refresh = new ActivityRefresh(window.Dispatcher, Publish);
            artDelay = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(120) };
            artDelay.Tick += (sender, args) => LoadArt();
            window.Closed += (sender, args) => Dispose();
        }

        public void Show(bool visible)
        {
            if (visible == shown) return;
            if (!visible) active.SaveScroll();
            shown = visible;
            resources["NagiActivityVisibility"] = shown ? Visibility.Visible : Visibility.Collapsed;
            if (shown) Refresh();
            else
            {
                refresh?.Hide();
                artDelay?.Stop();
                artGame = null;
                artRevision++;
                wanted = null;
                displayedGame = null;
                model.Focused = null;
                if (previousArt != null) previousArt.Source = null;
                if (backgroundArt != null) backgroundArt.Source = null;
            }
        }

        public void Refresh()
        {
            if (!shown || refresh == null) return;
            var source = PlaySessions.Find(api);
            var games = ActivityGame.Capture(api.Database.Games, path => api.Database.GetFullFilePath(path));
            var today = DateTime.Today;
            refresh.Request(() => ActivityHistory.Read(source, games, today));
        }

        public void Focus() => Focus(false, false);

        private void Focus(bool animate, bool repeating)
        {
            if (!shown) return;
            if (!HasGames)
            {
                FocusEmpty?.Invoke();
                return;
            }

            if (shelves == null || active.List == null)
            {
                host.UpdateLayout();
                if (shelves == null)
                {
                    shelves = VisualTree.Named<ItemsControl>(host, "NagiActivityShelves");
                    if (shelves == null) return;
                    shelves.RenderTransform = shelfShift;
                    rowSlot = VisualTree.Named<FrameworkElement>(host, "NagiActivityRowSlot");
                    rowSlot.SizeChanged += (s, e) => PositionShelves(false);
                    PositionShelves(false);
                    shelves.PreviewMouseWheel += (sender, args) =>
                    {
                        StepShelf(args.Delta > 0 ? -1 : 1);
                        args.Handled = true;
                    };
                }
            }

            foreach (var shelf in model.Available.Where(shelf => shelf.Visibility == Visibility.Visible)) Bind(shelf);
            var list = active.List;
            if (list == null) return;
            if (active.Scroll == null || active.Stride <= 0) list.UpdateLayout();
            active.Position(motion, animate, repeating);
            list.SelectedIndex = active.Index;
            if (list.ItemContainerGenerator.ContainerFromIndex(active.Index) == null)
            {
                list.ScrollIntoView(list.SelectedItem);
                list.UpdateLayout();
            }
            if (list.ItemContainerGenerator.ContainerFromIndex(active.Index) is ListBoxItem item) item.Focus();
            else list.Focus();

            Preview();
            FocusMoved?.Invoke();
        }

        public bool Handle(NagiInput input)
        {
            if (!HasGames || (input.Kind != InputKind.Press && input.Kind != InputKind.Repeat)) return true;
            switch (input.Action)
            {
                case NagiAction.MoveUp: StepShelf(-1); break;
                case NagiAction.MoveDown: StepShelf(1); break;
                case NagiAction.MoveLeft: MoveTo(active.Index - 1, input.Kind == InputKind.Repeat); break;
                case NagiAction.MoveRight: MoveTo(active.Index + 1, input.Kind == InputKind.Repeat); break;
                case NagiAction.JumpToFirst: MoveTo(0); break;
                case NagiAction.Confirm:
                    if (input.Kind == InputKind.Press) Open();
                    break;
            }

            return true;
        }

        public void Dispose()
        {
            refresh?.Dispose();
            refresh = null;
            artDelay?.Stop();
            shown = false;
        }

        private void Publish(ActivityHistory history)
        {
            var focusContent = !HasGames || active.List?.IsKeyboardFocusWithin == true;
            var previousShelf = Array.IndexOf(model.Available, active);
            foreach (var shelf in model.Available) shelf.SaveScroll();
            model.Show(history);
            if (active.Tiles.Count == 0 && model.Available.Length > 0)
            {
                active = model.Available[Math.Max(0, Math.Min(previousShelf, model.Available.Length - 1))];
            }
            ShowShelfWindow();
            Preview();
            if (focusContent && CanFocus?.Invoke() == true) Focus();
        }

        private void Bind(ActivityShelf shelf)
        {
            if (shelf.List != null) return;
            var container = shelves.ItemContainerGenerator.ContainerFromItem(shelf);
            if (container == null) return;
            shelf.List = VisualTree.Named<ListBox>(container, "NagiActivityShelf");
            if (shelf.List == null) return;

            shelf.List.ApplyTemplate();
            shelf.Scroll = shelf.List.Template.FindName("NagiActivityScroll", shelf.List) as ScrollViewer;
            if (shelf.Scroll != null)
                shelf.Scroll.ScrollChanged += (s, e) => shelf.Scrolled(e.HorizontalChange, motion);
            if (shelf.List.Template.FindName("NagiActivityTrack", shelf.List) is ItemsPresenter track)
                track.RenderTransform = shelf.Slide;

            shelf.List.GotKeyboardFocus += (sender, args) =>
            {
                if (!(args.NewFocus is ListBoxItem item)) return;
                var index = shelf.List.ItemContainerGenerator.IndexFromContainer(item);
                if (index < 0) return;
                active = shelf;
                shelf.Index = index;
                shelf.List.SelectedIndex = index;
                Preview();
                FocusMoved?.Invoke();
            };
            shelf.List.MouseDoubleClick += (sender, args) =>
            {
                if (args.ChangedButton != MouseButton.Left || !(args.OriginalSource is DependencyObject source)
                    || !(ItemsControl.ContainerFromElement(shelf.List, source) is ListBoxItem item)) return;
                item.Focus();
                args.Handled = true;
                Open();
            };
        }

        private void ShowShelfWindow(bool animate = false)
        {
            var at = Array.IndexOf(model.Available, active);
            firstVisible = Math.Max(0, Math.Min(firstVisible, model.Available.Length - 2));
            if (at >= 0) firstVisible = Math.Max(at - 1, Math.Min(firstVisible, at));
            foreach (var shelf in model.Shelves)
            {
                shelf.Visibility = shelf.Tiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            PositionShelves(animate);
        }

        private void PositionShelves(bool animate)
        {
            if (rowSlot == null) return;
            var target = -firstVisible * rowSlot.ActualHeight;
            var current = shelfShift.Y;
            shelfShift.BeginAnimation(TranslateTransform.YProperty, null);
            shelfShift.Y = target;
            if (animate && motion.Profile.Slide && Math.Abs(current - target) > 0.5)
                shelfShift.BeginAnimation(TranslateTransform.YProperty, motion.Paced(new DoubleAnimation(current, target, motion.Profile.Move)
                {
                    EasingFunction = motion.MoveEase, FillBehavior = FillBehavior.Stop
                }));
        }

        private void StepShelf(int direction)
        {
            var available = model.Available;
            if (available.Length == 0) return;
            var at = Array.IndexOf(available, active);
            var shelf = available[Math.Max(0, Math.Min(at + direction, available.Length - 1))];
            if (shelf == active) return;
            active = shelf;
            active.Index = 0;
            active.TileOffset = null;
            ShowShelfWindow(true);
            Focus();
        }

        private void MoveTo(int index, bool repeating = false)
        {
            index = Math.Max(0, Math.Min(index, active.Tiles.Count - 1));
            if (index == active.Index) return;
            active.Index = index;
            active.TileOffset = null;
            Focus(true, repeating);
        }

        private void Preview()
        {
            var tile = active.Selected;
            if (wanted == tile) return;
            wanted = tile;
            artGame = tile?.GameId;
            artRevision++;
            artDelay.Stop();
            if (preview == null) preview = VisualTree.Named<FrameworkElement>(host, "NagiActivityPreview");
            if (preview != null && model.Focused != null)
                preview.BeginAnimation(UIElement.OpacityProperty, motion.Paced(new DoubleAnimation(0,
                    new Duration(motion.Profile.TextDelay)) { EasingFunction = motion.MoveEase }));
            if (tile == null) ShowPreview(null);
            else artDelay.Start();
        }

        private void LoadArt()
        {
            artDelay.Stop();
            if (!shown || !artGame.HasValue) return;
            var id = artGame.Value;
            if (displayedGame == id)
            {
                ShowText();
                return;
            }
            var revision = artRevision;
            var background = api.Database.Games.Get(id)?.BackgroundImage;
            if (string.IsNullOrEmpty(background))
            {
                ShowPreview(null);
                return;
            }
            var path = api.Database.GetFullFilePath(background);
            Task.Run(() => ArtLoader.Decode(path, 1600)).ContinueWith(task =>
            {
                if (task.IsFaulted) NagiLog.Error("Activity: background read failed", task.Exception);
                if (task.Status != TaskStatus.RanToCompletion) return;
                host.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (shown && revision == artRevision) ShowPreview(task.Result);
                }));
            }, TaskScheduler.Default);
        }

        private void ShowPreview(BitmapSource image)
        {
            if (backgroundArt == null) backgroundArt = VisualTree.Named<Image>(host, "NagiActivityArt");
            if (previousArt == null) previousArt = VisualTree.Named<Image>(host, "NagiActivityPreviousArt");
            if (backgroundArt != null && previousArt != null)
            {
                // If interrupted early, retain the more visible image for the next transition.
                var outgoing = previousArt.Opacity > 0.5 && previousArt.Source != null ? previousArt.Source : backgroundArt.Source;
                previousArt.BeginAnimation(UIElement.OpacityProperty, null);
                backgroundArt.BeginAnimation(UIElement.OpacityProperty, null);
                previousArt.Source = outgoing;
                backgroundArt.Source = image;
                var fade = motion.Paced(new DoubleAnimation(outgoing == null ? 0 : 1, outgoing == null ? 1 : 0,
                    motion.Profile.Scene) { EasingFunction = motion.MoveEase });
                if (outgoing == null) backgroundArt.BeginAnimation(UIElement.OpacityProperty, fade);
                else
                {
                    fade.Completed += (s, e) => { if (previousArt.Opacity == 0) previousArt.Source = null; };
                    previousArt.BeginAnimation(UIElement.OpacityProperty, fade);
                }
            }
            displayedGame = artGame;
            ShowText();
        }

        private void ShowText()
        {
            model.Focused = wanted;
            if (preview != null) entrance.Play(preview);
        }

        private void Open()
        {
            var tile = active.Selected;
            if (tile == null) return;
            if (!ActivityGame.IsVisible(api.Database.Games.Get(tile.GameId)))
            {
                Refresh();
                return;
            }

            active.SaveScroll();
            if (OpenGame?.Invoke(tile.GameId) == true) return;
            model.OpenFailed();
            Focus();
        }
    }
}
