using System;
using System.Collections.Generic;
using System.Diagnostics;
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

    public sealed class PageTabItem : Observable, ICurrentItem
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
    public sealed partial class GamePageModel : Observable
    {
        public const double RingSize = 112;
        public const double RingThickness = 10;

        private BeatCard beat;
        private GamePageTab tab;
        private IList<PageTabItem> tabs;
        private readonly Action<GamePageTab> pickTab;
        private TrophyRow largeTrophy;
        private GameHighlight highlight;
        private NewsItem latestNews;
        private string trophyGrades;
        private string trophyLastUnlock;
        private string description;
        internal Lazy<Task<string>> DescriptionWithImages { get; set; }
        internal bool OverviewRead { get; set; }

        public GamePageModel(HomeGame info, string backLabel, IList<GameFact> facts, IList<GameFact> allFacts, bool hasDescription,
            Action<GamePageTab> pickTab, TrophyTabModel trophies = null, IReadOnlyList<GamePageTab> tabs = null,
            TimelineTabModel timeline = null, GamePageShots screenshots = null, CapturesTabModel captures = null, CaptureViewerModel captureViewer = null,
            NewsTabModel news = null, NewsReaderModel newsReader = null)
        {
            Info = info;
            News = news ?? new NewsTabModel();
            NewsReader = newsReader ?? new NewsReaderModel();
            Trophies = trophies ?? new TrophyTabModel();
            Timeline = timeline ?? new TimelineTabModel();
            Screenshots = screenshots ?? new GamePageShots();
            Captures = captures ?? new CapturesTabModel();
            CaptureViewer = captureViewer ?? new CaptureViewerModel();
            this.pickTab = pickTab;
            BackLabel = backLabel;
            InstallText = Core.InstallText.For(info.Game.IsInstalled, info.Game.InstallSize);
            Facts = facts;
            AllFacts = allFacts;
            HasDescription = hasDescription;
            ShowTabs(tabs ?? PageTabs.For(false));
            info.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(HomeGame.FriendRows))
                {
                    Notify(nameof(HasCards));
                    NotifyOverviewCards();
                }
                if (e.PropertyName != nameof(HomeGame.Trophies)) return;
                Notify(nameof(TrophyRingDash));
                Notify(nameof(TrophyPercentText));
                Notify(nameof(HasCards));
                NotifyOverviewCards();
            };
        }

        public HomeGame Info { get; }
        public string BackLabel { get; }
        public string InstallText { get; }
        public IList<GameFact> Facts { get; }
        public IList<GameFact> AllFacts { get; }
        public bool HasFacts => Facts.Count > 0;
        public bool HasDescription { get; }
        public ImageSource Artwork { get; internal set; }
        public bool UsesNativeArtwork { get; internal set; }
        public string Description { get => description; internal set => Set(ref description, value); }
        public IList<PageTabItem> Tabs { get => tabs; private set => Set(ref tabs, value); }
        public TrophyTabModel Trophies { get; }
        public TimelineTabModel Timeline { get; }
        public IReadOnlyList<GamePageTab> TabOrder { get; private set; }
        public bool HasOneTab => TabOrder.Count == 1;

        // Tabs join while the page is open, as their data arrives.
        internal void ShowTabs(IReadOnlyList<GamePageTab> order)
        {
            TabOrder = order;
            Tabs = order.Select(t => new PageTabItem(t, pickTab) { IsCurrent = t == tab }).ToList();
            Notify(nameof(TabOrder));
            Notify(nameof(HasOneTab));
        }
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
                NotifyOverviewCards();
            }
        }

        public bool HasHighlight => highlight != null;
        public NewsTabModel News { get; }
        public NewsReaderModel NewsReader { get; }
        public string LatestNewsTitle => Words.Say("NagiCoreTextLATESTNEWS");

        public NewsItem LatestNews
        {
            get => latestNews;
            internal set
            {
                Set(ref latestNews, value);
                Notify(nameof(HasLatestNews));
                NotifyOverviewCards();
            }
        }

        public bool HasLatestNews => latestNews != null;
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
                Recap?.UpdateBeat(value);
                Notify(nameof(BeatMarks));
                Notify(nameof(HasCards));
                NotifyOverviewCards();
            }
        }

        public IList<BeatMark> BeatMarks => beat?.Marks.Select(m => new BeatMark(m)).ToList() ?? new List<BeatMark>();

        public DoubleCollection TrophyRingDash => Info.Trophies == null ? null : TrophyCount.DashFor(Info.Trophies.Fraction, RingSize, RingThickness);

        public string TrophyPercentText =>
            Info.Trophies == null ? null : Words.Say("NagiCoreTextPercent", Info.Trophies.Percent);

        public bool HasCards => beat != null || HasFacts || Info.Trophies != null || Info.HasFriendRows;
        public bool HasOverviewCards => HasHighlight || beat != null || Info.Trophies != null || Info.HasFriendRows || HasLatestNews;

        // Overview holds at most four cards. With all five, Latest news takes the friends card's place: the header's
        // friends pill still shows who plays.
        public bool ShowsFriendsCard => OverviewCardRules.ShowsFriends(HasHighlight, beat != null, Info.Trophies != null, Info.HasFriendRows, HasLatestNews);

        private void NotifyOverviewCards()
        {
            Notify(nameof(HasOverviewCards));
            Notify(nameof(ShowsFriendsCard));
        }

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
                Notify(nameof(IsNews));
                Notify(nameof(OffersRecap));
            }
        }

        public bool IsNews => tab == GamePageTab.News;
        public bool IsAbout => tab == GamePageTab.About;
        public bool IsTrophies => tab == GamePageTab.Trophies;
        public bool IsCaptures => tab == GamePageTab.Captures;
        public bool IsTimeline => tab == GamePageTab.Timeline;
    }

    // Nagi's game page: Playnite's details view (PART_ElemGameDetails) with the theme's NagiGamePage layer, which Nagi Core
    // fills when the view opens. Playnite keeps opening it, closing it on B and filling its own parts (art, description).
    public sealed partial class GamePage
    {
        public const string DetailsName = "PART_ElemGameDetails";
        public const string PageName = "NagiGamePage";
        private const string AboutScrollName = "NagiGamePageAboutScroll";
        public const string ShotsName = "NagiGamePageShots";
        private const string MainName = "NagiGamePageMain";
        private const string BackName = "NagiGamePageBack";
        private const string MediaRowName = "ShotsRow";
        private const string TrailerName = "NagiGamePageTrailer";
        internal const string TrailerPreviewHostName = "NagiGamePageTrailerPreview";
        private const string GameMenuName = "NagiGamePageGameMenu";
        private const string NewsCardName = "NagiGamePageNewsCard";
        private const string OverviewName = "NagiGamePageOverviewScroll";
        private const string DlcRowName = "DlcRow";
        public const string DlcName = "NagiGamePageDlc";
        private const int DlcPicturesAhead = 6;
        private const double OverviewRowRoom = 12;
        private const double EntranceTravel = 12;
        private static readonly string[] ActionNames = { MainName, GameMenuName, RecapName };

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

        private readonly IPlayniteAPI api;
        private readonly LiveState live;
        private readonly MotionPublisher motion;
        private readonly Action<TimeSpan> follow;
        private readonly IEasingFunction exitFade = new SineEase { EasingMode = EasingMode.EaseInOut };
        private readonly RunningGames running;
        private readonly Func<NagiSettings> settings;
        private readonly Action silenceMusic;
        private readonly GameScreenshotSources screenshotSources;
        private readonly StorePictures storePictures;
        private readonly DescriptionImages descriptionImages;
        private Window window;
        private PlayniteMain playnite;
        private AddonData addons;
        private Func<string> backLabel;
        private Action<bool> coverScreen;
        private FrameworkElement details;
        private FrameworkElement wallpaperBase;
        internal bool ShowsWallpaper => !MediaOpen && wallpaperBase?.Tag == null;
        private FrameworkElement page;
        private FrameworkElement tabBody;
        private DispatcherOperation opening;
        private DispatcherOperation entrance;
        private DispatcherOperation prewarmArtwork;
        private readonly PictureCache<ImageSource> artwork = new PictureCache<ImageSource>(6);
        private readonly Dictionary<string, Task<ImageSource>> artworkLoading = new Dictionary<string, Task<ImageSource>>();
        private GamePageModel model;
        private readonly TrophyPictures icons = new TrophyPictures();
        private string previousBackLabel;
        private int opened;
        private bool closing;
        private bool immediateClose;
        private GameScreenshotSources.Request shotRequest;
        private int actionIndex;
        private ScrollGlide glide;
        private DispatcherTimer countRefresh;
        private TrailerPreview trailerPreview;
        private bool trailerPreviewsEnabled;
        private bool hasActiveGame;
        private GamePageTab nextTab = GamePageTab.Overview;
        // The open game's tabs known to have something to show. Kept on Rebuild so tabs never drop out and back.
        private readonly HashSet<GamePageTab> filled = new HashSet<GamePageTab>();
        private string nextAction;
        private Trophy nextTrophy;
        private bool nextClosesOnBack;
        private bool closesOnBack;
        private readonly TrophyTab trophyTab;
        private readonly TimelineTab timelineTab;
        private readonly CapturePictures capturePictures = new CapturePictures();
        private readonly CapturesTab capturesTab;
        private readonly CaptureViewer captureViewer;
        private readonly NewsTab newsTab;
        private readonly GameDlc dlc;
        private readonly SteamDlcOwnership dlcOwnership;
        private readonly HashSet<StoreTile> dlcPictures = new HashSet<StoreTile>();
        private UIElement overviewRows;
        private ScrollGlide overviewGlide;
        private int? nextDlc;
        private DlcReturn nextDlcReturn;
        private Task<IReadOnlyList<Capture>> pageCaptures;

        private sealed class DlcReturn
        {
            public GamePageModel Page { get; set; }
            public DateTime? Modified { get; set; }
            public Task<IReadOnlyList<Capture>> Captures { get; set; }
            public Stopwatch Time { get; } = new Stopwatch();
        }

        internal GamePage(IPlayniteAPI api, LiveState live, MotionPublisher motion, RunningGames running, Func<NagiSettings> settings,
            GameScreenshotSources screenshotSources, StorePictures storePictures, string descriptionPictureFolder,
            Action<TimeSpan> follow, Action silenceMusic, GameNews news, GameDlc dlc, SteamDlcOwnership dlcOwnership)
        {
            this.api = api;
            this.dlc = dlc;
            this.dlcOwnership = dlcOwnership;
            this.live = live;
            this.motion = motion;
            this.follow = follow;
            this.running = running;
            this.settings = settings;
            this.silenceMusic = silenceMusic;
            this.screenshotSources = screenshotSources;
            this.storePictures = storePictures;
            descriptionImages = new DescriptionImages(pictureFolder: descriptionPictureFolder);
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
            newsTab = new NewsTab(news, async (url, width) => await storePictures.Decode(url, width), follow);
            newsTab.FocusMoved += () => FocusMoved?.Invoke();
            newsTab.LeftList += () => FocusAction(actionIndex);
            newsTab.Arrived += ShowLatestNews;
            newsTab.Model.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(NewsTabModel.State) && newsTab.Model.HasItems) Filled(GamePageTab.News);
            };
        }

        public event Action FocusMoved;

        // A DLC tile was chosen: its Store page opens with the game's name as the way back, and the action reopens this page.
        internal event Action<StoreOrigin, StoreTile> DlcStorePageRequested;

        public bool IsOpen => !closing && details != null && details.IsVisible && model != null;
        internal string GameName => model?.Info.Name;
        internal Guid? DisplayedGameId => IsOpen ? model.Info.Game.Id : (Guid?)null;
        internal Guid? OpeningGameId { get; private set; }
        internal bool MediaOpen => IsOpen && (captureViewer.IsOpen || model.Screenshots.ViewerOpen);
        internal string TrailerBrowserFolder { get; set; }
        internal bool HasActiveGame => hasActiveGame || running.Current.HasValue;
        internal bool TrailerPreviewActive => trailerPreview?.HasPlayer == true;
        internal bool TrailerPreviewAudible => trailerPreview?.IsAudible == true;
        internal string TrailerAudioHint => trailerPreview?.AudioHint;

        public HintPlace HintPlace =>
            model?.RecapOpen == true ? HintPlace.GameMenuList
            : captureViewer.IsOpen ? captureViewer.HintPlace
            : newsTab.ReaderOpen ? newsTab.HintPlace
            : model?.Tab == GamePageTab.News && newsTab.HintPlace != HintPlace.None ? newsTab.HintPlace
            : model?.Tab == GamePageTab.About ? HintPlace.GamePageAbout
            : model?.Tab == GamePageTab.Trophies && trophyTab.HintPlace != HintPlace.None ? trophyTab.HintPlace
            : model?.Tab == GamePageTab.Captures && capturesTab.HintPlace != HintPlace.None ? capturesTab.HintPlace
            : model?.Tab == GamePageTab.Timeline && timelineTab.HintPlace != HintPlace.None ? timelineTab.HintPlace
            : model?.Screenshots.Zone == GamePageZone.Similar ? (model.HasOneTab ? HintPlace.GamePageSimilarOneTab : HintPlace.GamePageSimilar)
            : model?.Screenshots.Zone == GamePageZone.Dlc ? (model.HasOneTab ? HintPlace.GamePageDlcOneTab : HintPlace.GamePageDlc)
            : model?.Screenshots.Zone == GamePageZone.Viewer ? HintPlace.StoreShot
            : model?.Screenshots.Zone == GamePageZone.Shots ? (model.HasOneTab ? HintPlace.GamePageShotOneTab : HintPlace.GamePageShot)
            : model?.HasOneTab == true ? HintPlace.GamePageOneTab
            : HintPlace.GamePage;

        public string ActionLabel => model?.Screenshots.TrailerFocused == true ? "NagiCoreTextTrailer"
            : actionIndex == RecapIndex ? "NagiCoreTextViewRecap"
            : actionIndex == 0 ? model?.Info.MainAction : HintSets.GameSettings;


        public bool Attach(Window mainWindow, PlayniteMain playniteMain, AddonData addonData, Func<string> back,
            Action<bool> cover = null, Func<bool> previewInFront = null)
        {
            window = mainWindow;
            playnite = playniteMain;
            addons = addonData;
            backLabel = back;
            coverScreen = cover;
            details = VisualTree.Named<FrameworkElement>(window, DetailsName);
            wallpaperBase = details == null ? null : VisualTree.Named<FrameworkElement>(details, "GamePageBase");
            if (details == null || playnite == null)
            {
                NagiLog.Info("Game page: the theme has no " + DetailsName + "; details stay Playnite's");
                return false;
            }

            live.GamePageVisibility = Visibility.Visible;
            live.GamePagePlayniteVisibility = Visibility.Collapsed;
            details.IsVisibleChanged += (s, e) =>
            {
                if (closing) return;
                if ((bool)e.NewValue) QueueOpening();
                else if (!immediateClose && model != null && details.Opacity > 0 && details.Visibility != Visibility.Visible)
                    BeginClosing();
                else Closed();
            };
            playnite.DetailsOpened += Reopen;
            details.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnClicked));
            details.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler(OnDlcClicked));
            trophyTab.Attach(details);
            timelineTab.Attach(details, motion);
            capturesTab.Attach(details, motion);
            newsTab.Attach(details, motion);
            captureViewer.Attach(details.Dispatcher);
            if (previewInFront != null)
            {
                trailerPreview = new TrailerPreview(details.Dispatcher,
                    () => !HasActiveGame && model?.LargeTrophy == null
                        && model?.RecapOpen != true && !trophyTab.Model.ChoicesOpen && previewInFront(), TrailerBrowserFolder);
                trailerPreview.AudioChanged += () => FocusMoved?.Invoke();
                trailerPreview.SilenceMusic = silenceMusic;
                trailerPreview.StartAudible = settings().TrailerPreviewSound;
                RefreshPreviewGameState();
                window.Activated += (s, e) => trailerPreview?.Refresh();
                window.Deactivated += (s, e) => trailerPreview?.Interrupt();
            }
            api.Database.Games.ItemCollectionChanged += (s, e) => QueueSimilar();
            api.Database.Games.ItemUpdated += (s, e) =>
            {
                QueueSimilar();
                if (e.UpdatedItems == null) return;
                var shown = model?.Info.Game.Id;
                var rebuild = shown.HasValue && e.UpdatedItems.Any(u => u.NewData?.Id == shown);
                var gameStateChanged = trailerPreview != null && e.UpdatedItems.Any(u =>
                    u.OldData?.IsLaunching != u.NewData?.IsLaunching || u.OldData?.IsRunning != u.NewData?.IsRunning);
                if (!rebuild && !gameStateChanged) return;
                details.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (gameStateChanged) RefreshPreviewGameState();
                    if (rebuild) Rebuild(shown.Value);
                }), DispatcherPriority.Background);
            };
            if (details.IsVisible) QueueOpening();
            else if (live.IntroVisibility == Visibility.Collapsed) QueuePrewarm();
            return true;
        }

        internal void QueuePrewarm()
        {
            if (details == null || playnite == null || details.IsVisible) return;
            details.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!details.IsVisible) FindPage();
            }), DispatcherPriority.ApplicationIdle);
        }

        private FrameworkElement FindPage()
        {
            if (page != null && VisualTree.IsInside(details, page)) return page;
            details.ApplyTemplate();
            return page = VisualTree.Named<FrameworkElement>(details, PageName);
        }

        private void QueueOpening()
        {
            opening?.Abort();
            MotionPublisher.Hold(details, UIElement.OpacityProperty, 0d);
            opening = details.Dispatcher.BeginInvoke(new Action(Opened), DispatcherPriority.DataBind);
        }

        private bool InFront => IsOpen && window.IsActive && !playnite.GameStatusOpen && !playnite.GameMenuPending;

        public bool Owns(PadButton button) => InFront && button != PadButton.Guide
            && (button != PadButton.B || trail.Count > 0 || closesOnBack || model.RecapOpen || model.Screenshots.ViewerOpen || captureViewer.IsOpen || newsTab.ReaderOpen);

        // From a milestone, close through Playnite even when the achievement list owns keyboard focus.
        public bool Handle(NagiInput input)
        {
            if (!InFront) return false;
            if (switchingGame || returning != null && input.Action == NagiAction.Confirm) return true;
            if (input.Kind == InputKind.Press) returning = null;
            var press = input.Kind == InputKind.Press;
            var acts = press || input.Kind == InputKind.Repeat;
            if (model.RecapOpen)
            {
                HandleRecap(input.Action, press, acts);
                return true;
            }
            if (captureViewer.IsOpen) return captureViewer.Handle(input);
            if (newsTab.ReaderOpen) return newsTab.Handle(input);
            if (input.Button == PadButton.R3)
            {
                if (press) trailerPreview?.ToggleAudio(silenceMusic);
                return true;
            }

            if (model.Tab == GamePageTab.Captures && capturesTab.Handle(input)) return true;
            if (model.Tab == GamePageTab.Trophies && trophyTab.Handle(input.Action == NagiAction.SwitchScreen
                ? new NagiInput(input.Button, NagiAction.SortFilter, input.Kind, input.Source) : input)) return true;
            if (model.Tab == GamePageTab.Timeline && timelineTab.Handle(input)) return true;
            if (model.Tab == GamePageTab.News && newsTab.Handle(input)) return true;
            if (model.Tab == GamePageTab.Overview && model.Screenshots.Zone == GamePageZone.Actions && HandleRecapCard(input, acts)) return true;
            if (model.Tab == GamePageTab.Overview && HandleShots(input)) return true;
            switch (input.Action)
            {
                case NagiAction.Back:
                    if (trail.Count > 0)
                    {
                        if (press) BackToGame();
                        return true;
                    }
                    if (!closesOnBack) return false;
                    if (press) playnite.CloseDetails();
                    return true;
                case NagiAction.QuickMenu:
                    return false;
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                    if (press) StepTab(input.Action == NagiAction.NextTab ? 1 : -1);
                    break;
                case NagiAction.Search:
                    if (press) Activate(GameMenuName);
                    break;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    if (acts && actionIndex < RecapIndex)
                        FocusAction(Math.Max(0, Math.Min(RecapIndex - 1, actionIndex + (input.Action == NagiAction.MoveRight ? 1 : -1))));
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
            if (model.RecapOpen) FocusRecap(model.RecapChoice);
            else if (model.Tab == GamePageTab.Trophies && trophyTab.InList) VisualTree.Named<FrameworkElement>(details, TrophyTab.FocusName)?.Focus();
            else if (captureViewer.IsOpen || newsTab.ReaderOpen) FocusMoved?.Invoke();
            else if (model.Tab == GamePageTab.News && newsTab.InList) newsTab.TakeFocus();
            else if (model.Tab == GamePageTab.Captures && capturesTab.InGrid) capturesTab.TakeFocus();
            else if (model.Tab == GamePageTab.Timeline && timelineTab.InDays) timelineTab.TakeFocus();
            else if (model.Screenshots.Zone == GamePageZone.Shots) FocusShot();
            else if (model.Screenshots.Zone == GamePageZone.Similar) FocusSimilar(true);
            else if (model.Screenshots.Zone == GamePageZone.Dlc) FocusDlcTile();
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
            var target = reopenGame;
            reopenGame = null;
            OpenPage(target);
        }

        private async void OpenPage(Guid? target, GameVisit restore = null, ImageSource prepared = null)
        {
            opening = null;
            var resume = nextDlcReturn;
            nextDlcReturn = null;
            if (model != null || !details.IsVisible) return;
            if (!((target ?? playnite.RequestedDetailsGame ?? playnite.SelectedGameId) is Guid id) || !(api.Database.Games.Get(id) is Game game))
            {
                details.BeginAnimation(UIElement.OpacityProperty, null);
                return;
            }

            var ticket = ++opened;
            if (resume?.Page.Info.Game.Id == id && resume.Page.Owner == Profiles?.SignedIn && resume.Modified == game.Modified && settings().SteamDlc && FindPage() != null)
            {
                ResumeDlcPage(resume, game, ticket);
                return;
            }

            OpeningGameId = id;
            var path = game.BackgroundImage;
            var nativeArt = trail.Count == 0 && Uri.TryCreate(path, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
            var picture = nativeArt ? null : prepared ?? await ReadArtwork(path);
            if (ticket != opened || !details.IsVisible) return;
            OpeningGameId = null;
            filled.Clear();
            if (nextTab != GamePageTab.Overview) filled.Add(nextTab);
            trophyTab.Start(nextTrophy, settings().AchievementsOrder);
            closesOnBack = nextClosesOnBack;
            nextClosesOnBack = false;
            timelineTab.Start();
            capturesTab.Start();
            newsTab.Start(game, ShowsNews(game));
            capturePictures.Clear();
            pageCaptures = null;
            var built = Build(game, picture, nativeArt);
            nextTab = GamePageTab.Overview;
            nextTrophy = null;
            var action = nextAction;
            nextAction = null;
            var dlcAt = nextDlc;
            nextDlc = null;
            if (!built)
            {
                details.BeginAnimation(UIElement.OpacityProperty, null);
                return;
            }
            previousBackLabel = live.BackLabel;
            live.BackLabel = model.BackLabel;
            actionIndex = 0;
            overviewGlide?.Reset();
            Reveal(ticket, restore?.Action ?? Array.IndexOf(ActionNames, action), dlcAt);
            returning = restore;
            QueueSimilar();
            _ = details.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ticket != opened) return;
                RefreshScreenshots(screenshotSources.RequestFor(game, StoreCountry()));
            }), DispatcherPriority.Background);
        }

        private void ResumeDlcPage(DlcReturn resume, Game game, int ticket)
        {
            model = resume.Page;
            closesOnBack = nextClosesOnBack;
            nextClosesOnBack = false;
            QueueSimilar();
            pageCaptures = resume.Captures;
            nextAction = null;
            nextDlc = null;
            previousBackLabel = live.BackLabel;
            live.BackLabel = model.BackLabel;
            model.Info.RefreshAction();
            BindPage();
            entrance = details.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ticket != opened || !details.IsVisible) return;
                var scroller = VisualTree.Named<ScrollViewer>(page, DlcName);
                scroller?.Focus();
                if (scroller != null) AlignDlcTile(scroller, model.Screenshots, instant: true);

                // WPF applies the queued scroll offsets during layout. Show the page once the tile's in place.
                entrance = details.Dispatcher.BeginInvoke(new Action(() =>
                {
                    entrance = null;
                    if (ticket != opened || !details.IsVisible) return;
                    RevealBackdrop();
                    FocusMoved?.Invoke();
                    WatchTrailerPreview();
                    NagiLog.Info($"Game page: DLC return restored {game.Name} in {resume.Time.ElapsedMilliseconds} ms");
                    details.Dispatcher.BeginInvoke(new Action(() => RefreshResumedDlcPage(resume.Page, game, ticket)),
                        DispatcherPriority.Background);
                }), DispatcherPriority.Loaded);
            }), DispatcherPriority.Loaded);
        }

        private void RefreshResumedDlcPage(GamePageModel shown, Game game, int ticket)
        {
            if (ticket != opened || shown != model || !IsOpen) return;
            RefreshAgeRating();
            ResumeCounts(shown.Info);
            RefreshDlcOwnership();
            LoadDlc(shown, alreadyShown: true);
            if (!shown.OverviewRead) ReadAddons(shown);
            if (ShowsNews(game)) newsTab.Refresh(game);

            var shots = shown.Screenshots;
            if (shots.IsLoading || shotRequest?.GameId != game.Id || !screenshotSources.IsCurrent(shotRequest))
                RefreshScreenshots(screenshotSources.RequestFor(game, StoreCountry()));
            else
                foreach (var shot in shots.Shots.Where(shot => shot.Picture == null))
                    LoadShotPicture(shot, StorePage.ShotDecodeWidth, ticket, shotRequest, picture => shot.Picture = picture);

            if (shots.HasTrailer && shots.TrailerPicture == null) LoadGameTrailer(shots, game.Id);
        }

        private string StoreCountry() => StoreCurrencies.For(settings().StoreCountry, StoreCurrencies.WindowsRegion()).Country;

        private void Reveal(int ticket, int action, int? dlcAt = null)
        {
            var profile = motion.Profile;
            var offset = profile.Slide ? EntranceTravel : 0;
            var opacity = profile.Slide ? 0.72 : 0.62;
            entrance = details.Dispatcher.BeginInvoke(new Action(() =>
            {
                entrance = null;
                if (ticket != opened || !details.IsVisible) return;
                // The prepared artwork is visible from the first frame. Only the foreground needs to move.
                motion.Reveal(page, y: offset, opacity: opacity, duration: profile.Details);
                RevealBackdrop();
                if (offset != 0) follow?.Invoke(profile.Details.TimeSpan);
                if (dlcAt is int tile && model.Tab == GamePageTab.Overview && model.Screenshots.Dlc.HasDlc)
                {
                    model.Screenshots.FocusDlc(tile);
                    FocusDlcTile(instant: true);
                }
                else FocusAction(action);
                WatchTrailerPreview();
            }), DispatcherPriority.Loaded);
        }

        private void RevealBackdrop()
        {
            if (VisualTree.Named<FrameworkElement>(details, "NagiCardBackdrop")?.IsVisible == true)
                coverScreen?.Invoke(true);
            details.BeginAnimation(UIElement.OpacityProperty, null);
        }

        internal Task<ImageSource> PreviewArtwork() => model?.Artwork != null
            ? Task.FromResult(model.Artwork) : ReadArtwork(model?.Info.Game.BackgroundImage);

        internal async Task<ImageSource> ReadArtwork(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                var fullPath = api.Database.GetFullFilePath(path);
                if (!ArtLoader.IsLocalFile(fullPath)) return null;
                var width = Math.Min(2560, DisplayRate.WidthOf(window));
                var key = fullPath + "|" + System.IO.File.GetLastWriteTimeUtc(fullPath).Ticks + "|" + width;
                var cached = artwork.Get(key);
                if (cached != null) return cached;
                if (artworkLoading.TryGetValue(key, out var pending)) return await pending;
                var load = Task.Run<ImageSource>(() => WallpaperPictures.DecodeAtMost(fullPath, width));
                artworkLoading.Add(key, load);
                try
                {
                    var picture = await load;
                    artwork.Add(key, picture);
                    return picture;
                }
                finally { artworkLoading.Remove(key); }
            }
            catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException || error is ArgumentException)
            {
                NagiLog.Info($"Game page: art unavailable ({error.GetType().Name})");
                return null;
            }
        }

        internal void PrewarmArtwork(Game game)
        {
            if (details == null || string.IsNullOrEmpty(game?.BackgroundImage)) return;
            prewarmArtwork?.Abort();
            prewarmArtwork = details.Dispatcher.BeginInvoke(new Action(() => _ = ReadArtwork(game.BackgroundImage)), DispatcherPriority.Background);
        }

        // The tab the page opens on next, and the trophy focused there; Overview otherwise.
        public void OpenNextOn(GamePageTab tab, Trophy trophy, bool closeOnBack = false)
        {
            nextTab = tab;
            nextTrophy = trophy;
            nextClosesOnBack = closeOnBack;
        }

        internal Action RememberForReopen(Guid gameId)
        {
            var tab = model.Tab;
            var closeOnBack = closesOnBack;
            var visits = trail.Snapshot();
            var profile = trail.Profile;
            var action = ActionNames[Math.Min(actionIndex, ActionNames.Length - 1)];
            var dlcAt = model.Screenshots.Zone == GamePageZone.Dlc ? model.Screenshots.DlcIndex : (int?)null;
            return () =>
            {
                if (profile != trail.Profile) return;
                OpenNextOn(tab, null, closeOnBack);
                nextAction = action;
                nextDlc = dlcAt;
                foreach (var visit in visits) trail.Push(visit);
                if (trail.Count > 0) reopenGame = gameId;
                if (playnite.OpenDetails(visits.FirstOrDefault()?.Parent ?? gameId)) return;
                trail.Clear();
                reopenGame = null;
                OpenNextOn(GamePageTab.Overview, null);
                nextAction = null;
                nextDlc = null;
            };
        }

        public PlayerCounts Counts { get; set; }

        public FriendsOnGames Friends { get; set; }

        public IEnumerable<HomeGame> ShownGames => model == null ? Enumerable.Empty<HomeGame>() : new[] { model.Info };

        internal void CloseImmediately()
        {
            if (closing) Closed();
            if (playnite?.DetailsOpen != true) return;
            immediateClose = true;
            playnite.CloseDetails();
            if (playnite.DetailsOpen) immediateClose = false;
        }

        private void Reopen()
        {
            if (!closing) return;
            Closed();
            if (details.IsVisible) QueueOpening();
        }

        private void BeginClosing()
        {
            closing = true;
            trailerPreview?.EndVisit();
            var ticket = ++opened;
            var profile = motion.Profile;
            var opacity = details.Opacity;
            // Playnite has closed the page logically. Keep its visuals alive while input returns to the revealed section.
            MotionPublisher.Hold(details, UIElement.IsHitTestVisibleProperty, false);
            MotionPublisher.Hold(details, UIElement.VisibilityProperty, Visibility.Visible);
            coverScreen?.Invoke(false);
            live.BackLabel = previousBackLabel;
            glide?.Stop();
            countRefresh?.Stop();

            var fade = motion.Tween(opacity, 0, profile.DetailsExit, ease: exitFade);
            fade.FillBehavior = FillBehavior.HoldEnd;
            fade.Completed += (s, e) =>
            {
                if (ticket == opened) Closed();
            };
            if (profile.Slide && MotionPublisher.TranslationOf(page) is TranslateTransform shift)
            {
                var end = (double)shift.GetAnimationBaseValue(TranslateTransform.YProperty) + EntranceTravel;
                var glideOut = motion.Tween(shift.Y, end, profile.DetailsExit, leaving: true);
                glideOut.FillBehavior = FillBehavior.HoldEnd;
                MotionPublisher.Start(shift, TranslateTransform.YProperty, glideOut);
                follow?.Invoke(profile.DetailsExit.TimeSpan);
            }
            MotionPublisher.Start(details, UIElement.OpacityProperty, fade);
        }

        private void Closed(bool switching = false)
        {
            trail.Invalidate();
            returning = null;
            switchingGame = false;
            if (!switching)
            {
                trail.Clear();
                reopenGame = null;
            }
            trailerPreview?.EndVisit();
            opening?.Abort();
            opening = null;
            OpeningGameId = null;
            entrance?.Abort();
            entrance = null;
            opened++;
            if (!switching) coverScreen?.Invoke(false);
            if (model != null && !closing) live.BackLabel = previousBackLabel;
            previousBackLabel = null;
            details.BeginAnimation(UIElement.OpacityProperty, null);
            page?.BeginAnimation(UIElement.OpacityProperty, null);
            if (page?.RenderTransform is TranslateTransform shift && !shift.IsFrozen)
                shift.BeginAnimation(TranslateTransform.YProperty, null);
            tabBody?.BeginAnimation(UIElement.OpacityProperty, null);
            glide?.Stop();
            glide = null;
            overviewGlide?.Stop();
            overviewGlide = null;
            dlcPictures.Clear();
            captureViewer.Close();
            newsTab.Stop();
            model = null;
            closesOnBack = false;
            // The hidden HTML view otherwise keeps rendering the last description when the palette changes.
            if (page != null) page.DataContext = null;
            pageCaptures = null;
            countRefresh?.Stop();
            Counts?.Leave(PlayerCounts.Page);
            if (closing)
            {
                details.BeginAnimation(UIElement.VisibilityProperty, null);
                details.BeginAnimation(UIElement.IsHitTestVisibleProperty, null);
                closing = false;
            }
            immediateClose = false;
        }

        private bool Build(Game game, ImageSource picture, bool nativeArt)
        {
            if (FindPage() == null)
            {
                NagiLog.Info("Game page: the details view has no " + PageName);
                return false;
            }

            var candidates = PageTabs.For(settings().Timeline, ShowsNews(game));
            var tab = model?.Tab ?? nextTab;
            if (!candidates.Contains(tab)) tab = GamePageTab.Overview;
            var info = new HomeGame(game, key => details.TryFindResource(key) as Geometry)
            {
                LogoPath = HomeGame.LogoPathFor(api, game)
            };
            info.RefreshMeta(DateTime.Now);
            info.RefreshAction();
            info.LoadLogo();
            var source = GameFactSource.From(game);
            var markup = game.Description;
            var textOnly = DescriptionImages.WithoutImages(markup);
            var aboutFacts = GameFacts.About(source);
            var hasDescription = !string.IsNullOrWhiteSpace(markup);
            if (hasDescription || aboutFacts.Count > 0) filled.Add(GamePageTab.About);
            var tabs = PageTabs.Shown(candidates, filled.Contains, tab);
            var previous = model;
            if (actionIndex == 2) actionIndex = 0;
            model = new GamePageModel(info, previous?.BackLabel ?? (trail.Count > 0 ? trail.ParentName : backLabel()), GameFacts.Card(source), aboutFacts,
                hasDescription, ShowTab, trophyTab.Model, tabs, timelineTab.Model, previous?.Screenshots, capturesTab.Model, captureViewer.Model,
                newsTab.Model, newsTab.Reader)
            {
                Owner = Profiles?.SignedIn,
                Tab = tab,
                Artwork = picture,
                UsesNativeArtwork = nativeArt,
                Description = textOnly,
                DescriptionWithImages = textOnly == markup ? null
                    : new Lazy<Task<string>>(() => Task.Run(() => descriptionImages.WithLoadedImages(markup))),
                Highlight = previous?.Highlight,
                LatestNews = previous?.LatestNews
            };
            RefreshAgeRating();
            ShowLargeTrophy(nameof(TrophyTabModel.Detail));
            if (tab == GamePageTab.Timeline) ShowTimeline();
            if (tab == GamePageTab.Captures) capturesTab.Show(PageCaptures());
            LoadGameTrailer(model.Screenshots, game.Id);
            BindPage();
            if (model.IsAbout) LoadDescription(model);
            ReadAddons(model);
            LoadDlc(model);
            Friends?.Apply(info);
            ResumeCounts(info);
            NagiLog.Info($"Game page: {game.Name}, {model.InstallText}, from {model.BackLabel}, facts {model.Facts.Count}, about {model.AllFacts.Count}");
            return true;
        }

        private void BindPage()
        {
            page.DataContext = model;
            // The tab pill sits on the page's tab once its buttons are laid out.
            details.Dispatcher.BeginInvoke(new Action(() => SlidingPill.In(page, SlidingPill.ChipPillName, motion)?.Follow()),
                DispatcherPriority.Loaded);
            tabBody = VisualTree.Named<FrameworkElement>(page, TextEntrance.AsideName);
            if (glide == null && VisualTree.Named<ScrollViewer>(page, AboutScrollName) is ScrollViewer about)
                glide = new ScrollGlide(about, motion);
            if (overviewGlide == null && VisualTree.Named<ScrollViewer>(page, OverviewName) is ScrollViewer overview)
            {
                overviewGlide = new ScrollGlide(overview, motion);
                if (overview.Content is UIElement rows && rows != overviewRows)
                {
                    overviewRows = rows;
                    if (rows is FrameworkElement content) content.SizeChanged += AlignSimilar;
                    // Only explicit row navigation should move Overview.
                    rows.AddHandler(FrameworkElement.RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler((s, e) => e.Handled = true));
                }
            }
        }

        private void ResumeCounts(HomeGame info)
        {
            Counts?.Show(PlayerCounts.Page, info);
            if (countRefresh == null)
            {
                countRefresh = new DispatcherTimer(DispatcherPriority.Background, details.Dispatcher) { Interval = TimeSpan.FromSeconds(60) };
                countRefresh.Tick += (s, e) => Counts?.Refresh(PlayerCounts.Page);
            }

            countRefresh.Stop();
            countRefresh.Start();
        }

        // A metadata download or an install changes the game while its page is open.
        private void Rebuild(Guid id)
        {
            if (!IsOpen || model.Info.Game.Id != id) return;
            var game = api.Database.Games.Get(id);
            if (game != null && Build(game, model.Artwork, model.UsesNativeArtwork))
            {
                Focus();
                WatchTrailerPreview();
            }
        }

        internal void RefreshAgeRating() =>
            model?.Info.ApplyAgeRating(settings().ShowAgeRating, id => api.Database.AgeRatings.Get(id)?.Name);

        internal void ApplyTrailerPreviewSettings(NagiSettings effective)
        {
            if (trailerPreview != null) trailerPreview.StartAudible = effective.TrailerPreviewSound;
            var enabled = TrailerPreviewVisit.Enabled(effective, TrailerAutoplay.GameInfo);
            var shots = model?.Screenshots;
            var preview = shots == null ? null : PreviewPathFor(model.Info.Game.Id);
            if (enabled == trailerPreviewsEnabled && preview == shots?.PreviewPath) return;
            trailerPreviewsEnabled = enabled;
            if (shots != null) shots.PreviewPath = preview;
            WatchTrailerPreview();
        }

        private string PreviewPathFor(Guid gameId) =>
            GameTrailer.PreviewPath(api.Paths.ConfigurationPath, gameId, settings().TrailerPreviewVideo);

        internal void InterruptTrailerPreview()
        {
            trailerPreview?.Interrupt();
            if (trailerPreview != null) RefreshPreviewGameState();
        }

        internal void ReleaseTrailerPreview()
        {
            trailerPreview?.Dispose();
            trailerPreview = null;
        }

        private void RefreshPreviewGameState()
        {
            hasActiveGame = api.Database.Games.Any(game => game.IsLaunching || game.IsRunning);
            trailerPreview?.Refresh();
        }

        private void WatchTrailerPreview()
        {
            if (trailerPreview == null) return;
            var path = trailerPreviewsEnabled && IsOpen && entrance == null ? model.Screenshots.PreviewPath : null;
            var host = path == null ? null : VisualTree.Named<Grid>(details, TrailerPreviewHostName);
            trailerPreview.Watch(host, path, model?.Tab == GamePageTab.Overview);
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
                    if (shown != model || !IsOpen) return;
                    if (set != null && set.Total > 0) Filled(GamePageTab.Trophies);
                    shown.Info.Trophies = trophies;
                    shown.TrophyGrades = GameTrophyText.Grades(set);
                    shown.TrophyLastUnlock = TrophyText.LastUnlock(set?.LastUnlock, DateTime.Now);
                    trophyTab.Use(set);
                    ReadHighlight(shown, set);
                    shown.Beat = BeatCard.For(times, settings().HltbTimes, game.Playtime);
                    NagiLog.Info($"Game page: {game.Name} cards: times {(shown.Beat != null ? "yes" : "no")}, facts {(shown.HasFacts ? "yes" : "no")}, trophies {(trophies != null ? trophies.Text : "no")}");
                }), DispatcherPriority.Background);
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
                if (shown != model || !IsOpen) return;
                if (media?.Count > 0) Filled(GamePageTab.Captures);
                var card = GameHighlight.For(set?.Trophies, media, history, DateTime.Now);
                shown.Highlight = card;
                var played = shown.Info.Game;
                shown.Recap = WelcomeBack.From(DateTime.UtcNow, played.LastActivity, played.IsRunning || played.IsLaunching,
                    history, set?.Trophies, media, played.Playtime);
                shown.Recap?.UpdateBeat(shown.Beat);
                RefreshRecap(shown);
                if (shown.HasRecap && shown.Recap.Preview != null)
                    LoadRecapPicture(shown.Recap.Preview);
                shown.OverviewRead = true;
                if (card.Unlock != null) icons.Load(new[] { card.Unlock }, details.Dispatcher);
                if (settings().Timeline && !filled.Contains(GamePageTab.Timeline))
                {
                    var game = shown.Info.Game;
                    var playtime = game.Playtime;
                    var added = game.Added;
                    var hasDays = await Task.Run(() => GameTimeline.Build(history, set?.Trophies, playtime, added, media).Days.Count > 0);
                    if (shown != model || !IsOpen) return;
                    if (hasDays) Filled(GamePageTab.Timeline);
                }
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
                    var hadMedia = shots.HasMedia;
                    shots.Show(found);
                    if (!hadMedia && shots.HasMedia && model.Tab == GamePageTab.Overview)
                        motion.Reveal(VisualTree.Named<FrameworkElement>(page, MediaRowName), opacity: 0, duration: motion.Profile.Chip);
                    // The media row arriving above a focused DLC row pushes it down; keep it on screen.
                    if (!hadMedia && shots.Zone == GamePageZone.Dlc) FocusDlcTile(instant: true);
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

        internal void RefreshTrailer(Guid gameId)
        {
            if (model?.Info.Game.Id != gameId) return;
            var shots = model.Screenshots;
            if (shots.TrailerPath != null) capturePictures.ForgetClipTile(shots.TrailerPath);
            trailerPreview?.EndVisit();
            LoadGameTrailer(shots, gameId, replaced: true);
            WatchTrailerPreview();
        }

        private async void LoadGameTrailer(GamePageShots shots, Guid gameId, bool replaced = false)
        {
            var configuration = api.Paths.ConfigurationPath;
            var steam = GameTrailer.SteamFor(configuration, gameId);
            var path = steam?.Stream.AbsoluteUri ?? GameTrailer.PathFor(configuration, gameId);
            shots.PreviewPath = PreviewPathFor(gameId);
            if ((!shots.SetTrailer(path, replaced) && shots.TrailerPicture != null) || path == null) return;
            var revision = shots.TrailerRevision;
            try
            {
                ImageSource picture = steam == null ? await capturePictures.ClipTile(path) :
                    steam.Thumbnail == null ? null : await storePictures.Decode(steam.Thumbnail.AbsoluteUri, StorePage.ShotDecodeWidth);
                if (picture != null && model?.Screenshots == shots && shots.TrailerRevision == revision)
                    shots.TrailerPicture = picture;
            }
            catch (Exception error) { NagiLog.Error("Game page: trailer thumbnail failed", error); }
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
            var below = shots.HasMedia ? ShotsName : shots.Dlc.HasDlc ? DlcName : shots.HasSimilar ? SimilarName : null;
            if (before == GamePageZone.Actions && (input.Action != NagiAction.MoveDown || below == null
                || VisualTree.Named<FrameworkElement>(details, below) == null)) return false;
            var index = shots.ShotIndex;
            var tile = shots.DlcIndex;
            var similar = shots.SimilarIndex;
            if (!shots.Handle(input, StepTab, PlayTrailer, OpenDlc, OpenSimilar, model.HasOneTab)) return false;
            if (model?.Screenshots != shots) return true;
            if (similar == shots.SimilarIndex && before == shots.Zone && index == shots.ShotIndex && tile == shots.DlcIndex) return true;
            trailerPreview?.Refresh();
            if ((before == GamePageZone.Dlc || before == GamePageZone.Similar)
                && shots.Zone != GamePageZone.Dlc && shots.Zone != GamePageZone.Similar) overviewGlide?.GlideTo(0);

            if (shots.Zone == GamePageZone.Actions)
                FocusAction(input.Action == NagiAction.MoveUp ? actionIndex : 0);
            else if (shots.Zone == GamePageZone.Shots) FocusShot();
            else if (shots.Zone == GamePageZone.Dlc) FocusDlcTile();
            else if (shots.Zone == GamePageZone.Similar) FocusSimilar(false);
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

        private async void LoadDlc(GamePageModel shown, bool alreadyShown = false)
        {
            var game = shown.Info.Game;
            if (dlc == null || !settings().SteamDlc || !GameDlc.Eligible(game)) return;
            var country = StoreCountry();
            if (dlc.TryGetCached(game, country, out var kept, out var fresh))
            {
                if (!alreadyShown) ShowDlc(shown, kept, false);
                if (fresh) return;
            }

            try
            {
                var read = await dlc.For(game, country);
                if (shown == model && IsOpen && read != kept) ShowDlc(shown, read, true);
            }
            catch (Exception e)
            {
                NagiLog.Error("Game page: DLC unavailable", e);
            }
        }

        private void ShowDlc(GamePageModel shown, DlcRead read, bool arriving)
        {
            var shots = shown.Screenshots;
            var hadDlc = shots.Dlc.HasDlc;
            var wasInRow = shots.Zone == GamePageZone.Dlc;
            shots.ShowDlc(read);
            if (wasInRow && shots.Zone == GamePageZone.Actions)
            {
                overviewGlide?.GlideTo(0);
                FocusAction(0);
            }
            if (!shots.Dlc.HasDlc) return;
            LoadDlcPictures(shots);
            RefreshDlcOwnership();
            NagiLog.Info($"Game page: {shown.Info.Name} DLC {shots.Dlc.Tiles.Count} of {read.Total}");
            if (arriving && !hadDlc && shown.Tab == GamePageTab.Overview)
                motion.Reveal(VisualTree.Named<FrameworkElement>(page, DlcRowName), opacity: 0, duration: motion.Profile.Chip);
        }

        internal void RefreshDlcOwnership()
        {
            var row = model?.Screenshots.Dlc;
            if (row == null) return;
            var tiles = row.Tiles;
            var revision = dlcOwnership.Revision;
            foreach (var tile in tiles)
            {
                tile.DlcOwned = dlcOwnership.Kept(tile.Game.AppId, out var fresh) == true;
                if (!fresh) ResolveDlcOwnership(tile, tiles, revision);
            }
        }

        private async void ResolveDlcOwnership(StoreTile tile, IReadOnlyList<StoreTile> tiles, int revision)
        {
            var owned = await dlcOwnership.Check(tile.Game.AppId);
            if (revision == dlcOwnership.Revision && model?.Screenshots.Dlc.Tiles == tiles)
                tile.DlcOwned = owned == true;
        }

        // Pictures for the tiles on screen and a few past the focused one.
        private void LoadDlcPictures(GamePageShots shots)
        {
            var tiles = shots.Dlc.Tiles;
            var last = Math.Min(tiles.Count - 1, shots.DlcIndex + DlcPicturesAhead);
            for (var i = 0; i <= last; i++)
            {
                var tile = tiles[i];
                if (tile.Picture != null || string.IsNullOrEmpty(tile.Game.Picture) || !dlcPictures.Add(tile)) continue;
                storePictures.Decode(tile.Game.Picture, StoreScreen.TileDecodeWidth).ContinueWith(task =>
                {
                    if (task.IsFaulted) NagiLog.Error("Game page: DLC picture failed", task.Exception);
                    if (task.Status != TaskStatus.RanToCompletion || task.Result == null) return;
                    details.Dispatcher.BeginInvoke(new Action(() => tile.Picture = task.Result));
                }, TaskScheduler.Default);
            }
        }

        private void FocusDlcTile(bool instant = false)
        {
            var shots = model.Screenshots;
            var scroller = VisualTree.Named<ScrollViewer>(details, DlcName);
            scroller?.Focus();
            FocusMoved?.Invoke();
            LoadDlcPictures(shots);
            if (scroller == null) return;
            details.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (model?.Screenshots != shots || shots.Zone != GamePageZone.Dlc) return;
                AlignDlcTile(scroller, shots, instant);
            }), DispatcherPriority.Loaded);
        }

        private void AlignDlcTile(ScrollViewer scroller, GamePageShots shots, bool instant)
        {
            // Returning from the Store can target a DLC tile outside the realized containers.
            var offset = DlcOffset(shots.DlcIndex, scroller.HorizontalOffset, scroller.ViewportWidth);
            if (offset != scroller.HorizontalOffset) scroller.ScrollToHorizontalOffset(offset);
            ShowOverviewRow(DlcRowName, instant);
        }

        internal static double DlcOffset(int index, double offset, double viewport)
        {
            const double ring = 10;
            var left = index * StoreGrid.TileStride;
            var right = left + StoreGrid.TileWidth;
            if (left - ring < offset) return Math.Max(0, left - ring);
            return Math.Max(offset, right + ring - viewport);
        }

        private void ShowOverviewRow(string rowName, bool instant)
        {
            var overview = VisualTree.Named<ScrollViewer>(page, OverviewName);
            var row = VisualTree.Named<FrameworkElement>(page, rowName);
            if (overview == null || row == null || overviewGlide == null || !VisualTree.IsInside(overview, row)) return;
            var bottom = row.TransformToAncestor(overview).Transform(new Point(0, row.ActualHeight)).Y + overview.VerticalOffset;
            var target = bottom + OverviewRowRoom - overview.ViewportHeight;
            if (instant) overviewGlide.JumpTo(target);
            else overviewGlide.GlideTo(target);
        }

        private void OpenDlc(StoreTile tile)
        {
            if (tile == null || model == null || DlcStorePageRequested == null) return;
            var name = model.Info.Name;
            var resume = new DlcReturn { Page = model, Modified = model.Info.Game.Modified, Captures = pageCaptures };
            var reopen = RememberForReopen(model.Info.Game.Id);
            NagiLog.Info($"Game page: DLC {tile.Game.AppId} of {name}");
            CloseImmediately();
            DlcStorePageRequested(new StoreOrigin(name, () =>
            {
                resume.Time.Start();
                nextDlcReturn = resume;
                reopen();
                if (!playnite.DetailsOpen) nextDlcReturn = null;
            }, isDlc: true), new StoreTile(tile.Game.Copy(), false) { Picture = tile.Picture });
        }

        private void OnDlcClicked(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || model?.Tab != GamePageTab.Overview || !InFront || MediaOpen || newsTab.ReaderOpen
                || !(e.OriginalSource is FrameworkElement element) || !(element.DataContext is StoreTile tile)) return;
            var tiles = model.Screenshots.Dlc.Tiles;
            for (var at = 0; at < tiles.Count; at++)
            {
                if (tiles[at] != tile) continue;
                e.Handled = true;
                model.Screenshots.FocusDlc(at);
                OpenDlc(tile);
                return;
            }
        }

        private void ShowLargeTrophy(string changed)
        {
            if (changed != nameof(TrophyTabModel.Detail) || model == null) return;
            model.LargeTrophy = trophyTab.Model.Detail ?? timelineTab.Model.Detail;
            trailerPreview?.Refresh();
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

        private bool ShowsNews(Game game) => settings().SteamNews && GameNews.Eligible(game);

        private void Filled(GamePageTab tab)
        {
            if (!filled.Add(tab) || model == null || !IsOpen) return;
            var order = PageTabs.Shown(PageTabs.For(settings().Timeline, ShowsNews(model.Info.Game)), filled.Contains, model.Tab);
            if (order.SequenceEqual(model.TabOrder)) return;
            model.ShowTabs(order);
            details.Dispatcher.BeginInvoke(new Action(() => SlidingPill.In(page, SlidingPill.ChipPillName, motion)?.Follow()),
                DispatcherPriority.Loaded);
            FocusMoved?.Invoke();
        }

        private void ShowLatestNews(NewsItem latest)
        {
            if (model == null || !IsOpen) return;
            var arriving = !model.HasLatestNews && latest != null;
            model.LatestNews = latest;
            RefreshRecap(model);
            if (arriving && model.Tab == GamePageTab.Overview)
                motion.Reveal(VisualTree.Named<FrameworkElement>(page, NewsCardName), opacity: 0, duration: motion.Profile.Chip);
        }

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
            var order = model.TabOrder.ToList();
            var direction = Math.Sign(order.IndexOf(tab) - order.IndexOf(model.Tab));
            if (model.Tab == GamePageTab.Trophies) trophyTab.TabLeft();
            var wasInShots = model.Screenshots.Zone != GamePageZone.Actions;
            model.Screenshots.ReturnToActions();
            model.Tab = tab;
            WatchTrailerPreview();
            SlidingPill.In(page, SlidingPill.ChipPillName, motion)?.Follow();
            if (model.IsAbout) LoadDescription(model);
            if (tab == GamePageTab.Timeline) ShowTimeline();
            else timelineTab.TabLeft();
            if (tab == GamePageTab.Captures) capturesTab.Show(PageCaptures());
            else capturesTab.TabLeft();
            if (tab != GamePageTab.News) newsTab.TabLeft();
            glide?.Reset();
            overviewGlide?.Reset();
            motion.SlideTab(tabBody, direction, follow);
            if (wasInShots || actionIndex == RecapIndex) FocusAction(0);
            else FocusMoved?.Invoke();
        }

        private void FocusAction(int at)
        {
            if (model == null || model.RecapOpen) return;
            actionIndex = model.ActionAt(at);
            VisualTree.Named<Control>(details, ActionNames[actionIndex])?.Focus();
            FocusMoved?.Invoke();
        }

        private void Activate(string action)
        {
            var game = model?.Info.Game;
            if (game == null) return;
            if (action == RecapName)
            {
                if (model.OffersRecap)
                {
                    model.OpenRecap();
                    AnimateRecap();
                    trailerPreview?.Refresh();
                    FocusRecap(GamePageModel.RecapMain);
                }
                return;
            }
            if (action == GameMenuName)
            {
                playnite.OpenGameMenu(game.Id, Focus);
                trailerPreview?.Refresh();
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
            trailerPreview?.Interrupt(manual: true);
            Trailer.Open(shots.TrailerPath, model.Info.Name, () =>
            {
                if (model?.Screenshots == shots && model.Tab == GamePageTab.Overview) FocusShot();
            });
        }

        private void OnClicked(object sender, RoutedEventArgs e)
        {
            if (!(e.OriginalSource is FrameworkElement element)) return;
            if (switchingGame) return;
            if (model?.RecapOpen == true)
            {
                e.Handled = true;
                ChooseRecap(element.Name);
                return;
            }
            if (element.DataContext is SimilarGame match && InFront && !MediaOpen && model.Tab == GamePageTab.Overview)
            {
                e.Handled = true;
                OpenSimilar(match);
                return;
            }
            if (element.Name == BackName)
            {
                e.Handled = true;
                if (InFront && !MediaOpen && !newsTab.ReaderOpen) BackToGame();
                return;
            }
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

        public void JumpTo(double offset)
        {
            Stop();
            target = Math.Max(0, Math.Min(scroller.ScrollableHeight, offset));
            scroller.ScrollToVerticalOffset(target);
        }

        public void Reset() => JumpTo(0);

        public void Stop() => scroller.BeginAnimation(OffsetProperty, null);
    }
}
