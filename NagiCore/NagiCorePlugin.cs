using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Plugins;

namespace Nagi.Core
{
    public class NagiCorePlugin : GenericPlugin
    {
        public static readonly Guid PluginId = Guid.Parse("9b9f6bd5-3100-4149-837e-981c786bdd10");

        private readonly bool active;
        private SettingsWatcher settingsWatcher;
        private GlassSurfaces glass;
        private MotionPublisher motion;
        private PerformanceEffects performanceEffects;
        private NagiShell shell;
        private TopBar topBar;
        private HintBar hints;
        private HomeScreen home;
        private LibraryScreen library;
        private GamePage page;
        private RunningView runningView;
        private LaunchWatch launch;
        private SessionSummary sessionSummary;
        private TrailerPlayer trailer;
        private HoverMusic hoverMusic;
        private bool musicStartupComplete;
        private SoundBoard sounds;
        private ProfileKeeper profiles;
        private ProfilesScreen profilesScreen;
        private ThemesScreen themesScreen;
        private WizardPreferences wizardPreferences;
        private IReadOnlyList<CompanionAddonCheck> companionChecks = Array.Empty<CompanionAddonCheck>();
        private CompanionAddonsCard companionCard;
        private DiscordScreen discord;
        private ProfileDraft additionalProfile;
        private Action<NagiSettings> publishDisplay;
        private SquareKeys keys;
        private SquareArt squares;
        private StartupIntro intro;
        private IdleScreen idle;
        private WallpaperSources wallpaperSources;
        private FileSystemWatcher wallpaperWatcher;
        private AppearancePublisher appearance;
        private readonly Random wallpaperRandom = new Random();
        private SteamAccount steam;
        private TrophyStore trophies;
        private SmartLibrary smartLibrary;
        private TrophySetup trophySetup;
        private StoreScreen store;
        private StorePrices prices;
        private StoreShops shops;
        private PopUps popUps;
        private Updater updater;
        private MetadataProgress metadataProgress;
        private readonly RunningGames running = new RunningGames();
        private GamePauser pauser;
        private GuideOverlay guide;
        private readonly HashSet<Guid> playing = new HashSet<Guid>();

        private readonly string themeFolder;
        private readonly Version themeVersion;

        public override Guid Id => PluginId;

        public static string DataDir { get; private set; }

        public static SettingsStore Settings { get; private set; }

        public static InputRouter Input { get; private set; }

        public NagiCorePlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = false };
            active = NagiActivation.IsActive(api.ApplicationInfo.Mode, ReadFullscreenTheme(api));
            if (!active) return;

            NagiLog.StartSession(GetType().Assembly.GetName().Version.ToString(3));
            Words.Use(Words.LanguageFor(api.ApplicationSettings.Language), api.Resources.GetString);
            NagiLog.Info($"Language: {Words.Language} (Playnite: {api.ApplicationSettings.Language})");
            DataDir = GetPluginUserDataPath();
            themeFolder = Path.Combine(api.Paths.ConfigurationPath, "Themes", "Fullscreen", NagiActivation.ThemeId);
            themeVersion = ThemeCompatibility.ReadVersion(themeFolder);
            NagiLog.Info($"Theme: {themeVersion?.ToString() ?? "unknown version"}" +
                (ThemeCompatibility.HasHub(themeVersion) ? "" : ", older than the Hub: Hub hidden"));
            var app = Application.Current;
            app?.Dispatcher.Invoke(() =>
            {
                sounds = new SoundBoard(new SoundPacks(themeFolder, DataDir), api.Paths.ConfigurationPath);
                ResourceWriter.Set(app.Resources, "NagiCheckingAddons", true);
            });
        }


        private static bool ConfirmDiscord(IPlayniteAPI api, string question, string action)
        {
            var cancel = new MessageBoxOption(Words.Say("NagiCoreTextCancel"), true, true);
            var accept = new MessageBoxOption(Words.Say(action));
            return api.Dialogs.ShowMessage(Words.Say(question), Words.Say("NagiCoreTextDiscordSetting"), MessageBoxImage.None,
                new List<MessageBoxOption> { cancel, accept }) == accept;
        }

        private void Start(IPlayniteAPI api)
        {
            Directory.CreateDirectory(DataDir);
            NagiLog.Info("Data folder: " + DataDir);

            var settingsFile = Path.Combine(DataDir, "settings.json");
            profiles = new ProfileKeeper(api, DataDir, settingsFile);
            Settings = new SettingsStore(profiles.Begin(), null, profiles.SharedSettings);
            Settings.Load();

            var app = Application.Current;
            if (app == null) return;

            var paletteFolder = Path.Combine(themeFolder, "Palettes");
            var palettes = Palette.LoadFolder(paletteFolder);
            NagiLog.Info($"{palettes.Count} palettes in {paletteFolder}");

            var version = GetType().Assembly.GetName().Version.ToString(3);
            var storeClient = StoreClient.Web(version);
            var storePictures = StorePictures.Web(Path.Combine(DataDir, "Store", "Pictures"), version);
            wallpaperSources = new WallpaperSources(DataDir, () => api.Database.Games, api.Database.GetFullFilePath, storePictures.Get);
            wallpaperSources.Shuffle(Settings, wallpaperRandom);
            var wallhaven = new Wallhaven(DataDir, storePictures.Download);
            var playerCountClient = new PlayerCountClient(version);
            var steamSearch = new SteamSearchMemory(Path.Combine(DataDir, "steam-app-ids.json"));
            var screenshotSources = new GameScreenshotSources(DataDir, api.Paths.ExtensionsDataPath, storeClient.Details,
                name => steamSearch.Find(name, playerCountClient.Search, exact: true), GameScreenshotSources.Web(version));
            keys = new SquareKeys(api.Paths.ExtensionsDataPath);
            var steamGridDb = new SteamGridDb(version);
            squares = new SquareArt(Path.Combine(DataDir, "Square"), steamGridDb, () => api.Database.Games.Where(g => !g.Hidden));
            var priceWeb = PriceWeb.Http(version);
            prices = new StorePrices(priceWeb, () => Secret.Unprotect(Settings.Current.GgDealsKey, SecretPurpose.GgDeals));
            shops = new StoreShops(priceWeb, () => Secret.Unprotect(Settings.Current.IsThereAnyDealKey, SecretPurpose.IsThereAnyDeal));

            app.Dispatcher.Invoke(() =>
            {
                var live = new LiveState();
                ResourceWriter.Set(app.Resources, "NagiLive", live);
                appearance = new AppearancePublisher(app.Resources, palettes, themeFolder);
                var streams = new StreamDevices(new StreamDeviceStore(DataDir), app.Dispatcher);
                motion = new MotionPublisher(app.Resources);
                performanceEffects = new PerformanceEffects(app.Resources);
                var wallpaper = wallpaperSources.Playback = new LiveWallpaper(app.Resources, () =>
                    launch?.IsStarting != true && (idle?.WallpaperVisible ?? shell?.WallpaperVisible == true));
                wallpaperSources.Clips.CanDecode = () => wallpaper.CanDecode;
                wallpaper.Suspended += wallpaperSources.Clips.Suspend;
                Func<string, Task<string>> resolveWallpaper = async key =>
                {
                    if (key.StartsWith("live:", StringComparison.Ordinal))
                    {
                        var poster = await wallpaperSources.Clips.Read(key, wallpaperSources.Resolve(key), false, System.Threading.CancellationToken.None);
                        return poster?.Poster;
                    }
                    var parts = key.Split(':');
                    if (parts.Length != 3 || parts[0] != "online") return await wallpaperSources.LocalPath(wallpaperSources.Resolve(key)?.Path);
                    var saved = wallhaven.Saved(parts[1], parts[2], palettes.FirstOrDefault(p => p.Id == parts[1]));
                    return saved == null ? null : await wallhaven.FileFor(parts[1], saved, true);
                };
                appearance.Wallpaper = new WallpaperBackdrop(app.Resources, wallpaperSources.Pictures, motion, resolveWallpaper, wallpaperSources);
                wallpaperWatcher = wallpaperSources.WatchOwn(key =>
                    app.Dispatcher.BeginInvoke(new Action(() => appearance.Wallpaper.FileChanged(Settings.Current, key))));
                intro = new StartupIntro(live, motion, Settings.Current.StartupLogo &&
                    !profiles.NeedsFirstSetup && profiles.SignedIn?.NeedsAppearanceSetup != true &&
                    profiles.SignedIn?.NeedsPreferencesSetup != true);
                glass = new GlassSurfaces(app.Dispatcher, motion, path => api.Database.GetFullFilePath(path));
                appearance.ToneChanged += () => glass.Tone = appearance.Tone;
                Input = new InputRouter(app.Dispatcher);
                NativeFullscreenDialogs.Attach(glass, motion, Input, () => shell?.GameMenuPending == true, () => shell?.FilterPresetsPending == true,
                    dialog => library?.ObserveFilterPresetDialog(dialog), (modal, open) => hints?.ShowModal(modal, open),
                    (menu, items) => shell?.ShowGameMenuLayout(menu, items));
                topBar = new TopBar(app.Resources, live, app.Dispatcher);
                topBar.HideWithoutAddon(MissingSections());
                hints = new HintBar(app.Resources, live);
                Input.HoldProgressChanged += hints.SetHoldProgress;
                Input.PromptInput += hints.ObserveInput;
                steam = new SteamAccount(app.Dispatcher, DataDir);
                trophies = new TrophyStore(() => TrophySource.Find(api), action => app.Dispatcher.BeginInvoke(action));
                trophySetup = new TrophySetup(api, trophies, Path.Combine(DataDir, "trophy-setup.txt"),
                    () => shell != null && shell.NagiInFront && !api.Database.Games.Any(g => g.IsRunning || g.IsLaunching),
                    () => steam.SignedIn && steam.Connection.SteamId != 0 ? steam.Connection.SteamId.ToString() : null, app.Dispatcher)
                {
                    ButtonIdle = () => Input.ButtonIdle
                };
                steam.UseProfileFolder(Path.GetDirectoryName(Settings.FilePath));
                updater = new Updater(api, app.Dispatcher, DataDir, GetType().Assembly.GetName().Version, () => Settings.Current.CheckForUpdates);
                var settingsScreen = new SettingsScreen(live, Settings, motion, palettes, version, keys.SourceFor,
                    () => steam.SignedIn ? Words.Say("NagiCoreTextSignedInAs0", steam.Connection.Login.AccountName) : null,
                    purpose => purpose == SecretPurpose.GgDeals ? prices.KeyRefused : purpose == SecretPurpose.IsThereAnyDeal && shops.KeyRefused,
                    streams, glass.Follow, () => updater.Status, () => CompanionAddons.Summary(companionChecks));
                UseUpdates(settingsScreen);
                settingsScreen.FollowAddons(companionChecks, MissingSections());
                var bridge = DiscordAccess.Find(api.Addons);
                bridge.Configure(settingsScreen.Row("NagiCoreTextDiscordSetting"));
                settingsScreen.ConfirmDiscord = () => ConfirmDiscord(api, "NagiCoreTextDiscordConsent", "NagiCoreTextDiscordEnable");
                companionCard = new CompanionAddonsCard(live, companionChecks);
                var companionRow = settingsScreen.Row(SettingsCatalog.CompanionAddonsRow);
                if (companionRow != null) companionRow.Open = () => shell.OpenCompanionAddons(fromSettings: true);
                var displaySettings = Settings.Current;
                var effectivePerformance = displaySettings.PerformanceMode;
                publishDisplay = current =>
                {
                    displaySettings = current;
                    var effective = streams.Effective(current);
                    effectivePerformance = effective.PerformanceMode;
                    Publish(appearance, glass, motion, topBar, hints, effective);
                    performanceEffects.Apply(effective);
                    idle?.Apply(effective);
                    home?.ApplyTrailerPreviewSettings(effective);
                    page?.ApplyTrailerPreviewSettings(effective);
                };
                themesScreen = new ThemesScreen(live, Settings, motion, palettes, publishDisplay,
                    () => profiles.DisplayName, () => home?.ThemePreview(), wallpaperSources, wallhaven, glass.Follow)
                {
                    Appearance = appearance
                };
                wizardPreferences = new WizardPreferences(live, Settings, SaveWizardPreferences, LowEndPc.Detected,
                    MissingSections);
                wizardPreferences.Preview += publishDisplay;
                wizardPreferences.BackRequested += ReturnToAppearanceSetup;
                wizardPreferences.Finished += FinishProfileWizard;
                settingsScreen.ThemesRequested += themesScreen.OpenFromSettings;
                settingsScreen.Row("NagiCoreTextGuideCustomize").Open = () =>
                {
                    var host = VisualTree.Named<System.Windows.Controls.ContentControl>(app.MainWindow, "NagiGuideEditorHost");
                    new GuideEditor(Settings, profiles.DisplayName, hints.Style).Open(host, Input, settingsScreen, motion, shell);
                };
                themesScreen.LeftSettings += settingsScreen.Close;
                var keyEntry = new SquareKeyEntry(api, Settings, steamGridDb, settingsScreen);
                var keyRow = settingsScreen.Row("NagiCoreTextSteamGridDBKey");
                if (keyRow != null) keyRow.Open = () => keyEntry.Ask(keyRow);
                UseStoreKeys(api, app, settingsScreen);
                var dlcCacheFolder = Path.Combine(DataDir, "Cache", "Dlc");
                var dlcOwnership = new SteamDlcOwnership(steam.Connection, Path.Combine(dlcCacheFolder, "ownership.json"));
                page = new GamePage(api, live, motion, running, () => Settings.Current, screenshotSources, storePictures,
                    Path.Combine(DataDir, "Cache", "DescriptionImages"), glass.Follow, () => hoverMusic?.Silence(),
                    new GameNews(new NewsClient(version).Fetch, name => steamSearch.Find(name, playerCountClient.Search), PlayerCounts.Online,
                        cacheFolder: Path.Combine(DataDir, "Cache", "News"),
                        remembered: name => steamSearch.TryGet(name, out var appId) ? appId : null),
                    new GameDlc(storeClient.DlcIds, (ids, country) => storeClient.Items(ids, country, kinds: StoreItemKinds.Dlc),
                        name => steamSearch.Find(name, playerCountClient.Search), PlayerCounts.Online,
                        cachePath: Path.Combine(dlcCacheFolder, "catalog.json"),
                        remembered: name => steamSearch.TryGet(name, out var appId) ? appId : null), dlcOwnership);
                page.Profiles = profiles;
                var defaultPalette = palettes.FirstOrDefault(p => p.Id == Palette.DefaultId);
                profilesScreen = new ProfilesScreen(api, live, motion, profiles)
                {
                    LoadBackdrop = async id =>
                    {
                        if (id == Guid.Empty)
                            return defaultPalette == null ? null : new ProfileBackdropScene(defaultPalette, null, WallpaperVeil.Normal);

                        var settingsPath = profiles.Store.SettingsPath(id);
                        var profileLook = await Task.Run(() =>
                        {
                            var store = new SettingsStore(settingsPath);
                            store.Load();
                            return store.Current;
                        });
                        var palette = palettes.FirstOrDefault(p => p.Id == profileLook.Palette)
                            ?? defaultPalette;
                        if (palette == null) return null;

                        WallpaperPicture picture = null;
                        if (!string.IsNullOrEmpty(profileLook.Wallpaper))
                        {
                            try
                            {
                                var path = await resolveWallpaper(profileLook.Wallpaper);
                                picture = await wallpaperSources.Pictures.Load(path, DisplayRate.WidthOf(app.MainWindow));
                                if (picture != null) picture = await picture.Softened(profileLook.WallpaperBlur);
                            }
                            catch (Exception error) { NagiLog.Error("Profiles: wallpaper preview unavailable", error); }
                        }

                        return new ProfileBackdropScene(palette, picture, profileLook.WallpaperVeil, profileLook.Accent,
                            appearance.ToneFor(palette, accent: AccentShades.Shown(palette, profileLook.Accent)));
                    }
                };
                profilesScreen.BeginAdditionalSetup = BeginAdditionalSetup;
                profilesScreen.PreviewAdditional = look => publishDisplay(look ?? Settings.Current);
                profilesScreen.StartingProfile += id =>
                {
                    if (profiles.SignedIn?.Id == id) return;
                    var target = new SettingsStore(profiles.Store.SettingsPath(id), sharedPath: profiles.SharedSettings);
                    target.Load();
                    wallpaperSources.Shuffle(target, wallpaperRandom);
                };
                var quickMenu = new QuickMenu(api, live, motion, running, settingsScreen, () => shell != null && shell.NagiInFront && !profilesScreen.IsOpen,
                    () => profiles.DisplayName, streams: streams, profiles: profilesScreen, themes: themesScreen, follow: glass.Follow);
                launch = new LaunchWatch(api, app.Dispatcher, DataDir);
                runningView = new RunningView(api, live, motion, running, launch, () => quickMenu.IsOpen || settingsScreen.IsOpen || profilesScreen.IsOpen || shell.IsCallOpen);
                shell = new NagiShell(live, Input, home = new HomeScreen(api, app.Resources, glass, motion, running, () => Settings.Current, squares),
                    library = new LibraryScreen(api, app.Resources, motion, () => streams.Effective(Settings.Current), squares, steam), topBar, hints, settingsScreen, quickMenu, motion, page, runningView, profilesScreen, themesScreen, wizardPreferences, glass.Follow);
                shell.Preferences = Settings;
                shell.Collections = new CollectionManager(api, profiles, Input, hints, shell.RefreshCollections);
                smartLibrary = new SmartLibrary(api, profiles, trophies, Input, app.Dispatcher, shell.Collections.SmartUpdated);
                shell.Collections.Library = smartLibrary;
                shell.ConnectShelves(profiles);
                if (profiles.Enabled)
                    settingsScreen.UseCollections(() => shell.Collections.Open(Guid.Empty, "NagiCoreTextSettings", settingsScreen.RestoreFocus));
                shell.Streams = streams;
                shell.CompanionAddons = companionCard;
                companionCard.Closed += shell.CompanionAddonsClosed;
                idle = new IdleScreen(app.Dispatcher, motion, Input,
                    () => shell.CanShowIdle && !api.Database.Games.Any(game => game.IsLaunching || game.IsRunning),
                    () => api.Database.Games.Where(game => !game.Hidden && IdleArtwork.CanResolve(game.BackgroundImage))
                        .Select(game => new IdleArt(api.Database.GetFullFilePath(game.BackgroundImage), game.Name,
                            game.LastActivity, game.Added, game.Playtime)));
                shell.EditImages = (id, closed) =>
                {
                    var game = api.Database.Games.Get(id);
                    var window = app.MainWindow;
                    var host = window == null ? null : VisualTree.Named<Grid>(window, "NagiGameImagePickerHost");
                    if (game != null && host != null)
                        new GameImagePicker(window, host, Input, game, new GameImageSave(api, squares), steamGridDb,
                            keys.KeyFor(Settings.Current), Settings.Current.UsesSquareArt, shell.FocusContent, motion, glass.Follow,
                            closed).ShowPicker(() => settingsScreen.OpenAt(keyRow, closed));
                };
                shell.OpenScreenshotSource = (id, menu) => ScreenshotSourceMenu.Open(menu, Input, api,
                    api.Database.Games.Get(id), screenshotSources,
                    () => StoreCurrencies.For(Settings.Current.StoreCountry, StoreCurrencies.WindowsRegion()).Country, page.RefreshScreenshots, motion);
                var trailerBrowserFolder = Path.Combine(DataDir, "TrailerBrowser");
                var youTubeAvailable = CompanionAddons.IsReady(companionChecks, CompanionAddons.ExtraMetadataLoader);
                home.TrailerBrowserFolder = page.TrailerBrowserFolder = trailerBrowserFolder;
                shell.OpenManageTrailer = (id, menu) => ManageTrailerMenu.Open(menu, Input, api,
                    api.Database.Games.Get(id), storeClient,
                    () => StoreCurrencies.For(Settings.Current.StoreCountry, StoreCurrencies.WindowsRegion()).Country,
                    trailerBrowserFolder, youTubeAvailable, changed =>
                    {
                        home.RefreshTrailer(changed);
                        page.RefreshTrailer(changed);
                    }, motion);
                shell.GameMenuServices = new GameMenuServices
                {
                    Api = api,
                    Input = Input,
                    Motion = motion,
                    Glass = glass,
                    MenuHints = open => hints.ShowModal(HintPlace.GameMenu, open),
                    Trophies = id => trophies?.For(id)?.Count,
                    ScreenshotSource = id => ScreenshotSourceMenu.Describe(screenshotSources.Choice(id)),
                };
                trailer = new TrailerPlayer(live, () => hoverMusic?.Silence(), () => hints.Style, trailerBrowserFolder);
                hints.StyleChanged += trailer.RefreshHints;
                shell.Trailer = trailer;
                trailer.Opened += () => { wallpaper.Trailer = true; wallpaper.Refresh(); };
                trailer.Closed += () => { wallpaper.Trailer = false; wallpaper.Refresh(); };
                running.InstallFolder = id => api.Database.Games.Get(id)?.InstallDirectory;
                pauser = new GamePauser(running, launch, () => Settings.Current.PauseOnGuide);
                pauser.GuideEnabled = () => Settings.Current.InGameGuide;
                shell.Pauser = pauser;
                quickMenu.Pauser = pauser;
                runningView.Pauser = pauser;
                pauser.Changed += () =>
                {
                    quickMenu.RefreshStatus();
                    runningView.Refresh();
                };
                home.Trailer = trailer;
                home.SilenceGameMusic = () => hoverMusic?.Silence();
                page.Trailer = trailer;
                trailer.Closed += shell.ShowHintsNow;
                UseStreamSetup(api, streams, settingsScreen);
                if (settingsScreen.Streaming != null)
                    settingsScreen.Streaming.Profiles = () => profiles.Enabled ? (IReadOnlyList<ProfileRecord>)profiles.Store.Profiles : new ProfileRecord[0];
                var counts = new PlayerCounts(playerCountClient, steamSearch, app.Dispatcher, () => Settings.Current);
                var battery = new ControllerBattery(app.Resources, app.Dispatcher, Settings.Current);
                shell.Battery = battery;
                battery.Changed += () => topBar.ShowBattery(battery.Shown.Visible);
                home.Counts = counts;
                library.Counts = counts;
                page.Counts = counts;
                Input.Listen(page.Handle, page.Owns);
                Input.Listen(runningView.Handle, runningView.Owns);
                Input.PadBackPressed += runningView.PadBack;
                Input.Listen(quickMenu.Handle, quickMenu.Owns);
                Input.Listen(settingsScreen.Handle, settingsScreen.Owns);
                Input.SuppressNavigationCopies = () => themesScreen.WallpaperOpen;
                Input.Listen(themesScreen.Handle, themesScreen.Owns);
                Input.Listen(profilesScreen.Handle, profilesScreen.Owns);
                Input.Listen(wizardPreferences.Handle, wizardPreferences.Owns);
                Input.Listen(trailer.Handle, trailer.Owns);
                Input.Listen(companionCard.Handle, companionCard.Owns);
                intro.Listen(Input);
                discord = new DiscordScreen(bridge, (prompt, caption, prefill) =>
                {
                    var typed = api.Dialogs.SelectString(prompt, caption, prefill);
                    return typed != null && typed.Result ? typed.SelectedString : null;
                }, (question, action) => ConfirmDiscord(api, question, action));
                discord.VoiceChanged += () => topBar.ShowDiscordCall(discord.LocalVoice);
                quickMenu.UseDiscord(discord);
                discord.Configure(Settings.FilePath, Settings.Current.ShowDiscord);
                StartFriends(api, app, live, settingsScreen);
                sessionSummary = new SessionSummary(api, popUps, app.Dispatcher, () => shell.CanShowSessionSummary, () => Settings.Current.SessionSummary);
                shell.UseTrophies(new TrophiesScreen(api, live, trophies, () => Settings.Current));
                StartStore(api, app, live, storeClient, storePictures, counts);
                store.Page.DlcOwnership = dlcOwnership;
                Action refreshDlcOwnership = () =>
                {
                    page.RefreshDlcOwnership();
                    store.Page.RefreshDlcOwnership();
                };
                steam.Connection.LoginChanged += () =>
                {
                    dlcOwnership.Forget();
                    refreshDlcOwnership();
                };
                steam.Connection.LoggedOn += () => app.Dispatcher.BeginInvoke(refreshDlcOwnership);
                shell.UseActivity(new ActivityScreen(api, live, motion, trophies, glass.Follow, steam));
                shell.Hub = new HubScreen(api, Settings, () => profiles.DisplayName, steam, discord, store, storeClient,
                    storePictures, DataDir, trailer, motion, home.Friends, shell.OpenHubItem, topBar.IsVisible, battery);
                profiles.SignedInChanged += shell.Hub.ProfileChanged;
                shell.Running = running;
                Input.Listen(value =>
                {
                    if (value.Button == PadButton.Guide && guide?.Shortcut(value) == true) return true;
                    return shell.HandleGuide(value);
                }, shell.OwnsGuide);
                var callClock = System.Diagnostics.Stopwatch.StartNew();
                var incomingCall = new IncomingCallDialog(live, motion, discord,
                    () => Settings.Current.DiscordMessagePopUps,
                    () => shell.CanShowCall && PopUps.ForegroundIsOurs(), () => shell.CanReturnToGame, () => callClock.Elapsed, glass.Follow);
                discord.ChecksSlowly = () => playing.Count > 0 && Settings.Current.DiscordMessagePopUps;
                IDisposable callInput = null;
                incomingCall.Opening += () =>
                {
                    idle?.Reset();
                    // The last to listen is the first to hear, and some dialogs start listening only as they open.
                    callInput = Input.Listen(incomingCall.Handle, incomingCall.Owns);
                };
                incomingCall.Closed += previous => callInput?.Dispose();
                shell.UseIncomingCalls(incomingCall);
                sounds.Apply(Settings.Current);
                settingsScreen.UseStorage(new StorageScreen(api, () => app.MainWindow, () => shell.CanShowStorageDetails, shell.StorageDetails, motion));
                settingsScreen.UseSoundPacks(sounds, () =>
                {
                    var window = app.MainWindow;
                    var host = window == null ? null : VisualTree.Named<ContentControl>(window, SoundPackBrowser.HostName);
                    if (host == null)
                    {
                        NagiLog.Info("Sound packs: the theme has no sound pack dialog host");
                        return;
                    }
                    new SoundPackBrowser(window, host, Input, sounds, Settings, hints, motion, glass.Follow,
                        settingsScreen.RefreshSoundPacks, settingsScreen.RestoreFocus, (prompt, caption, prefill) =>
                        {
                            var typed = api.Dialogs.SelectString(prompt, caption, prefill);
                            return typed != null && typed.Result ? typed.SelectedString : null;
                        }, name => ConfirmSoundPackRemoval(api, name)).Show();
                });
                var overTrailer = false;
                var quickMenuWasOpen = false;
                var facts = PressFacts.None;
                shell.DetailsOpened += () => facts |= PressFacts.OpenedDetails;
                shell.GameMenuOpening += () => facts |= PressFacts.OpenedGameMenu;
                settingsScreen.SteppedWithin += () => facts |= PressFacts.SteppedWithin;
                Input.KeyTyped += () => facts |= PressFacts.Typed;
                Input.Delivering += input =>
                {
                    overTrailer = trailer.IsOpen;
                    quickMenuWasOpen = quickMenu.IsOpen;
                    facts = hints.BackGoesNowhere ? PressFacts.BackGoesNowhere : PressFacts.None;
                };
                Input.Delivering += sounds.Delivering;
                Input.Delivered += (input, taken) =>
                {
                    if (quickMenuWasOpen && !quickMenu.IsOpen) facts |= PressFacts.ClosedQuickMenu;
                    if (!overTrailer) sounds.Delivered(input, taken, quickMenu.IsOpen, facts);
                    home.RefreshTrailerPreview();
                };
                Input.PassedToPlaynite += (button, fresh) => sounds.PassedToPlaynite(button, fresh, hints.BackGoesNowhere,
                    NativeFullscreenDialogs.TypesOnKeyboard(System.Windows.Input.Keyboard.FocusedElement));
                publishDisplay(Settings.Current);
                var effectiveCoverSize = streams.Effective(Settings.Current).CoverSize;
                streams.Changed += () =>
                {
                    var current = streams.Effective(Settings.Current);
                    if (effectivePerformance != streams.Effective(displaySettings).PerformanceMode) publishDisplay(displaySettings);
                    library.ApplySquareTiles(current);
                    if (effectiveCoverSize != current.CoverSize)
                    {
                        effectiveCoverSize = current.CoverSize;
                        library.Apply(current);
                    }
                };
                Settings.Changed += (s, e) =>
                {
                    discord.Configure(Settings.FilePath, Settings.Current.ShowDiscord);
                    if (!Settings.Current.DiscordMessagePopUps) popUps.DismissDiscord();
                    if (!Settings.Current.PauseOnGuide) pauser.Resume("Pause games on Guide was turned off");
                    publishDisplay(Settings.Current);
                    shell.ReconcileSectionVisibility();
                    var effective = streams.Effective(Settings.Current);
                    effectiveCoverSize = effective.CoverSize;
                    home.ApplyTabs(Settings.Current);
                    home.RefreshGameArt();
                    home.ShowTimes(Settings.Current.HltbTimes);
                    home.RefreshAgeRating();
                    page.RefreshAgeRating();
                    library.Apply(Settings.Current);
                    sounds.Apply(Settings.Current);
                    hoverMusic?.Apply(Settings.Current);
                    counts.Apply(Settings.Current);
                    battery.Apply(Settings.Current);
                    store?.Apply();
                    ApplySquares();
                };
                settingsWatcher = new SettingsWatcher(Settings.FilePath, Settings, app.Dispatcher);
                profiles.SignedInChanged += () =>
                {
                    shell.ResetGallery();
                    discord.Configure(Settings.FilePath, Settings.Current.ShowDiscord);
                    idle.Reset();
                    home.EndTrailerPreviewVisit();
                    page.ProfileChanged();
                    page.InterruptTrailerPreview();
                    settingsWatcher.Dispose();
                    settingsWatcher = new SettingsWatcher(Settings.FilePath, Settings, app.Dispatcher);
                };
                ResourceWriter.Set(app.Resources, "NagiCoreNoticeVisibility", Visibility.Collapsed);
            });
        }

        // Steam friends for the signed-in profile: the Friends section, the sign-in screen, the top bar's pill, friends on
        // Home and the game page, and the activity pop-ups.
        private void StartFriends(IPlayniteAPI api, Application app, LiveState live, SettingsScreen settingsScreen)
        {
            var steamLibrary = new SteamLibraryIndex(() => api.Database.Games, api.Database.GetFullFilePath);
            var onGames = new FriendsOnGames(steam, steamLibrary);
            home.Friends = onGames;
            library.Friends = onGames;
            page.Friends = onGames;
            onGames.Watch(() => home.ShownGames);
            onGames.Watch(() => new[] { library.ShownGame });
            onGames.Watch(() => page.ShownGames);
            var friendsScreen = new FriendsScreen(live, steam, onGames, steamLibrary);
            var signInScreen = new SteamSignInScreen(live, steam);
            var chat = new ChatScreen(live, steam, onGames, Input, () => shell.ChatInFront);
            friendsScreen.UseDiscord(discord, motion, glass.Follow);
            shell.UseFriends(friendsScreen, signInScreen, chat);
            Input.Listen(signInScreen.Handle, signInScreen.Owns);
            Input.Listen(chat.Handle, chat.Owns);
            friendsScreen.ChatRequested += chat.Open;
            popUps = new PopUps(app.Dispatcher, motion,
                () => shell.NagiInFront && playing.Count == 0 && !signInScreen.IsOpen && PopUps.ForegroundIsOurs(), glass.Follow);
            hints.StyleChanged += popUps.RefreshHint;
            discord.CanShowFriends = () => shell.CanOpenDiscord && playing.Count == 0 && Settings.Current.DiscordMessagePopUps;
            discord.ShowFriends = shell.ShowFriendsForMessage;
            discord.MessageAlert += alert =>
            {
                if (Settings.Current.DiscordMessagePopUps && popUps.Show(alert)) discord.LoadAlertPortrait(alert.Face);
            };
            discord.SessionReset += popUps.DismissDiscord;
            discord.CallGrace = TimeSpan.FromSeconds(2);
            discord.CallStarted += (conversation, sentAsMessage) =>
            {
                if (!Settings.Current.DiscordMessagePopUps) return;
                if (conversation != null) popUps.Dismiss(DiscordScreen.AlertKey(conversation));
                // The dialog announces the call. DiscordBridge adds its own notification right after this event.
                app.Dispatcher.BeginInvoke(new Action(() =>
                {
                    api.Notifications.Remove("discordbridge-n-call");
                    if (sentAsMessage) api.Notifications.Remove("discordbridge-n-" + conversation);
                }));
            };
            new FriendActivity(steam, onGames, popUps, () => Settings.Current, app.Dispatcher) { OpenChat = chat.Open };
            Input.Listen(popUps.Handle, popUps.Owns);
            steam.Chat.Changed += () => topBar.ShowUnread(steam.SignedIn ? steam.Chat.UnreadFriends : 0);

            var accountRow = settingsScreen.Row("NagiCoreTextSteamAccount");
            if (accountRow != null)
            {
                accountRow.ActionLabel = () => steam.SignedIn ? "NagiCoreTextSignOut" : "NagiCoreTextSignIn";
                accountRow.Open = () =>
                {
                    if (!steam.SignedIn)
                    {
                        signInScreen.Open();
                        return;
                    }

                    var answer = api.Dialogs.ShowMessage(Words.Say("NagiCoreTextSteamSignOutConfirmation"),
                        Words.Say("NagiCoreTextSteamAccount"), MessageBoxButton.YesNo);
                    if (answer == MessageBoxResult.Yes) steam.Connection.SignOut();
                };
            }

            Action showPill = () =>
            {
                var shown = steam.SignedIn && steam.Friends.HasList;
                topBar.ShowFriends(shown ? steam.Friends.List().Count(f => f.IsOnline) : (int?)null);
            };
            steam.Connection.Changed += showPill;
            steam.Connection.LoginChanged += () =>
            {
                showPill();
                popUps.Clear();
                if (accountRow != null) settingsScreen.Refresh(accountRow);
            };
            profiles.SignedInChanged += () => steam.UseProfileFolder(Path.GetDirectoryName(Settings.FilePath));
        }

        // The Store section: Steam's store, its pictures and the last lists kept in the data folder.
        private void StartStore(IPlayniteAPI api, Application app, LiveState live, StoreClient client, StorePictures pictures, PlayerCounts counts)
        {
            store = new StoreScreen(api, live, client, new StoreLists(DataDir),
                pictures, () => Settings.Current.StoreCountry, () => steam != null && steam.SignedIn,
                new StoreWishlist(steam.Connection), counts, Input,
                prices, shops, () => Settings.Current.KeyshopPrices);
            store.FollowGlass = glass.Follow;
            store.Page.WishlistRefused += () => popUps?.Show(new PopUp("store:wishlist", null, Words.Say("NagiCoreTextWishlist"), Words.Say("NagiCoreTextSteamDidntChangeYourWishlist")));
            store.Page.TrailerRequested += trailer.OpenStream;
            steam.Connection.LoginChanged += () => app.Dispatcher.BeginInvoke(new Action(() =>
            {
                store.Wishlist.Forget();
                store.ResetAlerts();
                store.ForgetWishlist();
            }));
            var bigPicture = new BigPicture(() => app.MainWindow == null ? IntPtr.Zero : new System.Windows.Interop.WindowInteropHelper(app.MainWindow).Handle);
            store.Page.SteamRequested += (game, button) => bigPicture.OpenStore(game.AppId);
            store.SteamStoreRequested += () => bigPicture.OpenStore(null);
            shell.UseStore(store);
            store.StartAlerts(Input, () => Path.GetDirectoryName(Settings.FilePath),
                () => playing.Count != 0 || app.Dispatcher.HasShutdownStarted,
                () => shell.CanShowIdle && shell.ChatInFront && !idle.Showing && !popUps.Busy
                    && app.MainWindow.IsActive && PopUps.ForegroundIsOurs());
        }

        private void UseUpdates(SettingsScreen settingsScreen)
        {
            var row = settingsScreen.Row("NagiCoreTextCheckForUpdates");
            if (row == null) return;
            row.ActionLabel = () => "NagiCoreTextCheck";
            row.Open = updater.CheckNow;
            updater.Changed += () => settingsScreen.Refresh(row);
        }

        private static void UseStreamSetup(IPlayniteAPI api, StreamDevices streams, SettingsScreen settingsScreen)
        {
            var rows = settingsScreen.Streaming;
            if (rows == null) return;
            var setup = new StreamSetup(streams, (prompt, caption, prefill) =>
            {
                var typed = api.Dialogs.SelectString(prompt, caption, prefill);
                return typed != null && typed.Result ? typed.SelectedString : null;
            }, fingerprint => TrustCertificate(api, fingerprint), settingsScreen.Refresh);
            rows.Port.Open = () => _ = setup.EnterPort(rows.Port);
            rows.Token.Open = () => _ = setup.EnterToken(rows.Token);
            rows.ResetPort = () => _ = setup.ResetPort(rows.Port);
            rows.RemoveToken = () => _ = setup.RemoveToken(rows.Token);
        }

        // Cancel is the default and B's answer, so a stray A never trusts a certificate.
        private static bool TrustCertificate(IPlayniteAPI api, string fingerprint)
        {
            var cancel = new MessageBoxOption(Words.Say("NagiCoreTextCancel"), true, true);
            var trust = new MessageBoxOption(Words.Say("NagiCoreTextTrust"));
            var answer = api.Dialogs.ShowMessage(Words.Say("NagiCoreTextVibepolloCertificatePrompt") +
                Environment.NewLine + Environment.NewLine + fingerprint, Words.Say("NagiCoreTextVibepolloCertificate"), MessageBoxImage.Warning,
                new List<MessageBoxOption> { cancel, trust });
            return answer == trust;
        }

        private static bool ConfirmSoundPackRemoval(IPlayniteAPI api, string name)
        {
            var cancel = new MessageBoxOption(Words.Say("NagiCoreTextCancel"), true, true);
            var remove = new MessageBoxOption(Words.Say("NagiCoreTextRemove"));
            var answer = api.Dialogs.ShowMessage(Words.Say("NagiCoreTextSoundPackRemovePrompt", name),
                Words.Say("NagiCoreTextSoundPackRemove"), MessageBoxImage.None, new List<MessageBoxOption> { cancel, remove });
            return answer == remove;
        }

        private void UseStoreKeys(IPlayniteAPI api, Application app, SettingsScreen settingsScreen)
        {
            var entry = new StoreKeyEntry(api, Settings, settingsScreen);
            var ggRow = settingsScreen.Row("NagiCoreTextGGDealsKey");
            var itadRow = settingsScreen.Row("NagiCoreTextIsThereAnyDealKey");
            var gg = new StoreKeyService("GG.deals",
                Words.Say("NagiCoreTextYourFreeAPIKeyFromGgDealsSettingsAPIItStaysOn"), SecretPurpose.GgDeals,
                key => prices.CheckKey(key, StoreCurrencies.For(Settings.Current.StoreCountry, StoreCurrencies.WindowsRegion()).Country), (s, v) => s.GgDealsKey = v);
            var itad = new StoreKeyService("IsThereAnyDeal",
                Words.Say("NagiCoreTextYourFreeAPIKeyFromIsthereanydealComSettingsAPIItStaysOn"),
                SecretPurpose.IsThereAnyDeal, key => shops.CheckKey(key), (s, v) => s.IsThereAnyDealKey = v);
            if (ggRow != null) ggRow.Open = () => entry.Ask(ggRow, gg);
            if (itadRow != null) itadRow.Open = () => entry.Ask(itadRow, itad);
            prices.KeyRefusedChanged += () => app.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ggRow != null) settingsScreen.Refresh(ggRow);
            }));
            shops.KeyRefusedChanged += () => app.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (itadRow != null) settingsScreen.Refresh(itadRow);
            }));
        }

        // Applies settings everywhere; the Themes screen also passes unsaved ones to preview them.
        private static void Publish(AppearancePublisher appearance, GlassSurfaces glass, MotionPublisher motion, TopBar topBar, HintBar hints,
            NagiSettings settings)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            motion.Apply(settings);
            var palette = appearance.Apply(settings);
            var resourcesMs = watch.ElapsedMilliseconds;
            glass.Tone = appearance.Tone;
            glass.Enabled = !settings.PerformanceMode;
            glass.Refresh();
            var glassMs = watch.ElapsedMilliseconds - resourcesMs;
            topBar.Apply(settings);
            hints.Apply(settings);
            NagiLog.Info($"Appearance: palette {palette?.Id ?? "none"} (asked {settings.Palette}), accent {(settings.Accent.Length > 0 ? settings.Accent : "from palette")}, corners {settings.Corners}, glass {(glass.Enabled ? "blurred" : "solid")} in {watch.ElapsedMilliseconds} ms (resources {resourcesMs}, glass {glassMs})");
        }

        public override void OnGameSelected(OnGameSelectedEventArgs args)
        {
            // Playnite can announce its initial selection before OnApplicationStarted.
            if (!active || musicStartupComplete || hoverMusic != null) return;
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher?.CheckAccess() == true) hoverMusic = HoverMusic.Connect(PlayniteApi, dispatcher);
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            var app = Application.Current;
            if (!active || app == null) return;
            Dates.TimeCulture = TopBar.CachedWindowsCulture;
            app.Dispatcher.BeginInvoke(new Action(() =>
            {
                try { StartFullscreen(app); }
                catch (Exception error)
                {
                    NagiLog.Error("Fullscreen startup failed", error);
                    ResourceWriter.Set(app.Resources, "NagiStartupFailed", true);
                    ResourceWriter.Set(app.Resources, "NagiCoreNoticeVisibility", Visibility.Visible);
                    ResourceWriter.Set(app.Resources, "NagiCheckingAddons", false);
                }
            }), DispatcherPriority.Loaded);
        }

        private GuideTarget CurrentGuideGame()
        {
            if (!active || !Settings.Current.InGameGuide || shell.IsCallOpen ||
                (profiles.Enabled && profiles.SignedIn == null) || playing.Count != 1 ||
                !(running.Current is Guid id) || !playing.Contains(id) || launch.Waiting(id)) return null;

            // Do not enumerate processes or send messages to a suspended window on each input tick.
            var existing = guide?.ActiveTarget;
            if (existing != null)
            {
                if (existing.Game != id || existing.Profile != Settings.FilePath ||
                    GameWindow.ProcessOf(existing.Window) != existing.ProcessId) return null;
                existing.Elapsed = running.Elapsed(id);
                return existing;
            }

            if (!GamePauser.CanPause(running.Elapsed(id), false)) return null;
            var window = ForegroundWindow.Current;
            if (window == IntPtr.Zero || running.WindowOf(id) != window) return null;
            var pid = GameWindow.ProcessOf(window);
            var path = GamePause.ExecutableOf(pid);
            if (!running.IsGuideProcess(id, pid, path)) return null;
            return new GuideTarget
            {
                Game = id, Profile = Settings.FilePath, Window = window, ProcessId = pid,
                Elapsed = running.Elapsed(id), Borderless = GuideOverlay.CanCover(window)
            };
        }

        private void StartFullscreen(Application app)
        {
            metadataProgress = new MetadataProgress();
            metadataProgress.Attach(PlayniteApi, app.Dispatcher);
            if (hoverMusic == null) hoverMusic = HoverMusic.Connect(PlayniteApi, app.Dispatcher);
            musicStartupComplete = true;
            var checkTime = System.Diagnostics.Stopwatch.StartNew();
            companionChecks = CompanionAddons.Check(PlayniteApi.Addons);
            NagiLog.Info($"Startup: checked companion add-ons in {checkTime.ElapsedMilliseconds} ms: "
                + string.Join(", ", companionChecks.Select(addon => $"{addon.Name} {(addon.IsReady ? "ready" : addon.StatusLabel)}")));

            Start(PlayniteApi);
            glass.AdoptExisting();
            motion.AdoptExisting();
            motion.UseDisplay(Application.Current.MainWindow);
            hints.ClaimPlaynitePrompts();
            profiles.Attach(Settings, app.Resources, app.Dispatcher, steam, (LiveState)app.Resources["NagiLive"]);
            appearance.Wallpaper.RefreshDisplay(Settings.Current);
            sounds.Preload();
            sounds.Apply(Settings.Current);
            var addons = AddonData.Find(PlayniteApi, trophies);
            shell.Start(Application.Current.MainWindow, addons);
            WarnOutdatedTheme(app.Dispatcher);
            guide = new GuideOverlay(app.MainWindow, Input, pauser, CurrentGuideGame, motion,
                () => profiles.DisplayName, () => hints.Style, PlayniteApi, trophies, discord, steam);
            Settings.ProfileChanging += guide.ClearGameData;
            steam.Connection.LoginChanged += guide.ClearCaptures;
            guide.Avatar = () => profiles.SignedIn == null ? null : profiles.ViewOf(profiles.SignedIn)?.Picture;
            sessionSummary?.Attach(addons);
            hoverMusic?.Apply(Settings.Current);
            hoverMusic?.Attach(app.MainWindow, Input, shell.MusicTargetAt);
            if (profiles.NeedsFirstSetup) publishDisplay(wizardPreferences.FirstLook());
            if (profilesScreen.OpenFirstSetup())
            {
                ResourceWriter.Set(app.Resources, "NagiCheckingAddons", false);
                profilesScreen.Closed += FinishFirstProfileStartup;
                return;
            }

            ContinueFirstSetup(fromCheck: true);
        }

        // Sections Nagi can't show: their add-on isn't ready, or the theme is older than the Hub.
        private IEnumerable<NagiScreen> MissingSections() => CompanionAddons.SectionsWithoutAddon(companionChecks)
            .Concat(ThemeCompatibility.HasHub(themeVersion) ? Enumerable.Empty<NagiScreen>() : new[] { NagiScreen.Hub });

        // Playnite's own message box, so it appears whatever the older theme is missing.
        private void WarnOutdatedTheme(Dispatcher dispatcher)
        {
            var core = GetType().Assembly.GetName().Version;
            if (!ThemeCompatibility.IsOutdated(themeVersion, core)) return;
            NagiLog.Info($"Theme {themeVersion} is older than Nagi Core {core.ToString(3)}");
            dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    PlayniteApi.Dialogs.ShowMessage(Words.Say("NagiCoreTextThemeOutdated", themeVersion.ToString(), core.ToString(3)),
                        Words.Say("NagiCoreTextThemeOutdatedTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                catch (Exception error) { NagiLog.Error("Outdated theme notice", error); }
            }), DispatcherPriority.ApplicationIdle);
        }

        private void FinishFirstProfileStartup()
        {
            profilesScreen.Closed -= FinishFirstProfileStartup;
            ContinueFirstSetup();
        }

        private void ContinueFirstSetup(bool fromCheck = false)
        {
            if ((profiles.SignedIn?.NeedsAppearanceSetup == true && OpenAppearanceSetup()) ||
                (profiles.SignedIn?.NeedsPreferencesSetup == true && wizardPreferences.Open()))
            {
                if (fromCheck) ResourceWriter.Set(Application.Current.Resources, "NagiCheckingAddons", false);
                return;
            }
            FinishStartup(fromCheck);
        }

        private bool BeginAdditionalSetup(ProfileDraft draft)
        {
            if (!wizardPreferences.CanOpen) return false;
            additionalProfile = draft;
            if (OpenAppearanceSetup()) return true;

            additionalProfile = null;
            return false;
        }

        private bool OpenAppearanceSetup(bool showWallpaper = false) =>
            themesScreen.OpenSetup(additionalProfile == null ? wizardPreferences.FirstLook() : WizardPreferences.AdditionalLook(additionalProfile.Settings),
                additionalProfile?.Profile.Name,
                SaveWizardAppearance, FinishWizardAppearance, additionalProfile == null ? (Action)null : ReturnToAdditionalAvatar,
                showWallpaper);

        private bool SaveWizardAppearance(string palette, string wallpaper)
        {
            if (additionalProfile == null)
                return Settings.SaveAppearance(palette, wallpaper) &&
                    (profiles.SignedIn?.NeedsAppearanceSetup != true || profiles.Store.CompleteAppearanceSetup());

            additionalProfile.Settings.Palette = palette;
            additionalProfile.Settings.Wallpaper = wallpaper;
            return true;
        }

        private void ReturnToAdditionalAvatar()
        {
            additionalProfile = null;
            profilesScreen.ResumeAdditionalAvatar();
        }

        private void ReturnToAppearanceSetup()
        {
            if (!OpenAppearanceSetup(showWallpaper: true)) return;
            wizardPreferences.Hide();
            shell.FocusContent();
            shell.ShowHintsNow();
        }

        private void FinishWizardAppearance()
        {
            if (additionalProfile != null)
            {
                wizardPreferences.Open(additionalProfile.Settings);
                return;
            }

            if (profiles.SignedIn?.NeedsPreferencesSetup == true && wizardPreferences.Open()) return;
            FinishProfileWizard();
        }

        private bool SaveWizardPreferences(NagiSettings draft) => additionalProfile == null
            ? Settings.SaveFirstRunPreferences(draft) && profiles.Store.CompletePreferencesSetup()
            : profiles.Store.AddCompleted(additionalProfile);

        private void FinishProfileWizard()
        {
            if (additionalProfile == null)
            {
                FinishWizardStartup();
                return;
            }

            var id = additionalProfile.Profile.Id;
            additionalProfile = null;
            profilesScreen.FinishAdditionalSetup(id);
        }

        private void FinishWizardStartup()
        {
            shell.FocusContent();
            shell.ShowHintsNow();
            FinishStartup();
            if (companionCard?.AllReady == false) shell.OpenCompanionAddons(fromSettings: false);
        }

        private void FinishStartup(bool fromCheck = false)
        {
            var window = Application.Current.MainWindow;
            trophies?.Refresh();
            trophySetup?.StartLater();
            popUps?.Attach(window);
            steam?.Connection.Start();
            if (profiles.AskAtStart)
            {
                profilesScreen.OpenAtStartup();
                ProfileFromStream(DateTime.UtcNow);
            }
            else shell?.StartSection();

            intro.Leaving = shell == null ? null : (Action<Duration>)shell.EnterFromIntro;
            intro.Finished = () =>
            {
                page?.QueuePrewarm();
                shell?.QueuePrewarm();
            };
            if (fromCheck)
            {
                ResourceWriter.Set(Application.Current.Resources, "NagiCheckingAddons", false);
                if (!profilesScreen.IsOpen) shell.FocusContent();
            }
            idle.Attach(window);
            intro.Play(window, () => sounds.PlayStartup(Settings.Current.StartupSound));
            ApplySquares();
            updater?.StartLater();
        }

        private void ProfileFromStream(DateTime started)
        {
            var streams = shell.Streams;
            if (streams == null) return;
            Action decide = null;
            decide = () =>
            {
                streams.Checked -= decide;
                var id = StreamDevices.StartupProfile(streams.Status, streams.Active, DateTime.UtcNow - started, p => profiles.Store.Find(p) != null);
                if (id != null && profilesScreen.SignInAtStart(id.Value))
                    NagiLog.Info("Streaming: " + streams.Active.Label + " signed in its profile at start");
            };
            if (streams.HasChecked) decide();
            else streams.Checked += decide;
        }

        // Start after Playnite loads its games, so the active screen can give its games priority.
        private void ApplySquares()
        {
            var current = Settings.Current;
            var first = current.SquareTiles ? home.ShelfGames : current.LibrarySquareTiles ? library.VisibleSquareGames() : null;
            squares.Apply(current.UsesSquareArt, keys.KeyFor(current), first);
            home.ApplyTiles(current);
            library.ApplySquareTiles(shell.Streams?.Effective(current) ?? current);
        }

        // Before Playnite runs the game's play action, so what is already running can be told from what the start opens.
        public override void OnGameStarting(OnGameStartingEventArgs args)
        {
            if (!active) return;
            launch?.Starting(args.Game, args.SourceAction);
            var game = args.Game;
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                hoverMusic?.Silence();
                idle?.Reset();
                home?.InterruptTrailerPreview();
                page?.InterruptTrailerPreview();
                trailer?.Close("a game is starting");
                wallpaperSources?.Playback?.Refresh();
                if (shell != null) sessionSummary?.Starting(game.Id, game.Name);
            }));
        }

        public override void OnGameStarted(OnGameStartedEventArgs args)
        {
            if (!active) return;
            running.Started(args.Game.Id, args.StartedProcessId);
            if (playing.Add(args.Game.Id) && playing.Count == 1) steam?.Connection.GameStarted();
            launch?.Started(args.Game.Id, args.StartedProcessId);
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (wallpaperSources?.Playback != null)
                {
                    wallpaperSources.Playback.Game = true;
                    wallpaperSources.Playback.Refresh();
                }
                hoverMusic?.GameStarted(args.Game.Id);
                idle?.Reset();
                home?.InterruptTrailerPreview();
                page?.InterruptTrailerPreview();
                sessionSummary?.Started(args.Game.Id);
                profiles?.GameStarted(args.Game.Id);
                if (playing.Count == 1 && playing.Contains(args.Game.Id)) guide?.GameStarted(args.Game.Id);
                else guide?.ClearGameData();
                home?.RefreshActions();
                page?.RefreshAction();
                runningView?.Refresh();
            }));
        }

        public override void OnGameStopped(OnGameStoppedEventArgs args)
        {
            if (!active) return;
            running.Stopped(args.Game.Id);
            smartLibrary?.Request(true);
            if (playing.Remove(args.Game.Id) && playing.Count == 0) steam?.Connection.GameStopped();
            trophies?.Refresh();
            var cancelled = launch != null && launch.WasCancelled(args.Game.Id);
            launch?.Stopped(args.Game.Id);
            shell?.AfterGame();
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (wallpaperSources?.Playback != null)
                {
                    wallpaperSources.Playback.Game = playing.Count != 0;
                    wallpaperSources.Playback.Refresh();
                }
                hoverMusic?.GameStopped(args.Game.Id);
                guide?.ClearGameData();
                if (guide != null && CurrentGuideGame() == null) guide.Dispose();
                pauser?.Stopped(args.Game.Id);
                page?.RefreshAction();
                sessionSummary?.Stopped(args.Game.Id, args.ElapsedSeconds, cancelled);
            }));
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            if (!active) return;
            smartLibrary?.Dispose();
            metadataProgress?.Dispose();
            Application.Current?.Dispatcher.Invoke(new Action(() =>
            {
                discord?.Configure(null, false);
                wallpaperSources?.Playback?.Dispose();
                launch?.Shutdown();
                hoverMusic?.Dispose();
                home?.ReleaseTrailerPreview();
                page?.ReleaseTrailerPreview();
                store?.StopAlerts();
                idle?.Dispose();
                if (guide != null)
                {
                    Settings.ProfileChanging -= guide.ClearGameData;
                    steam.Connection.LoginChanged -= guide.ClearCaptures;
                    guide.ClearGameData();
                    guide.Dispose();
                }
                pauser?.Stop();
                sounds?.Dispose();
            }));
            shell?.Streams?.Dispose();
            steam?.Connection.Stop();
            settingsWatcher?.Dispose();
            wallpaperWatcher?.Dispose();
            Input?.Dispose();
            NagiLog.Info("Nagi Core stopped");
        }

        private static string ReadFullscreenTheme(IPlayniteAPI api)
        {
            try { return api.ApplicationSettings.FullscreenTheme; }
            catch (Exception) { return null; }
        }
    }
}
