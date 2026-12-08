using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed class BeatMark
    {
        public BeatMark(double at)
        {
            Before = new GridLength(at, GridUnitType.Star);
            After = new GridLength(1 - at, GridUnitType.Star);
        }

        public GridLength Before { get; }
        public GridLength After { get; }
    }

    public sealed class PageTabItem : Observable
    {
        private bool isCurrent;

        public PageTabItem(GamePageTab tab, Action<GamePageTab> pick)
        {
            Tab = tab;
            Label = Words.Say(tab.ToString());
            Pick = new ActionCommand(() => pick(tab));
        }

        public GamePageTab Tab { get; }
        public string Label { get; }
        public ICommand Pick { get; }

        public bool IsCurrent
        {
            get => isCurrent;
            set => Set(ref isCurrent, value);
        }
    }

    // What the theme's NagiGamePage layer binds to.
    public sealed class GamePageModel : Observable
    {
        public const double RingSize = 112;
        public const double RingThickness = 10;

        private BeatCard beat;
        private GamePageTab tab;
        private TrophyRow largeTrophy;

        public GamePageModel(HomeGame info, string backLabel, IList<GameFact> facts, IList<GameFact> allFacts, bool hasDescription,
            Action<GamePageTab> pickTab, TrophyTabModel trophies = null, IReadOnlyList<GamePageTab> tabs = null, TimelineTabModel timeline = null)
        {
            Info = info;
            Trophies = trophies ?? new TrophyTabModel();
            Timeline = timeline ?? new TimelineTabModel();
            TabOrder = tabs ?? PageTabs.For(false);
            BackLabel = backLabel;
            InstallText = Core.InstallText.For(info.Game.IsInstalled, info.Game.InstallSize);
            Facts = facts;
            AllFacts = allFacts;
            HasDescription = hasDescription;
            Tabs = TabOrder.Select(t => new PageTabItem(t, pickTab)).ToList();
            Tabs[0].IsCurrent = true;
            info.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(HomeGame.FriendRows)) Notify(nameof(HasCards));
                if (e.PropertyName != nameof(HomeGame.Trophies)) return;
                Notify(nameof(TrophyRingDash));
                Notify(nameof(TrophyLine));
                Notify(nameof(HasCards));
            };
        }

        public HomeGame Info { get; }
        public string BackLabel { get; }
        public string InstallText { get; }
        public IList<GameFact> Facts { get; }
        public IList<GameFact> AllFacts { get; }
        public bool HasFacts => Facts.Count > 0;
        public bool HasDescription { get; }
        public IList<PageTabItem> Tabs { get; }
        public TrophyTabModel Trophies { get; }
        public TimelineTabModel Timeline { get; }
        public IReadOnlyList<GamePageTab> TabOrder { get; }

        // One trophy large over the page, from the Trophies or the Timeline tab.
        public TrophyRow LargeTrophy { get => largeTrophy; set => Set(ref largeTrophy, value); }

        public BeatCard Beat
        {
            get => beat;
            set
            {
                Set(ref beat, value);
                Notify(nameof(BeatMarks));
                Notify(nameof(HasCards));
            }
        }

        public IList<BeatMark> BeatMarks => beat?.Marks.Select(m => new BeatMark(m)).ToList() ?? new List<BeatMark>();

        public DoubleCollection TrophyRingDash => Info.Trophies == null ? null : TrophyCount.DashFor(Info.Trophies.Fraction, RingSize, RingThickness);

        public string TrophyLine
        {
            get
            {
                var trophies = Info.Trophies;
                if (trophies == null) return null;
                return trophies.IsComplete ? Words.Say("All unlocked") : Words.Say("{0}% unlocked", Math.Floor(trophies.Fraction * 100));
            }
        }

        public bool HasCards => beat != null || HasFacts || Info.Trophies != null || Info.HasFriendRows;

        public GamePageTab Tab
        {
            get => tab;
            set
            {
                Set(ref tab, value);
                foreach (var item in Tabs) item.IsCurrent = item.Tab == value;
                Notify(nameof(IsAbout));
                Notify(nameof(IsTrophies));
                Notify(nameof(IsTimeline));
            }
        }

        public bool IsAbout => tab == GamePageTab.About;
        public bool IsTrophies => tab == GamePageTab.Trophies;
        public bool IsTimeline => tab == GamePageTab.Timeline;
    }

    // Nagi's game page: Playnite's details view (PART_ElemGameDetails) with the theme's NagiGamePage layer, which Nagi Core
    // fills when the view opens. Playnite keeps opening it, closing it on B and filling its own parts (art, description).
    public sealed class GamePage
    {
        public const string DetailsName = "PART_ElemGameDetails";
        public const string PageName = "NagiGamePage";
        public const string ScrollName = "PART_ScrollHtmlDescription";
        private static readonly string[] ActionNames = { "NagiGamePageMain", "NagiGamePageGameMenu" };
        private const int LogoDecodeWidth = 800;

        // About's facts column in the theme; the description stops short of it.
        private const double AboutFactsWidth = 560;

        private readonly IPlayniteAPI api;
        private readonly ResourceDictionary resources;
        private readonly LiveState live;
        private readonly MotionPublisher motion;
        private readonly TextEntrance entrance;
        private readonly RunningGames running;
        private readonly Func<NagiSettings> settings;
        private Window window;
        private PlayniteMain playnite;
        private AddonData addons;
        private Func<string> backLabel;
        private FrameworkElement details;
        private GamePageModel model;
        private int actionIndex;
        private ScrollGlide glide;
        private DispatcherTimer countRefresh;
        private GamePageTab nextTab = GamePageTab.Overview;
        private Trophy nextTrophy;
        private readonly TrophyTab trophyTab;
        private readonly TimelineTab timelineTab;

        public GamePage(IPlayniteAPI api, ResourceDictionary resources, LiveState live, MotionPublisher motion, RunningGames running, Func<NagiSettings> settings)
        {
            this.api = api;
            this.resources = resources;
            this.live = live;
            this.motion = motion;
            this.running = running;
            this.settings = settings;
            entrance = new TextEntrance(motion);
            var icons = new TrophyPictures();
            trophyTab = new TrophyTab(icons);
            timelineTab = new TimelineTab(icons);
            timelineTab.FocusMoved += () => FocusMoved?.Invoke();
            timelineTab.LeftDays += () => FocusAction(actionIndex);
            trophyTab.Model.PropertyChanged += (s, e) => ShowLargeTrophy(e.PropertyName);
            timelineTab.Model.PropertyChanged += (s, e) => ShowLargeTrophy(e.PropertyName);
            trophyTab.FocusMoved += () => FocusMoved?.Invoke();
            trophyTab.LeftList += () => FocusAction(actionIndex);
        }

        public event Action FocusMoved;

        public bool IsOpen => details != null && details.IsVisible && model != null;

        public HintPlace HintPlace =>
            model?.Tab == GamePageTab.About ? HintPlace.GamePageAbout
            : model?.Tab == GamePageTab.Trophies && trophyTab.HintPlace != HintPlace.None ? trophyTab.HintPlace
            : model?.Tab == GamePageTab.Timeline && timelineTab.HintPlace != HintPlace.None ? timelineTab.HintPlace
            : HintPlace.GamePage;

        public string ActionLabel => actionIndex == 0 ? model?.Info.MainAction : HintSets.GameSettings;

        public bool Attach(Window mainWindow, PlayniteMain playniteMain, AddonData addonData, Func<string> back)
        {
            window = mainWindow;
            playnite = playniteMain;
            addons = addonData;
            backLabel = back;
            details = VisualTree.Named<FrameworkElement>(window, DetailsName);
            if (details == null || playnite == null)
            {
                NagiLog.Info("Game page: the theme has no " + DetailsName + "; details stay Playnite's");
                return false;
            }

            live.GamePageVisibility = Visibility.Visible;
            live.GamePagePlayniteVisibility = Visibility.Collapsed;
            ResourceWriter.Set(resources, "NagiGamePageDescriptionMargin", new Thickness(72, 0, 72 + AboutFactsWidth + 40, 0));
            details.IsVisibleChanged += (s, e) =>
            {
                if ((bool)e.NewValue) details.Dispatcher.BeginInvoke(new Action(Opened), DispatcherPriority.Loaded);
                else Closed();
            };
            details.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnClicked));
            trophyTab.Attach(details);
            timelineTab.Attach(details, motion);
            api.Database.Games.ItemUpdated += (s, e) =>
            {
                var shown = model?.Info.Game.Id;
                if (shown == null || e.UpdatedItems?.Any(u => u.NewData?.Id == shown) != true) return;
                details.Dispatcher.BeginInvoke(new Action(() => Rebuild(shown.Value)), DispatcherPriority.Background);
            };
            return true;
        }

        private bool InFront => IsOpen && window.IsActive && !playnite.GameStatusOpen;

        public bool Owns(PadButton button) => InFront && button != PadButton.B && button != PadButton.Guide;

        // The page takes every button but B (Playnite closes the view, unless a trophy or the show list is open over it) and
        // Guide (the Quick menu opens over the page).
        public bool Handle(NagiInput input)
        {
            if (!InFront) return false;
            var press = input.Kind == InputKind.Press;
            var acts = press || input.Kind == InputKind.Repeat;
            if (model.Tab == GamePageTab.Trophies && trophyTab.Handle(input)) return true;
            if (model.Tab == GamePageTab.Timeline && timelineTab.Handle(input)) return true;
            switch (input.Action)
            {
                case NagiAction.Back:
                case NagiAction.QuickMenu:
                    return false;
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                    if (press) ShowTab(PageTabs.Step(model.TabOrder, model.Tab, input.Action == NagiAction.NextTab ? 1 : -1));
                    break;
                case NagiAction.GameMenu:
                    if (press) Activate(1);
                    break;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    if (acts) FocusAction(actionIndex + (input.Action == NagiAction.MoveRight ? 1 : -1));
                    break;
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    if (acts && model.Tab == GamePageTab.About) glide?.Step(input.Action == NagiAction.MoveDown ? 1 : -1);
                    break;
                case NagiAction.Confirm:
                    if (press) Activate(actionIndex);
                    break;
            }

            return true;
        }

        public void Focus() => details?.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (model?.Tab == GamePageTab.Trophies && trophyTab.InList) VisualTree.Named<FrameworkElement>(details, TrophyTab.FocusName)?.Focus();
            else if (model?.Tab == GamePageTab.Timeline && timelineTab.InDays) timelineTab.TakeFocus();
            else FocusAction(actionIndex);
        }), DispatcherPriority.ContextIdle);

        public void RefreshAction()
        {
            if (model == null) return;
            model.Info.RefreshAction();
            FocusMoved?.Invoke();
        }

        private void Opened()
        {
            if (!details.IsVisible || !(playnite.SelectedGameId is Guid id)) return;
            trophyTab.Start(nextTrophy);
            timelineTab.Start();
            var built = Build(id);
            nextTab = GamePageTab.Overview;
            nextTrophy = null;
            if (!built) return;
            actionIndex = 0;
            details.Opacity = 0;
            var fade = motion.Paced(new DoubleAnimation(0, 1, motion.Profile.Move) { EasingFunction = motion.MoveEase });
            details.BeginAnimation(UIElement.OpacityProperty, fade);
            var page = VisualTree.Named<FrameworkElement>(details, PageName);
            if (page != null) entrance.Play(page);
            FocusAction(0);
        }

        // The tab the page opens on next, and the trophy focused there; Overview otherwise.
        public void OpenNextOn(GamePageTab tab, Trophy trophy)
        {
            nextTab = tab;
            nextTrophy = trophy;
        }

        public PlayerCounts Counts { get; set; }

        public FriendsOnGames Friends { get; set; }

        public IEnumerable<HomeGame> ShownGames => model == null ? Enumerable.Empty<HomeGame>() : new[] { model.Info };

        private void Closed()
        {
            glide?.Stop();
            glide = null;
            model = null;
            countRefresh?.Stop();
            Counts?.Leave(PlayerCounts.Page);
        }

        private bool Build(Guid id)
        {
            var game = api.Database.Games.Get(id);
            var page = VisualTree.Named<FrameworkElement>(details, PageName);
            if (game == null || page == null)
            {
                NagiLog.Info(page == null ? "Game page: the details view has no " + PageName : "Game page: no game " + id);
                return false;
            }

            var tabs = PageTabs.For(settings().Timeline);
            var tab = model?.Tab ?? nextTab;
            if (!tabs.Contains(tab)) tab = GamePageTab.Overview;
            var info = new HomeGame(game, key => details.TryFindResource(key) as Geometry) { LogoPath = HomeGame.LogoPathFor(api, game) };
            info.RefreshMeta(DateTime.Now);
            info.RefreshAction();
            info.LogoTried = true;
            info.Logo = ArtLoader.Decode(info.LogoPath, LogoDecodeWidth);
            var source = GameFactSource.From(game);
            model = new GamePageModel(info, backLabel(), GameFacts.Card(source), GameFacts.About(source),
                !string.IsNullOrWhiteSpace(game.Description), ShowTab, trophyTab.Model, tabs, timelineTab.Model) { Tab = tab };
            ShowLargeTrophy(nameof(TrophyTabModel.Detail));
            if (tab == GamePageTab.Timeline) ShowTimeline();
            page.DataContext = model;
            var scroller = VisualTree.Named<ScrollViewer>(details, ScrollName);
            if (glide == null && scroller != null) glide = new ScrollGlide(scroller, motion);
            ReadAddons(model);
            Friends?.Apply(info);
            Counts?.Show(PlayerCounts.Page, info);
            if (countRefresh == null)
            {
                countRefresh = new DispatcherTimer(DispatcherPriority.Background, details.Dispatcher) { Interval = TimeSpan.FromSeconds(60) };
                countRefresh.Tick += (s, e) => Counts?.Refresh(PlayerCounts.Page);
            }

            countRefresh.Stop();
            countRefresh.Start();
            NagiLog.Info($"Game page: {game.Name}, {model.InstallText}, from {model.BackLabel}, facts {model.Facts.Count}, about {model.AllFacts.Count}");
            return true;
        }

        // A metadata download or an install changes the game while its page is open.
        private void Rebuild(Guid id)
        {
            if (!IsOpen || model.Info.Game.Id != id) return;
            Build(id);
            FocusMoved?.Invoke();
        }

        private void ReadAddons(GamePageModel shown)
        {
            var achievements = addons?.Achievements;
            var hltb = addons?.Hltb;
            if (achievements == null && hltb == null)
            {
                NagiLog.Info("Game page: no HowLongToBeat or Playnite Achievements data");
                trophyTab.Use(null);
                return;
            }

            var game = shown.Info.Game;
            Task.Run(() =>
            {
                var set = achievements?.For(game.Id);
                var trophies = set?.Count;
                var times = hltb?.Read(game.Id);
                details.Dispatcher.BeginInvoke(new Action(() =>
                {
                    shown.Info.Trophies = trophies;
                    if (shown == model) trophyTab.Use(set);
                    shown.Beat = BeatCard.For(times, settings().HltbTimes, game.Playtime);
                    NagiLog.Info($"Game page: {game.Name} cards: times {(shown.Beat != null ? "yes" : "no")}, facts {(shown.HasFacts ? "yes" : "no")}, trophies {(trophies != null ? trophies.Text : "no")}");
                }));
            }).ContinueWith(t => NagiLog.Error("Game page: add-on data failed", t.Exception), TaskContinuationOptions.OnlyOnFaulted);
        }

        private void ShowLargeTrophy(string changed)
        {
            if (changed != nameof(TrophyTabModel.Detail) || model == null) return;
            model.LargeTrophy = trophyTab.Model.Detail ?? timelineTab.Model.Detail;
        }

        private void ShowTimeline()
        {
            var game = model.Info.Game;
            var sessions = addons?.Sessions;
            var achievements = addons?.Achievements;
            var playtime = game.Playtime;
            var added = game.Added;
            timelineTab.Show(() =>
            {
                var played = sessions?.For(game.Id);
                var trophies = achievements?.For(game.Id)?.Trophies;
                return new TimelineRead(GameTimeline.Build(played, trophies, playtime, added), sessions != null, achievements != null);
            });
        }

        private void ShowTab(GamePageTab tab)
        {
            if (model == null || model.Tab == tab) return;
            if (model.Tab == GamePageTab.Trophies) trophyTab.TabLeft();
            model.Tab = tab;
            if (tab == GamePageTab.Timeline) ShowTimeline();
            else timelineTab.TabLeft();
            glide?.Reset();
            FocusMoved?.Invoke();
        }

        private void FocusAction(int at)
        {
            actionIndex = Math.Max(0, Math.Min(ActionNames.Length - 1, at));
            VisualTree.Named<Control>(details, ActionNames[actionIndex])?.Focus();
            FocusMoved?.Invoke();
        }

        private void Activate(int action)
        {
            var game = model?.Info.Game;
            if (game == null) return;
            if (action == 1)
            {
                if (playnite.OpenGameMenu(game.Id)) Focus();
                NagiLog.Info("Game page: game menu of " + game.Name);
                return;
            }

            NagiLog.Info($"Game page: {model.Info.MainAction} {game.Name}");
            if (game.IsRunning) running.Resume(game.Id);
            else if (!game.IsInstalled) api.InstallGame(game.Id);
            else api.StartGame(game.Id);
        }

        private void OnClicked(object sender, RoutedEventArgs e)
        {
            if (!(e.OriginalSource is FrameworkElement element)) return;
            var at = Array.IndexOf(ActionNames, element.Name);
            if (at < 0) return;
            actionIndex = at;
            Activate(at);
        }
    }

    // Up and Down glide the description by a fifth of its height, a repeat continuing from where the last glide is going.
    public sealed class ScrollGlide
    {
        private static readonly DependencyProperty OffsetProperty = DependencyProperty.RegisterAttached("Offset", typeof(double), typeof(ScrollGlide),
            new PropertyMetadata(0.0, (d, e) => (d as ScrollViewer)?.ScrollToVerticalOffset((double)e.NewValue)));

        private readonly ScrollViewer scroller;
        private readonly MotionPublisher motion;
        private double target;

        public ScrollGlide(ScrollViewer scroller, MotionPublisher motion)
        {
            this.scroller = scroller;
            this.motion = motion;
        }

        public void Step(int direction)
        {
            var from = scroller.VerticalOffset;
            if (Math.Abs(target - from) > scroller.ViewportHeight) target = from;
            target = Math.Max(0, Math.Min(scroller.ScrollableHeight, target + direction * Math.Max(40, scroller.ViewportHeight / 5)));
            if (!motion.Profile.Slide)
            {
                Stop();
                scroller.ScrollToVerticalOffset(target);
                return;
            }

            var glide = motion.Paced(new DoubleAnimation(from, target, motion.Profile.Move) { EasingFunction = motion.MoveEase });
            scroller.BeginAnimation(OffsetProperty, glide);
        }

        public void GlideTo(double offset)
        {
            var from = scroller.VerticalOffset;
            target = Math.Max(0, Math.Min(scroller.ScrollableHeight, offset));
            if (!motion.Profile.Slide)
            {
                Stop();
                scroller.ScrollToVerticalOffset(target);
                return;
            }

            scroller.BeginAnimation(OffsetProperty, motion.Paced(new DoubleAnimation(from, target, motion.Profile.Move) { EasingFunction = motion.MoveEase }));
        }

        public void Reset()
        {
            Stop();
            target = 0;
            scroller.ScrollToVerticalOffset(0);
        }

        public void Stop() => scroller.BeginAnimation(OffsetProperty, null);
    }
}
