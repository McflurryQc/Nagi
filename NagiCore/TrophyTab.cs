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
    public enum TrophyShow { All, Unlocked, Locked }

    public enum TrophyListOrder { Default, NewestUnlocked, RarestFirst }

    public static class TrophyListing
    {
        public static readonly string[] Shows = { "All", "Unlocked", "Locked" };
        public static readonly string[] Orders = { "Default order", "Newest unlocked", "Rarest first" };
        public static readonly string[] GradeNames = { "Bronze", "Silver", "Gold", "Platinum" };

        public static IReadOnlyList<Trophy> Of(IEnumerable<Trophy> trophies, TrophyShow show, TrophyListOrder order)
        {
            var shown = trophies.Where(t => show == TrophyShow.All || t.Unlocked == (show == TrophyShow.Unlocked));
            switch (order)
            {
                case TrophyListOrder.NewestUnlocked:
                    return shown.OrderBy(t => t.Unlocked ? 0 : 1).ThenByDescending(t => t.UnlockedAt ?? DateTime.MinValue).ThenBy(t => t.Order).ToList();
                case TrophyListOrder.RarestFirst:
                    return shown.OrderBy(t => t.Rarity.HasValue ? 0 : 1).ThenBy(t => t.Rarity ?? 0).ThenBy(t => t.Order).ToList();
                default:
                    return shown.OrderBy(t => t.Order).ToList();
            }
        }

        public static string Label(TrophyShow show, TrophyListOrder order) => Words.Say(Shows[(int)show]) + " · " + Words.Say(Orders[(int)order]);

        public static string GradeName(TrophyGrade grade) => Words.Say(GradeNames[(int)grade]);

        // When it was unlocked, else how far along a locked trophy that counts is.
        public static string When(Trophy trophy)
        {
            if (trophy.Unlocked) return trophy.UnlockedAt.HasValue ? TrophyText.Date(trophy.UnlockedAt.Value) : null;
            return trophy.ProgressOf > 0 ? TrophyText.Number(trophy.Progress ?? 0) + " / " + TrophyText.Number(trophy.ProgressOf.Value) : null;
        }

        public static string Key(Trophy trophy) => trophy.Order + "|" + trophy.Name;
    }

    public sealed class TrophyRow : Observable
    {
        private bool revealed;
        private bool isFocused;
        private ImageSource icon;

        public TrophyRow(Trophy trophy, bool revealed)
        {
            Trophy = trophy;
            this.revealed = revealed;
            GradeName = TrophyListing.GradeName(trophy.Grade);
            RarityLine = TrophyGrades.RarityLine(trophy);
            When = TrophyListing.When(trophy);
            Status = When ?? Words.Say("Still locked");
        }

        public Trophy Trophy { get; }
        public TrophyGrade Grade => Trophy.Grade;
        public string GradeName { get; }
        public string RarityLine { get; }
        public string When { get; }

        // The large view's last line: the unlock date, the progress, or "Still locked".
        public string Status { get; }

        public bool Locked => !Trophy.Unlocked;
        public bool Concealed => Trophy.Hidden && !Trophy.Unlocked && !revealed;
        public string Name => Concealed ? Words.Say("Hidden trophy") : Trophy.Name;
        public string Description => Concealed ? null : Trophy.Description;
        public ImageSource Icon { get => icon; set { Set(ref icon, value); Notify(nameof(HasIcon)); } }
        public bool HasIcon => icon != null && !Concealed;
        public bool IsFocused { get => isFocused; set => Set(ref isFocused, value); }

        public void Reveal()
        {
            if (!Concealed) return;
            revealed = true;
            Notify(nameof(Concealed));
            Notify(nameof(Name));
            Notify(nameof(Description));
            Notify(nameof(HasIcon));
        }
    }

    public sealed class TrophyTabModel : Observable
    {
        private bool hasSet;
        private string note;
        private string countText;
        private string shareLine;
        private DoubleCollection ringDash;
        private bool platinum;
        private IReadOnlyList<TrophyGradeCount> grades = new TrophyGradeCount[0];
        private string label;
        private bool choicesOpen;
        private TrophyRow detail;
        private bool inList;

        public bool HasSet { get => hasSet; set => Set(ref hasSet, value); }
        public string Note { get => note; set => Set(ref note, value); }
        public string CountText { get => countText; set => Set(ref countText, value); }
        public string ShareLine { get => shareLine; set => Set(ref shareLine, value); }
        public DoubleCollection RingDash { get => ringDash; set => Set(ref ringDash, value); }
        public bool Platinum { get => platinum; set => Set(ref platinum, value); }
        public IReadOnlyList<TrophyGradeCount> Grades { get => grades; set => Set(ref grades, value); }
        public ObservableCollection<TrophyRow> Rows { get; } = new ObservableCollection<TrophyRow>();
        public string Label { get => label; set => Set(ref label, value); }
        public bool ChoicesOpen { get => choicesOpen; set => Set(ref choicesOpen, value); }

        public IReadOnlyList<TrophyChoice> Choices { get; } = TrophyListing.Shows.Select((s, i) => new TrophyChoice(s, i == 0 ? "Show" : null))
            .Concat(TrophyListing.Orders.Select((o, i) => new TrophyChoice(o, i == 0 ? "Order" : null))).ToList();

        public TrophyRow Detail { get => detail; set { Set(ref detail, value); Notify(nameof(HasDetail)); } }
        public bool HasDetail => detail != null;

        // A trophy row has focus; the rows draw their ring only then.
        public bool InList { get => inList; set => Set(ref inList, value); }
    }

    // The game page's Trophies tab: the game's ring, grades and trophy list. Down from the actions enters the list; A shows
    // a trophy large, Y reveals a hidden one until the tab is left, Start picks what to show and in what order.
    public sealed class TrophyTab
    {
        public const string FocusName = "NagiGamePageTrophiesFocus";
        public const string ListName = "NagiGamePageTrophyList";
        private const int PageSize = 24;
        private const int IconDecodeWidth = 128;
        private const double RowRoom = 8;

        private readonly Dictionary<string, ImageSource> pictures = new Dictionary<string, ImageSource>();
        private readonly HashSet<string> revealed = new HashSet<string>();
        private FrameworkElement details;
        private TrophySet set;
        private IReadOnlyList<Trophy> listed = new Trophy[0];
        private TrophyShow show;
        private TrophyListOrder order;
        private int row;
        private int choice;
        private Trophy wanted;

        public TrophyTabModel Model { get; } = new TrophyTabModel();

        public event Action FocusMoved;

        // Asks the page to put focus back on its actions.
        public event Action LeftList;

        public bool InList => Model.InList;

        public bool Concealed => FocusedRow?.Concealed == true;

        public HintPlace HintPlace =>
            Model.HasDetail ? (Model.Detail.Concealed ? HintPlace.TrophyDetailHidden : HintPlace.TrophyDetail)
            : Model.ChoicesOpen ? HintPlace.TrophiesOrder
            : Model.InList ? (Concealed ? HintPlace.GamePageTrophiesHidden : HintPlace.GamePageTrophies)
            : HintPlace.None;

        private TrophyRow FocusedRow => Model.InList && row < Model.Rows.Count ? Model.Rows[row] : null;

        public void Attach(FrameworkElement detailsView) => details = detailsView;

        // A new page: All in the default order, nothing revealed; trophy, when given, is focused once the data is read.
        public void Start(Trophy focus)
        {
            show = TrophyShow.All;
            order = TrophyListOrder.Default;
            revealed.Clear();
            wanted = focus;
            set = null;
            Model.ChoicesOpen = false;
            Model.Detail = null;
            Model.InList = false;
            Model.HasSet = false;
            Model.Note = null;
            Model.Rows.Clear();
        }

        public void Use(TrophySet trophies)
        {
            set = trophies != null && trophies.Total > 0 ? trophies : null;
            Model.HasSet = set != null;
            Model.Note = set == null ? Words.Say("No trophies for this game") : null;
            if (set != null)
            {
                var count = set.Count;
                Model.CountText = count.Text;
                Model.RingDash = TrophyCount.DashFor(count.Fraction, GamePageModel.RingSize, GamePageModel.RingThickness);
                Model.ShareLine = count.IsComplete ? Words.Say("All unlocked") : Words.Say("{0}% unlocked", set.Share);
                Model.Platinum = set.Platinum;
                Model.Grades = new[] { TrophyGrade.Gold, TrophyGrade.Silver, TrophyGrade.Bronze }.Select(g => new TrophyGradeCount(g, set.Earned(g))).ToList();
            }

            var keep = FocusedRow?.Trophy;
            List(keep);
            if (wanted != null && set != null)
            {
                var at = listed.ToList().FindIndex(t => TrophyListing.Key(t) == TrophyListing.Key(wanted));
                wanted = null;
                if (at >= 0)
                {
                    row = at;
                    EnsureRows(row);
                    Model.InList = true;
                    TakeFocus();
                }
            }

            ShowFocus();
        }

        // Leaving the tab closes what is open over the list and hides revealed trophies again.
        public void TabLeft()
        {
            Model.ChoicesOpen = false;
            Model.Detail = null;
            Model.InList = false;
            if (revealed.Count > 0)
            {
                revealed.Clear();
                List(null);
            }

            ShowFocus();
        }

        public bool Handle(NagiInput input)
        {
            var press = input.Kind == InputKind.Press;
            var acts = press || input.Kind == InputKind.Repeat;
            if (Model.HasDetail) return HandleDetail(input.Action, press);
            if (Model.ChoicesOpen) return HandleChoices(input.Action, press, acts);

            switch (input.Action)
            {
                case NagiAction.SortFilter:
                    if (press && set != null) OpenChoices();
                    return set != null;
                case NagiAction.MoveDown:
                    if (!Model.InList)
                    {
                        if (acts && press && Model.Rows.Count > 0) Enter();
                        return true;
                    }

                    if (acts) MoveTo(row + 1);
                    return true;
                case NagiAction.MoveUp:
                    if (!Model.InList) return false;
                    if (acts)
                    {
                        if (row == 0) Leave();
                        else MoveTo(row - 1);
                    }

                    return true;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                case NagiAction.GameMenu:
                    return Model.InList;
                case NagiAction.Confirm:
                    if (!Model.InList) return false;
                    if (press && FocusedRow != null) Model.Detail = FocusedRow;
                    FocusMoved?.Invoke();
                    return true;
                case NagiAction.Search:
                    if (press) Reveal(FocusedRow);
                    return true;
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                    if (press && Model.InList) Leave();
                    return false;
                default:
                    return false;
            }
        }

        private bool HandleDetail(NagiAction action, bool press)
        {
            if (!press) return action != NagiAction.QuickMenu;
            if (action == NagiAction.Back || action == NagiAction.Confirm)
            {
                Model.Detail = null;
                FocusMoved?.Invoke();
            }
            else if (action == NagiAction.Search) Reveal(Model.Detail);

            return action != NagiAction.QuickMenu;
        }

        private bool HandleChoices(NagiAction action, bool press, bool acts)
        {
            switch (action)
            {
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    if (acts) choice = Math.Max(0, Math.Min(Model.Choices.Count - 1, choice + (action == NagiAction.MoveDown ? 1 : -1)));
                    ShowChoices();
                    return true;
                case NagiAction.Confirm:
                    if (press) Pick(choice);
                    return true;
                case NagiAction.Back:
                case NagiAction.SortFilter:
                    if (press)
                    {
                        Model.ChoicesOpen = false;
                        ShowFocus();
                    }

                    return true;
                case NagiAction.QuickMenu:
                    return false;
                default:
                    return true;
            }
        }

        private void OpenChoices()
        {
            choice = (int)show;
            Model.ChoicesOpen = true;
            ShowFocus();
            ShowChoices();
        }

        private void ShowChoices()
        {
            for (var i = 0; i < Model.Choices.Count; i++)
            {
                Model.Choices[i].IsFocused = i == choice;
                Model.Choices[i].IsCurrent = i < TrophyListing.Shows.Length ? i == (int)show : i - TrophyListing.Shows.Length == (int)order;
            }

            FocusMoved?.Invoke();
        }

        private void Pick(int at)
        {
            if (at < TrophyListing.Shows.Length) show = (TrophyShow)at;
            else order = (TrophyListOrder)(at - TrophyListing.Shows.Length);
            Model.ChoicesOpen = false;
            row = 0;
            List(null);
            if (Model.Rows.Count == 0 && Model.InList) Leave();
            ShowFocus();
            ScrollToTop();
        }

        private void List(Trophy keep)
        {
            listed = set == null ? new Trophy[0] : TrophyListing.Of(set.Trophies, show, order);
            Model.Label = set == null ? null : TrophyListing.Label(show, order);
            Model.Rows.Clear();
            if (keep != null)
            {
                var at = listed.ToList().FindIndex(t => TrophyListing.Key(t) == TrophyListing.Key(keep));
                row = at >= 0 ? at : Math.Min(row, Math.Max(0, listed.Count - 1));
            }

            EnsureRows(Math.Max(row, 0));
        }

        // Rows are built a page at a time as focus nears the end, so a game with a thousand trophies opens at once.
        private void EnsureRows(int index)
        {
            var target = Math.Min(listed.Count, (index / PageSize + 2) * PageSize);
            var added = new List<TrophyRow>();
            while (Model.Rows.Count < target)
            {
                var trophy = listed[Model.Rows.Count];
                var item = new TrophyRow(trophy, revealed.Contains(TrophyListing.Key(trophy)));
                Model.Rows.Add(item);
                added.Add(item);
            }

            LoadIcons(added);
        }

        private void MoveTo(int index)
        {
            if (index < 0 || index >= listed.Count) return;
            row = index;
            EnsureRows(row);
            ShowFocus();
        }

        private void Enter()
        {
            row = Math.Min(row, Model.Rows.Count - 1);
            if (row < 0) return;
            Model.InList = true;
            TakeFocus();
            ShowFocus();
        }

        private void Leave()
        {
            Model.InList = false;
            ShowFocus();
            LeftList?.Invoke();
        }

        private void Reveal(TrophyRow target)
        {
            if (target == null || !target.Concealed) return;
            revealed.Add(TrophyListing.Key(target.Trophy));
            target.Reveal();
            FocusMoved?.Invoke();
        }

        private void TakeFocus() => details?.Dispatcher.BeginInvoke(new Action(() => VisualTree.Named<FrameworkElement>(details, FocusName)?.Focus()),
            DispatcherPriority.Loaded);

        private void ShowFocus()
        {
            for (var i = 0; i < Model.Rows.Count; i++) Model.Rows[i].IsFocused = Model.InList && !Model.ChoicesOpen && i == row;
            BringIntoView();
            FocusMoved?.Invoke();
        }

        private void BringIntoView()
        {
            if (details == null || !Model.InList) return;
            var index = row;
            details.Dispatcher.BeginInvoke(new Action(() =>
            {
                var list = VisualTree.Named<ItemsControl>(details, ListName);
                if (list?.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement item)
                    item.BringIntoView(new Rect(-RowRoom, -RowRoom, item.ActualWidth + 2 * RowRoom, item.ActualHeight + 2 * RowRoom));
            }), DispatcherPriority.Loaded);
        }

        private void ScrollToTop() => details?.Dispatcher.BeginInvoke(new Action(() =>
        {
            var list = VisualTree.Named<ItemsControl>(details, ListName);
            (list?.Parent as ScrollViewer)?.ScrollToTop();
        }), DispatcherPriority.Loaded);

        // Icons are decoded off the UI thread and kept while Playnite runs.
        private void LoadIcons(IList<TrophyRow> rows)
        {
            foreach (var item in rows) item.Icon = item.Trophy.Icon != null && pictures.TryGetValue(item.Trophy.Icon, out var known) ? known : null;
            var paths = rows.Where(r => r.Icon == null && r.Trophy.Icon != null).Select(r => r.Trophy.Icon).Distinct().ToList();
            if (paths.Count == 0 || details == null) return;
            var dispatcher = details.Dispatcher;
            Task.Run(() =>
            {
                foreach (var path in paths)
                {
                    var picture = ArtLoader.Decode(path, IconDecodeWidth);
                    dispatcher.BeginInvoke(new Action(() =>
                    {
                        pictures[path] = picture;
                        foreach (var item in rows.Where(r => r.Trophy.Icon == path)) item.Icon = picture;
                    }));
                }
            }).ContinueWith(t => NagiLog.Error("Trophies: icons failed", t.Exception), TaskContinuationOptions.OnlyOnFaulted);
        }
    }
}
