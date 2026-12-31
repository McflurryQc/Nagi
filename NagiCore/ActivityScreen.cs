using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;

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

        internal ActivityShelf(string title, bool isMilestones = false, bool isReplay = false)
        {
            Title = title;
            IsMilestones = isMilestones;
            IsReplay = isReplay;
        }

        public string Title { get; }
        public bool IsMilestones { get; }
        public bool IsReplay { get; }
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
                    if (!previous.SameSelection(Tiles[index])) continue;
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
        private DateTime historyDay;
        private string note;
        private bool chosen;
        private string openError;

        public string Title => Words.Say("NagiCoreTextActivity");
        public string Summary
        {
            get
            {
                var count = history?.GamesPlayed ?? 0;
                if (count == 0) return null;
                if (count == 1) return Words.Say("NagiCoreText1GamePlayedInTheLast30Days");
                var number = count.ToString("N0", Words.Culture);
                return Words.Say("NagiCoreText0GamesPlayedInTheLast30Days", number);
            }
        }
        public Visibility SummaryVisibility => history?.GamesPlayed > 0 ? Visibility.Visible : Visibility.Collapsed;
        public string WeekLabel => Words.Say("NagiCoreTextLast7Days");
        public string MonthLabel => Words.Say("NagiCoreTextLast30Days");
        public IReadOnlyList<ActivityShelf> Shelves { get; } = new[]
        {
            new ActivityShelf(Words.Say("NagiCoreTextThisWeek")),
            new ActivityShelf(Words.Say("NagiCoreTextMostPlayedLast30Days")),
            new ActivityShelf(Words.Say("NagiCoreTextMostPlayedAllTime"))
        };
        internal ActivityShelf Milestones { get; } = new ActivityShelf(Words.Say("NagiCoreTextAchievementMilestones"), true);
        internal ActivityShelf Replays { get; } = new ActivityShelf(Words.Say("NagiCoreTextReplay"), isReplay: true);
        public IReadOnlyList<ActivityShelf> Rows { get; }
        public IReadOnlyList<ActivityList> Lists { get; } = new[]
        {
            new ActivityList(Words.Say("NagiCoreTextRecentSessions")),
            new ActivityList(Words.Say("NagiCoreTextLongestSessions"))
        };

        public ActivityModel() => Rows = new[] { Shelves[0], Shelves[1], Replays, Shelves[2], Milestones };

        internal ActivityShelf[] AvailableRows { get; private set; } = Array.Empty<ActivityShelf>();
        internal ActivityList[] AvailableLists { get; private set; } = Array.Empty<ActivityList>();
        public ActivityShelf FocusedRow { get; private set; }
        public ActivityList FocusedList { get; private set; }
        public int FocusedIndex => FocusedRow?.Index ?? FocusedList?.Index ?? -1;
        internal bool HasGames => AvailableRows.Length > 0 || AvailableLists.Length > 0;
        internal bool AtTop => !HasGames || (FocusedList == null && FocusedRow == AvailableRows.FirstOrDefault())
            || (AvailableRows.Length == 0 && FocusedIndex == 0);
        internal ListBox FocusedView => FocusedRow?.List ?? FocusedList?.View;
        internal ActivityMilestone FocusedMilestone => FocusedRow?.Selected?.Milestone;
        internal ReplayPreview FocusedReplay => FocusedRow?.Selected?.Replay;
        internal Guid? FocusedGame => FocusedRow?.Selected?.GameId ?? FocusedList?.Selected?.Session.GameId;
        public string Week => Duration(history?.Week ?? 0);
        public string Month => Duration(history?.Month ?? 0);
        public IReadOnlyList<ActivitySession> Sessions => history?.Sessions ?? Array.Empty<ActivitySession>();
        public Visibility TotalsVisibility => history?.State == ActivityHistoryState.Ready || history?.State == ActivityHistoryState.Incomplete
            ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ListsVisibility => AvailableLists.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility SessionsVisibility => HasGames ? Visibility.Visible : Visibility.Collapsed;
        public string Note => note == null ? openError : openError == null ? note : note + " " + openError;
        public Visibility NoteVisibility => string.IsNullOrEmpty(Note) ? Visibility.Collapsed : Visibility.Visible;

        public void ShowFocus(ActivityShelf active)
        {
            foreach (var shelf in Rows)
            {
                var tile = shelf == active ? shelf.Selected : null;
                shelf.FocusName = tile?.Name;
                shelf.FocusDetail = tile?.Detail;
            }
        }

        public void Show(ActivityHistory snapshot) => Show(snapshot, DateTime.Now);

        internal bool AlreadyShowing(ActivityHistory snapshot, DateTime day) =>
            openError == null && historyDay == day && snapshot?.SameDisplay(history) == true;

        internal void Show(ActivityHistory snapshot, DateTime now)
        {
            var previous = FocusPosition;
            history = snapshot;
            historyDay = now.Date;
            Shelves[0].Update(snapshot?.ThisWeek);
            Shelves[1].Update(snapshot?.MostPlayed);
            Shelves[2].Update(snapshot?.AllTime);
            Lists[0].Update(snapshot?.Recent, now);
            Lists[1].Update(snapshot?.Longest, now);
            AvailableLists = Lists.Where(list => list.Lines.Count > 0).ToArray();
            RefreshRows(previous);
            openError = null;
            switch (snapshot?.State)
            {
                case ActivityHistoryState.MissingAddon: note = Words.Say("NagiCoreTextInstallGameActivityToSeeYourSessionHistory"); break;
                case ActivityHistoryState.Unreadable: note = Words.Say("NagiCoreTextCouldNotReadYourSessionHistory"); break;
                case ActivityHistoryState.Incomplete: note = Words.Say("NagiCoreTextSomeSessionHistoryCouldNotBeRead"); break;
                case ActivityHistoryState.Ready: note = Sessions.Count == 0 ? Words.Say("NagiCoreTextNoSessionsInTheLast30Days") : null; break;
                default: note = Words.Say("NagiCoreTextReadingSessionHistory"); break;
            }

            Notify(null);
        }

        internal void ShowMilestones(IReadOnlyList<ActivityTile> milestones) => ShowExtra(Milestones, milestones);

        internal void ShowReplays(IReadOnlyList<ActivityTile> cards) => ShowExtra(Replays, cards);

        private void ShowExtra(ActivityShelf row, IReadOnlyList<ActivityTile> tiles)
        {
            if (row.Tiles.Count == 0 && tiles.Count == 0) return;
            var previous = FocusPosition;
            row.Update(tiles);
            RefreshRows(previous);
            Notify(null);
        }

        private int FocusPosition => FocusedList != null ? AvailableRows.Length + Array.IndexOf(AvailableLists, FocusedList)
            : Array.IndexOf(AvailableRows, FocusedRow);

        private void RefreshRows(int previous)
        {
            AvailableRows = Rows.Where(row => row.Tiles.Count > 0).ToArray();
            foreach (var row in Rows)
                row.Visibility = row.Tiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            // Milestones arrive before the sessions read from disk. Until the player moves, each arrival picks the first focus again.
            if (chosen && (FocusedRow?.Selected != null || FocusedList?.Selected != null)) return;
            var first = !chosen || previous < 0;
            var at = first ? 0 : Math.Min(previous, AvailableRows.Length + AvailableLists.Length - 1);
            FocusedRow = AvailableRows.ElementAtOrDefault(at);
            FocusedList = AvailableLists.ElementAtOrDefault(at - AvailableRows.Length);
            // Replay cards are a detour, so first focus goes to a game whenever there is one.
            if (first && FocusedRow == Replays && AvailableRows.Length + AvailableLists.Length > 1)
            {
                FocusedRow = AvailableRows.FirstOrDefault(row => row != Replays);
                FocusedList = FocusedRow == null ? AvailableLists.FirstOrDefault() : null;
            }
        }

        // Activity's own focus calls select what is already selected. Any other selection is the player's.
        internal void Select(ActivityShelf row, int index)
        {
            if (row != FocusedRow || index != row.Index) chosen = true;
            FocusedRow = row;
            FocusedList = null;
            row.Index = index;
            NotifyPlace();
        }

        internal void Select(ActivityList list, int index)
        {
            if (list != FocusedList || index != list.Index) chosen = true;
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
            openError = Words.Say("NagiCoreTextCouldNotOpenThisGamesPage");
            Notify(nameof(Note));
            Notify(nameof(NoteVisibility));
        }

        private static string Duration(ulong seconds) => seconds == 0 ? Words.Say("NagiCoreTextMinutes", 0) : MetaText.Duration(seconds);
    }

    public sealed class ActivityScreen : IDisposable
    {
        public const string HostName = "NagiActivityHost";
        public delegate bool OpenActivityGame(Guid gameId, GamePageTab tab, Trophy achievement, bool fromMilestone);

        private readonly IPlayniteAPI api;
        private readonly SteamAccount steam;
        private readonly LiveState live;
        private readonly TrophyStore trophies;
        private readonly ActivityModel model = new ActivityModel();
        private ContentControl host;
        private ItemsControl shelves;
        private ItemsControl lists;
        private double scrollOffset;
        private readonly TranslateTransform shelfShift = new TranslateTransform();
        private FrameworkElement viewport;
        private FrameworkElement content;
        private ActivityRefresh<ActivityHistory> refresh;
        private ActivityRefresh<IReadOnlyList<ActivityTile>> milestoneRefresh;
        private ActivityRefresh<IReadOnlyList<ActivityTile>> replayRefresh;
        private CancellationTokenSource replayRead;
        private ReplayPeriod? pendingReplay;
        private IReadOnlyList<TrophySet> queuedTrophies;
        private TrophyAvailability queuedAvailability;
        private readonly ActivityLibrary library = new ActivityLibrary();
        private int capturedRevision = -1;
        private IReadOnlyDictionary<Guid, ActivityGame> milestoneGames;
        private bool shown;
        private int? preloadedRevision;
        private readonly MotionPublisher motion;
        private readonly Action<TimeSpan> follow;

        public ActivityScreen(IPlayniteAPI api, LiveState live, MotionPublisher motion, TrophyStore trophies, Action<TimeSpan> follow = null,
            SteamAccount steam = null)
        {
            this.api = api;
            this.steam = steam;
            this.live = live;
            this.motion = motion;
            this.trophies = trophies;
            this.follow = follow;
        }

        public OpenActivityGame OpenGame { get; set; }
        public Func<bool> CanFocus { get; set; }
        public event Action FocusMoved;
        public event Action FocusEmpty;

        internal HintBar Hints { get; set; }
        internal ReplayScreen Replay { get; private set; }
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
            var replayHost = VisualTree.Named<Grid>(window, "NagiReplayHost");
            var source = PlaySessions.Find(api);
            if (replayHost != null && source != null && Hints != null)
            {
                Replay = new ReplayScreen(replayHost, source, trophies, Hints, motion, Focus,
                    () => FocusedElement?.IsKeyboardFocused == true ? model.FocusedReplay?.Period : null,
                    CaptureGames,
                    token => CaptureIndex.GalleryReader(api, steam, token),
                    id =>
                    {
                        var art = api.Database.Games.Get(id)?.BackgroundImage;
                        return string.IsNullOrEmpty(art) ? null : api.Database.GetFullFilePath(art);
                    },
                    id =>
                    {
                        var game = api.Database.Games.Get(id);
                        return game == null ? null : HomeGame.LogoPathFor(api, game);
                    },
                    () => shown && CanFocus?.Invoke() != false, follow);
            }
            host.Content = model;
            refresh = new ActivityRefresh<ActivityHistory>(window.Dispatcher, Publish, ActivityHistory.Unavailable(ActivityHistoryState.Unreadable));
            milestoneRefresh = new ActivityRefresh<IReadOnlyList<ActivityTile>>(window.Dispatcher, PublishMilestones, null);
            replayRefresh = new ActivityRefresh<IReadOnlyList<ActivityTile>>(window.Dispatcher, PublishReplays, null);
            trophies.Changed += ReadMilestones;
            api.Database.Games.ItemCollectionChanged += LibraryChanged;
            api.Database.Games.ItemUpdated += GamesUpdated;
            window.Closed += (sender, args) => Dispose();
        }

        public void Show(bool visible)
        {
            if (visible == shown) return;
            if (!visible) Replay?.Close(false);
            if (!visible) model.FocusedRow?.SaveScroll();
            shown = visible;
            live.ActivityVisibility = shown ? Visibility.Visible : Visibility.Hidden;
            if (!shown)
            {
                preloadedRevision = null;
                refresh?.Hide();
                StopReplays();
                pendingReplay = null;
                model.ShowFocus(null);
            }
        }

        internal void Preload()
        {
            if (shown || refresh == null) return;
            preloadedRevision = library.Revision;
            ReadHistory();
        }

        internal void RefreshAfterEntry()
        {
            // Idle preloading already started this visit's initial read.
            if (preloadedRevision != library.Revision) Refresh();
            else
            {
                RefreshMilestones();
                host.Dispatcher.BeginInvoke(new Action(ReadReplays), DispatcherPriority.Background);
            }
            preloadedRevision = null;
        }

        internal void InvalidateHistory()
        {
            library.Invalidate();
            if (!shown) refresh?.Hide();
        }

        private ActivityGame[] CaptureGames() =>
            library.Capture(api.Database.Games, path => api.Database.GetFullFilePath(path));

        public void Refresh()
        {
            if (!shown || refresh == null) return;
            ReadHistory();
            RefreshMilestones();
        }

        private void RefreshMilestones()
        {
            trophies.RefreshIfOld();
            ReadMilestones();
        }

        private void GamesUpdated(object sender, ItemUpdatedEventArgs<Game> args)
        {
            if (args.UpdatedItems.Any(item => ActivityLibrary.Changed(item.OldData, item.NewData)))
                LibraryChanged(sender, args);
        }

        private void LibraryChanged(object sender, EventArgs args)
        {
            library.Invalidate();
            var revision = library.Revision;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (revision != library.Revision || refresh == null) return;
                if (!shown)
                {
                    if (preloadedRevision != revision) refresh.Hide();
                    return;
                }
                StopReplays();
                Refresh();
                Replay?.Refresh();
            }), DispatcherPriority.Background);
        }

        internal bool ReplayAvailable => Replay != null;

        // Opens Replay on a period from elsewhere, such as the Hub. B runs leave when given, and otherwise returns to the
        // matching card when it is shown; cards still being read take the selection when they arrive.
        internal void OpenReplay(ReplayPeriod period, Action leave = null, string leaveName = null)
        {
            if (Replay == null || !shown) return;
            pendingReplay = null;
            var index = ReplayIndex(period);
            if (index >= 0)
            {
                model.Select(model.Replays, index);
                Focus(null, false);
            }
            else pendingReplay = period;
            Replay.Start(period, leave, leaveName);
        }

        private int ReplayIndex(ReplayPeriod period) =>
            model.Replays.Tiles.ToList().FindIndex(tile => tile.Replay.Period.Equals(period));

        // Cards wait for the shelves and milestones, then read only the games played since the earliest card's period.
        private void ReadReplays()
        {
            if (!shown || replayRefresh == null || Replay == null) return;
            var source = PlaySessions.Find(api);
            if (source == null) return;
            StopReplays();
            replayRead = new CancellationTokenSource();
            var token = replayRead.Token;
            var games = CaptureGames();
            var now = DateTime.Now;
            replayRefresh.Request(() => ReplayPreview.Read(source.Read, games, ReplayPreview.Shelf(now), now, token, source.Written)?
                .Select(preview => new ActivityTile(preview)).ToArray());
        }

        private void StopReplays()
        {
            replayRead?.Cancel();
            replayRead?.Dispose();
            replayRead = null;
            replayRefresh?.Hide();
        }

        private void ReadMilestones()
        {
            if (!shown || milestoneRefresh == null) return;
            var sets = trophies.All;
            var availability = trophies.Availability;
            var revision = library.Revision;
            if (ReferenceEquals(sets, queuedTrophies) && availability == queuedAvailability && revision == capturedRevision) return;
            if (revision != capturedRevision)
            {
                milestoneGames = CaptureGames().ToDictionary(game => game.Id);
                capturedRevision = revision;
            }
            queuedTrophies = sets;
            queuedAvailability = availability;
            var games = milestoneGames;
            milestoneRefresh.Request(() => ActivityMilestone.Select(availability, sets, games));
        }

        private void ReadHistory()
        {
            var source = PlaySessions.Find(api);
            var games = CaptureGames();
            var today = DateTime.Today;
            // Shelf cards occupy 174 DIPs including their margins. Prepare the visible band plus its edges.
            var width = host.ActualWidth > 0 ? host.ActualWidth : Window.GetWindow(host)?.ActualWidth ?? 0;
            var visibleCount = Math.Max(1, (int)Math.Ceiling(width / 174)) + 2;
            var firstVisible = model.Shelves.Select(row => row.Stride > 0 ? (int)(row.Scroll.HorizontalOffset / row.Stride) : 0).ToArray();
            refresh.Request(() => ActivityHistory.Read(source, games, today).PrepareArtwork(visibleCount, firstVisible));
        }

        public void Focus()
        {
            if (!shown) return;
            if (Replay?.Open == true) { Replay.Focus(); return; }
            if (!HasGames || model.FocusedView != null)
            {
                Focus(null, false);
                return;
            }

            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (shown && CanFocus?.Invoke() != false) Focus(null, false);
            }), DispatcherPriority.Loaded);
        }

        private void Focus(NagiAction? move, bool repeating)
        {
            if (!shown) return;
            if (!HasGames)
            {
                FocusEmpty?.Invoke();
                return;
            }

            BindViews();

            var view = model.FocusedView;
            if (view != null)
            {
                if (model.FocusedRow is ActivityShelf row)
                {
                    if (row.Stride <= 0 && move.HasValue) view.UpdateLayout();
                    row.Position(motion, move.HasValue && move != NagiAction.MoveUp && move != NagiAction.MoveDown, repeating);
                }

                view.SelectedIndex = model.FocusedIndex;
                if (FocusedElement == null)
                {
                    view.ScrollIntoView(view.SelectedItem);
                    if (move.HasValue) view.UpdateLayout();
                    else RestoreTileWhenReady(view, model.FocusedIndex);
                }
                if (FocusedElement is ListBoxItem item) item.Focus();
                else view.Focus();
            }

            UpdateFocus();
            PositionPanel(move.HasValue);
            FocusMoved?.Invoke();
        }

        private void RestoreTileWhenReady(ListBox view, int index)
        {
            view.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!shown || CanFocus?.Invoke() == false || !view.IsKeyboardFocusWithin
                    || model.FocusedView != view || model.FocusedIndex != index) return;
                FocusedElement?.Focus();
            }), DispatcherPriority.Loaded);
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
            Replay?.Dispose();
            Replay = null;
            trophies.Changed -= ReadMilestones;
            api.Database.Games.ItemCollectionChanged -= LibraryChanged;
            api.Database.Games.ItemUpdated -= GamesUpdated;
            milestoneRefresh?.Dispose();
            milestoneRefresh = null;
            StopReplays();
            replayRefresh?.Dispose();
            replayRefresh = null;
            refresh?.Dispose();
            refresh = null;
            shown = false;
        }

        private void Publish(ActivityHistory history)
        {
            // Rendering outranks Background, so the cards are read once the shelves are on screen.
            host.Dispatcher.BeginInvoke(new Action(ReadReplays), DispatcherPriority.Background);
            var now = DateTime.Now;
            if (model.AlreadyShowing(history, now.Date)) return;
            var focusContent = !HasGames || host.IsKeyboardFocusWithin;
            foreach (var row in model.AvailableRows) row.SaveScroll();
            model.Show(history, now);
            PositionPanel();
            UpdateFocus();
            if (shown && focusContent && CanFocus?.Invoke() == true) Focus();
        }

        private void PublishMilestones(IReadOnlyList<ActivityTile> milestones) => PublishExtra(milestones, model.Milestones, model.ShowMilestones);

        private async void PublishReplays(IReadOnlyList<ActivityTile> cards)
        {
            if (cards != null && cards.Count == model.Replays.Tiles.Count &&
                cards.Zip(model.Replays.Tiles, (a, b) => a.SameDisplay(b)).All(same => same)) return;
            if (cards == null || replayRead == null) return;
            var token = replayRead.Token;
            try
            {
                // Resolve only the winning games on the dispatcher. Multiple periods often share one backdrop.
                foreach (var group in cards.GroupBy(card => card.Replay.Top.BackdropPath))
                {
                    if (string.IsNullOrEmpty(group.Key)) continue;
                    var path = api.Database.GetFullFilePath(group.Key);
                    var art = await Task.Run(() => ArtLoader.Decode(path, 640));
                    if (token.IsCancellationRequested) return;
                    foreach (var card in group) card.Replay.Art = art;
                }
            }
            catch (Exception error) { NagiLog.Error("Activity: Replay artwork", error); }
            if (token.IsCancellationRequested) return;
            PublishExtra(cards, model.Replays, model.ShowReplays);
            if (!(pendingReplay is ReplayPeriod period)) return;
            pendingReplay = null;
            var index = ReplayIndex(period);
            if (index < 0) return;
            model.Select(model.Replays, index);
            UpdateFocus();
        }

        private void PublishExtra(IReadOnlyList<ActivityTile> tiles, ActivityShelf row, Action<IReadOnlyList<ActivityTile>> show)
        {
            if (tiles == null || (tiles.Count == 0 && row.Tiles.Count == 0)) return;
            var focusContent = !HasGames || host.IsKeyboardFocusWithin;
            model.FocusedRow?.SaveScroll();
            show(tiles);
            PositionPanel();
            UpdateFocus();
            if (shown && focusContent && CanFocus?.Invoke() == true) Focus();
        }

        private void BindViews()
        {
            if (shelves == null)
            {
                shelves = VisualTree.Named<ItemsControl>(host, "NagiActivityShelves");
                viewport = VisualTree.Named<FrameworkElement>(host, "NagiActivityViewport");
                content = VisualTree.Named<FrameworkElement>(host, "NagiActivityContent");
                if (content != null && viewport != null)
                {
                    content.RenderTransform = shelfShift;
                    viewport.SizeChanged += (s, e) => PositionPanel();
                    viewport.PreviewMouseWheel += (sender, args) =>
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
                var changed = model.FocusedView != view || model.FocusedIndex != index;
                select(index);
                if (changed) PositionPanel(true);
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

        private void PositionPanel(bool animate = false)
        {
            if (content == null) return;
            var row = model.FocusedRow;
            var list = model.FocusedList;
            var index = model.FocusedIndex;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!shown || viewport.ActualHeight <= 0 || row != model.FocusedRow || list != model.FocusedList
                    || (list != null && index != list.Index)) return;

                var focused = row != null ? shelves.ItemContainerGenerator.ContainerFromItem(row) as FrameworkElement
                    : list?.View?.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
                if (focused == null) return;
                var top = StartOf(focused);
                var target = SnapOffset(StartsThrough(list, index), scrollOffset, top, top + focused.ActualHeight,
                    viewport.ActualHeight);
                SlideTo(target, animate);
            }), DispatcherPriority.Loaded);
        }

        private double StartOf(FrameworkElement item) => item.TranslatePoint(new Point(), content).Y;

        private IEnumerable<double> StartsThrough(ActivityList list, int index)
        {
            foreach (var row in model.AvailableRows)
                if (shelves.ItemContainerGenerator.ContainerFromItem(row) is FrameworkElement item)
                    yield return StartOf(item);
            if (list == null) yield break;
            yield return StartOf(lists);
            for (var i = 0; i <= index; i++)
                if (list.View.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement line)
                    yield return StartOf(line);
        }

        internal static double SnapOffset(IEnumerable<double> starts, double offset, double top, double bottom,
            double visibleHeight)
        {
            if (top < offset) return top;
            if (bottom <= offset + visibleHeight) return offset;
            var minimum = bottom - visibleHeight;
            foreach (var start in starts)
                if (start >= minimum) return Math.Min(start, top);
            return top;
        }

        private void SlideTo(double offset, bool animate)
        {
            var target = -offset;
            if (offset == scrollOffset && (animate || !shelfShift.HasAnimatedProperties)) return;
            scrollOffset = offset;
            var current = shelfShift.Y;
            shelfShift.BeginAnimation(TranslateTransform.YProperty, null);
            shelfShift.Y = target;
            var slide = animate && motion.Profile.Slide && Math.Abs(current - target) > 0.5;
            if (slide)
                shelfShift.BeginAnimation(TranslateTransform.YProperty, motion.Paced(new DoubleAnimation(current, target, motion.Profile.Move)
                {
                    EasingFunction = motion.MoveEase, FillBehavior = FillBehavior.Stop
                }));
            follow?.Invoke(slide ? motion.Profile.Move.TimeSpan : TimeSpan.Zero);
        }

        private void Move(NagiAction action, bool repeating = false)
        {
            if (!model.Move(action)) return;
            Focus(action, repeating);
        }

        private void UpdateFocus()
        {
            model.ShowFocus(model.FocusedView?.IsKeyboardFocusWithin == true ? model.FocusedRow : null);
        }

        private void Open()
        {
            if (FocusedElement?.IsKeyboardFocused == true && model.FocusedReplay is ReplayPreview card)
            {
                model.FocusedRow.SaveScroll();
                Replay?.Start(card.Period);
                return;
            }
            if (FocusedElement?.IsKeyboardFocused != true || !(model.FocusedGame is Guid game)) return;
            if (!ActivityGame.IsVisible(api.Database.Games.Get(game)))
            {
                InvalidateHistory();
                Refresh();
                return;
            }

            model.FocusedRow?.SaveScroll();
            var tab = GamePageTab.Overview;
            Trophy achievement = null;
            var milestone = model.FocusedMilestone;
            if (milestone != null && trophies.Availability == TrophyAvailability.Ready)
                tab = milestone.Destination(trophies.All.FirstOrDefault(set => set.GameId == game), out achievement);
            if (OpenGame?.Invoke(game, tab, achievement, milestone != null) == true) return;
            if (!ActivityGame.IsVisible(api.Database.Games.Get(game)))
            {
                InvalidateHistory();
                Refresh();
                return;
            }

            model.OpenFailed();
            Focus();
        }
    }
}
