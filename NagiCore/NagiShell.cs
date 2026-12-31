using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    public enum NagiScreen { Home, Library, Friends, Trophies, Store, Activity, Hub }

    // Which screen shows, and the top bar above it. Library uses Playnite's own game list with Nagi's shortcuts.
    public sealed class NagiShell
    {
        public const string LibraryListName = "PART_ListGameItems";

        private static readonly string[] HomeParts = { HomeScreen.HostName };
        private static readonly string[] LibraryParts = { "NagiLibraryView", LibraryScreen.HostName, "NagiLibraryFooter" };
        private static readonly string[] FriendsParts = { FriendsScreen.HostName };
        private static readonly string[] TrophiesParts = { TrophiesScreen.HostName };
        private static readonly string[] StoreParts = { StoreScreen.HostName };
        private static readonly string[] ActivityParts = { ActivityScreen.HostName };
        private static readonly TimeSpan QuietRefresh = TimeSpan.FromMilliseconds(80);

        private readonly LiveState live;
        private readonly HomeScreen home;
        private readonly LibraryScreen library;
        private GalleryScreen gallery => library.Gallery;
        private readonly TopBar topBar;
        private readonly HintBar hints;
        private readonly SettingsScreen settings;
        private readonly ThemesScreen themes;
        private readonly WizardPreferences wizardPreferences;
        private readonly QuickMenu quickMenu;
        private readonly MotionPublisher motion;
        private readonly SectionMotion sectionMotion;
        private SlidingPill sectionPill;
        private readonly GamePage page;
        private readonly RunningView runningView;
        private readonly ProfilesScreen profiles;
        private readonly InputRouter input;
        private Window window;
        private FrameworkElement homeArt;
        private FrameworkElement libraryArt;
        private FrameworkElement mainBackdrop;
        private FrameworkElement artGround;

        internal bool WallpaperVisible
        {
            get
            {
                if (window?.IsVisible != true || window.WindowState == WindowState.Minimized || RunningViewOpen ||
                    home.TrailerPreviewActive || page.TrailerPreviewActive || profiles.IsOpen && !themes.IsOpen) return false;
                if (themes.IsOpen || settings.IsOpen) return true;
                if (page.IsOpen) return page.ShowsWallpaper;
                return artGround?.Opacity < 1;
            }
        }
        private FrameworkElement[] coveredSection = Array.Empty<FrameworkElement>();
        private FrameworkElement topBarElement;
        private FrameworkElement gameImagePicker;
        private FrameworkElement idleOverlay;
        private LibraryFocus libraryFocus;
        private readonly Dictionary<NagiScreen, Action> refresh = new Dictionary<NagiScreen, Action>();
        private readonly DispatcherTimer refreshTimer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly DispatcherTimer prewarmHold = new DispatcherTimer(DispatcherPriority.Background);
        private bool prewarmStepQueued;
        private readonly Dictionary<NagiScreen, FrameworkElement[]> sectionParts = new Dictionary<NagiScreen, FrameworkElement[]>();
        private SectionPrewarm prewarm;
        private bool homeReady;
        private bool restoreOnActivate;
        private PlayniteMain playnite;
        private FriendsScreen friends;
        private SteamSignInScreen signIn;
        private ChatScreen chat;
        private TrophiesScreen trophies;
        private Action returnFromAchievements;
        private bool restoreFocusAfterMenus;
        private StoreScreen store;
        private ActivityScreen activity;
        internal HubScreen Hub { get; set; }
        internal SettingsStore Preferences { get; set; }
        internal void StartSection(bool switching = false)
        {
            var target = HubLayout.Destination(Preferences.Current, topBar.VisibleSections, switching, homeReady);
            if (switching || Current != target) Show(target, 0, animate: false, focus: false);
        }
        private CompanionAddonsCard companionAddons;
        private bool companionFromSettings;
        private IncomingCallDialog incomingCall;

        internal void UseIncomingCalls(IncomingCallDialog dialog)
        {
            incomingCall = dialog;
            dialog.HintsChanged += ShowHints;
            dialog.Closed += previous =>
            {
                // Whatever was open under the dialog keeps its own place.
                // A game may be in front by now, so Nagi takes the focus only when the player comes back.
                if (!window.IsActive) restoreOnActivate = true;
                else if (previous == null || !previous.IsVisible || !previous.IsEnabled || !previous.Focus()) FocusContent();
                ShowHints();
            };
        }

        internal CompanionAddonsCard CompanionAddons
        {
            get => companionAddons;
            set
            {
                companionAddons = value;
                value.FocusMoved += ShowHints;
            }
        }

        // The card opened from Nagi settings > About sits over the settings screen, which takes focus back when it closes.
        internal void OpenCompanionAddons(bool fromSettings)
        {
            if (companionAddons == null || companionAddons.IsOpen) return;
            // Open publishes the initial focus hints synchronously.
            companionFromSettings = fromSettings;
            companionAddons.Open(fromSettings);
        }

        internal void CompanionAddonsClosed()
        {
            if (companionFromSettings && settings.IsOpen) settings.RestoreFocus();
            else FocusContent();
            ShowHints();
        }

        public NagiShell(LiveState live, InputRouter input, HomeScreen home, LibraryScreen library, TopBar topBar, HintBar hints,
            SettingsScreen settings, QuickMenu quickMenu, MotionPublisher motion, GamePage page, RunningView runningView, ProfilesScreen profiles,
            ThemesScreen themes, WizardPreferences wizardPreferences, Action<TimeSpan> followMotion = null)
        {
            refreshTimer.Tick += (s, e) => RefreshCurrent();
            prewarmHold.Tick += (s, e) =>
            {
                prewarmHold.Stop();
                QueuePrewarm();
            };
            this.live = live;
            this.home = home;
            this.library = library;
            this.topBar = topBar;
            this.hints = hints;
            this.settings = settings;
            this.quickMenu = quickMenu;
            this.motion = motion;
            sectionMotion = new SectionMotion(motion, followMotion);
            this.page = page;
            home.ArtworkSelected = page.PrewarmArtwork;
            library.ArtworkSelected = page.PrewarmArtwork;
            this.runningView = runningView;
            this.profiles = profiles;
            this.themes = themes;
            this.wizardPreferences = wizardPreferences;
            this.input = input;
            live.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(LiveState.IntroVisibility)) home.RefreshTrailerPreview();
            };
            topBar.Picked += Switch;
            settings.LoadGameArt = SelectedArtwork;
            settings.PlaceName = PlaceName;
            themes.PlaceName = PlaceName;
            settings.FocusMoved += ShowHints;
            wizardPreferences.FocusMoved += ShowHints;
            themes.FocusMoved += ShowHints;
            themes.Closed += () =>
            {
                // From the Quick menu B goes back to the screen under it; from Nagi settings, back to them.
                if (quickMenu.ForgetReturn(QuickAction.Themes))
                {
                    restoreFocusAfterMenus = false;
                    FocusContent();
                }
                ShowHints();
            };
            quickMenu.FocusMoved += ShowHints;
            quickMenu.Closed += () =>
            {
                if (restoreFocusAfterMenus)
                {
                    restoreFocusAfterMenus = false;
                    window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (window.IsActive && ChatInFront && chat?.IsOpen != true) FocusContent();
                    }), DispatcherPriority.Input);
                }
                ShowHints();
            };
            settings.Closed += () =>
            {
                if (!quickMenu.ReturnFromSettings(settings.RestartPending))
                {
                    restoreFocusAfterMenus = false;
                    FocusContent();
                }
                ShowHints();
            };
            home.HandedToPlaynite += () => restoreOnActivate = true;
            page.FocusMoved += ShowHints;
            runningView.FocusMoved += ShowHints;
            runningView.Left += AfterRunningView;
            profiles.FocusMoved += ShowHints;
            profiles.SignedIn += ShowSignedInHome;
            profiles.Closed += () =>
            {
                if (!quickMenu.ResumeFrom(QuickAction.EditProfile)) FocusContent();
                ShowHints();
            };
            input.CanHoldView = () => LibraryInFront() && (gallery?.Open == true ? !gallery.Modal && !InTopBar() : library.CanHoldView)
                || SectionInFront(NagiScreen.Trophies) && !InTopBar() && trophies?.CanHoldView == true;
            input.CanHoldLibraryFilters = () => LibraryInFront() && library.CanOpenFilters;
            library.NativeFiltersChanged += () =>
            {
                if (!library.FiltersOpen) input.Forget();
                ShowHints();
            };
            input.Listen(Handle, button => ScreenInFront() && (Current != NagiScreen.Library || gallery?.Active == true || button == PadButton.View || store?.IsFromElsewhere == true));
            topBar.SetCurrent(Current);
        }

        public ControllerBattery Battery { get; set; }

        public TrailerPlayer Trailer { get; set; }

        public GamePauser Pauser { get; set; }

        public RunningGames Running { get; set; }

        // Guide in a game brings Playnite up, and the same press reaches Nagi a moment later: it must not send the player
        // straight back. Playnite also comes up for every Guide press it sees while in the back, so Nagi acts on the
        // release, once Playnite has seen the press while in front.
        private static readonly TimeSpan GuideEcho = TimeSpan.FromMilliseconds(600);
        private static readonly TimeSpan ComingUp = TimeSpan.FromSeconds(1);
        private bool guideEcho;

        // Playnite handles the Guide button after Nagi and comes up again when it sees it while in the back: the game is
        // given the front once Playnite is done with the press.
        private static readonly TimeSpan GuideHandedOver = TimeSpan.FromMilliseconds(150);
        private DispatcherTimer backToGame;
        private static readonly TimeSpan GameSettled = TimeSpan.FromSeconds(5);
        private DateTime broughtUp;

        public void UseFriends(FriendsScreen friendsScreen, SteamSignInScreen signInScreen, ChatScreen chatScreen)
        {
            friends = friendsScreen;
            refresh[NagiScreen.Friends] = friends.RefreshAfterSwitch;
            signIn = signInScreen;
            chat = chatScreen;
            chat.FocusMoved += ShowHints;
            chat.Closed += ShowHints;
            friends.FocusMoved += ShowHints;
            friends.SignInRequested += signIn.Open;
            friends.GameRequested += gameId =>
            {
                if (playnite == null) return;
                page.OpenNextOn(GamePageTab.Overview, null);
                if (playnite.OpenDetails(gameId)) restoreOnActivate = true;
            };
            friends.StoreGameRequested += game => store?.OpenFrom(
                new StoreOrigin(Words.Say("NagiCoreTextFriends"), FocusAfterStorePage),
                new StoreTile(new StoreGame { AppId = game.AppId, Name = game.Name }, false) { Picture = game.Picture }, loadOffer: true);
            signIn.FocusMoved += ShowHints;
            signIn.Closed += approved =>
            {
                if (!settings.IsOpen) FocusContent();
                ShowHints();
            };
        }

        public void UseTrophies(TrophiesScreen trophiesScreen)
        {
            trophies = trophiesScreen;
            refresh[NagiScreen.Trophies] = trophies.RefreshAfterSwitch;
            trophies.FocusMoved += ShowHints;
            home.AchievementsRequested += gameId => OpenAchievements(gameId, home.FocusAchievements);
            trophies.PageClosed += () =>
            {
                var restore = returnFromAchievements;
                returnFromAchievements = null;
                if (restore != null) restore();
                else ReconcileSectionVisibility();
            };
            trophies.GameRequested += (gameId, _) =>
            {
                if (playnite == null) return;
                page.OpenNextOn(GamePageTab.Overview, null);
                if (playnite.OpenDetails(gameId)) restoreOnActivate = true;
            };
        }

        private void OpenAchievements(Guid gameId, Action afterClose)
        {
            if (trophies?.CanOpenGame != true)
            {
                afterClose?.Invoke();
                return;
            }

            var previous = Current;
            var reopenPage = page.IsOpen ? page.RememberForReopen(gameId) : null;
            if (reopenPage != null) page.CloseImmediately();
            if (Current != NagiScreen.Trophies) Show(NagiScreen.Trophies, 0);

            if (!trophies.OpenGame(gameId))
            {
                if (Current != previous) Show(previous, 0);
                reopenPage?.Invoke();
                afterClose?.Invoke();
                return;
            }

            returnFromAchievements = () =>
            {
                if (!topBar.IsVisible(previous))
                {
                    ShowSectionFallback();
                    return;
                }

                if (Current != previous) Show(previous, 0);
                reopenPage?.Invoke();
                afterClose?.Invoke();
            };
        }

        public void UseStore(StoreScreen storeScreen)
        {
            store = storeScreen;
            refresh[NagiScreen.Store] = store.RefreshAfterSwitch;
            store.FocusMoved += ShowHints;
            page.DlcStorePageRequested += (origin, tile) => store.OpenFrom(origin, tile);
            store.ElsewherePageClosed += back =>
            {
                (back ?? FocusAfterStorePage)();
                ShowHints();
            };
            store.Page.Closed += _ =>
            {
                if (Current == NagiScreen.Store) ReconcileSectionVisibility();
            };
            store.Page.PlayRequested += gameId =>
            {
                if (playnite == null) return;
                page.OpenNextOn(GamePageTab.Overview, null);
                if (playnite.OpenDetails(gameId)) restoreOnActivate = true;
            };
        }

        private void FocusAfterStorePage()
        {
            if (ReconcileSectionVisibility()) return;
            if (window?.IsActive == true) FocusContent();
            else restoreOnActivate = true;
        }

        public void UseActivity(ActivityScreen activityScreen)
        {
            activity = activityScreen;
            activity.Hints = hints;
            refresh[NagiScreen.Activity] = activity.RefreshAfterEntry;
            activity.FocusMoved += ShowHints;
            activity.FocusEmpty += FocusTopBar;
            activity.CanFocus = () => Current == NagiScreen.Activity && ChatInFront && !page.IsOpen && !RunningViewOpen
                && (chat == null || !chat.IsOpen);
            activity.OpenGame = (gameId, tab, achievement, fromMilestone) =>
            {
                if (playnite == null) return false;
                page.OpenNextOn(tab, achievement, fromMilestone);
                if (playnite.OpenDetails(gameId)) return true;
                page.OpenNextOn(GamePageTab.Overview, null);
                return false;
            };
        }

        internal void OpenHubItem(HubCard card, HubTarget target)
        {
            if (Current != NagiScreen.Hub || Hub.Editing) return;
            switch (target)
            {
                case HubTarget.Friends: Switch(NagiScreen.Friends); return;
                case HubTarget.Activity: Switch(NagiScreen.Activity); return;
                case HubTarget.Replay:
                    var period = card.Replay.Period;
                    Switch(NagiScreen.Activity, remember: false);
                    window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        // B goes back to the Hub widget, as it does from a Hub widget's achievements.
                        if (Current == NagiScreen.Activity) activity?.OpenReplay(period, () =>
                        {
                            if (Current != NagiScreen.Activity) return;
                            Switch(NagiScreen.Hub, remember: false);
                            if (Current == NagiScreen.Hub) Hub.Focus();
                        }, TopBar.Name(NagiScreen.Hub));
                    }), DispatcherPriority.Loaded);
                    return;
                case HubTarget.Achievements: OpenAchievements(card.GameId, Hub.Focus); return;
                case HubTarget.Store:
                    store.OpenFrom(new StoreOrigin(TopBar.Name(NagiScreen.Hub), FocusAfterStorePage), new StoreTile(card.Offer, false));
                    ShowHints();
                    return;
                case HubTarget.Storage:
                    settings.HubStorageClosed = Hub.ReturnFromStorage;
                    settings.Storage.Open(card.Drive.Id);
                    return;
                case HubTarget.Chat: chat.Open(card.Friend); return;
                case HubTarget.Music:
                case HubTarget.Voice: quickMenu.OpenHubControls(target == HubTarget.Voice); return;
                case HubTarget.Play:
                    if (Running?.CanResume(card.GameId) == true) Running.Resume(card.GameId);
                    else Hub.Play(card.GameId);
                    return;
            }
            if (playnite == null || card.GameId == Guid.Empty) return;
            page.OpenNextOn(target == HubTarget.News ? GamePageTab.News : GamePageTab.Overview, null);
            if (!playnite.OpenDetails(card.GameId)) page.OpenNextOn(GamePageTab.Overview, null);
        }

        private Guid? beforeStorageDetails;
        internal bool CanShowStorageDetails => playnite?.CanOpenDetails == true;

        internal bool StorageDetails(Guid id)
        {
            if (!CanShowStorageDetails) return false;
            beforeStorageDetails = playnite.SelectedGameId;
            page.OpenNextOn(GamePageTab.Overview, null);
            if (playnite.OpenDetails(id) && playnite.DetailsOpen) return true;
            playnite.RestoreSelection(beforeStorageDetails);
            beforeStorageDetails = null;
            return false;
        }

        public void ShowHintsNow() => ShowHints();
        internal void ResetGallery() => gallery?.Reset();

        // Playnite's details view opened, from any screen or from Playnite's own list.
        internal event Action DetailsOpened;

        // Game settings is about to open, from any screen.
        internal event Action GameMenuOpening;

        internal Action<Guid, Action> EditImages { get; set; }
        internal Action<Guid, Window> OpenScreenshotSource { get; set; }
        internal Action<Guid, Window> OpenManageTrailer { get; set; }
        internal CollectionManager Collections { get; set; }
        internal GuideEditor GuideEditor { get; set; }
        internal Guid ActiveCollection => Current == NagiScreen.Library ? library.CollectionId : home.CollectionId;

        internal void ConnectShelves(ProfileKeeper keeper)
        {
            home.Selector.Connect(keeper, () => SwitchShelves(NagiScreen.Home), () => ManageEmptyCollection(NagiScreen.Home));
            library.Selector.Connect(keeper, () => SwitchShelves(NagiScreen.Library), () => ManageEmptyCollection(NagiScreen.Library));
            input.CanSwitchShelves = () => keeper.SignedIn != null && window != null && !InTopBar() &&
                GameMediaInFront() && ScreenInFront() &&
                (Current == NagiScreen.Home && homeReady ||
                 Current == NagiScreen.Library && library.CanHoldView);
            input.HoldProgressChanged += (button, fraction) =>
            {
                if (button != PadButton.Y) return;
                var dash = Hint.RingFor(motion.Profile.Style == MotionStyle.Reduced && fraction > 0 ? 1 : fraction);
                home.Selector.SetHoldProgress(dash);
                library.Selector.SetHoldProgress(dash);
            };
            keeper.SignedInChanged += () =>
            {
                activity?.Replay?.Close(false);
                input.Forget();
                if (homeReady) home.ChangeShelves(false, reset: true);
                library.ChangeShelves(false, reset: true);
            };
        }

        internal void RefreshCollections()
        {
            if (homeReady && home.Selector.Personal) home.ChangeShelves(false);
            if (library.Selector.Personal) library.ChangeShelves(false);
        }

        private void ManageEmptyCollection(NagiScreen screen)
        {
            if (Current != screen || !MenusClosed || GameMenuPending) return;
            Collections?.Open(ActiveCollection, screen == NagiScreen.Home ? "NagiCoreTextHome" : "NagiCoreTextLibrary", FocusContent);
        }

        private void SwitchShelves(NagiScreen screen)
        {
            if (Current != screen || !MenusClosed || GameMenuPending) return;
            if (screen == NagiScreen.Home) home.SwitchView();
            else if (screen == NagiScreen.Library) library.SwitchView();
            ShowHints();
        }

        internal GameMenuServices GameMenuServices { get; set; }
        internal bool GameMenuPending => playnite?.GameMenuPending == true;
        internal void ShowGameMenuLayout(Window menu, ItemsControl items) => playnite?.ShowGameMenuLayout(menu, items);
        internal bool FilterPresetsPending => playnite?.FilterPresetsPending == true;

        public NagiScreen Current { get; private set; } = NagiScreen.Library;

        public StreamDevices Streams { get; set; }

        // The summary after a game waits for Playnite in front with the running view gone and no Playnite window over it.
        public bool CanShowSessionSummary => window != null && window.IsActive && !RunningViewOpen && !PlayniteInFront() && !profiles.IsOpen;

        public void Start(Window mainWindow, AddonData addons)
        {
            window = mainWindow;
            Hub.LibraryUpdating = () => playnite?.LibraryUpdate?.Updating == true;
            Hub.OpenCompanionAddons = () => OpenCompanionAddons(fromSettings: false);
            Hub.Attach(VisualTree.Named<Grid>(window, "NagiHubHost"), addons, ShowHints);
            homeArt = VisualTree.Named<FrameworkElement>(window, HomeScreen.ArtHostName);
            libraryArt = VisualTree.Named<FrameworkElement>(window, "NagiLibraryArt");
            mainBackdrop = VisualTree.Named<FrameworkElement>(window, "NagiBackdrop");
            artGround = VisualTree.Named<FrameworkElement>(window, "NagiArtGround");
            backToGame = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = GuideHandedOver };
            backToGame.Tick += (s, e) => BackToGame();
            topBarElement = VisualTree.Named<FrameworkElement>(window, TopBar.ElementName);
            gameImagePicker = VisualTree.Named<FrameworkElement>(window, "NagiGameImagePickerHost");
            // Edit images draws its own page shortcuts above the screen.
            if (gameImagePicker != null)
                gameImagePicker.IsVisibleChanged += (s, e) => hints.ShowModal(HintPlace.None, (bool)e.NewValue);
            idleOverlay = VisualTree.Named<FrameworkElement>(window, "NagiIdle");
            var list = VisualTree.Named<ListBox>(window, LibraryListName);
            if (list != null) libraryFocus = new LibraryFocus(list, () => Current == NagiScreen.Library && gallery?.Active != true && Collections?.IsOpen != true && window.IsActive
                && playnite?.DetailsOpen != true && !GameMenuPending && !page.IsOpen && !RunningViewOpen && !library.FiltersOpen && !FilterPresetsPending);
            window.Activated += (s, e) =>
            {
                if (profiles.IsSignInOpen)
                {
                    profiles.Focus();
                    return;
                }

                if (Pauser?.GuideOwnsPause == true || !(GameBehind() is Guid game)) return;
                if (DateTime.Now - broughtUp < ComingUp)
                {
                    FocusContent();
                    return;
                }

                broughtUp = DateTime.Now;
                restoreOnActivate = false;
                CloseEverything();
                NagiLog.Info("Guide: Home over the running game");
                if (Current != NagiScreen.Home) Show(NagiScreen.Home, 0);
                home.Select(game);
                FocusContent();
                ShowHints();
            };
            window.Activated += (s, e) =>
            {
                if (!restoreOnActivate || RunningViewOpen) return;
                restoreOnActivate = false;
                FocusContent();
            };
            window.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) =>
            {
                if (!InTopBar()) Battery?.Close();
                home.RefreshTrailerPreview();
                ShowHints();
            }), true);
            playnite = PlayniteMain.For(window);
            if (playnite != null)
            {
                playnite.EditImages = EditImages;
                playnite.OpenScreenshotSource = OpenScreenshotSource;
                playnite.OpenManageTrailer = OpenManageTrailer;
                playnite.GameMenuServices = GameMenuServices;
                playnite.CanOpenAchievements = () => trophies?.CanOpenGame == true;
                playnite.OpenAchievements = OpenAchievements;
                playnite.GameMenuInput = input;
                playnite.SearchClosed += input.Forget;
                playnite.GameMenuHost = VisualTree.Named<Grid>(window, "NagiGameMenuHost");
                playnite.GameMenuOpening += () => GameMenuOpening?.Invoke();
                playnite.GameMenuClosed += () =>
                {
                    input.Forget();
                    ShowHints();
                };
                playnite.DetailsOpened += () =>
                {
                    home.EndTrailerPreviewVisit();
                    DetailsOpened?.Invoke();
                };
                playnite.DetailsClosed += () =>
                {
                    restoreOnActivate = false;
                    if (settings.Storage?.InDetails == true)
                    {
                        playnite.RestoreSelection(beforeStorageDetails);
                        beforeStorageDetails = null;
                        settings.Storage.ReturnFromDetails();
                        return;
                    }
                    if (profiles.IsSignInOpen) profiles.Focus();
                    else if (topBar.IsVisible(Current) || HasSectionDetail)
                        FocusScreen();
                    else ShowSectionFallback();
                    ShowHints();
                };
            }

            Collections?.Attach(VisualTree.Named<Grid>(window, "NagiCollectionsHost"));
            homeReady = home.Attach(window, playnite, addons, HomePreviewInFront);
            library.Attach(window, playnite, addons, Trailer);
            if (gallery?.Available == true) ConnectGallery(gallery);
            home.ShelfHintsChanged += ShowHints;
            settings.Attach(window);
            themes.Attach(window);
            wizardPreferences.Attach(window);
            companionAddons?.Attach(window);
            incomingCall?.Attach(window);
            quickMenu.Attach(window, playnite);
            page.Attach(window, playnite, addons, () => TopBar.Name(Current), CoverSection,
                () => page.DisplayedGameId.HasValue && GameMediaInFront());
            runningView.Attach(window, playnite);
            Trailer?.Attach(window);
            Pauser?.Attach(window);
            profiles.Attach(window);
            friends?.Attach(window);
            signIn?.Attach(window, motion);
            chat?.Attach(window, motion);
            trophies?.Attach(window);
            store?.Attach(window, motion);
            activity?.Attach(window);
            sectionPill = SlidingPill.In(window, SlidingPill.SectionPillName, motion);
            topBar.Attach(window);
            // The settle lives as long as Library's art frame, which holds it through its events.
            ArtSettle.Attach(motion, VisualTree.Named<FrameworkElement>(window, "NagiLibraryArtFrame"),
                VisualTree.Named<FrameworkElement>(window, "NagiLibraryArtZoom"));
            foreach (NagiScreen screen in Enum.GetValues(typeof(NagiScreen)))
                sectionParts[screen] = FindSectionParts(screen).ToArray();
            if (Battery != null)
            {
                Battery.Changed += BatteryChanged;
                Battery.Start(window, () => NagiInFront && !RunningViewOpen);
            }

            Show(homeReady ? NagiScreen.Home : NagiScreen.Library, 0, animate: false);
            if (homeReady)
            {
                prewarm = new SectionPrewarm(topBar.VisibleSections, Current);
                QueuePrewarm();
            }
            window.Closed += (s, e) =>
            {
                prewarm?.Stop();
                prewarmHold.Stop();
                CancelRefresh();
                sectionMotion.Stop();
                Hub.Detach();
            };
            Streams?.Start();
        }

        // After a game Home's shelf is reordered and focus goes back to what was focused, once Playnite is in front.
        public void AfterGame()
        {
            if (window == null) return;
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                activity?.InvalidateHistory();
                if (homeReady) home.Reload();
                Hub.Invalidate();
                if (Current == NagiScreen.Activity && !refreshTimer.IsEnabled) activity?.Refresh();
                if (window.IsActive) FocusContent();
                else restoreOnActivate = true;
            }), DispatcherPriority.ApplicationIdle);
        }

        private void ShowSignedInHome()
        {
            var switchingProfile = profiles.IsSwitchingProfile;
            if (switchingProfile)
            {
                if (Current == NagiScreen.Store)
                {
                    store?.AllPrices.Close();
                    store?.Page.Close();
                    store?.Search.Close();
                }
                CloseEverything();
            }

            if (homeReady)
            {
                home.LoadStartupShelf();
                StartSection(switchingProfile);
            }
        }

        internal bool CanOpenDiscord => window != null && topBar.IsVisible(NagiScreen.Friends) &&
            ScreenInFront() && GameMediaInFront() && !HasSectionDetail && store?.Search.IsOpen != true &&
            !library.FiltersOpen && friends?.Model.ProfileOpen != true && friends?.Model.StatusOpen != true;

        internal void ShowFriendsForMessage()
        {
            if (Current == NagiScreen.Friends) FocusContent();
            else Switch(NagiScreen.Friends);
        }

        private void ConnectGallery(GalleryScreen captures)
        {
            captures.FocusTopBar = FocusTopBar;
            captures.Changed = ShowHints;
            captures.RestoreGames = () => { FocusLibrary(); ShowHints(); };
            quickMenu.CanBrowseCaptures = () => !captures.Active && topBar.IsVisible(NagiScreen.Library) && ScreenInFront()
                && !HasSectionDetail && !library.FiltersOpen && !library.InSortOrRail && !GameMenuPending
                && Trailer?.IsOpen != true && !InTopBar() && chat?.IsOpen != true;
            quickMenu.BrowseCaptures = () =>
            {
                var origin = Current;
                Switch(NagiScreen.Library, remember: false);
                captures.Enter(origin, () =>
                {
                    if (origin == NagiScreen.Library) FocusLibrary();
                    else Switch(origin, remember: false);
                    ShowHints();
                });
            };
        }

        public void Switch(NagiScreen screen) => Switch(screen, remember: true);

        private void Switch(NagiScreen screen, bool remember)
        {
            if (screen == Current || !topBar.IsVisible(screen)) return;
            Show(screen, topBar.Direction(Current, screen));
            if (remember && Preferences.Current.StartupSection == HubStart.Last && Preferences.Current.LastSection != screen.ToString())
                Preferences.RememberSection(screen);
        }

        internal bool ReconcileSectionVisibility()
        {
            if (window == null || topBar.IsVisible(Current) || page.IsOpen || HasSectionDetail)
                return false;

            ShowSectionFallback();
            return true;
        }

        private void ShowSectionFallback()
        {
            if (Current == NagiScreen.Store) store?.Search.Close();
            var destination = homeReady ? NagiScreen.Home : NagiScreen.Library;
            var menusOpen = settings.IsOpen || quickMenu.IsOpen;
            restoreFocusAfterMenus = menusOpen;
            var focus = !menusOpen && ChatInFront && chat?.IsOpen != true && window.IsActive;
            Show(destination, topBar.Direction(Current, destination), focus: focus);
            if (!window.IsActive) restoreOnActivate = true;
        }

        private void Show(NagiScreen screen, int direction, bool animate = true, bool focus = true)
        {
            if (screen == NagiScreen.Home && !homeReady) return;
            if (Current == NagiScreen.Library && screen != Current)
            {
                gallery?.Leave();
                library.CloseNativeFilters();
            }
            if (Current == NagiScreen.Home && screen != Current) home.EndTrailerPreviewVisit();
            returnFromAchievements = null;
            prewarm?.Skip(screen);
            CancelRefresh();
            store?.CloseElsewherePage();
            var previousArt = SectionArtwork(Current);
            var nextArt = SectionArtwork(screen);
            var delay = sectionMotion.Switch(SectionParts(screen), direction, () =>
            {
                Current = screen;
                Publish();
            }, animate, previousArt, nextArt, cacheEntrance: nextArt != null);
            HoldPrewarm(delay > QuietRefresh ? delay : QuietRefresh);
            var resumedStore = screen == NagiScreen.Store && store?.ResumeDisplayedTab() == true;
            if (!resumedStore && refresh.ContainsKey(screen))
            {
                // Opening an individual game's achievements needs the section ready in the same call.
                if (direction == 0 && screen == NagiScreen.Trophies) RefreshCurrent();
                else
                {
                    refreshTimer.Interval = delay > QuietRefresh ? delay : QuietRefresh;
                    refreshTimer.Start();
                }
            }
            if (focus) FocusContent();
            ShowHints();
        }

        private void CancelRefresh()
        {
            if (!refreshTimer.IsEnabled) return;
            refreshTimer.Stop();
            NagiLog.Info($"Shell: cancelled refresh {Current}");
        }

        private void RefreshCurrent()
        {
            if (live.QuickMenuVisibility == Visibility.Visible)
            {
                refreshTimer.Interval = QuietRefresh;
                refreshTimer.Start();
                return;
            }
            var afterSlide = refreshTimer.IsEnabled;
            refreshTimer.Stop();
            NagiLog.Info($"Shell: refresh {Current}" + (afterSlide ? " after transition" : " without transition"));
            refresh[Current]();
            QueuePrewarm();
        }

        // A switch holds the remaining sections until its slide and refresh are done.
        private void HoldPrewarm(TimeSpan delay)
        {
            if (prewarm?.HasNext != true) return;
            prewarmHold.Stop();
            prewarmHold.Interval = delay;
            prewarmHold.Start();
        }

        internal void QueuePrewarm()
        {
            if (live.IntroVisibility != Visibility.Collapsed || prewarmStepQueued || prewarmHold.IsEnabled) return;
            // Game settings' layout comes after the screens.
            if (prewarm?.HasNext != true)
            {
                if (prewarm != null) GameSettingsLayout.QueuePrewarm(window.Dispatcher);
                return;
            }
            prewarmStepQueued = true;
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                // The refresh and the hold both queue the next step when they finish.
                if (refreshTimer.IsEnabled || prewarmHold.IsEnabled)
                {
                    prewarmStepQueued = false;
                    return;
                }
                var next = prewarm.TakeNext();
                if (!next.HasValue)
                {
                    prewarmStepQueued = false;
                    QueuePrewarm();
                    return;
                }
                var screen = next.Value;
                if (!topBar.IsVisible(screen))
                {
                    prewarmStepQueued = false;
                    QueuePrewarm();
                    return;
                }

                SetPrewarmVisibility(screen, Visibility.Hidden);
                Preload(screen);
                window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (Current != screen) SetPrewarmVisibility(screen, Visibility.Collapsed);
                    NagiLog.Info($"Shell: prewarmed {screen}");
                    prewarmStepQueued = false;
                    QueuePrewarm();
                }), DispatcherPriority.Loaded);
            }), DispatcherPriority.ApplicationIdle);
        }

        private void Preload(NagiScreen screen)
        {
            switch (screen)
            {
                case NagiScreen.Friends: friends?.Preload(); break;
                case NagiScreen.Trophies: trophies?.Preload(); break;
                case NagiScreen.Store: store?.Preload(); break;
                case NagiScreen.Activity: activity?.Preload(); break;
            }
        }

        private void SetPrewarmVisibility(NagiScreen screen, Visibility visibility)
        {
            switch (screen)
            {
                case NagiScreen.Friends: live.FriendsVisibility = visibility; break;
                case NagiScreen.Trophies: live.TrophiesVisibility = visibility; break;
                case NagiScreen.Store: live.StoreVisibility = visibility; break;
                case NagiScreen.Activity: live.ActivityVisibility = visibility; break;
            }
        }

        private void ShowHints()
        {
            if (incomingCall?.IsOpen == true) hints.Show(incomingCall.CanLeave ? HintPlace.IncomingCallFailed : HintPlace.IncomingCall);
            else if (companionAddons?.IsOpen == true)
                hints.Show(companionFromSettings ? HintPlace.CompanionAddonsFromSettings : HintPlace.CompanionAddons, nextAction: companionAddons.HintAction);
            else if (wizardPreferences.IsOpen) hints.Show(HintPlace.WizardPreferences, nextAction: wizardPreferences.HintAction);
            else if (signIn != null && signIn.IsOpen) hints.Show(signIn.HintPlace);
            else if (profiles.IsOpen) hints.Show(profiles.HintPlace);
            else if (themes.IsOpen) hints.ShowThemes(themes.HintPlace, themes.HintAction);
            else if (settings.IsOpen && settings.Storage?.IsOpen == true) hints.Show(settings.Storage.Hints);
            else if (settings.IsOpen) hints.ShowSettings(settings.HintPlace, settings.CanReset, settings.HintAction);
            else if (quickMenu.IsOpen) hints.ShowQuickMenu(quickMenu.HintPlace, quickMenu.HintAction,
                !quickMenu.IsConfirming && quickMenu.CanBrowseCaptures?.Invoke() == true);
            else if (chat != null && chat.IsOpen) hints.Show(chat.HintPlace);
            else if (runningView.IsOpen) hints.Show(HintPlace.RunningGame, false, runningView.ActionLabel);
            else if (page.IsOpen) hints.Show(page.HintPlace, nextAction: page.ActionLabel, trailerAudio: page.TrailerAudioHint);
            else if (store?.IsFromElsewhere == true) hints.Show(store.HintPlace, false, store.HintAction);
            else if (!OnAchievementsPage && InTopBar()) hints.Show(Battery != null && Battery.IsOpen ? HintPlace.TopBarCard : HintPlace.TopBar);
            else if (Current == NagiScreen.Hub) hints.Show(Hub.Hints, nextAction: Hub.ActionLabel);
            else if (Current == NagiScreen.Library && gallery?.Active == true) hints.Show(gallery.Hints);
            else if (Current == NagiScreen.Home) hints.Show(home.OnActions ? HintPlace.HomeActions : HintPlace.HomeShelf,
                nextAction: home.OnActions ? null : home.ShelfActionLabel, trailerAudio: home.TrailerAudioHint);
            else if (Current == NagiScreen.Friends && friends != null) hints.Show(friends.HintPlace, nextAction: friends.Model.Discord?.HintAction);
            else if (Current == NagiScreen.Trophies && trophies != null) hints.Show(trophies.HintPlace);
            else if (Current == NagiScreen.Store && store != null) hints.Show(store.HintPlace, false, store.HintAction);
            else if (Current == NagiScreen.Activity) hints.Show(playnite?.CanOpenDetails == true && activity?.CanOpenFocusedGame == true
                ? HintPlace.Activity : HintPlace.ActivityEmpty, nextAction: activity?.ReplayAvailable == true ? "NagiCoreTextReplay" : null);
            else
            {
                var place = library.HintPlace;
                hints.Show(place, nextAction: place == HintPlace.Library ? library.KeyboardHintAction : null);
            }
        }

        // Playnite's game menu is a window of its own and while it is up every button goes to Playnite; so do they while
        // its details view is up without Nagi's game page.
        public bool NagiInFront => window != null && !PlayniteInFront();

        internal bool IsCallOpen => incomingCall?.IsOpen == true;

        internal bool CanShowCall => NagiInFront && window.WindowState != WindowState.Minimized && window.IsEnabled
            && live.IntroVisibility == Visibility.Collapsed && !runningView.IsStarting && !profiles.IsFirstSetupOpen && !profiles.IsSignInOpen
            && !themes.IsFirstSetupOpen && !wizardPreferences.IsOpen && signIn?.IsOpen != true && !input.IsTyping && !GameMenuPending;

        internal bool CanReturnToGame => Running?.Current is Guid game && Running.CanResume(game);

        internal bool CanShowIdle => NagiInFront && gallery?.Modal != true && Collections?.IsOpen != true && incomingCall?.IsOpen != true && window.WindowState != WindowState.Minimized && window.IsEnabled
            && !RunningViewOpen && live.IntroVisibility == Visibility.Collapsed && !profiles.IsOpen && !themes.IsOpen
            && companionAddons?.IsOpen != true && !quickMenu.IsConfirming && (signIn?.IsOpen != true) && (chat?.IsOpen != true)
            && friends?.Model.Discord?.Editing != true && (Trailer?.IsOpen != true) && !page.MediaOpen && (store?.Search.IsOpen != true)
            && (store?.Page.MediaOpen != true) && gameImagePicker?.IsVisible != true && playnite?.GameMenuPending != true;

        // The chat covers the screens but sits under Nagi's menus: it takes buttons only while none of them is open.
        public bool ChatInFront => NagiInFront && MenusClosed;

        private bool MenusClosed => Collections?.IsOpen != true && signIn?.IsOpen != true && !profiles.IsOpen && !themes.IsOpen && !settings.IsOpen && !quickMenu.IsOpen
            && companionAddons?.IsOpen != true && incomingCall?.IsOpen != true;

        private bool PlayniteInFront() => window != null && (!window.IsActive || playnite != null && playnite.DetailsOpen && !page.IsOpen);

        // Playnite's running view covers every screen; Home, Library and the game page wait behind it, while the Quick menu
        // still opens over it.
        private bool RunningViewOpen => runningView.IsOpen || playnite != null && playnite.GameStatusOpen;

        private bool ScreenInFront() => !PlayniteInFront() && !page.IsOpen && !RunningViewOpen;

        private bool LibraryInFront() => SectionInFront(NagiScreen.Library);

        private bool SectionInFront(NagiScreen screen) => Current == screen && ScreenInFront() && ChatInFront
            && !wizardPreferences.IsOpen && chat?.IsOpen != true && Trailer?.IsOpen != true;

        private bool GameMediaInFront() =>
            window.IsEnabled && window.WindowState != WindowState.Minimized && !RunningViewOpen && MenusClosed
            && window.IsActive && live.IntroVisibility == Visibility.Collapsed && !wizardPreferences.IsOpen
            && chat?.IsOpen != true && gameImagePicker?.IsVisible != true && idleOverlay?.IsVisible != true
            && playnite?.GameMenuPending != true && !FilterPresetsPending && Trailer?.IsOpen != true && !page.MediaOpen;

        private bool HomePreviewInFront() =>
            Current == NagiScreen.Home && ScreenInFront() && store?.IsFromElsewhere != true &&
            !page.HasActiveGame && GameMediaInFront();

        internal GameMusicTarget? MusicTargetAt(DependencyObject element)
        {
            if (gallery?.Open == true || !GameMediaInFront() || page.TrailerPreviewAudible || home.TrailerPreviewAudible) return null;

            if (page.DisplayedGameId is Guid game) return new GameMusicTarget(GameMusicLocation.GameInformation, game);
            if (playnite?.DetailsOpen == true)
            {
                if (page.OpeningGameId is Guid openingGame) return new GameMusicTarget(GameMusicLocation.GameInformation, openingGame, opening: true);
                return null;
            }

            if (element == null) return null;
            if (Current == NagiScreen.Home && home.CoverAt(element) is Guid homeGame)
                return new GameMusicTarget(GameMusicLocation.Home, homeGame);
            if (Current == NagiScreen.Library && library.CoverAt(element) is Guid libraryGame)
                return new GameMusicTarget(GameMusicLocation.Library, libraryGame);

            return null;
        }

        // Playnite focuses its game list as the view closes, even on Home: the screen takes focus back after it.
        private void AfterRunningView()
        {
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (RunningViewOpen) return;
                if (window.IsActive) FocusContent();
                else restoreOnActivate = true;
                ShowHints();
            }), DispatcherPriority.ContextIdle);
        }

        internal void FocusContent()
        {
            if (Collections?.IsOpen == true) return;
            if (incomingCall?.IsOpen == true) incomingCall.Focus();
            else if (companionAddons?.IsOpen == true) companionAddons.Focus();
            else if (wizardPreferences.IsOpen) wizardPreferences.Focus();
            else if (profiles.IsFirstSetupOpen || profiles.IsSignInOpen) profiles.Focus();
            else if (themes.IsFirstSetupOpen) themes.Focus();
            else if (runningView.IsOpen) runningView.Focus();
            else if (page.IsOpen) page.Focus();
            else FocusScreen();
        }

        private void FocusScreen()
        {
            if (store?.IsFromElsewhere == true) store.Focus();
            else if (Current == NagiScreen.Hub) Hub.Focus();
            else if (Current == NagiScreen.Home) home.Focus();
            else if (Current == NagiScreen.Friends) friends?.Focus();
            else if (Current == NagiScreen.Trophies) trophies?.Focus();
            else if (Current == NagiScreen.Store) store?.Focus();
            else if (Current == NagiScreen.Activity) activity?.Focus();
            else FocusLibrary();
        }

        public bool OwnsGuide(PadButton button) => button == PadButton.Guide && !profiles.IsFirstSetupOpen && !profiles.IsSignInOpen && !themes.IsFirstSetupOpen && !wizardPreferences.IsOpen
            && companionAddons?.IsOpen != true;

        private void BackToGame()
        {
            backToGame.Stop();
            if (profiles.IsSignInOpen) return;
            if (window == null || !window.IsActive || !(Running?.Current is Guid game)) return;
            CloseEverything();
            NagiLog.Info("Guide: back to the game");
            if (Running.Resume(game)) return;
            NagiLog.Info("Guide: Home");
            if (Current != NagiScreen.Home) Show(NagiScreen.Home, 0);
            else FocusContent();
            ShowHints();
        }

        // Guide swaps between the running game and Nagi; with no game it goes to the start section from anywhere.
        public bool HandleGuide(NagiInput input)
        {
            if (input.Action != NagiAction.Guide || profiles.IsSignInOpen) return false;
            if (input.Kind == InputKind.Press)
            {
                guideEcho = window == null || !window.IsActive || DateTime.Now - broughtUp < GuideEcho;
                return true;
            }

            if (input.Kind != InputKind.Release || window == null || !window.IsActive) return true;
            if (guideEcho)
            {
                guideEcho = false;
                return true;
            }

            if (runningView.IsStarting) return true;
            if (Collections?.ConfirmGuideExit(FollowGuide) == true || GuideEditor?.ConfirmGuideExit(FollowGuide) == true) return true;
            FollowGuide();
            return true;
        }

        private void FollowGuide()
        {
            if (Running?.Current is Guid game && Running.CanResume(game))
            {
                backToGame.Stop();
                backToGame.Start();
                return;
            }

            CloseEverything();
            var start = HubLayout.GuideDestination(Preferences.Current, topBar.VisibleSections, homeReady);
            NagiLog.Info("Guide: " + start);
            if (Current != start) Show(start, 0);
            else FocusContent();
            ShowHints();
        }

        // A game that runs with its own window, past its first seconds, behind Playnite.
        private Guid? GameBehind()
        {
            var game = Running?.Current;
            if (game == null || runningView.IsStarting || (Running.Elapsed(game.Value) ?? TimeSpan.Zero) < GameSettled || !Running.CanResume(game.Value)) return null;
            return game;
        }

        private void CloseEverything()
        {
            Collections?.Close();
            activity?.Replay?.Close(false);
            Hub?.CancelEditor();
            gallery?.Leave();
            library.CloseNativeFilters();
            Trailer?.Close("Guide");
            signIn?.Close(false);
            themes.Close(false);
            settings.Close();
            profiles.Close();
            quickMenu.Close();
            chat?.Close();
            store?.CloseElsewherePage();
            page.CloseImmediately();
            if (RunningViewOpen) playnite?.CloseRunningView();
        }

        private bool Handle(NagiInput input)
        {
            if (!ScreenInFront()) return false;
            if (ReplayNavigation.Routes(SectionInFront(NagiScreen.Activity), activity?.Replay?.Open == true, input.Action)
                && activity?.Replay != null) return activity.Replay.Handle(input);
            if (Current == NagiScreen.Hub && Hub.Editing) return Hub.Handle(input);
            // A native Game settings window can close before the returning overlay takes input.
            if (Current == NagiScreen.Home && GameMenuPending) return true;
            if (input.Action == NagiAction.SwitchShelves)
            {
                SwitchShelves(Current);
                return true;
            }
            if (Current == NagiScreen.Home && home.TakeTrailerFocusInput(input)) return true;
            if (Current == NagiScreen.Library && library.FiltersOpen)
            {
                switch (input.Action)
                {
                    case NagiAction.Back:
                        if (input.Kind == InputKind.Press) library.BackFromNativeFilters();
                        return true;
                    case NagiAction.JumpToFirst:
                        if (input.Kind == InputKind.Press) library.CloseNativeFilters();
                        return true;
                    case NagiAction.SwitchScreen:
                    case NagiAction.PreviousSection:
                    case NagiAction.NextSection:
                    case NagiAction.PreviousTab:
                    case NagiAction.NextTab:
                    case NagiAction.LibraryFilterPresets:
                        return true;
                    default:
                        return false;
                }
            }
            if (store?.IsFromElsewhere == true)
            {
                if (store.CanSwitchFromOutsidePage && IsSectionShoulder(input.Action))
                {
                    if (input.Kind == InputKind.Press)
                        Switch(topBar.Step(Current, input.Action == NagiAction.NextTab || input.Action == NagiAction.NextSection ? 1 : -1));
                    return true;
                }

                return store.Handle(input);
            }
            if (input.Action == NagiAction.SwitchScreen && !InTopBar()
                && (Current == NagiScreen.Trophies && (OnAchievementsPage || trophies?.SortOpen == true)
                    || Current == NagiScreen.Library && library.InSortOrRail))
                input = new NagiInput(input.Button, NagiAction.SortFilter, input.Kind, input.Source);
            if (OnAchievementsPage) return trophies.Handle(input);
            if (Current == NagiScreen.Library && gallery?.Modal == true) return gallery.Handle(input);
            var acts = input.Kind == InputKind.Press || input.Kind == InputKind.Repeat;
            switch (input.Action)
            {
                case NagiAction.SwitchScreen:
                    if (input.Kind == InputKind.Press) Switch(Current == NagiScreen.Home ? NagiScreen.Library : NagiScreen.Home);
                    return true;
                case NagiAction.PreviousSection:
                case NagiAction.NextSection:
                    if (input.Kind == InputKind.Press) Switch(topBar.Step(Current, input.Action == NagiAction.NextSection ? 1 : -1));
                    return true;
            }

            if (InTopBar()) return HandleTopBar(input, acts);
            if (Current == NagiScreen.Library && gallery?.Active == true) return gallery.Handle(input);
            if (Current == NagiScreen.Library && gallery?.ShortcutVisible == true && input.Action == NagiAction.MoveUp && acts && library.AtTop)
            {
                if (input.Kind == InputKind.Press) gallery.FocusShortcut();
                return true;
            }
            if (input.Action == NagiAction.MoveUp && acts && AtTopOfContent())
            {
                if (Current == NagiScreen.Home && input.Kind == InputKind.Repeat) return true;
                FocusTopBar();
                return true;
            }

            if (Current == NagiScreen.Friends) return friends == null || friends.Handle(input);
            if (Current == NagiScreen.Trophies) return trophies == null || trophies.Handle(input);
            if (Current == NagiScreen.Store) return store == null || store.Handle(input);
            if (Current == NagiScreen.Hub) return Hub.Handle(input);
            if (Current == NagiScreen.Activity) return activity == null || activity.Handle(input);
            return Current == NagiScreen.Home ? home.Handle(input) : library.Handle(input);
        }

        private static bool IsSectionShoulder(NagiAction action) =>
            action == NagiAction.PreviousTab || action == NagiAction.NextTab
            || action == NagiAction.PreviousSection || action == NagiAction.NextSection;

        // In the top bar the shell takes every button, so nothing reaches the screen under it.
        private bool HandleTopBar(NagiInput input, bool acts)
        {
            if (!acts) return true;
            if (Battery != null && Battery.IsOpen) return HandleBatteryCard(input);
            switch (input.Action)
            {
                case NagiAction.MoveLeft:
                    MoveInTopBar(-1);
                    break;
                case NagiAction.MoveRight:
                    MoveInTopBar(1);
                    break;
                case NagiAction.MoveDown:
                    ReturnToContent();
                    break;
                case NagiAction.Back:
                    ReturnToContent();
                    break;
                case NagiAction.Confirm:
                    if (input.Kind == InputKind.Press && Keyboard.FocusedElement is ButtonBase button) Invoke(button);
                    break;
            }

            return true;
        }

        // While the battery card is open A and B close it and leave the status pill focused.
        private bool HandleBatteryCard(NagiInput input)
        {
            switch (input.Action)
            {
                case NagiAction.Confirm:
                case NagiAction.Back:
                    if (input.Kind == InputKind.Press) Battery.Close();
                    break;
                case NagiAction.MoveDown:
                    Battery.Close();
                    ReturnToContent();
                    break;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    Battery.Close();
                    MoveInTopBar(input.Action == NagiAction.MoveLeft ? -1 : 1);
                    break;
            }

            return true;
        }

        // A pill that loses its battery takes no focus any more, so the focus moves on to the next button.
        private void BatteryChanged()
        {
            if (!Battery.Shown.Visible && Keyboard.FocusedElement is FrameworkElement focused && focused.Name == ControllerBattery.PillName) FocusTopBar();
            ShowHints();
        }

        // The screen a page opened from the Quick menu returns to, for its back pill.
        private string PlaceName() => page.IsOpen ? page.GameName : TopBar.Name(Current);

        private Task<ImageSource> SelectedArtwork()
        {
            if (store?.IsFromElsewhere == true) return Task.FromResult(store.Page.Model?.Background);
            if (page.IsOpen) return page.PreviewArtwork();
            if (OnAchievementsPage) return Task.FromResult(trophies.Page.Art);
            if (Current == NagiScreen.Store) return Task.FromResult(store?.Page.Model?.Background);
            return page.ReadArtwork(Current == NagiScreen.Home ? home.SelectedBackground :
                Current == NagiScreen.Library ? library.ShownGame?.Game.BackgroundImage : null);
        }

        private bool OnAchievementsPage => Current == NagiScreen.Trophies && trophies?.Page != null;

        private bool HasSectionDetail => activity?.Replay?.Open == true || OnAchievementsPage || store?.IsFromElsewhere == true
            || Current == NagiScreen.Store && store?.Page.IsOpen == true;

        private bool InTopBar() =>
            topBarElement != null && Keyboard.FocusedElement is DependencyObject focused && VisualTree.IsInside(topBarElement, focused);

        private bool AtTopOfContent() => Current == NagiScreen.Hub ? Hub.AtTop : Current == NagiScreen.Home ? home.AtTop : Current == NagiScreen.Friends ? friends == null || friends.AtTop
            : Current == NagiScreen.Trophies ? trophies == null || trophies.AtTop : Current == NagiScreen.Store ? store == null || store.AtTop
            : Current == NagiScreen.Activity ? activity == null || activity.AtTop : library.AtTop;

        private Control[] TopBarButtons() =>
            VisualTree.Descendants(topBarElement).OfType<ButtonBase>()
                .Where(b => b.Focusable && b.IsVisible && b.IsEnabled)
                .OrderBy(b => b.TranslatePoint(new Point(), topBarElement).X)
                .Cast<Control>().ToArray();

        // The section pills take no focus, so the first button is the update or notifications button, else the avatar.
        private void FocusTopBar() => TopBarButtons().FirstOrDefault()?.Focus();

        private void MoveInTopBar(int by)
        {
            var buttons = TopBarButtons();
            var at = Array.IndexOf(buttons, Keyboard.FocusedElement as Control);
            if (at < 0) return;
            buttons[Math.Max(0, Math.Min(buttons.Length - 1, at + by))].Focus();
        }

        private void ReturnToContent() => FocusContent();

        private static void Invoke(ButtonBase button)
        {
            if (UIElementAutomationPeer.CreatePeerForElement(button)?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke) invoke.Invoke();
        }

        // The screen behind the start-up logo fades in as the logo leaves, the top bar settling down from just above.
        // The section and its art only fade: moving full-screen art would show its edges.
        public void EnterFromIntro(Duration duration)
        {
            if (window == null) return;
            var parts = SectionParts(Current).Where(part => part.IsVisible).ToList();
            var art = SectionArtwork(Current);
            if (art != null && art.IsVisible && !parts.Any(part => art.IsDescendantOf(part))) parts.Add(art);
            foreach (var part in parts)
            {
                if (Current == NagiScreen.Hub)
                    motion.Reveal(part, y: 10, opacity: .6, duration: duration);
                else motion.Reveal(part, opacity: 0, duration: duration);
            }
            if (topBarElement?.IsVisible == true) motion.Reveal(topBarElement, y: -16, opacity: 0, duration: duration);
        }

        private FrameworkElement[] SectionParts(NagiScreen screen) =>
            sectionParts.TryGetValue(screen, out var parts) ? parts : Array.Empty<FrameworkElement>();

        private void CoverSection(bool cover)
        {
            foreach (var part in coveredSection) part.BeginAnimation(UIElement.VisibilityProperty, null);
            coveredSection = Array.Empty<FrameworkElement>();
            if (!cover) return;

            // Details has its own opaque backdrop. Keep the previous section measured for an immediate return.
            coveredSection = SectionParts(Current).Concat(new[] { mainBackdrop, topBarElement })
                .Where(part => part?.IsVisible == true).ToArray();
            foreach (var part in coveredSection)
                MotionPublisher.Hold(part, UIElement.VisibilityProperty, Visibility.Hidden);
        }

        private FrameworkElement SectionArtwork(NagiScreen screen) =>
            screen == NagiScreen.Home ? homeArt : screen == NagiScreen.Library ? libraryArt : null;

        private IEnumerable<FrameworkElement> FindSectionParts(NagiScreen screen)
        {
            if (window == null) yield break;
            if (screen == NagiScreen.Library && VisualTree.Named<FrameworkElement>(window, "NagiLibrarySection") is FrameworkElement librarySection)
            {
                yield return librarySection;
                yield break;
            }
            foreach (var name in screen == NagiScreen.Home ? HomeParts : screen == NagiScreen.Friends ? FriendsParts : screen == NagiScreen.Trophies ? TrophiesParts
                : screen == NagiScreen.Hub ? new[] { "NagiHubHost" }
                : screen == NagiScreen.Store ? StoreParts : screen == NagiScreen.Activity ? ActivityParts : LibraryParts)
            {
                var part = VisualTree.Named<FrameworkElement>(window, name);
                if (part != null) yield return part;
            }
        }

        private void Publish()
        {
            // Keep the two cover layouts measured so their first visible frame doesn't have to rebuild the grid.
            live.HomeVisibility = Current == NagiScreen.Home ? Visibility.Visible : homeReady ? Visibility.Hidden : Visibility.Collapsed;
            live.LibraryVisibility = Current == NagiScreen.Library ? Visibility.Visible : Visibility.Hidden;
            friends?.Show(Current == NagiScreen.Friends);
            trophies?.Show(Current == NagiScreen.Trophies);
            store?.Show(Current == NagiScreen.Store);
            activity?.Show(Current == NagiScreen.Activity);
            Hub.Show(Current == NagiScreen.Hub);
            topBar.SetCurrent(Current);
            sectionPill?.Follow();
        }

        private void FocusLibrary()
        {
            if (window == null || library.FiltersOpen) return;
            if (gallery?.Active == true) { gallery.Focus(); return; }
            if (libraryFocus != null)
            {
                libraryFocus.Restore();
                return;
            }

            window.Dispatcher.BeginInvoke(new Action(() => VisualTree.Named<FrameworkElement>(window, LibraryListName)?.Focus()), DispatcherPriority.Loaded);
        }
    }
}
