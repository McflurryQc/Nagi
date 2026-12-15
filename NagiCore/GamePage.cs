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
            Label = PageTabs.Label(tab);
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
        private GameHighlight highlight;
        private string trophyGrades;
        private string trophyLastUnlock;
        private string description;
        internal Lazy<Task<string>> DescriptionWithImages { get; set; }

        public GamePageModel(HomeGame info, string backLabel, IList<GameFact> facts, IList<GameFact> allFacts, bool hasDescription,
            Action<GamePageTab> pickTab, TrophyTabModel trophies = null, IReadOnlyList<GamePageTab> tabs = null,
            TimelineTabModel timeline = null, GamePageShots screenshots = null, CapturesTabModel captures = null, CaptureViewerModel captureViewer = null)
        {
            Info = info;
            Trophies = trophies ?? new TrophyTabModel();
            Timeline = timeline ?? new TimelineTabModel();
            Screenshots = screenshots ?? new GamePageShots();
            Captures = captures ?? new CapturesTabModel();
            CaptureViewer = captureViewer ?? new CaptureViewerModel();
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
                if (e.PropertyName == nameof(HomeGame.FriendRows))
                {
                    Notify(nameof(HasCards));
                    Notify(nameof(HasOverviewCards));
                }
                if (e.PropertyName != nameof(HomeGame.Trophies)) return;
                Notify(nameof(TrophyRingDash));
                Notify(nameof(TrophyLine));
                Notify(nameof(HasCards));
                Notify(nameof(HasOverviewCards));
            };
        }

        public HomeGame Info { get; }
        public string BackLabel { get; }
        public string InstallText { get; }
        public IList<GameFact> Facts { get; }
        public IList<GameFact> AllFacts { get; }
        public bool HasFacts => Facts.Count > 0;
        public bool HasDescription { get; }
        public string Description { get => description; internal set => Set(ref description, value); }
        public IList<PageTabItem> Tabs { get; }
        public TrophyTabModel Trophies { get; }
        public TimelineTabModel Timeline { get; }
        public IReadOnlyList<GamePageTab> TabOrder { get; }
        public GamePageShots Screenshots { get; }
        public CapturesTabModel Captures { get; }
        public CaptureViewerModel CaptureViewer { get; }

        public GameHighlight Highlight
        {
            get => highlight;
            internal set
            {
                Set(ref highlight, value);
                Notify(nameof(HasHighlight));
                Notify(nameof(HasOverviewCards));
            }
        }

        public bool HasHighlight => highlight != null;
        public string TrophyGrades { get => trophyGrades; internal set => Set(ref trophyGrades, value); }
        public string TrophyLastUnlock { get => trophyLastUnlock; internal set => Set(ref trophyLastUnlock, value); }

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
                Notify(nameof(HasOverviewCards));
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
                return trophies.IsComplete ? Words.Say("NagiCoreTextAllUnlocked") : Words.Say("NagiCoreText0Unlocked", Math.Floor(trophies.Fraction * 100));
            }
        }

        public bool HasCards => beat != null || HasFacts || Info.Trophies != null || Info.HasFriendRows;
        public bool HasOverviewCards => HasHighlight || beat != null || Info.Trophies != null || Info.HasFriendRows;

        public GamePageTab Tab
        {
            get => tab;
            set
            {
                Set(ref tab, value);
                foreach (var item in Tabs) item.IsCurrent = item.Tab == value;
                Notify(nameof(IsAbout));
                Notify(nameof(IsTrophies));
                Notify(nameof(IsCaptures));
                Notify(nameof(IsTimeline));
            }
        }

        public bool IsAbout => tab == GamePageTab.About;
        public bool IsTrophies => tab == GamePageTab.Trophies;
        public bool IsCaptures => tab == GamePageTab.Captures;
        public bool IsTimeline => tab == GamePageTab.Timeline;
    }

    // Nagi's game page: Playnite's details view (PART_ElemGameDetails) with the theme's NagiGamePage layer, which Nagi Core
    // fills when the view opens. Playnite keeps opening it, closing it on B and filling its own parts (art, description).
    public sealed class GamePage
    {
        public const string DetailsName = "PART_ElemGameDetails";
        public const string PageName = "NagiGamePage";
        public const string ScrollName = "PART_ScrollHtmlDescription";
        public const string ShotsName = "NagiGamePageShots";
        private const string MainName = "NagiGamePageMain";
        private const string TrailerName = "NagiGamePageTrailer";
        private const string GameMenuName = "NagiGamePageGameMenu";
        private static readonly string[] ActionNames = { MainName, GameMenuName };

        private TrailerPlayer trailer;

        public TrailerPlayer Trailer
        {
            get => trailer;
            set
            {
                trailer = value;
                captureViewer.Player = value;
            }
        }

        // About's facts column in the theme; the description stops short of it.
        private const double AboutFactsWidth = 520;

        private readonly IPlayniteAPI api;
        private readonly ResourceDictionary resources;
        private readonly LiveState live;
        private readonly MotionPublisher motion;
        private readonly TextEntrance entrance;
        private readonly RunningGames running;
        private readonly Func<NagiSettings> settings;
        private readonly GameScreenshotSources screenshotSources;
        private readonly StorePictures storePictures;
        private readonly DescriptionImages descriptionImages;
        private Window window;
        private PlayniteMain playnite;
        private AddonData addons;
        private Func<string> backLabel;
        private FrameworkElement details;
        private GamePageModel model;
        private readonly TrophyPictures icons = new TrophyPictures();
        private string previousBackLabel;
        private int opened;
        private GameScreenshotSources.Request shotRequest;
        private int actionIndex;
        private ScrollGlide glide;
        private DispatcherTimer countRefresh;
        private GamePageTab nextTab = GamePageTab.Overview;
        private string nextAction;
        private Trophy nextTrophy;
        private readonly TrophyTab trophyTab;
        private readonly TimelineTab timelineTab;
        private readonly CapturePictures capturePictures = new CapturePictures();
        private readonly CapturesTab capturesTab;
        private readonly CaptureViewer captureViewer;
        private Task<IReadOnlyList<Capture>> pageCaptures;
        private string nextCapture;

        internal GamePage(IPlayniteAPI api, ResourceDictionary resources, LiveState live, MotionPublisher motion, RunningGames running, Func<NagiSettings> settings,
            GameScreenshotSources screenshotSources, StorePictures storePictures, string descriptionPictureFolder)
        {
            this.api = api;
            this.resources = resources;
            this.live = live;
            this.motion = motion;
            this.running = running;
            this.settings = settings;
            this.screenshotSources = screenshotSources;
            this.storePictures = storePictures;
            descriptionImages = new DescriptionImages(pictureFolder: descriptionPictureFolder);
            entrance = new TextEntrance(motion);
            trophyTab = new TrophyTab(icons);
            timelineTab = new TimelineTab(icons, null, capturePictures);
            timelineTab.FocusMoved += () => FocusMoved?.Invoke();
            timelineTab.LeftDays += () => FocusAction(actionIndex);
            trophyTab.Model.PropertyChanged += (s, e) => ShowLargeTrophy(e.PropertyName);
            timelineTab.Model.PropertyChanged += (s, e) => ShowLargeTrophy(e.PropertyName);
            trophyTab.FocusMoved += () => FocusMoved?.Invoke();
            trophyTab.LeftList += () => FocusAction(actionIndex);
            capturesTab = new CapturesTab(capturePictures);
            captureViewer = new CaptureViewer(capturePictures);
            capturesTab.FocusMoved += () => FocusMoved?.Invoke();
            capturesTab.LeftGrid += () => FocusAction(actionIndex);
            capturesTab.Opened += (items, at) => captureViewer.Open(items, at, model?.Info.Name, capturesTab.FocusAt);
            timelineTab.CaptureOpened += (items, at) => captureViewer.Open(items, at, model?.Info.Name, timelineTab.FocusCapture);
            captureViewer.Changed += () => FocusMoved?.Invoke();
        }

        public event Action FocusMoved;

        public bool IsOpen => details != null && details.IsVisible && model != null;
        internal bool MediaOpen => IsOpen && (captureViewer.IsOpen || model.Screenshots.ViewerOpen);

        public HintPlace HintPlace =>
            captureViewer.IsOpen ? captureViewer.HintPlace
            : model?.Tab == GamePageTab.About ? HintPlace.GamePageAbout
            : model?.Tab == GamePageTab.Trophies && trophyTab.HintPlace != HintPlace.None ? trophyTab.HintPlace
            : model?.Tab == GamePageTab.Captures && capturesTab.HintPlace != HintPlace.None ? capturesTab.HintPlace
            : model?.Tab == GamePageTab.Timeline && timelineTab.HintPlace != HintPlace.None ? timelineTab.HintPlace
            : model?.Screenshots.Zone == GamePageZone.Viewer ? HintPlace.StoreShot
            : model?.Screenshots.Zone == GamePageZone.Shots ? HintPlace.GamePageShot
            : HintPlace.GamePage;

        public string ActionLabel => model?.Screenshots.TrailerFocused == true ? "NagiCoreTextTrailer"
            : actionIndex == 0 ? model?.Info.MainAction : HintSets.GameSettings;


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
            ResourceWriter.Set(resources, "NagiGamePageDescriptionMargin", new Thickness(96, 490, 96 + AboutFactsWidth + 64, 100));
            details.IsVisibleChanged += (s, e) =>
            {
                if ((bool)e.NewValue) details.Dispatcher.BeginInvoke(new Action(Opened), DispatcherPriority.Loaded);
                else Closed();
            };
            details.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnClicked));
            trophyTab.Attach(details);
            timelineTab.Attach(details, motion);
            capturesTab.Attach(details, motion);
            captureViewer.Attach(details.Dispatcher);
            api.Database.Games.ItemUpdated += (s, e) =>
            {
                var shown = model?.Info.Game.Id;
                if (shown == null || e.UpdatedItems?.Any(u => u.NewData?.Id == shown) != true) return;
                details.Dispatcher.BeginInvoke(new Action(() => Rebuild(shown.Value)), DispatcherPriority.Background);
            };
            return true;
        }

        private bool InFront => IsOpen && window.IsActive && !playnite.GameStatusOpen;

        public bool Owns(PadButton button) => InFront && button != PadButton.Guide
            && (button != PadButton.B || model.Screenshots.ViewerOpen || captureViewer.IsOpen);

        // Playnite handles B unless an overlay on the page takes it. Guide opens the Quick menu.
        public bool Handle(NagiInput input)
        {
            if (!InFront) return false;
            var press = input.Kind == InputKind.Press;
            var acts = press || input.Kind == InputKind.Repeat;
            if (captureViewer.IsOpen) return captureViewer.Handle(input);
            if (model.Tab == GamePageTab.Captures && capturesTab.Handle(input)) return true;
            if (model.Tab == GamePageTab.Trophies && trophyTab.Handle(input.Action == NagiAction.SwitchScreen
                ? new NagiInput(input.Button, NagiAction.SortFilter, input.Kind, input.Source) : input)) return true;
            if (model.Tab == GamePageTab.Timeline && timelineTab.Handle(input)) return true;
            if (model.Tab == GamePageTab.Overview && HandleShots(input)) return true;
            switch (input.Action)
            {
                case NagiAction.Back:
                case NagiAction.QuickMenu:
                    return false;
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                    if (press) StepTab(input.Action == NagiAction.NextTab ? 1 : -1);
                    break;
                case NagiAction.GameMenu:
                    if (press) Activate(GameMenuName);
                    break;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    if (acts) FocusAction(actionIndex + (input.Action == NagiAction.MoveRight ? 1 : -1));
                    break;
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    if (acts && model.Tab == GamePageTab.About) glide?.Step(input.Action == NagiAction.MoveDown ? 1 : -1, !press);
                    break;
                case NagiAction.Confirm:
                    if (press) Activate(ActionNames[Math.Min(actionIndex, ActionNames.Length - 1)]);
                    break;
            }

            return true;
        }

        public void Focus() => details?.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!IsOpen) return;
            if (model.Tab == GamePageTab.Trophies && trophyTab.InList) VisualTree.Named<FrameworkElement>(details, TrophyTab.FocusName)?.Focus();
            else if (captureViewer.IsOpen) FocusMoved?.Invoke();
            else if (model.Tab == GamePageTab.Captures && capturesTab.InGrid) capturesTab.TakeFocus();
            else if (model.Tab == GamePageTab.Timeline && timelineTab.InDays) timelineTab.TakeFocus();
            else if (model.Screenshots.Zone == GamePageZone.Shots) FocusShot();
            else if (model.Screenshots.ViewerOpen) FocusMoved?.Invoke();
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
            if (model != null || !details.IsVisible || !(playnite.SelectedGameId is Guid id)) return;
            opened++;
            trophyTab.Start(nextTrophy);
            timelineTab.Start();
            capturesTab.Start(nextCapture);
            capturePictures.Clear();
            pageCaptures = null;
            var built = Build(id);
            nextTab = GamePageTab.Overview;
            nextTrophy = null;
            nextCapture = null;
            var action = nextAction;
            nextAction = null;
            if (!built) return;
            previousBackLabel = live.BackLabel;
            live.BackLabel = model.BackLabel;
            var country = StoreCurrencies.For(settings().StoreCountry, StoreCurrencies.WindowsRegion()).Country;
            RefreshScreenshots(screenshotSources.RequestFor(model.Info.Game, country));
            actionIndex = 0;
            details.Opacity = 0;
            var fade = motion.Paced(new DoubleAnimation(0, 1, motion.Profile.Move) { EasingFunction = motion.MoveEase });
            details.BeginAnimation(UIElement.OpacityProperty, fade);
            var page = VisualTree.Named<FrameworkElement>(details, PageName);
            if (page != null) entrance.Play(page);
            FocusAction(Array.IndexOf(ActionNames, action));
        }

        // The open page goes to its Captures tab, read again for what the last session saved, with this capture focused.
        public void ShowCaptures(string path)
        {
            if (model == null) return;
            pageCaptures = null;
            var wasInGrid = capturesTab.InGrid;
            capturesTab.Start(path);
            if (wasInGrid) FocusAction(actionIndex);
            if (model.Tab == GamePageTab.Captures) capturesTab.Show(PageCaptures());
            else ShowTab(GamePageTab.Captures);
        }

        // The tab the page opens on next, and the trophy focused there; Overview otherwise.
        public void OpenNextOn(GamePageTab tab, Trophy trophy)
        {
            nextTab = tab;
            nextTrophy = trophy;
        }

        internal Action RememberForReopen(Guid gameId)
        {
            var tab = model.Tab;
            var action = ActionNames[Math.Min(actionIndex, ActionNames.Length - 1)];
            return () =>
            {
                OpenNextOn(tab, null);
                nextAction = action;
                if (playnite.OpenDetails(gameId)) return;
                OpenNextOn(GamePageTab.Overview, null);
                nextAction = null;
            };
        }

        // The Captures tab with this capture focused, when the page opens next.
        public void OpenNextOnCapture(string path)
        {
            nextTab = GamePageTab.Captures;
            nextCapture = path;
        }

        public PlayerCounts Counts { get; set; }

        public FriendsOnGames Friends { get; set; }

        public IEnumerable<HomeGame> ShownGames => model == null ? Enumerable.Empty<HomeGame>() : new[] { model.Info };

        private void Closed()
        {
            opened++;
            if (model != null)
            {
                live.BackLabel = previousBackLabel;
                // The hidden HTML view otherwise keeps rendering the last description when the palette changes.
                var page = VisualTree.Named<FrameworkElement>(details, PageName);
                if (page != null) page.DataContext = null;
            }
            previousBackLabel = null;
            glide?.Stop();
            glide = null;
            captureViewer.Close();
            model = null;
            pageCaptures = null;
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
            var info = new HomeGame(game, key => details.TryFindResource(key) as Geometry)
            {
                LogoPath = HomeGame.LogoPathFor(api, game)
            };
            info.RefreshMeta(DateTime.Now);
            info.RefreshAction();
            info.LoadLogo();
            var source = GameFactSource.From(game);
            var description = game.Description;
            var textOnly = DescriptionImages.WithoutImages(description);
            var previous = model;
            model = new GamePageModel(info, previous?.BackLabel ?? backLabel(), GameFacts.Card(source), GameFacts.About(source),
                !string.IsNullOrWhiteSpace(description), ShowTab, trophyTab.Model, tabs, timelineTab.Model, previous?.Screenshots, capturesTab.Model, captureViewer.Model)
            {
                Tab = tab,
                Description = textOnly,
                DescriptionWithImages = textOnly == description ? null
                    : new Lazy<Task<string>>(() => Task.Run(() => descriptionImages.WithLoadedImages(description))),
                Highlight = previous?.Highlight
            };
            ShowLargeTrophy(nameof(TrophyTabModel.Detail));
            if (tab == GamePageTab.Timeline) ShowTimeline();
            if (tab == GamePageTab.Captures) capturesTab.Show(PageCaptures());
            page.DataContext = model;
            LoadTrailerThumbnail(model.Screenshots, GameTrailer.PathFor(api, game));
            if (model.IsAbout) LoadDescription(model);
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
            if (Build(id)) Focus();
        }

        private void ReadAddons(GamePageModel shown)
        {
            var achievements = addons?.Achievements;
            var hltb = addons?.Hltb;
            if (achievements == null && hltb == null)
            {
                NagiLog.Info("Game page: no HowLongToBeat or Playnite Achievements data");
                trophyTab.Use(null);
                ReadHighlight(shown, null);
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
                    if (shown != model) return;
                    shown.Info.Trophies = trophies;
                    shown.TrophyGrades = GameTrophyText.Grades(set);
                    shown.TrophyLastUnlock = TrophyText.LastUnlock(set?.LastUnlock, DateTime.Now);
                    trophyTab.Use(set);
                    ReadHighlight(shown, set);
                    shown.Beat = BeatCard.For(times, settings().HltbTimes, game.Playtime);
                    NagiLog.Info($"Game page: {game.Name} cards: times {(shown.Beat != null ? "yes" : "no")}, facts {(shown.HasFacts ? "yes" : "no")}, trophies {(trophies != null ? trophies.Text : "no")}");
                }));
            }).ContinueWith(t => NagiLog.Error("Game page: add-on data failed", t.Exception), TaskContinuationOptions.OnlyOnFaulted);
        }

        private async void ReadHighlight(GamePageModel shown, TrophySet set)
        {
            var captures = PageCaptures();
            try
            {
                var source = addons?.Sessions;
                var id = shown.Info.Game.Id;
                var history = await Task.Run(() => source != null && source.Read(id, out var sessions) == PlaySessionFileState.Readable
                    ? sessions : null);
                IReadOnlyList<Capture> media = null;
                try { media = await captures; }
                catch (Exception e) { NagiLog.Error("Game page: personal captures unavailable", e); }
                if (shown != model) return;
                var card = GameHighlight.For(set?.Trophies, media, history, DateTime.Now);
                shown.Highlight = card;
                if (card.Unlock != null) icons.Load(new[] { card.Unlock }, details.Dispatcher);
                if (card.Preview != null) card.Preview.Picture = await capturePictures.Tile(card.Preview.Capture);
            }
            catch (Exception e) { NagiLog.Error("Game page: highlight unavailable", e); }
        }

        internal void RefreshScreenshots(GameScreenshotSources.Request request)
        {
            if (model?.Info.Game.Id != request.GameId || !screenshotSources.IsCurrent(request)) return;
            var openedAs = opened;
            shotRequest = request;
            var shots = model.Screenshots;
            var hidden = request.Choice.Source == ScreenshotSource.Hidden;
            if (shots.BeginLookup(!hidden)) FocusAction(actionIndex);
            if (hidden) return;

            request.Images.ContinueWith(task =>
            {
                if (task.IsFaulted) NagiLog.Error("Game page: screenshots failed", task.Exception);
                var found = task.Status == TaskStatus.RanToCompletion
                    ? task.Result.Select(url => new StoreShot(url)).ToArray()
                    : Array.Empty<StoreShot>();
                details.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!IsShownScreenshotRequest(openedAs, request)) return;
                    shots.Show(found);
                    foreach (var shot in found)
                        LoadShotPicture(shot, StorePage.ShotDecodeWidth, openedAs, request, picture =>
                        {
                            shot.Picture = picture;
                            if (shots.ViewerOpen && shots.FocusedShot == shot && shots.Viewed == null) shots.Viewed = picture;
                        });
                }));
            }, TaskScheduler.Default);
        }

        private bool IsShownScreenshotRequest(int openedAs, GameScreenshotSources.Request request) =>
            opened == openedAs && shotRequest == request && screenshotSources.IsCurrent(request);

        private void LoadTrailerThumbnail(GamePageShots shots, string path)
        {
            if (!shots.SetTrailer(path) || path == null) return;
            capturePictures.ClipTile(path).ContinueWith(task =>
            {
                if (task.IsFaulted) NagiLog.Error("Game page: trailer thumbnail failed", task.Exception);
                if (task.Status != TaskStatus.RanToCompletion || task.Result == null) return;
                details.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (model?.Screenshots == shots && shots.TrailerPath == path) shots.TrailerPicture = task.Result;
                }));
            }, TaskScheduler.Default);
        }

        private void LoadShotPicture(StoreShot shot, int width, int openedAs, GameScreenshotSources.Request request, Action<ImageSource> show)
        {
            storePictures.Decode(shot.Url, width).ContinueWith(task =>
            {
                if (task.IsFaulted) NagiLog.Error("Game page: screenshot picture failed", task.Exception);
                if (task.Status != TaskStatus.RanToCompletion || task.Result == null) return;
                details.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (IsShownScreenshotRequest(openedAs, request)) show(task.Result);
                }));
            }, TaskScheduler.Default);
        }

        private bool HandleShots(NagiInput input)
        {
            var shots = model.Screenshots;
            var before = shots.Zone;
            if (before == GamePageZone.Actions && (input.Action != NagiAction.MoveDown || !shots.HasMedia
                || VisualTree.Named<ScrollViewer>(details, ShotsName) == null)) return false;
            var index = shots.ShotIndex;
            if (!shots.Handle(input, StepTab, PlayTrailer)) return false;
            if (before == shots.Zone && index == shots.ShotIndex) return true;

            if (shots.Zone == GamePageZone.Actions)
                FocusAction(input.Action == NagiAction.MoveUp ? actionIndex : 0);
            else if (shots.Zone == GamePageZone.Shots) FocusShot();
            else
            {
                var shot = shots.FocusedShot;
                LoadShotPicture(shot, StorePage.ViewerDecodeWidth, opened, shotRequest, picture =>
                {
                    if (shots.ViewerOpen && shots.FocusedShot == shot) shots.Viewed = picture;
                });
                FocusMoved?.Invoke();
            }

            return true;
        }

        private void FocusShot()
        {
            var shots = model.Screenshots;
            var scroller = VisualTree.Named<ScrollViewer>(details, ShotsName);
            scroller?.Focus();
            FocusMoved?.Invoke();
            if (scroller == null) return;
            details.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (model?.Screenshots != shots || shots.Zone != GamePageZone.Shots) return;
                if (shots.TrailerFocused)
                {
                    scroller.ScrollToHorizontalOffset(0);
                    return;
                }
                var list = VisualTree.Descendants(scroller).OfType<ItemsControl>().FirstOrDefault();
                if (list?.ItemContainerGenerator.ContainerFromIndex(shots.ShotIndex) is FrameworkElement shot)
                    shot.BringIntoView(new Rect(-10, 0, shot.ActualWidth + 20, shot.ActualHeight));
            }), DispatcherPriority.Loaded);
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
            var captures = PageCaptures();
            timelineTab.Show(() =>
            {
                var played = sessions?.For(game.Id);
                var trophies = achievements?.For(game.Id)?.Trophies;
                var taken = captures.Status == TaskStatus.Faulted ? null : captures.Result;
                return new TimelineRead(GameTimeline.Build(played, trophies, playtime, added, taken), sessions != null, achievements != null);
            });
        }

        // The game's captures, read once per page for the Captures tab and the timeline.
        private Task<IReadOnlyList<Capture>> PageCaptures()
        {
            if (pageCaptures != null) return pageCaptures;
            pageCaptures = Task.Run(CaptureIndex.Reader(api, model.Info.Game));
            return pageCaptures;
        }

        private void StepTab(int step) => ShowTab(PageTabs.Step(model.TabOrder, model.Tab, step));

        private async void LoadDescription(GamePageModel shown)
        {
            if (!shown.HasDescription || shown.DescriptionWithImages == null) return;
            try
            {
                var loaded = await shown.DescriptionWithImages.Value;
                if (model == shown && shown.IsAbout) shown.Description = loaded;
            }
            catch (Exception error)
            {
                NagiLog.Error("Game page: description images failed", error);
            }
        }

        private void ShowTab(GamePageTab tab)
        {
            if (model == null || model.Tab == tab) return;
            if (model.Tab == GamePageTab.Trophies) trophyTab.TabLeft();
            var wasInShots = model.Screenshots.Zone != GamePageZone.Actions;
            model.Screenshots.ReturnToActions();
            model.Tab = tab;
            if (model.IsAbout) LoadDescription(model);
            if (tab == GamePageTab.Timeline) ShowTimeline();
            else timelineTab.TabLeft();
            if (tab == GamePageTab.Captures) capturesTab.Show(PageCaptures());
            else capturesTab.TabLeft();
            glide?.Reset();
            if (wasInShots) FocusAction(0);
            else FocusMoved?.Invoke();
        }

        private void FocusAction(int at)
        {
            actionIndex = Math.Max(0, Math.Min(ActionNames.Length - 1, at));
            VisualTree.Named<Control>(details, ActionNames[actionIndex])?.Focus();
            FocusMoved?.Invoke();
        }

        private void Activate(string action)
        {
            var game = model?.Info.Game;
            if (game == null) return;
            if (action == GameMenuName)
            {
                playnite.OpenGameMenu(game.Id, Focus);
                NagiLog.Info("Game page: game menu of " + game.Name);
                return;
            }

            NagiLog.Info($"Game page: {model.Info.MainAction} {game.Name}");
            if (game.IsRunning) running.Resume(game.Id);
            else if (!game.IsInstalled) api.InstallGame(game.Id);
            else api.StartGame(game.Id);
        }

        private void PlayTrailer()
        {
            var shots = model?.Screenshots;
            if (shots?.TrailerPath == null || Trailer == null) return;
            Trailer.Open(shots.TrailerPath, model.Info.Name, () =>
            {
                if (model?.Screenshots == shots && model.Tab == GamePageTab.Overview) FocusShot();
            });
        }

        private void OnClicked(object sender, RoutedEventArgs e)
        {
            if (!(e.OriginalSource is FrameworkElement element)) return;
            if (element.Name == TrailerName && model?.Tab == GamePageTab.Overview && model.Screenshots.HasTrailer)
            {
                model.Screenshots.FocusTrailer();
                FocusShot();
                PlayTrailer();
                return;
            }
            var at = Array.IndexOf(ActionNames, element.Name);
            if (at < 0) return;
            if (model != null && model.Screenshots.Zone != GamePageZone.Actions)
            {
                model.Screenshots.ReturnToActions();
                FocusAction(at);
            }
            else actionIndex = at;
            Activate(element.Name);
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

        public void Step(int direction, bool repeating = false)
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

            // A held direction restarts the glide every repeat: an ease-out would surge and slow each time, while a linear
            // glide over two repeat intervals settles at one steady speed.
            var glide = repeating
                ? new DoubleAnimation(from, target, new Duration(TimeSpan.FromMilliseconds(2 * ButtonGrammar.FastRepeatMs)))
                : new DoubleAnimation(from, target, motion.Profile.Move) { EasingFunction = motion.MoveEase };
            scroller.BeginAnimation(OffsetProperty, motion.Paced(glide));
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
