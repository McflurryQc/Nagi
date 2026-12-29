using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Playnite.SDK;

namespace Nagi.Core
{
    public sealed class TrophyGradeCount
    {
        public TrophyGradeCount(TrophyGrade grade, int count)
        {
            Grade = grade;
            Count = count;
            Text = TrophyText.Number(count);
        }

        public TrophyGrade Grade { get; }
        public int Count { get; }
        public string Text { get; }
    }

    // A trophy in the latest unlocks row.
    public sealed class TrophyTile : Observable
    {
        private bool isFocused;
        private ImageSource icon;

        public TrophyTile(TrophySet set, Trophy trophy)
        {
            Game = set;
            Trophy = trophy;
        }

        public TrophySet Game { get; }
        public Trophy Trophy { get; }
        public TrophyGrade Grade => Trophy.Grade;
        public ImageSource Icon { get => icon; set { Set(ref icon, value); Notify(nameof(HasIcon)); } }
        public bool HasIcon => icon != null;
        public bool IsFocused { get => isFocused; set => Set(ref isFocused, value); }
    }

    public sealed class TrophyGameRow : Observable
    {
        private bool isFocused;
        private ImageSource cover;

        public TrophyGameRow(TrophySet set, string coverPath, DateTime now)
        {
            Game = set;
            CoverPath = coverPath;
            Count = set.Count;
            Done = new GridLength(Count.Fraction, GridUnitType.Star);
            Left = new GridLength(1 - Count.Fraction, GridUnitType.Star);
            LastText = set.LastUnlock.HasValue ? TrophyText.Since(set.LastUnlock.Value, now) : Words.Say("NagiCoreTextNoUnlocksYet");
            Grades = TrophyText.Grades(new[] { set });
        }

        public TrophySet Game { get; }
        public Guid GameId => Game.GameId;
        public string Name => Game.Name;
        public string CoverPath { get; }
        public TrophyCount Count { get; }
        public GridLength Done { get; }
        public GridLength Left { get; }
        public string LastText { get; }
        public IReadOnlyList<TrophyGradeCount> Grades { get; }
        public bool Platinum => Game.Platinum;
        public bool IsLast { get; set; }
        public ImageSource Cover { get => cover; set => Set(ref cover, value); }
        public bool IsFocused { get => isFocused; set => Set(ref isFocused, value); }
    }

    public sealed class TrophyChoice : Observable
    {
        private bool isFocused;
        private bool isCurrent;

        public TrophyChoice(string label, string group = null)
        {
            Label = Words.Say(label);
            Group = group == null ? null : Words.Say(group);
        }

        public string Label { get; }

        // Shown above the first choice of a group.
        public string Group { get; }
        public bool HasGroup => Group != null;
        public bool IsFocused { get => isFocused; set => Set(ref isFocused, value); }
        public bool IsCurrent { get => isCurrent; set => Set(ref isCurrent, value); }
    }

    public enum TrophiesFocus { Latest, Games }

    public sealed class AchievementsPageModel : Observable
    {
        private ImageSource art;
        private bool useWallpaper;
        private ImageSource logo;
        private string lastUnlock;
        private string share;
        private bool complete;
        private IReadOnlyList<TrophyGradeCount> grades;

        public AchievementsPageModel(TrophySet game, TrophyTabModel tab)
        {
            GameId = game.GameId;
            Name = game.Name;
            Tab = tab;
        }

        public Guid GameId { get; }
        public string Name { get; }
        public TrophyTabModel Tab { get; }
        public ImageSource Art { get => art; set => Set(ref art, value); }
        public bool UseWallpaper { get => useWallpaper; internal set => Set(ref useWallpaper, value); }
        public ImageSource Logo { get => logo; set => Set(ref logo, value); }
        public string LastUnlock { get => lastUnlock; private set => Set(ref lastUnlock, value); }
        public bool Complete { get => complete; private set => Set(ref complete, value); }
        public string Share { get => share; private set => Set(ref share, value); }
        public IReadOnlyList<TrophyGradeCount> Grades { get => grades; private set => Set(ref grades, value); }

        public void Update(TrophySet set)
        {
            LastUnlock = TrophyText.LastUnlock(set?.LastUnlock, DateTime.Now) ?? Words.Say("NagiCoreTextNoUnlocksYet");
            Complete = set != null && set.Total > 0 && set.Unlocked == set.Total;
            Share = set == null ? null : Words.Say("NagiCoreTextPercent", set.Share);
            Grades = set == null ? new TrophyGradeCount[0] : TrophyText.Grades(new[] { set });
        }
    }

    public sealed class TrophiesModel : Observable
    {
        private AchievementsPageModel page;
        public AchievementsPageModel Page { get => page; set => Set(ref page, value); }

        private string summaryText;
        private IReadOnlyList<TrophyGradeCount> grades = new TrophyGradeCount[0];
        private bool hasTotals;
        private string checkingSuffix;
        private IReadOnlyList<TrophyTile> latest = new TrophyTile[0];
        private string focusName;
        private string focusDetail;
        private IReadOnlyList<TrophyGameRow> games = new TrophyGameRow[0];
        private string sortOrder;
        private string note;
        private bool sortOpen;
        private bool active;

        public string Title => Words.Say("NagiCoreTextAchievements");
        public string SummaryText { get => summaryText; private set => Set(ref summaryText, value); }
        public IReadOnlyList<TrophyGradeCount> Grades { get => grades; set => Set(ref grades, value); }
        public bool HasTotals { get => hasTotals; set => Set(ref hasTotals, value); }
        public string CheckingSuffix { get => checkingSuffix; set => Set(ref checkingSuffix, value); }
        public string LatestTitle => Words.Say("NagiCoreTextLatestUnlocks");
        public IReadOnlyList<TrophyTile> Latest { get => latest; set { Set(ref latest, value); Notify(nameof(HasLatest)); } }
        public bool HasLatest => latest.Count > 0;
        public string FocusName { get => focusName; set => Set(ref focusName, value); }
        public string FocusDetail { get => focusDetail; set => Set(ref focusDetail, value); }
        public string GamesTitle => Words.Say("NagiCoreTextGames");
        public IReadOnlyList<TrophyGameRow> Games { get => games; set { Set(ref games, value); Notify(nameof(HasGames)); } }
        public bool HasGames => games.Count > 0;
        public string SortLabel => Words.Say("NagiCoreTextSort0", SortOrder);
        public string SortOrder
        {
            get => sortOrder;
            set { Set(ref sortOrder, value); Notify(nameof(SortLabel)); }
        }
        public string Note { get => note; set => Set(ref note, value); }
        public bool SortOpen { get => sortOpen; set => Set(ref sortOpen, value); }
        public IReadOnlyList<TrophyChoice> Orders { get; } = TrophyOrders.Labels.Select(l => new TrophyChoice(l)).ToList();
        public bool Active { get => active; set => Set(ref active, value); }

        public void UpdateTotals(int unlocked, int total, int games)
        {
            SummaryText = TrophyText.Number(unlocked) + " / " + TrophyText.Number(total) + " · "
                + Words.Count(games, "NagiCoreText0Game", "NagiCoreText0Games");
        }
    }

    public static class TrophyText
    {
        public static string Number(int value) => value.ToString("N0", Words.Culture);

        public static string Date(DateTime utc) => Dates.Day(utc.ToLocalTime(), DateTime.Now);

        public static string Ago(DateTime utc, DateTime now) => RelativeDate(utc.ToLocalTime(), now) ?? Date(utc);

        public static string LastUnlock(DateTime? utc, DateTime now) =>
            utc.HasValue ? Words.Say("NagiCoreTextLastUnlock0", Since(utc.Value, now)) : null;

        public static string Since(DateTime utc, DateTime now)
        {
            var local = utc.ToLocalTime();
            return RelativeDate(local, now) ?? Dates.Day(local, now);
        }

        private static string RelativeDate(DateTime local, DateTime now)
        {
            var days = (now.Date - local.Date).Days;
            if (days <= 0) return Words.Say("NagiCoreTextToday");
            if (days == 1) return Words.Say("NagiCoreTextYesterday");
            return days < 30 ? Words.Say("NagiCoreText0DaysAgo", days) : null;
        }

        public static string Detail(TrophyTile tile, DateTime now) =>
            tile.Game.Name + (tile.Trophy.UnlockedAt.HasValue ? " · " + Since(tile.Trophy.UnlockedAt.Value, now) : "");

        public static IReadOnlyList<TrophyGradeCount> Grades(IEnumerable<TrophySet> sets)
        {
            var list = sets.ToList();
            return new[]
            {
                new TrophyGradeCount(TrophyGrade.Platinum, list.Count(s => s.Platinum)),
                new TrophyGradeCount(TrophyGrade.Gold, list.Sum(s => s.Earned(TrophyGrade.Gold))),
                new TrophyGradeCount(TrophyGrade.Silver, list.Sum(s => s.Earned(TrophyGrade.Silver))),
                new TrophyGradeCount(TrophyGrade.Bronze, list.Sum(s => s.Earned(TrophyGrade.Bronze))),
            }.Where(grade => grade.Count > 0).ToList();
        }

        public static string Checking(TrophyChecking checking) =>
            checking == null ? null
                : checking.Total > 0 ? Words.Say("NagiCoreTextChecking0Of1", Number(checking.Done), Number(checking.Total))
                : Words.Say("NagiCoreTextChecking");

        // The newest unlocks across every game, newest first.
        public static IReadOnlyList<TrophyTile> LatestOf(IEnumerable<TrophySet> sets, int most) =>
            sets.SelectMany(s => s.Trophies.Where(t => t.Unlocked && t.UnlockedAt.HasValue).Select(t => new TrophyTile(s, t)))
                .OrderByDescending(t => t.Trophy.UnlockedAt.Value).ThenBy(t => t.Game.Name, StringComparer.CurrentCultureIgnoreCase)
                .Take(most).ToList();
    }

    public enum TrophyGameOrder { LastUnlocked, MostComplete, LeastComplete, NameAZ, NameZA, MostTrophies }

    public static class TrophyOrders
    {
        public static readonly string[] Labels = { "NagiCoreTextLastUnlocked", "NagiCoreTextMostComplete", "NagiCoreTextLeastComplete", "NagiCoreTextNameAZ", "NagiCoreTextNameZA", "NagiCoreTextMostAchievements" };

        public static IReadOnlyList<TrophySet> Sort(IEnumerable<TrophySet> sets, TrophyGameOrder order)
        {
            var byName = StringComparer.CurrentCultureIgnoreCase;
            switch (order)
            {
                case TrophyGameOrder.MostComplete:
                    return sets.OrderByDescending(s => s.Count.Fraction).ThenBy(s => s.Name, byName).ToList();
                case TrophyGameOrder.LeastComplete:
                    return sets.OrderBy(s => s.Count.Fraction).ThenBy(s => s.Name, byName).ToList();
                case TrophyGameOrder.NameAZ:
                    return sets.OrderBy(s => s.Name, byName).ToList();
                case TrophyGameOrder.NameZA:
                    return sets.OrderByDescending(s => s.Name, byName).ToList();
                case TrophyGameOrder.MostTrophies:
                    return sets.OrderByDescending(s => s.Total).ThenBy(s => s.Name, byName).ToList();
                default:
                    return sets.OrderBy(s => s.LastUnlock.HasValue ? 0 : 1).ThenByDescending(s => s.LastUnlock ?? DateTime.MinValue)
                        .ThenBy(s => s.Name, byName).ToList();
            }
        }
    }

    // The Trophies section (NagiTrophiesHost, shown through NagiLive.TrophiesVisibility): the totals, the latest unlocks and
    // every game with trophies. A opens its achievements page; Start orders the games. Focus is drawn from
    // the model; the host's NagiTrophiesFocus holds keyboard focus.
    public sealed class TrophiesScreen
    {
        public const string HostName = "NagiTrophiesHost";
        public const string FocusName = "NagiTrophiesFocus";
        public const string GamesName = "NagiTrophiesGames";
        public const int LatestMost = 12;
        private const int IconDecodeWidth = 128;
        private const int CoverDecodeWidth = 160;
        private const double RowRoom = 8;

        // Kept until Playnite closes.
        private static TrophyGameOrder order;

        private readonly IPlayniteAPI api;
        private readonly LiveState live;
        private readonly TrophyStore store;
        private readonly Func<NagiSettings> settings;
        private readonly TrophyTab pageTab = new TrophyTab(standalone: true);
        private readonly TrophiesModel model = new TrophiesModel();
        private readonly Dictionary<string, ImageSource> pictures = new Dictionary<string, ImageSource>();
        private ContentControl host;
        private FrameworkElement focusElement;
        private TrophiesFocus focus = TrophiesFocus.Latest;
        private int latestIndex;
        private int gameIndex;
        private int orderIndex;
        private Guid rememberedGame;
        private IReadOnlyList<TrophySet> shownSets;
        private bool awaitingRefresh;

        public TrophiesScreen(IPlayniteAPI api, LiveState live, TrophyStore store, Func<NagiSettings> settings = null)
        {
            this.api = api;
            this.live = live;
            this.store = store;
            this.settings = settings;
            pageTab.FocusMoved += () => FocusMoved?.Invoke();
            live.TrophiesVisibility = Visibility.Collapsed;
            store.Changed += () =>
            {
                if (IsShown)
                {
                    if (!awaitingRefresh) Refresh();
                }
                else if (preloadAwaitingRead && store.HasRead)
                {
                    preloadAwaitingRead = false;
                    Refresh();
                }
            };
        }

        public AchievementsPageModel Page => model.Page;

        public event Action<Guid, Trophy> GameRequested;

        public event Action FocusMoved;
        public event Action PageClosed;

        private bool preloadAwaitingRead;

        public bool IsShown { get; private set; }
        internal bool CanOpenGame => host != null && store.Availability == TrophyAvailability.Ready;

        // Holding View sorts the games; a tap still goes Home.
        internal bool CanHoldView => Page == null && !model.SortOpen && model.HasGames;

        internal bool SortOpen => model.SortOpen;

        public bool AtTop => !model.SortOpen && (focus == TrophiesFocus.Latest || !model.HasLatest && gameIndex == 0 || !model.HasGames);

        public HintPlace HintPlace => Page != null ? pageTab.HintPlace : model.SortOpen ? HintPlace.TrophiesOrder : model.HasGames ? HintPlace.Trophies : HintPlace.TrophiesEmpty;

        public void Attach(Window window)
        {
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null)
            {
                NagiLog.Info($"Trophies: the theme has no {HostName}");
                return;
            }

            host.Content = model;
            pageTab.Attach(host, "NagiAchievementsPageList");
        }

        private void FindFocusElement()
        {
            var found = host == null ? null : VisualTree.Named<FrameworkElement>(host, FocusName);
            if (found == null || found == focusElement) return;
            focusElement = found;
            focusElement.IsKeyboardFocusWithinChanged += (s, e) => model.Active = focusElement.IsKeyboardFocusWithin;
        }

        public void Show(bool shown)
        {
            IsShown = shown;
            awaitingRefresh = shown;
            if (shown) preloadAwaitingRead = false;
            live.TrophiesVisibility = shown ? Visibility.Visible : Visibility.Collapsed;
            if (!shown)
            {
                model.SortOpen = false;
                if (Page != null) ClosePage();
            }
        }

        // Prewarm can come before Playnite Achievements has been read, so that first read fills the rows too.
        internal void Preload()
        {
            if (IsShown) return;
            Refresh();
            preloadAwaitingRead = !store.HasRead;
        }

        public void RefreshAfterSwitch()
        {
            awaitingRefresh = false;
            Refresh();
            store.RefreshIfOld();
        }

        // Coming from another section the template may not be applied yet, so the focus waits for it.
        public void Focus()
        {
            FindFocusElement();
            if (focusElement == null)
            {
                host?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!IsShown) return;
                    FindFocusElement();
                    if (focusElement != null) Focus();
                }), DispatcherPriority.Loaded);
                return;
            }

            focusElement.Focus();
            Keyboard.Focus(focusElement);
            ShowFocus();
        }

        public bool Handle(NagiInput input)
        {
            var press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            if (Page != null)
            {
                if (pageTab.Model.HasDetail || pageTab.Model.ChoicesOpen) return pageTab.Handle(input);
                switch (input.Action)
                {
                    case NagiAction.Back:
                        if (press)
                        {
                            ClosePage();
                            PageClosed?.Invoke();
                        }
                        break;
                    case NagiAction.GameMenu:
                        if (press) GameRequested?.Invoke(Page.GameId, null);
                        break;
                    default:
                        pageTab.Handle(input);
                        break;
                }
                return true;
            }
            if (model.SortOpen) HandleOrder(input.Action, press);
            else HandleSection(input.Action, press);
            return true;
        }

        private void HandleSection(NagiAction action, bool press)
        {
            switch (action)
            {
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    Move(action);
                    break;
                case NagiAction.Confirm:
                    if (!press) break;
                    if (focus == TrophiesFocus.Latest && latestIndex < model.Latest.Count)
                        OpenPage(model.Latest[latestIndex].Game, model.Latest[latestIndex].Trophy);
                    else if (focus == TrophiesFocus.Games && gameIndex < model.Games.Count)
                        OpenPage(model.Games[gameIndex].Game, null);
                    break;
                case NagiAction.SortFilter:
                    if (!press || !model.HasGames) break;
                    orderIndex = (int)order;
                    model.SortOpen = true;
                    ShowFocus();
                    break;
            }
        }

        internal bool OpenGame(Guid gameId)
        {
            var game = api.Database.Games.Get(gameId);
            if (game == null) return false;

            var cached = store.All.FirstOrDefault(set => set.GameId == gameId);
            OpenPage(cached ?? new TrophySet(game.Id, game.Name, Array.Empty<Trophy>()), null, rememberGame: false);
            if (cached == null) Task.Run(() => store.For(gameId));
            Focus();
            return true;
        }

        private void OpenPage(TrophySet set, Trophy focusRow, bool rememberGame = true)
        {
            if (rememberGame && focus == TrophiesFocus.Games) rememberedGame = set.GameId;
            var game = api?.Database.Games.Get(set.GameId);
            var background = string.IsNullOrEmpty(game?.BackgroundImage) ? null : api.Database.GetFullFilePath(game.BackgroundImage);
            var page = new AchievementsPageModel(set, pageTab.Model) { UseWallpaper = background == null || host == null };
            model.Page = page;
            live.BackLabel = Words.Say("NagiCoreTextAchievements");
            pageTab.Start(focusRow, settings?.Invoke().AchievementsOrder ?? TrophyListOrder.Default);
            UpdatePage(set);

            if (game == null || host == null) return;
            var logo = HomeGame.LogoPathFor(api, game);
            var dispatcher = host.Dispatcher;
            Task.Run(() =>
            {
                var art = ArtLoader.Decode(background, 1440);
                var mark = ArtLoader.DecodeLogo(logo);
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (Page != page) return;
                    page.Art = art;
                    page.UseWallpaper = art == null;
                    page.Logo = mark;
                }));
            }).ContinueWith(t => NagiLog.Error("Achievements: page art failed", t.Exception), TaskContinuationOptions.OnlyOnFaulted);
        }

        private void UpdatePage(TrophySet set)
        {
            if (Page == null) return;
            Page.Update(set);
            pageTab.Use(set);
        }

        private void ClosePage()
        {
            model.Page = null;
            live.BackLabel = null;
            pageTab.Start(null, TrophyListOrder.Default);
            ShowFocus();
        }

        private void Move(NagiAction action)
        {
            if (focus == TrophiesFocus.Latest)
            {
                if (action == NagiAction.MoveLeft) latestIndex = Math.Max(0, latestIndex - 1);
                else if (action == NagiAction.MoveRight && model.HasLatest) latestIndex = Math.Min(model.Latest.Count - 1, latestIndex + 1);
                else if (action == NagiAction.MoveDown && model.HasGames) focus = TrophiesFocus.Games;
                else return;
            }
            else
            {
                if (action == NagiAction.MoveDown && model.HasGames) gameIndex = Math.Min(model.Games.Count - 1, gameIndex + 1);
                else if (action == NagiAction.MoveUp && gameIndex > 0) gameIndex--;
                else if (action == NagiAction.MoveUp && model.HasLatest) focus = TrophiesFocus.Latest;
                else return;
            }

            if (focus == TrophiesFocus.Games && gameIndex < model.Games.Count) rememberedGame = model.Games[gameIndex].GameId;
            ShowFocus();
        }

        private void HandleOrder(NagiAction action, bool press)
        {
            switch (action)
            {
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    orderIndex = Math.Max(0, Math.Min(model.Orders.Count - 1, orderIndex + (action == NagiAction.MoveDown ? 1 : -1)));
                    ShowFocus();
                    break;
                case NagiAction.Confirm:
                    if (!press) break;
                    order = (TrophyGameOrder)orderIndex;
                    model.SortOpen = false;
                    shownSets = null;
                    gameIndex = 0;
                    focus = TrophiesFocus.Games;
                    rememberedGame = Guid.Empty;
                    Refresh();
                    if (model.HasGames) rememberedGame = model.Games[0].GameId;
                    ShowFocus();
                    break;
                case NagiAction.Back:
                case NagiAction.SortFilter:
                    if (!press) break;
                    model.SortOpen = false;
                    ShowFocus();
                    break;
            }
        }

        private void Refresh()
        {
            model.CheckingSuffix = TrophyText.Checking(store.Checking);

            var availability = store.Availability;
            if (availability != TrophyAvailability.Ready)
            {
                UpdatePage(null);
                Clear(availability == TrophyAvailability.Missing
                    ? Words.Say("NagiCoreTextAchievementsComeFromThePlayniteAchievementsAddOnInstallItFromPlaynites")
                    : Words.Say("NagiCoreTextThisVersionOfPlayniteAchievementsIsntSupportedYet"));
                return;
            }

            if (!store.HasRead)
            {
                if (Page != null) UpdatePage(store.All.FirstOrDefault(set => set.GameId == Page.GameId));
                Clear(Words.Say("NagiCoreTextReadingAchievements"));
                return;
            }

            var sets = store.All;
            if (sets.Count == 0)
            {
                UpdatePage(null);
                Clear(Words.Say("NagiCoreTextAchievementsEmptyNote"));
                return;
            }

            model.Note = null;
            if (ReferenceEquals(sets, shownSets)) return;
            shownSets = sets;
            if (Page != null) UpdatePage(sets.FirstOrDefault(s => s.GameId == Page.GameId));
            Build(sets);
        }

        private void Clear(string note)
        {
            shownSets = null;
            model.Note = note;
            model.HasTotals = false;
            model.Latest = new TrophyTile[0];
            model.Games = new TrophyGameRow[0];
            ShowFocus();
        }

        private void Build(IReadOnlyList<TrophySet> sets)
        {
            var now = DateTime.Now;
            model.UpdateTotals(sets.Sum(s => s.Unlocked), sets.Sum(s => s.Total), sets.Count);
            model.Grades = TrophyText.Grades(sets);
            model.HasTotals = true;

            var latestKey = latestIndex < model.Latest.Count ? Key(model.Latest[latestIndex]) : null;
            model.Latest = TrophyText.LatestOf(sets, LatestMost);
            var keptLatest = model.Latest.Select((t, i) => new { t, i }).FirstOrDefault(x => Key(x.t) == latestKey);
            latestIndex = keptLatest != null ? keptLatest.i : Math.Min(latestIndex, Math.Max(0, model.Latest.Count - 1));

            var games = TrophyOrders.Sort(sets, order).Select(s => new TrophyGameRow(s, CoverOf(s.GameId), now)).ToList();
            games[games.Count - 1].IsLast = true;
            model.Games = games;
            var kept = model.Games.Select((g, i) => new { g, i }).FirstOrDefault(x => x.g.GameId == rememberedGame);
            gameIndex = kept != null ? kept.i : Math.Min(gameIndex, Math.Max(0, model.Games.Count - 1));
            if (focus == TrophiesFocus.Latest && !model.HasLatest) focus = TrophiesFocus.Games;
            model.SortOrder = Words.Say(TrophyOrders.Labels[(int)order]);
            LoadPictures();
            ShowFocus();
        }

        private static string Key(TrophyTile tile) => tile.Game.GameId + "|" + tile.Trophy.Order + "|" + tile.Trophy.Name;

        private string CoverOf(Guid gameId)
        {
            var game = api?.Database.Games.Get(gameId);
            return string.IsNullOrEmpty(game?.CoverImage) ? null : api.Database.GetFullFilePath(game.CoverImage);
        }

        // Icons and covers are decoded off the UI thread and kept while Playnite runs.
        private void LoadPictures()
        {
            var tiles = model.Latest.ToList();
            var rows = model.Games.ToList();
            foreach (var tile in tiles) tile.Icon = Known(tile.Trophy.Icon);
            foreach (var row in rows) row.Cover = Known(row.CoverPath);
            var wanted = tiles.Where(t => t.Icon == null && t.Trophy.Icon != null).Select(t => Tuple.Create(t.Trophy.Icon, IconDecodeWidth))
                .Concat(rows.Where(r => r.Cover == null && r.CoverPath != null).Select(r => Tuple.Create(r.CoverPath, CoverDecodeWidth)))
                .Where(w => !pictures.ContainsKey(w.Item1)).ToList();
            if (wanted.Count == 0) return;
            var dispatcher = host?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            Task.Run(() =>
            {
                foreach (var want in wanted)
                {
                    var picture = ArtLoader.Decode(want.Item1, want.Item2);
                    dispatcher.BeginInvoke(new Action(() =>
                    {
                        pictures[want.Item1] = picture;
                        foreach (var tile in tiles.Where(t => t.Trophy.Icon == want.Item1)) tile.Icon = picture;
                        foreach (var row in rows.Where(r => r.CoverPath == want.Item1)) row.Cover = picture;
                    }));
                }
            }).ContinueWith(t => NagiLog.Error("Trophies: pictures failed", t.Exception), TaskContinuationOptions.OnlyOnFaulted);
        }

        private ImageSource Known(string path) => path != null && pictures.TryGetValue(path, out var picture) ? picture : null;

        private void ShowFocus()
        {
            for (var i = 0; i < model.Latest.Count; i++) model.Latest[i].IsFocused = !model.SortOpen && focus == TrophiesFocus.Latest && i == latestIndex;
            for (var i = 0; i < model.Games.Count; i++) model.Games[i].IsFocused = !model.SortOpen && focus == TrophiesFocus.Games && i == gameIndex;
            for (var i = 0; i < model.Orders.Count; i++)
            {
                model.Orders[i].IsFocused = i == orderIndex;
                model.Orders[i].IsCurrent = i == (int)order;
            }

            var tile = focus == TrophiesFocus.Latest && !model.SortOpen ? model.Latest.ElementAtOrDefault(latestIndex) : null;
            model.FocusName = tile?.Trophy.Name;
            model.FocusDetail = tile == null ? null : TrophyText.Detail(tile, DateTime.Now);
            BringIntoView();
            FocusMoved?.Invoke();
        }

        private void BringIntoView()
        {
            if (host == null || Page != null || focus != TrophiesFocus.Games || gameIndex >= model.Games.Count) return;
            var index = gameIndex;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!IsShown) return;
                var list = VisualTree.Named<ItemsControl>(host, GamesName);
                if (list == null) return;
                if (!(list.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement row))
                {
                    ScrollNear(list, index);
                    row = list.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
                }

                row?.BringIntoView(new Rect(-RowRoom, -RowRoom, row.ActualWidth + 2 * RowRoom, row.ActualHeight + 2 * RowRoom));
            }), DispatcherPriority.Loaded);
        }

        // The list is virtualized: a row far from the screen has no element until the list scrolls near it.
        private static void ScrollNear(ItemsControl list, int index)
        {
            var scroll = VisualTree.Descendants(list).OfType<ScrollViewer>().FirstOrDefault();
            if (scroll == null || list.Items.Count == 0) return;
            var stride = scroll.ExtentHeight / list.Items.Count;
            scroll.ScrollToVerticalOffset(Math.Max(0, index * stride - scroll.ViewportHeight / 2));
            list.UpdateLayout();
        }
    }
}
