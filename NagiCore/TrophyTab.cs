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
        public static readonly string[] Shows = { "NagiCoreTextAll", "NagiCoreTextUnlocked", "NagiCoreTextLocked" };
        public static readonly string[] Orders = { "NagiCoreTextDefaultOrder", "NagiCoreTextNewestUnlocked", "NagiCoreTextRarestFirst" };
        public static readonly string[] GradeNames = { "NagiCoreTextBronze", "NagiCoreTextSilver", "NagiCoreTextGold", "NagiCoreTextPlatinum" };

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

        // The theme puts the sort icon before it, as on Library's and Achievements' sort pills.
        public static string Label(TrophyShow show, TrophyListOrder order) =>
            Words.Say(Shows[(int)show]) + " · " + Words.Say(Orders[(int)order]);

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
            Status = When ?? Words.Say("NagiCoreTextStillLocked");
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
        public string Name => Concealed ? Words.Say("NagiCoreTextHiddenAchievement") : Trophy.Name;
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
        private string share;
        private string lastUnlock;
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
        // The same summary as Achievements > game: count and share in the ring, the last unlock under it.
        public string Share { get => share; set => Set(ref share, value); }
        public string LastUnlock { get => lastUnlock; set => Set(ref lastUnlock, value); }
        public DoubleCollection RingDash { get => ringDash; set => Set(ref ringDash, value); }
        public bool Platinum { get => platinum; set => Set(ref platinum, value); }
        public IReadOnlyList<TrophyGradeCount> Grades { get => grades; set => Set(ref grades, value); }
        public ObservableCollection<TrophyRow> Rows { get; } = new ObservableCollection<TrophyRow>();
        public string Label { get => label; set => Set(ref label, value); }
        public bool ChoicesOpen { get => choicesOpen; set => Set(ref choicesOpen, value); }

        public IReadOnlyList<TrophyChoice> Choices { get; } = TrophyListing.Shows.Select((s, i) => new TrophyChoice(s, i == 0 ? "NagiCoreTextShow" : null))
            .Concat(TrophyListing.Orders.Select((o, i) => new TrophyChoice(o, i == 0 ? "NagiCoreTextSortBy" : null))).ToList();

        public TrophyRow Detail { get => detail; set { Set(ref detail, value); Notify(nameof(HasDetail)); } }
        public bool HasDetail => detail != null;

        // A trophy row has focus; the rows draw their ring only then.
        public bool InList { get => inList; set => Set(ref inList, value); }
    }

    public sealed class TrophyTab
    {
        public const string FocusName = "NagiGamePageTrophiesFocus";
        public const string ListName = "NagiGamePageTrophyList";
        private const int PageSize = 24;

        private readonly TrophyPictures icons;
        private readonly HashSet<string> revealed = new HashSet<string>();
        private FrameworkElement details;
        private string listName;
        private TrophySet set;
        private IReadOnlyList<Trophy> listed = new Trophy[0];
        private TrophyShow show;
        private TrophyListOrder order;
        private int row;
        private int choice;
        private Trophy wanted;

        public TrophyTab(TrophyPictures icons = null, bool standalone = false)
        {
            Standalone = standalone;
            this.icons = icons ?? new TrophyPictures();
        }

        public TrophyTabModel Model { get; } = new TrophyTabModel();

        public event Action FocusMoved;

        // Asks the page to put focus back on its actions.
        public event Action LeftList;

        public bool Standalone { get; }

        public bool InList => Model.InList;

        public bool Concealed => FocusedRow?.Concealed == true;

        public HintPlace HintPlace =>
            Model.HasDetail ? (Model.Detail.Concealed ? HintPlace.TrophyDetailHidden : HintPlace.TrophyDetail)
            : Model.ChoicesOpen ? HintPlace.TrophiesOrder
            : Standalone ? (Concealed ? HintPlace.AchievementsPageHidden : HintPlace.AchievementsPage)
            : Model.InList ? (Concealed ? HintPlace.GamePageTrophiesHidden : HintPlace.GamePageTrophies)
            : HintPlace.None;

        private TrophyRow FocusedRow => Model.InList && row < Model.Rows.Count ? Model.Rows[row] : null;

        public void Attach(FrameworkElement view, string itemsName = ListName)
        {
            details = view;
            listName = itemsName;
        }

        public void Start(Trophy focus, TrophyListOrder order)
        {
            show = TrophyShow.All;
            this.order = order;
            revealed.Clear();
            wanted = focus;
            if (Standalone) row = 0;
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
            Model.Note = set == null ? Words.Say("NagiCoreTextNoAchievementsForThisGame") : null;
            if (set != null)
            {
                var count = set.Count;
                Model.CountText = count.Text;
                Model.RingDash = TrophyCount.DashFor(count.Fraction, GamePageModel.RingSize, GamePageModel.RingThickness);
                Model.Share = Words.Say("NagiCoreTextPercent", set.Share);
                Model.LastUnlock = TrophyText.LastUnlock(set.LastUnlock, DateTime.Now) ?? Words.Say("NagiCoreTextNoUnlocksYet");
                Model.Platinum = set.Platinum;
            }

            Model.Grades = set == null ? Array.Empty<TrophyGradeCount>() : TrophyText.Grades(new[] { set })
                .Where(g => g.Grade != TrophyGrade.Platinum).ToArray();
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
                    if (!Standalone) TakeFocus();
                }
            }

            if (Standalone)
            {
                Model.InList = listed.Count > 0;
                if (set == null) Model.ChoicesOpen = false;
                if (Model.HasDetail)
                {
                    var detail = FocusedRow;
                    Model.Detail = detail != null && TrophyListing.Key(detail.Trophy) == TrophyListing.Key(Model.Detail.Trophy)
                        ? detail : null;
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
                        if (row == 0 && !Standalone) Leave();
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
                    if (Standalone) return true;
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
            if (Standalone) Model.InList = Model.Rows.Count > 0;
            else if (Model.Rows.Count == 0 && Model.InList) Leave();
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

            icons.Load(added, details?.Dispatcher);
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
                var list = VisualTree.Named<ItemsControl>(details, listName);
                if (list == null || !Model.InList || index != row || index >= list.Items.Count) return;
                if (list.ItemContainerGenerator.ContainerFromIndex(index) == null)
                    VisualTree.Descendants(list).OfType<VirtualizingStackPanel>().FirstOrDefault()?.BringIndexIntoViewPublic(index);
                if (list.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement item)
                    item.BringIntoView();
            }), DispatcherPriority.Loaded);
        }

        private void ScrollToTop() => details?.Dispatcher.BeginInvoke(new Action(() =>
        {
            var list = VisualTree.Named<ItemsControl>(details, listName);
            if (list != null) VisualTree.Descendants(list).OfType<ScrollViewer>().FirstOrDefault()?.ScrollToTop();
        }), DispatcherPriority.Loaded);
    }
}
