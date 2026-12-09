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

        private string focusName;
        private string focusDetail;

        public string FocusName { get => focusName; internal set => Set(ref focusName, value); }
        public string FocusDetail { get => focusDetail; internal set => Set(ref focusDetail, value); }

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
                    if (previous.GameId != Tiles[index].GameId) continue;
                    Index = index;
                    return;
                }
            }

            Index = Math.Max(0, Math.Min(Index, Tiles.Count - 1));
            if (Tiles.Count == 0) TileOffset = null;
        }
    }

    public sealed class ActivityLine
    {
        internal ActivityLine(ActivitySession session, DateTime now)
        {
            Session = session;
            When = session.When(now);
        }

        public ActivitySession Session { get; }
        public string Name => Session.Name;
        public BitmapSource Cover => ActivityTile.ReadCover(Session.Game, 64);
        public string When { get; }
        public string Duration => Session.Duration;
    }

    public sealed class ActivityList : Observable
    {
        private ActivityLine[] lines = Array.Empty<ActivityLine>();

        internal ActivityList(string title) => Title = title;

        public string Title { get; }
        public IReadOnlyList<ActivityLine> Lines => lines;
        public Visibility Visibility => lines.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        internal ListBox View { get; set; }
        internal int Index { get; set; }
        internal ActivityLine Selected => lines.ElementAtOrDefault(Index);

        internal void Update(IReadOnlyList<ActivitySession> sessions, DateTime now)
        {
            var previous = Selected?.Session;
            lines = sessions?.Select(session => new ActivityLine(session, now)).ToArray() ?? Array.Empty<ActivityLine>();
            var index = previous == null ? -1 : Array.FindIndex(lines, line => previous.SameSession(line.Session));
            Index = index >= 0 ? index : Math.Max(0, Math.Min(Index, lines.Length - 1));
            Notify(null);
        }
    }

    public sealed class ActivityModel : Observable
    {
        private ActivityHistory history;
        private string note;
        private string openError;
        private ImageSource art;

        public string Title => Words.Say("Activity");
        public string Summary
        {
            get
            {
                var count = history?.GamesPlayed ?? 0;
                if (count == 0) return null;
                if (count == 1) return Words.Say("1 game played in the last 30 days");
                var number = count.ToString("N0", Words.Culture);
                return Words.Say("{0} games played in the last 30 days", number);
            }
        }
        public Visibility SummaryVisibility => history?.GamesPlayed > 0 ? Visibility.Visible : Visibility.Collapsed;
        public string WeekLabel => Words.Say("last 7 days");
        public string MonthLabel => Words.Say("last 30 days");
        public IReadOnlyList<ActivityShelf> Shelves { get; } = new[]
        {
            new ActivityShelf(Words.Say("This week")),
            new ActivityShelf(Words.Say("Most played · Last 30 days")),
            new ActivityShelf(Words.Say("Most played · All time"))
        };
        public IReadOnlyList<ActivityShelf> Rows => Shelves;
        public IReadOnlyList<ActivityList> Lists { get; } = new[]
        {
            new ActivityList(Words.Say("Recent sessions")),
            new ActivityList(Words.Say("Longest sessions"))
        };

        internal ActivityShelf[] AvailableRows { get; private set; } = Array.Empty<ActivityShelf>();
        internal ActivityList[] AvailableLists { get; private set; } = Array.Empty<ActivityList>();
        public ActivityShelf FocusedRow { get; private set; }
        public ActivityList FocusedList { get; private set; }
        public int FocusedIndex => FocusedRow?.Index ?? FocusedList?.Index ?? -1;
        internal bool HasGames => AvailableRows.Length > 0 || AvailableLists.Length > 0;
        internal bool AtTop => !HasGames || (FocusedList == null && FocusedRow == AvailableRows.FirstOrDefault())
            || (AvailableRows.Length == 0 && FocusedIndex == 0);
        internal ListBox FocusedView => FocusedRow?.List ?? FocusedList?.View;
        internal Guid? FocusedGame => FocusedRow?.Selected?.GameId ?? FocusedList?.Selected?.Session.GameId;
        public string Week => Duration(history?.Week ?? 0);
        public string Month => Duration(history?.Month ?? 0);
        public IReadOnlyList<ActivitySession> Sessions => history?.Sessions ?? Array.Empty<ActivitySession>();
        public Visibility TotalsVisibility => history?.State == ActivityHistoryState.Ready || history?.State == ActivityHistoryState.Incomplete
            ? Visibility.Visible : Visibility.Collapsed;
        public Visibility SessionsVisibility => HasGames ? Visibility.Visible : Visibility.Collapsed;
        public string Note => note == null ? openError : openError == null ? note : note + " " + openError;
        public Visibility NoteVisibility => string.IsNullOrEmpty(Note) ? Visibility.Collapsed : Visibility.Visible;

        public ImageSource Art { get => art; internal set => Set(ref art, value); }

        public void ShowFocus(ActivityShelf active)
        {
            foreach (var shelf in Shelves)
            {
                var tile = shelf == active ? shelf.Selected : null;
                shelf.FocusName = tile?.Name;
                shelf.FocusDetail = tile?.Detail;
            }
        }

        public void Show(ActivityHistory snapshot) => Show(snapshot, DateTime.Now);

        internal void Show(ActivityHistory snapshot, DateTime now)
        {
            var previous = FocusedList != null ? AvailableRows.Length + Array.IndexOf(AvailableLists, FocusedList)
                : Array.IndexOf(AvailableRows, FocusedRow);
            history = snapshot;
            Rows[0].Update(snapshot?.ThisWeek);
            Rows[1].Update(snapshot?.MostPlayed);
            Rows[2].Update(snapshot?.AllTime);
            Lists[0].Update(snapshot?.Sessions, now);
            Lists[1].Update(snapshot?.Longest, now);
            AvailableRows = Rows.Where(row => row.Tiles.Count > 0).ToArray();
            AvailableLists = Lists.Where(list => list.Lines.Count > 0).ToArray();
            foreach (var row in Rows)
                row.Visibility = row.Tiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            if (FocusedRow?.Selected == null && FocusedList?.Selected == null)
            {
                var at = Math.Max(0, Math.Min(previous, AvailableRows.Length + AvailableLists.Length - 1));
                FocusedRow = AvailableRows.ElementAtOrDefault(at);
                FocusedList = AvailableLists.ElementAtOrDefault(at - AvailableRows.Length);
            }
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

        internal void Select(ActivityShelf row, int index)
        {
            FocusedRow = row;
            FocusedList = null;
            row.Index = index;
            NotifyPlace();
        }

        internal void Select(ActivityList list, int index)
        {
            FocusedRow = null;
            FocusedList = list;
            list.Index = index;
            NotifyPlace();
        }

        private void NotifyPlace()
        {
            Notify(nameof(FocusedRow));
            Notify(nameof(FocusedList));
            Notify(nameof(FocusedIndex));
        }

        internal bool Move(NagiAction action)
        {
            if (FocusedRow is ActivityShelf row)
            {
                switch (action)
                {
                    case NagiAction.MoveLeft: return MoveWithin(row.Index - 1);
                    case NagiAction.MoveRight: return MoveWithin(row.Index + 1);
                    case NagiAction.JumpToFirst: return MoveWithin(0);
                    case NagiAction.MoveUp: return MoveToRow(Array.IndexOf(AvailableRows, row) - 1);
                    case NagiAction.MoveDown:
                        var next = Array.IndexOf(AvailableRows, row) + 1;
                        if (next < AvailableRows.Length) return MoveToRow(next);
                        if (AvailableLists.Length == 0) return false;
                        Select(AvailableLists[0], 0);
                        return true;
                }
            }

            if (FocusedList is ActivityList list)
            {
                switch (action)
                {
                    case NagiAction.MoveUp:
                        return list.Index > 0 ? MoveWithin(list.Index - 1) : MoveToRow(AvailableRows.Length - 1);
                    case NagiAction.MoveDown: return MoveWithin(list.Index + 1);
                    case NagiAction.MoveLeft:
                    case NagiAction.MoveRight:
                        var side = Array.IndexOf(Lists.ToArray(), list) + (action == NagiAction.MoveRight ? 1 : -1);
                        var other = Lists.ElementAtOrDefault(side);
                        if (other == null || other.Lines.Count == 0) return false;
                        Select(other, Math.Min(list.Index, other.Lines.Count - 1));
                        return true;
                    case NagiAction.JumpToFirst: return MoveWithin(0);
                }
            }

            return false;
        }

        private bool MoveWithin(int index)
        {
            var count = FocusedRow?.Tiles.Count ?? FocusedList.Lines.Count;
            index = Math.Max(0, Math.Min(index, count - 1));
            if (index == FocusedIndex) return false;
            if (FocusedRow is ActivityShelf row)
            {
                row.TileOffset = null;
                Select(row, index);
            }
            else Select(FocusedList, index);
            return true;
        }

        private bool MoveToRow(int index)
        {
            if (index < 0 || index >= AvailableRows.Length) return false;
            var row = AvailableRows[index];
            row.TileOffset = null;
            Select(row, 0);
            return true;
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
        private readonly LiveState live;
        private readonly ActivityModel model = new ActivityModel();
        private ContentControl host;
        private ItemsControl shelves;
        private ItemsControl lists;
        private int firstVisible;
        private readonly TranslateTransform shelfShift = new TranslateTransform();
        private FrameworkElement rowSlot;
        private ActivityRefresh refresh;
        private DispatcherTimer artDelay;
        private Guid? artGame;
        private bool shown;
        private readonly MotionPublisher motion;
        private Image backgroundArt;
        private int artRevision;

        public ActivityScreen(IPlayniteAPI api, LiveState live, MotionPublisher motion)
        {
            this.api = api;
            this.live = live;
            this.motion = motion;
        }

        public Func<Guid, bool> OpenGame { get; set; }
        public Func<bool> CanFocus { get; set; }
        public event Action FocusMoved;
        public event Action FocusEmpty;

        public bool AtTop => model.AtTop;
        public bool HasGames => model.HasGames;

        internal ListBoxItem FocusedElement =>
            model.FocusedView?.ItemContainerGenerator.ContainerFromIndex(model.FocusedIndex) as ListBoxItem;

        public bool CanOpenFocusedGame => FocusedElement?.IsKeyboardFocused == true
            && model.FocusedGame is Guid game && ActivityGame.IsVisible(api.Database.Games.Get(game));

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
            if (!visible) model.FocusedRow?.SaveScroll();
            shown = visible;
            live.ActivityVisibility = shown ? Visibility.Visible : Visibility.Collapsed;
            if (!shown)
            {
                refresh?.Hide();
                artDelay?.Stop();
                artGame = null;
                artRevision++;
                model.ShowFocus(null);
                model.Art = null;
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

            if (model.FocusedView == null) host.UpdateLayout();
            BindViews();

            var view = model.FocusedView;
            if (view != null)
            {
                if (model.FocusedRow is ActivityShelf row)
                {
                    if (row.Stride <= 0) view.UpdateLayout();
                    row.Position(motion, animate, repeating);
                }

                view.SelectedIndex = model.FocusedIndex;
                if (FocusedElement == null)
                {
                    view.ScrollIntoView(view.SelectedItem);
                    view.UpdateLayout();
                }
                if (FocusedElement is ListBoxItem item) item.Focus();
                else view.Focus();
            }

            UpdateFocus();
            FocusMoved?.Invoke();
        }

        public bool Handle(NagiInput input)
        {
            if (!HasGames || (input.Kind != InputKind.Press && input.Kind != InputKind.Repeat)) return true;
            switch (input.Action)
            {
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                case NagiAction.JumpToFirst:
                    Move(input.Action, input.Kind == InputKind.Repeat);
                    break;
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
            var focusContent = !HasGames || host.IsKeyboardFocusWithin;
            foreach (var row in model.AvailableRows) row.SaveScroll();
            model.Show(history);
            ShowShelfWindow();
            UpdateFocus();
            if (focusContent && CanFocus?.Invoke() == true) Focus();
        }

        private void BindViews()
        {
            if (shelves == null)
            {
                shelves = VisualTree.Named<ItemsControl>(host, "NagiActivityShelves");
                rowSlot = VisualTree.Named<FrameworkElement>(host, "NagiActivityRowSlot");
                if (shelves != null && rowSlot != null)
                {
                    shelves.RenderTransform = shelfShift;
                    rowSlot.SizeChanged += (s, e) => PositionShelves(false);
                    PositionShelves(false);
                    shelves.PreviewMouseWheel += (sender, args) =>
                    {
                        Move(args.Delta > 0 ? NagiAction.MoveUp : NagiAction.MoveDown);
                        args.Handled = true;
                    };
                }
            }

            if (shelves != null)
                foreach (var row in model.AvailableRows) Bind(row);
            if (lists == null) lists = VisualTree.Named<ItemsControl>(host, "NagiActivityLists");
            if (lists == null) return;
            foreach (var list in model.AvailableLists)
            {
                if (list.View != null) continue;
                var container = lists.ItemContainerGenerator.ContainerFromItem(list);
                if (container == null) continue;
                list.View = VisualTree.Named<ListBox>(container, "NagiActivityList");
                if (list.View != null) BindFocus(list.View, index => model.Select(list, index));
            }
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

            BindFocus(shelf.List, index => model.Select(shelf, index));
        }

        private void BindFocus(ListBox view, Action<int> select)
        {
            view.IsKeyboardFocusWithinChanged += (sender, args) =>
            {
                if (model.FocusedView == view && !view.IsKeyboardFocusWithin) model.ShowFocus(null);
            };
            view.GotKeyboardFocus += (sender, args) =>
            {
                if (!(args.NewFocus is ListBoxItem item)) return;
                var index = view.ItemContainerGenerator.IndexFromContainer(item);
                if (index < 0) return;
                select(index);
                view.SelectedIndex = index;
                UpdateFocus();
                FocusMoved?.Invoke();
            };
            view.MouseDoubleClick += (sender, args) =>
            {
                if (args.ChangedButton != MouseButton.Left || !(args.OriginalSource is DependencyObject source)
                    || !(ItemsControl.ContainerFromElement(view, source) is ListBoxItem item)) return;
                item.Focus();
                args.Handled = true;
                Open();
            };
        }

        private void ShowShelfWindow(bool animate = false)
        {
            var at = Array.IndexOf(model.AvailableRows, model.FocusedRow);
            firstVisible = Math.Max(0, Math.Min(firstVisible, model.AvailableRows.Length - 2));
            if (at >= 0) firstVisible = Math.Max(at - 1, Math.Min(firstVisible, at));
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

        private void Move(NagiAction action, bool repeating = false)
        {
            var row = model.FocusedRow;
            if (!model.Move(action)) return;
            if (row != model.FocusedRow) ShowShelfWindow(true);
            Focus(row != null && row == model.FocusedRow, repeating);
        }

        private void UpdateFocus()
        {
            model.ShowFocus(model.FocusedView?.IsKeyboardFocusWithin == true ? model.FocusedRow : null);
            var game = model.FocusedGame;
            if (game == artGame) return;
            artGame = game;
            artRevision++;
            artDelay.Stop();
            if (game.HasValue) artDelay.Start();
            else model.Art = null;
        }

        private void LoadArt()
        {
            artDelay.Stop();
            if (!shown || !artGame.HasValue) return;
            var id = artGame.Value;
            var revision = artRevision;
            var background = api.Database.Games.Get(id)?.BackgroundImage;
            if (string.IsNullOrEmpty(background))
            {
                model.Art = null;
                return;
            }
            var path = api.Database.GetFullFilePath(background);
            Task.Run(() => ArtLoader.Decode(path, 1600)).ContinueWith(task =>
            {
                if (task.IsFaulted) NagiLog.Error("Activity: background read failed", task.Exception);
                if (task.Status != TaskStatus.RanToCompletion) return;
                host.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (shown && revision == artRevision) ShowArt(task.Result);
                }));
            }, TaskScheduler.Default);
        }

        private void ShowArt(BitmapSource image)
        {
            model.Art = image;
            if (backgroundArt == null) backgroundArt = VisualTree.Named<Image>(host, "NagiOverviewArt");
            backgroundArt?.BeginAnimation(UIElement.OpacityProperty,
                motion.Paced(new DoubleAnimation(0, 1, motion.Profile.Move) { EasingFunction = motion.MoveEase }));
        }

        private void Open()
        {
            if (FocusedElement?.IsKeyboardFocused != true || !(model.FocusedGame is Guid game)) return;
            if (!ActivityGame.IsVisible(api.Database.Games.Get(game)))
            {
                Refresh();
                return;
            }

            model.FocusedRow?.SaveScroll();
            if (OpenGame?.Invoke(game) == true) return;
            if (!ActivityGame.IsVisible(api.Database.Games.Get(game)))
            {
                Refresh();
                return;
            }

            model.OpenFailed();
            Focus();
        }
    }
}
