using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    public enum TimelineState { Waiting, Reading, Days, Empty, NoAddons }

    // What the timeline read: the days, and which add-ons were there to read from.
    public sealed class TimelineRead
    {
        public TimelineRead(GameHistory history, bool hasSessions, bool hasTrophies)
        {
            History = history;
            HasSessions = hasSessions;
            HasTrophies = hasTrophies;
        }

        public GameHistory History { get; }
        public bool HasSessions { get; }
        public bool HasTrophies { get; }
    }

    public sealed class TimelineDayView : Observable
    {
        // The theme's icon pitch: an 84 px icon and a 16 px gap.
        public const double IconPitch = 100;

        private bool isFocused;
        private int at;
        private double rowWidth = 1400;

        // A capture thumbnail: 150 px wide and the gap.
        public const double CapturePitch = 166;

        public TimelineDayView(TimelineDay day, DateTime today)
        {
            Day = day;
            Title = GameTimeline.Title(day.Date, today);
            PlayedText = GameTimeline.PlayedText(day);
            UnlockedText = GameTimeline.UnlockedText(day);
            CapturedText = GameTimeline.CapturedText(day);
            var milestones = new List<string>();
            if (day.FirstPlayed) milestones.Add(Words.Say("NagiCoreTextFirstPlayed"));
            if (day.FirstTrophy) milestones.Add(Words.Say("NagiCoreTextFirstAchievement"));
            Milestone = milestones.Count > 0 ? string.Join(" · ", milestones) : null;
            Icons = day.Unlocks.Select(t => new TrophyRow(t, false)).ToList();
            Captures = day.Captures.Select(c => new CaptureItem(c, today)).ToList();
        }

        public TimelineDay Day { get; }
        public string Title { get; }
        public string PlayedText { get; }
        public string UnlockedText { get; }
        public string CapturedText { get; }
        public string Milestone { get; }
        public IReadOnlyList<TrophyRow> Icons { get; }
        public bool HasIcons => Icons.Count > 0;
        public IReadOnlyList<CaptureItem> Captures { get; }
        public bool HasCaptures => Captures.Count > 0;

        // Trophies, then captures, along one row.
        public int RowCount => Icons.Count + Captures.Count;
        public bool HasRow => RowCount > 0;
        public string GapText { get; set; }
        public bool IconsRequested { get; set; }

        public bool IsFocused
        {
            get => isFocused;
            set
            {
                Set(ref isFocused, value);
                ShowIcon();
            }
        }

        // The focused icon along the row, kept while the page is open.
        public int At
        {
            get => at;
            set
            {
                Set(ref at, Math.Max(0, Math.Min(RowCount - 1, value)));
                ShowIcon();
            }
        }

        public TrophyRow Focused => at < Icons.Count ? Icons[at] : null;

        public CaptureItem FocusedCapture => at >= Icons.Count && at - Icons.Count < Captures.Count ? Captures[at - Icons.Count] : null;

        public string FocusedTime => Focused?.Trophy.UnlockedAt is DateTime unlocked ? Dates.Time(unlocked.ToLocalTime()) : null;

        public double RowWidth
        {
            get => rowWidth;
            set
            {
                Set(ref rowWidth, value);
                Notify(nameof(RowShift));
            }
        }

        // The row slides so the focused icon stays in view, near the middle once the row is wider than the tab.
        public double RowShift
        {
            get
            {
                var wanted = Offset(at) + Pitch(at) / 2 - rowWidth / 2;
                var most = Math.Max(0, Offset(RowCount) - rowWidth);
                return -Math.Max(0, Math.Min(most, wanted));
            }
        }

        private double Offset(int index) => Math.Min(index, Icons.Count) * IconPitch + Math.Max(0, index - Icons.Count) * CapturePitch;

        private double Pitch(int index) => index < Icons.Count ? IconPitch : CapturePitch;

        private void ShowIcon()
        {
            for (var i = 0; i < Icons.Count; i++) Icons[i].IsFocused = isFocused && i == at;
            for (var i = 0; i < Captures.Count; i++) Captures[i].IsFocused = isFocused && Icons.Count + i == at;
            Notify(nameof(Focused));
            Notify(nameof(FocusedCapture));
            Notify(nameof(FocusedTime));
            Notify(nameof(RowShift));
        }
    }

    public sealed class TimelineTabModel : Observable
    {
        private TimelineState state;
        private string note;
        private string endText;
        private TrophyRow detail;
        private bool inDays;

        public TimelineState State
        {
            get => state;
            set
            {
                Set(ref state, value);
                Notify(nameof(HasDays));
                Notify(nameof(IsReading));
            }
        }

        public bool HasDays => state == TimelineState.Days;
        public bool IsReading => state == TimelineState.Reading;
        public string Note { get => note; set => Set(ref note, value); }
        public ObservableCollection<TimelineDayView> Days { get; } = new ObservableCollection<TimelineDayView>();

        // "Added to your library · March 2, 2024", under the oldest day; null when the timeline has no end line.
        public string EndText { get => endText; set => Set(ref endText, value); }

        public TrophyRow Detail { get => detail; set { Set(ref detail, value); Notify(nameof(HasDetail)); } }
        public bool HasDetail => detail != null;

        // A day has focus; the cards draw their ring only then.
        public bool InDays { get => inDays; set => Set(ref inDays, value); }
    }

    // The game page's Timeline tab: the game's days, read when the tab is first shown. Down from the actions enters the
    // days, Left and Right go along a day's trophies, A shows one large.
    public sealed class TimelineTab
    {
        public const string FocusName = "NagiGamePageTimelineFocus";
        public const string ListName = "NagiGamePageTimelineList";
        public const string ScrollName = "NagiGamePageTimelineScroll";
        public const string RowName = "NagiTimelineRow";
        private const int PageSize = 20;
        private const int IconReach = 2;

        // The focused day sits this far down the tab area, so the one before it shows above and the next one peeks in.
        private const double FocusTop = 0.12;

        private readonly TrophyPictures icons;
        private readonly CapturePictures pictures;
        private readonly Func<DateTime> now;
        private FrameworkElement details;
        private Dispatcher dispatcher;
        private MotionPublisher motion;
        private ScrollGlide glide;
        private IReadOnlyList<TimelineDay> days = new TimelineDay[0];
        private int focus;
        private int build;
        private bool asked;

        public TimelineTab(TrophyPictures icons = null, Func<DateTime> now = null, CapturePictures pictures = null)
        {
            this.icons = icons ?? new TrophyPictures();
            this.pictures = pictures;
            this.now = now ?? (() => DateTime.Now);
        }

        public TimelineTabModel Model { get; } = new TimelineTabModel();

        public event Action FocusMoved;

        // Asks the page to put focus back on its actions.
        public event Action LeftDays;

        // A on a capture: the day's captures, and which one.
        public event Action<IReadOnlyList<CaptureItem>, int> CaptureOpened;

        public bool InDays => Model.InDays;

        public int Focus => focus;

        public HintPlace HintPlace =>
            Model.HasDetail ? HintPlace.TrophyDetail
            : !Model.InDays || FocusedDay == null ? HintPlace.None
            : FocusedDay.FocusedCapture != null ? HintPlace.GamePageTimelineCapture
            : FocusedDay.Icons.Count > 1 ? HintPlace.GamePageTimelineTrophies
            : FocusedDay.Icons.Count == 1 ? HintPlace.GamePageTimelineTrophy
            : HintPlace.GamePageTimeline;

        private TimelineDayView FocusedDay => focus < Model.Days.Count ? Model.Days[focus] : null;

        public void Attach(FrameworkElement detailsView, MotionPublisher pageMotion)
        {
            details = detailsView;
            dispatcher = detailsView.Dispatcher;
            motion = pageMotion;
        }

        private ScrollGlide Glide
        {
            get
            {
                if (glide == null && details != null && motion != null && VisualTree.Named<ScrollViewer>(details, ScrollName) is ScrollViewer scroller)
                    glide = new ScrollGlide(scroller, motion);
                return glide;
            }
        }

        public void Use(Dispatcher uiDispatcher) => dispatcher = uiDispatcher;

        // A new page: nothing read until the tab is shown.
        public void Start()
        {
            build++;
            asked = false;
            days = new TimelineDay[0];
            focus = 0;
            Model.State = TimelineState.Waiting;
            Model.Note = null;
            Model.EndText = null;
            Model.Detail = null;
            Model.InDays = false;
            Model.Days.Clear();
        }

        // The tab is shown: the first time for this page, the days are read off the UI thread.
        public void Show(Func<TimelineRead> read)
        {
            if (asked) return;
            asked = true;
            Model.State = TimelineState.Reading;
            var mine = build;
            var ui = dispatcher;
            Task.Run(read).ContinueWith(t =>
            {
                if (t.IsFaulted) NagiLog.Error("Timeline: reading failed", t.Exception);
                var result = t.IsFaulted ? new TimelineRead(new GameHistory(new TimelineDay[0], null), true, true) : t.Result;
                ui?.BeginInvoke(new Action(() =>
                {
                    if (mine == build) Fill(result);
                }));
            });
            Glide?.Reset();
        }

        public void TabLeft()
        {
            Model.Detail = null;
            if (Model.InDays)
            {
                Model.InDays = false;
                ShowFocus();
            }
        }

        public bool Handle(NagiInput input)
        {
            var press = input.Kind == InputKind.Press;
            var acts = press || input.Kind == InputKind.Repeat;
            if (Model.HasDetail) return HandleDetail(input.Action, press);

            switch (input.Action)
            {
                case NagiAction.MoveDown:
                    if (!Model.InDays)
                    {
                        if (press && Model.Days.Count > 0) Enter();
                        return true;
                    }

                    if (acts) MoveTo(focus + 1);
                    return true;
                case NagiAction.MoveUp:
                    if (!Model.InDays) return false;
                    if (acts)
                    {
                        if (focus == 0) Leave();
                        else MoveTo(focus - 1);
                    }

                    return true;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    if (!Model.InDays) return false;
                    if (acts && FocusedDay != null && FocusedDay.HasRow)
                    {
                        var before = FocusedDay.At;
                        FocusedDay.At += input.Action == NagiAction.MoveRight ? 1 : -1;
                        if (FocusedDay.At != before) FocusMoved?.Invoke();
                    }

                    return true;
                case NagiAction.Confirm:
                    if (!Model.InDays) return false;
                    if (press && FocusedDay?.FocusedCapture is CaptureItem capture)
                        CaptureOpened?.Invoke(FocusedDay.Captures, FocusedDay.Captures.ToList().IndexOf(capture));
                    else if (press && FocusedDay?.Focused != null)
                    {
                        Model.Detail = FocusedDay.Focused;
                        FocusMoved?.Invoke();
                    }

                    return true;
                case NagiAction.GameMenu:
                case NagiAction.Search:
                    return Model.InDays;
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                    if (press && Model.InDays) Leave();
                    return false;
                default:
                    return false;
            }
        }

        // Back from the viewer on the capture it last showed.
        public void FocusCapture(int index)
        {
            var day = FocusedDay;
            if (day == null) return;
            day.At = day.Icons.Count + index;
            TakeFocus();
            FocusMoved?.Invoke();
        }

        public void TakeFocus()
        {
            if (details != null) VisualTree.Named<FrameworkElement>(details, FocusName)?.Focus();
        }

        private bool HandleDetail(NagiAction action, bool press)
        {
            if (!press) return action != NagiAction.QuickMenu;
            if (action == NagiAction.Back || action == NagiAction.Confirm)
            {
                Model.Detail = null;
                FocusMoved?.Invoke();
            }

            return action != NagiAction.QuickMenu;
        }

        private void Fill(TimelineRead read)
        {
            days = read.History.Days;
            var today = now();
            if (!read.HasSessions && !read.HasTrophies && days.Count == 0)
            {
                Model.Note = Words.Say("NagiCoreTextInstallGameActivityForPlaySessionsAndPlayniteAchievementsForAchievementsToSee");
                Model.State = TimelineState.NoAddons;
            }
            else if (days.Count == 0)
            {
                Model.Note = Words.Say("NagiCoreTextNothingHereYetPlayTheGameToStartItsTimeline");
                Model.State = TimelineState.Empty;
            }
            else
            {
                Model.Note = null;
                Model.State = TimelineState.Days;
            }

            Model.EndText = read.History.Added is DateTime added
                ? Words.Say("NagiCoreTextAddedToYourLibrary0", GameTimeline.Title(added, today))
                : null;
            EnsureDays(0);
            NagiLog.Info($"Timeline: {days.Count} days, sessions {(read.HasSessions ? "yes" : "no")}, trophies {(read.HasTrophies ? "yes" : "no")}" +
                         (days.Any(d => d.FirstPlayed) ? ", first played known" : "") + (Model.EndText != null ? ", ends at added" : ""));
            FocusMoved?.Invoke();
        }

        // Days are built a page at a time as the focus nears the last one built, so a long history opens at once.
        private void EnsureDays(int index)
        {
            var target = Math.Min(days.Count, (index / PageSize + 2) * PageSize);
            var today = now();
            while (Model.Days.Count < target)
            {
                var at = Model.Days.Count;
                var day = days[at];
                var view = new TimelineDayView(day, today);
                if (day.GapBelow.HasValue)
                {
                    var older = at + 1 < days.Count ? days[at + 1].Date : day.Date.AddDays(-day.GapBelow.Value);
                    view.GapText = GameTimeline.GapText(day.Date, older);
                }

                Model.Days.Add(view);
            }

            LoadNearIcons();
        }

        private void LoadNearIcons()
        {
            var from = Math.Max(0, focus - IconReach);
            var to = Math.Min(Model.Days.Count - 1, focus + IconReach);
            for (var i = from; i <= to; i++)
            {
                var day = Model.Days[i];
                if (day.IconsRequested || !day.HasRow) continue;
                day.IconsRequested = true;
                if (day.HasIcons) icons.Load(day.Icons.ToList(), dispatcher);
                if (day.HasCaptures && pictures != null) CaptureLoads.Pictures(pictures, day.Captures, dispatcher);
            }
        }

        private void Enter()
        {
            focus = 0;
            Model.InDays = true;
            TakeFocus();
            ShowFocus();
        }

        private void Leave()
        {
            Model.InDays = false;
            ShowFocus();
            Glide?.GlideTo(0);
            LeftDays?.Invoke();
        }

        private void MoveTo(int index)
        {
            if (index < 0 || index >= days.Count) return;
            focus = index;
            EnsureDays(focus);
            ShowFocus();
        }

        private void ShowFocus()
        {
            for (var i = 0; i < Model.Days.Count; i++) Model.Days[i].IsFocused = Model.InDays && i == focus;
            LoadNearIcons();
            BringIntoView();
            FocusMoved?.Invoke();
        }

        private void BringIntoView()
        {
            if (details == null || !Model.InDays) return;
            var index = focus;
            details.Dispatcher.BeginInvoke(new Action(() =>
            {
                var list = VisualTree.Named<ItemsControl>(details, ListName);
                var scroller = VisualTree.Named<ScrollViewer>(details, ScrollName);
                if (list == null || !(scroller?.Content is Visual content) || !(list.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement item)) return;
                var row = VisualTree.Named<FrameworkElement>(item, RowName);
                if (row != null && row.ActualWidth > 0 && index < Model.Days.Count) Model.Days[index].RowWidth = row.ActualWidth;
                var top = item.TransformToAncestor(content).Transform(new Point(0, 0)).Y;
                Glide?.GlideTo(index == 0 ? 0 : top - scroller.ViewportHeight * FocusTop);
            }), DispatcherPriority.Loaded);
        }
    }
}
