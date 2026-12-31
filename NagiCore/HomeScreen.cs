using System;
using System.Collections.Generic;
using System.ComponentModel;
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
    // Fills the theme's NagiHomeHost (info, shelf, hints) and NagiHomeArt (the selected game's art, inside the
    // NagiBackdrop that glass blurs) with one HomeModel, and moves the selection along the shelf.
    public sealed partial class HomeScreen
    {
        public const string HostName = "NagiHomeHost";
        private const string TopBarName = "NagiTopBar";

        public PlayerCounts Counts { get; set; }

        public FriendsOnGames Friends { get; set; }

        public IEnumerable<HomeGame> ShownGames => model.Games.Concat(new[] { model.Info });

        public const string ArtHostName = "NagiHomeArt";
        internal const string TrailerPreviewHostName = "NagiHomeTrailerPreview";
        public const string ShelfName = "NagiHomeShelf";
        public const string ArtZoomName = "NagiArtZoom";
        public const string InfoName = "NagiHomeInfo";
        internal const string ChipsName = "NagiHomeChips";
        public const string EmptyName = "NagiHomeEmpty";

        public const string SquareLayerName = "NagiTileSquare";

        private int firstVisible;
        private const int CoverDecodeWidth = 400;
        private const int SquareDecodeWidth = SquareArt.DecodeWidth;
        private const int MaxCoverDecodes = 3;
        private const int ThemePreviewArtWidth = 1280;
        private const double ZoomedScale = 1.06;
        private static readonly Duration ZoomDuration = new Duration(TimeSpan.FromSeconds(9));
        private static readonly TimeSpan ArtLoadLimit = TimeSpan.FromSeconds(1);
        private static readonly DependencyPropertyDescriptor ImageSourceProperty =
            DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));

        // While a direction is held, each new background would be decoded and uploaded at full size many times a second
        // and drop frames, so the art waits until the selection rests this long or the button is let go.
        private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(150);

        private readonly IPlayniteAPI api;
        private readonly GlassSurfaces glass;
        private readonly MotionPublisher motion;
        private readonly TextEntrance entrance;
        private readonly HomeModel model = new HomeModel();
        private readonly PictureCache<ImageSource> coverCache = new PictureCache<ImageSource>(72);
        private readonly Queue<Func<Task>> pendingCovers = new Queue<Func<Task>>();
        private int coverWorkers;
        private readonly FrameMeter meter = new FrameMeter();
        private ContentControl host;
        private ContentControl artHost;
        private DispatcherTimer settle;
        private int index;
        private int textVersion;
        private int heldFrom = -1;
        private PadButton heldButton;
        private DispatcherTimer artTimeout;
        private readonly HashSet<Image> watchedArtImages = new HashSet<Image>();
        private ArtSettle artSettle;
        private string wantedArt;
        private bool wantedArtIsCover;
        private bool artLoading;
        private ImageSource previewArt;
        private string previewArtPath;
        private bool artLoadTimedOut;
        private TrophyStore achievements;
        private readonly RunningGames running;
        private PlayniteMain playnite;
        private bool onActions;
        private HomeAction focusedAction;
        private readonly Func<NagiSettings> settings;
        private HltbReader hltb;
        private List<ShelfTab> tabs = new List<ShelfTab>();
        private ShelfTab currentTab;
        private ShelfTab requestedTab;
        private GameResultsMotion categoryResults;
        internal Action<Game> ArtworkSelected { get; set; }
        private TabSource tabSource;
        private SectionLabels presetLabels;
        private DispatcherTimer recount;
        private readonly HashSet<Guid> updatedGames = new HashSet<Guid>();
        private bool snapShelf;
        private readonly ResourceDictionary resources;
        private readonly SquareArt squares;
        private bool squareTiles;
        private int coverVersion;
        private TrailerPreview trailerPreview;
        private HomeTrailerFocus trailerFocus;
        private Grid trailerPreviewHost;
        private Func<bool> previewInFront;
        private bool trailerPreviewsEnabled;
        private HomeGame settledTrailerGame;
        // Nagi opens on a game the player didn't pick, so that first game keeps its trailer to itself.
        private bool quietStartupGame = true;

        public HomeScreen(IPlayniteAPI api, ResourceDictionary resources, GlassSurfaces glass, MotionPublisher motion, RunningGames running,
            Func<NagiSettings> settings, SquareArt squares)
        {
            this.api = api;
            this.resources = resources;
            this.glass = glass;
            this.motion = motion;
            entrance = new TextEntrance(motion, glass);
            this.running = running;
            this.settings = settings;
            this.squares = squares;
        }

        private HomeShelfLayout Layout => model.Layout;

        // The tile's width, and the rectangle its rounded clip cuts.
        private void PublishTileSize()
        {
            ResourceWriter.Set(resources, "NagiHomeTileWidth", Layout.TileWidth);
            ResourceWriter.Set(resources, "NagiHomeTileHeight", Layout.TileHeight);
            ResourceWriter.Set(resources, "NagiHomeTileRect", new Rect(0, 0, Layout.TileWidth, Layout.TileHeight));
        }

        // Details opens Playnite's own view; the shell gives focus back when it closes.
        public event Action HandedToPlaynite;
        public event Action<Guid> AchievementsRequested;

        public TrailerPlayer Trailer { get; set; }
        internal Action SilenceGameMusic { get; set; }
        internal string TrailerBrowserFolder { get; set; }
        internal bool TrailerPreviewActive => trailerPreview?.HasPlayer == true;
        internal bool TrailerPreviewAudible => trailerPreview?.IsAudible == true;
        internal string TrailerAudioHint => trailerPreview?.AudioHint;

        public event Action ShelfHintsChanged;

        public bool OnActions => onActions;

        internal string SelectedBackground => model.Selected?.Game.BackgroundImage;
        public string ShelfActionLabel => Selector.EmptyCollection != null ? "NagiCoreTextManageCollections" : model.Selected?.MainActionKey;

        public bool AtTop => Layout.AtTop(index, model.Games.Count, onActions);

        public bool Attach(Window window, PlayniteMain playniteMain, AddonData addons, Func<bool> trailerInFront = null)
        {
            playnite = playniteMain;
            host = VisualTree.Named<ContentControl>(window, HostName);
            artHost = VisualTree.Named<ContentControl>(window, ArtHostName);
            if (host == null || artHost == null)
            {
                NagiLog.Info($"Home: the theme has no {(host == null ? HostName : ArtHostName)}; Home stays off");
                return false;
            }

            settle = new DispatcherTimer(DispatcherPriority.Normal, host.Dispatcher) { Interval = SettleDelay };
            settle.Tick += (s, e) => ShowSelected();
            artTimeout = new DispatcherTimer(DispatcherPriority.Normal, host.Dispatcher) { Interval = ArtLoadLimit };
            artTimeout.Tick += (s, e) =>
            {
                artLoadTimedOut = true;
                ArtShown();
            };
            host.Content = model;
            // Home's template is only built once Home first shows, after its tabs were picked: the outline is placed
            // once that layout has run, or the first tab would show none until the tab changes.
            host.IsVisibleChanged += (s, e) =>
            {
                if (host.IsVisible)
                    host.Dispatcher.BeginInvoke(new Action(() => SlidingPill.In(host, SlidingPill.ChipPillName, motion)?.Place()),
                        DispatcherPriority.Loaded);
            };
            categoryResults = new GameResultsMotion(motion);
            artHost.Content = model;
            if (trailerInFront != null)
            {
                previewInFront = trailerInFront;
                trailerPreview = new TrailerPreview(window.Dispatcher, () =>
                    previewInFront() && PreviewGameHasFocus(), TrailerBrowserFolder);
                trailerPreview.AudioChanged += () => ShelfHintsChanged?.Invoke();
                trailerPreview.SilenceMusic = () => SilenceGameMusic?.Invoke();
                trailerPreview.StartAudible = settings().TrailerPreviewSound;
                trailerFocus = new HomeTrailerFocus(window, host, artHost, motion, glass, FadesForTrailers(settings()));
                trailerPreview.VisibilityChanged += trailerFocus.PreviewVisible;
                artHost.IsVisibleChanged += (s, e) => RefreshTrailerPreview();
                window.Activated += (s, e) => RefreshTrailerPreview();
                window.Deactivated += (s, e) => InterruptTrailerPreview();
            }
            artSettle = ArtSettle.Attach(motion, artHost);
            host.PreviewGotKeyboardFocus += KeepGameMenuOrigin;
            host.IsKeyboardFocusWithinChanged += (s, e) =>
            {
                if (!host.IsKeyboardFocusWithin) EndHeldMove();
                else MoveToTopBar(false);
            };
            if (VisualTree.Named<FrameworkElement>(window, TopBarName) is FrameworkElement topBar)
                topBar.IsKeyboardFocusWithinChanged += (s, e) => { if (topBar.IsKeyboardFocusWithin) MoveToTopBar(true); };
            host.AddHandler(UIElement.GotFocusEvent, new RoutedEventHandler(OnFocused));
            host.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnClicked));
            achievements = addons.Achievements;
            hltb = addons.Hltb;
            squareTiles = settings().SquareTiles;
            model.Layout = new HomeShelfLayout(settings().HomeLayout, squareTiles, host.ActualWidth);
            PublishTileSize();
            host.SizeChanged += (s, e) =>
            {
                if (!e.WidthChanged || e.NewSize.Width <= 0) return;
                model.Layout = new HomeShelfLayout(Layout.Mode, squareTiles, e.NewSize.Width);
                SlideShelf(false, snap: true);
            };
            if (squares != null) squares.Arrived += id => host.Dispatcher.BeginInvoke(new Action(() => SquareArrived(id)));
            presetLabels = settings().ShownPresetLabels;
            BuildTabs(settings().TabSource);
            LoadStartupShelf();
            recount = new DispatcherTimer(DispatcherPriority.Background, host.Dispatcher) { Interval = LibraryFilters.RecountDelay };
            recount.Tick += (s, e) => OnLibraryChanged();
            api.Database.Games.ItemCollectionChanged += (s, e) => QueueRecount();
            api.Database.Games.ItemUpdated += (s, e) => QueueRecount(e.UpdatedItems?.Where(u => u.NewData != null).Select(u => u.NewData.Id).ToList());
            host.Dispatcher.BeginInvoke(new Action(CountTabs), DispatcherPriority.Background);
            return true;
        }

        internal void LoadStartupShelf()
        {
            requestedTab = null;
            onActions = false;
            foreach (var tab in tabs)
            {
                tab.RememberedGame = null;
                tab.RememberedIndex = 0;
            }

            var initial = tabs.FirstOrDefault(t => t.Key == settings().DefaultShelf) ?? tabs[0];
            var games = initial.Games(api.Database.Games);
            if (games.Count == 0 && initial != tabs[0])
            {
                initial = tabs[0];
                games = initial.Games(api.Database.Games);
            }

            SelectTab(initial);
            snapShelf = true;
            try { Load(games: games); }
            finally { snapShelf = false; }
        }

        public void Focus(DispatcherPriority priority = DispatcherPriority.Loaded) => host.Dispatcher.BeginInvoke(new Action(() =>
        {
            SlideShelf(false);
            if (model.Games.Count == 0) VisualTree.Named<FrameworkElement>(host, EmptyName)?.Focus();
            else if (onActions) FocusAction(focusedAction);
            else FocusCover(index);
        }), priority);

        internal void FocusAchievements() => host.Dispatcher.BeginInvoke(
            new Action(() => FocusAction(HomeAction.Achievements)), DispatcherPriority.Loaded);

        // After a game the shelf's order changes (the game just played comes first); the selection follows the game.
        public void Reload() => Load(model.Selected?.Game.Id, index);

        // Home on this game's cover, when its shelf holds it.
        public void Select(Guid gameId) => Load(gameId, index);

        public void RefreshActions()
        {
            model.Info?.RefreshAction();
            ShelfHintsChanged?.Invoke();
        }

        // Home takes every button while it shows, so nothing reaches Playnite's hidden list behind it.
        public bool Handle(NagiInput input)
        {
            if (input.Button == PadButton.R3)
            {
                if (input.Kind == InputKind.Press) trailerPreview?.ToggleAudio(SilenceGameMusic);
                return true;
            }

            if (input.Action == NagiAction.PreviousTab || input.Action == NagiAction.NextTab)
            {
                if (input.Kind == InputKind.Press) StepTab(input.Action == NagiAction.NextTab ? 1 : -1);
                return true;
            }

            if (input.Action == NagiAction.JumpToFirst)
            {
                if (input.Kind == InputKind.Press) Select(0, true);
                return true;
            }

            if (input.Kind == InputKind.Release)
            {
                if (input.Button == heldButton) EndHeldMove();
                return true;
            }

            if (Selector.HandleEmptyCollection(input)) return true;
            if (HomeActions.ForShelfInput(input, onActions) is HomeAction action)
            {
                Activate(action);
                return true;
            }

            if (onActions) return HandleActions(input);
            if (Layout.EnterActions(index, model.Games.Count, input.Action, input.Kind))
            {
                FocusAction(HomeAction.Main);
                return true;
            }

            if (input.Action == NagiAction.Back && input.Kind == InputKind.Press) FocusCover(index);
            var direction = input.Action == NagiAction.MoveLeft || input.Action == NagiAction.MoveRight
                || Layout.IsVertical && (input.Action == NagiAction.MoveUp || input.Action == NagiAction.MoveDown);
            if (!direction) return true;

            // A direction held while returning from the actions or top bar belongs to that group.
            if (input.Kind == InputKind.Repeat && input.Button != heldButton) return true;
            var next = Layout.Move(index, model.Games.Count, input.Action);
            if (next == index) return true;
            if (input.Kind == InputKind.Press)
            {
                heldFrom = index;
                heldButton = input.Button;
                meter.Start();
            }

            Select(next, true, input.Kind == InputKind.Repeat);
            return true;
        }

        private bool HandleActions(NagiInput input)
        {
            var press = input.Kind == InputKind.Press;
            if (Layout.ReturnToCover(focusedAction, input.Action, input.Kind))
            {
                FocusCover(index);
                return true;
            }
            switch (input.Action)
            {
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    var actions = Actions;
                    var at = Array.IndexOf(actions, focusedAction);
                    var next = at + (input.Action == NagiAction.MoveRight ? 1 : -1);
                    FocusAction(actions[Math.Max(0, Math.Min(actions.Length - 1, next))]);
                    break;
                case NagiAction.Confirm:
                    if (press && Actions.Contains(focusedAction)) Activate(focusedAction);
                    break;
            }

            return true;
        }

        private HomeAction[] Actions => model.Info?.Game.Id == model.Selected?.Game.Id
            ? HomeActions.For(model.Info?.TrailerPath != null, model.Info?.HasAchievements == true)
            : HomeActions.For(false, false);

        private int ActionAt(string name) => Array.FindIndex(Actions, action => HomeActions.NameOf(action) == name);

        private void FocusAction(HomeAction action)
        {
            focusedAction = Actions.Contains(action) ? action : HomeAction.Main;
            VisualTree.Named<Control>(host, HomeActions.NameOf(focusedAction))?.Focus();
        }

        private void Activate(HomeAction action)
        {
            var game = model.Selected?.Game;
            if (game == null) return;
            switch (action)
            {
                case HomeAction.Main:
                    if (game.IsRunning) running.Resume(game.Id);
                    else if (!game.IsInstalled) api.InstallGame(game.Id);
                    else api.StartGame(game.Id);
                    NagiLog.Info($"Home: {model.Selected.MainAction} {game.Name}");
                    break;
                case HomeAction.Details:
                    if (playnite != null && playnite.OpenDetails(game.Id)) HandedToPlaynite?.Invoke();
                    NagiLog.Info("Home: details of " + game.Name);
                    break;
                case HomeAction.Trailer:
                    var trailer = model.Info?.TrailerPath;
                    if (trailer != null && Trailer != null && model.Info?.Game.Id == game.Id)
                    {
                        trailerPreview?.Interrupt(manual: true);
                        Trailer.Open(trailer, game.Name, () => FocusAction(HomeAction.Trailer));
                    }
                    break;
                case HomeAction.Achievements:
                    if (model.Info?.HasAchievements == true) AchievementsRequested?.Invoke(model.Info.Game.Id);
                    break;
                case HomeAction.GameMenu:
                    // A library change can recreate the cover while the menu is open.
                    var origin = onActions ? focusedAction : (HomeAction?)null;
                    playnite?.OpenGameMenu(game.Id, () => host.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (model.Games.Count == 0) Focus();
                        else if (origin.HasValue) FocusAction(origin.Value);
                        else FocusCover(index);
                    }), DispatcherPriority.ContextIdle));
                    NagiLog.Info("Home: game menu of " + game.Name);
                    break;
            }
        }

        private void OnClicked(object sender, RoutedEventArgs e)
        {
            if (!(e.OriginalSource is FrameworkElement element)) return;
            var at = ActionAt(element.Name);
            if (at < 0) return;
            focusedAction = Actions[at];
            Activate(focusedAction);
        }

        private void EndHeldMove()
        {
            if (heldFrom < 0) return;
            var stats = meter.Stop(motion.FrameRate);
            var moved = Math.Abs(index - heldFrom);
            var button = heldButton;
            heldFrom = -1;
            heldButton = PadButton.None;
            if (settle.IsEnabled) ShowSelected();
            if (moved < 2) return;
            var managedMb = GC.GetTotalMemory(false) / (1024 * 1024);
            NagiLog.Info($"Frames: held {button} for {stats.Seconds:0.0} s across {moved} games, {stats}; managed memory {managedMb} MB");
        }

        private void BuildTabs(TabSource source)
        {
            foreach (var existing in tabs) remembered[existing.Key] = existing;
            var previous = remembered;
            tabSource = source;
            tabs = Selector.Personal ? Selector.Choices().Select(PersonalTab).ToList() : LibraryFilters.BuildTabs(api, source, home: true).Select(CreateTab).ToList();
            foreach (var tab in tabs)
            {
                if (!previous.TryGetValue(tab.Key, out var old)) continue;
                tab.RememberedGame = old.RememberedGame;
                tab.RememberedIndex = old.RememberedIndex;
            }

            foreach (var tab in tabs) tab.Labels = Selector.Personal ? SectionLabels.TextAndIcon : presetLabels;
            model.Tabs.Clear();
        }

        private ShelfTab CreateTab(GameTab tab)
        {
            switch (tab.Key)
            {
                case "JumpBackIn":
                    return BuiltInTab(tab.Key, tab.DisplayLabel, "NagiCoreTextHomeLibraryEmpty", HomeShelves.JumpBackIn, g => !g.Hidden);
                case "Installed":
                    return BuiltInTab(tab.Key, tab.DisplayLabel, "NagiCoreTextNoGamesAreInstalled", HomeShelves.Installed, HomeShelves.IsInstalled);
                case "NeverPlayed":
                    return BuiltInTab(tab.Key, tab.DisplayLabel, "NagiCoreTextHomeAllGamesPlayed", HomeShelves.NeverPlayed, HomeShelves.IsUnplayed);
                default:
                    var preset = tab.Preset;
                    var filter = preset.Settings ?? new FilterPresetSettings();
                    var presetTab = new ShelfTab(tab.Key, tab.Label, "NagiCoreTextNoGamesMatchThisFilter",
                        games => HomeShelves.Preset(api.Database.GetFilteredGames(filter), filter.Hidden, preset.SortingOrder, preset.SortingOrderDirection),
                        () => api.Database.GetFilteredGames(filter).Count(g => filter.Hidden || !g.Hidden), PickTab);
                    presetTab.ShowIcon(LibraryFilters.IconKey(api, preset), key => host.TryFindResource(key) as Geometry);
                    return presetTab;
            }
        }

        private ShelfTab BuiltInTab(string key, string label, string emptyMessage, Func<IEnumerable<Game>, List<Game>> shelf,
            Func<Game, bool> matches) =>
            new ShelfTab(key, label, emptyMessage, shelf, () => api.Database.Games.Count(matches), PickTab);

        public void ApplyTabs(NagiSettings current)
        {
            if (currentTab == null) return;
            presetLabels = current.ShownPresetLabels;
            if (tabSource == current.TabSource)
            {
                foreach (var tab in tabs) tab.Labels = Selector.Personal ? SectionLabels.TextAndIcon : presetLabels;
                return;
            }

            RememberTab();
            var key = currentTab.Key;
            BuildTabs(current.TabSource);
            SelectTab(tabs.FirstOrDefault(t => t.Key == key) ?? tabs[0]);
            if (currentTab.Key != key) Load(currentTab.RememberedGame, currentTab.RememberedIndex);
            CountTabs();
        }

        private void QueueRecount(List<Guid> updated = null) => host.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (updated != null) updatedGames.UnionWith(updated);
            recount.Stop();
            recount.Start();
        }));

        private void OnLibraryChanged()
        {
            recount.Stop();
            // Game settings saves Favorite and Hidden while it stays open. Rebuilding the shelf under it would move
            // the main window's focus off the cover it has to return to, so wait until it closes.
            if (playnite?.GameMenuPending == true)
            {
                recount.Start();
                return;
            }
            CountTabs();
            var games = currentTab.Games(api.Database.Games);
            var changed = games.Any(g => updatedGames.Contains(g.Id)) ||
                !games.Select(g => g.Id).SequenceEqual(model.Games.Select(g => g.Game.Id));
            updatedGames.Clear();
            if (!changed) return;

            var restoreFocus = host.IsKeyboardFocusWithin;
            Load(model.Selected?.Game.Id, index, games);
            if (restoreFocus) Focus();
        }

        private void CountTabs()
        {
            var watch = Stopwatch.StartNew();
            foreach (var tab in tabs)
                tab.Count = LibraryFilters.CountGames(tab.Label, tab.CountGames);
            UpdateVisibleTabs();
            NagiLog.Info($"Home: counted {tabs.Count} shelves in {watch.ElapsedMilliseconds} ms");
        }

        private void UpdateVisibleTabs()
        {
            LibraryFilters.UpdateVisible(tabs, model.Tabs, currentTab, t => t.Count);
            Selector.Reveal(host, ChipsName, model.Tabs.IndexOf(currentTab), model.Tabs.Count);
        }

        private void SelectTab(ShelfTab tab)
        {
            if (currentTab != null) currentTab.IsCurrent = false;
            currentTab = tab;
            currentTab.IsCurrent = true;
            UpdateVisibleTabs();
            SlidingPill.In(host, SlidingPill.ChipPillName, motion)?.Follow();
        }

        private void StepTab(int by)
        {
            var at = model.Tabs.IndexOf(requestedTab ?? currentTab);
            PickTab(model.Tabs[LibraryFilters.Step(at, model.Tabs.Count, by)]);
        }

        private void RememberTab()
        {
            currentTab.RememberedGame = model.Selected?.Game.Id;
            currentTab.RememberedIndex = index;
        }

        // Each tab restores its own shelf position before the new results enter.
        private void PickTab(ShelfTab tab)
        {
            if (tab == (requestedTab ?? currentTab) || !model.Tabs.Contains(tab)) return;
            requestedTab = tab;
            var direction = Math.Sign(model.Tabs.IndexOf(tab) - model.Tabs.IndexOf(currentTab));
            categoryResults.Switch(direction, () =>
            {
                if (requestedTab != tab) return;
                requestedTab = null;
                if (tab == currentTab || !model.Tabs.Contains(tab)) return;
                RememberTab();
                SelectTab(tab);
                snapShelf = true;
                try { Load(tab.RememberedGame, tab.RememberedIndex); }
                finally { snapShelf = false; }
                if (host.IsVisible && playnite?.DetailsOpen != true && playnite?.GameStatusOpen != true) Focus();
            }, VisualTree.Named<FrameworkElement>(host, "NagiHomeResults"));
        }

        private void Load(Guid? keep = null, int fallback = 0, List<Game> games = null)
        {
            var tab = currentTab;
            games = games ?? tab.Games(api.Database.Games);
            var shelf = games.Select(game => new HomeGame(game, key => host.TryFindResource(key) as Geometry)
            {
                LogoPath = HomeGame.LogoPathFor(api, game)
            }).ToList();
            var target = HomeShelves.IndexToKeep(games.Select(game => game.Id).ToList(), keep, fallback);
            LoadCovers(shelf, target);
            model.Games.ReplaceAll(shelf);
            Selector.EmptyCollection = Selector.Personal && shelf.Count == 0 ? tab : null;
            NagiLog.Info($"Home: {model.Games.Count} games in {tab.Label}");
            if (squareTiles) squares?.Prefer(games);
            LoadTrophies();
            LoadTimes();
            if (model.Games.Count == 0)
            {
                EndTrailerPreviewVisit();
                model.Selected = null;
                textVersion++;
                settle?.Stop();
                onActions = false;
                index = 0;
                model.Info = null;
                model.EmptyMessage = tab.EmptyMessage;
                ShowArt(null);
                ShelfHintsChanged?.Invoke();
                return;
            }

            model.EmptyMessage = null;
            Select(target, false);
        }

        private string FullPath(string databasePath) =>
            string.IsNullOrEmpty(databasePath) ? null : api.Database.GetFullFilePath(databasePath);

        // A square tile shows the top of the cover at the tile's width, so covers are decoded larger then.
        private void LoadCovers(IList<HomeGame> games, int selected)
        {
            coverVersion++;
            pendingCovers.Clear();
            var square = squareTiles && squares != null;
            var width = square ? SquareDecodeWidth : CoverDecodeWidth;
            firstVisible = Layout.FirstVisible(selected, games.Count, firstVisible);
            var underlays = new List<Func<Task>>();
            foreach (var at in HomeShelves.CoverOrder(games.Count, selected, Layout.Capacity, firstVisible))
            {
                var game = games[at];
                var cover = FullPath(game.Game.CoverImage);
                var tile = square ? squares.FileFor(game.Game.Id) : null;
                var coverKey = ArtLoader.CoverKey(cover, width);
                var tileKey = ArtLoader.CoverKey(tile, SquareDecodeWidth);
                var fallback = square && tileKey == null;
                var cachedCover = (fallback ? squares.CachedFallback(cover, coverKey) : null) ?? coverCache.Get(coverKey);
                game.Cover = cachedCover ?? game.Cover;
                if (tileKey != null) game.Square = coverCache.Get(tileKey);
                if (tileKey != null && game.Square == null)
                    pendingCovers.Enqueue(() => DecodeCover(game, tile, tileKey, SquareDecodeWidth, true));
                if (coverKey == null || cachedCover != null) continue;
                Func<Task> load = () => DecodeCover(game, cover, coverKey, width, false, fallback);
                if (tileKey == null) pendingCovers.Enqueue(load);
                else underlays.Add(load);
            }

            // Keep portraits available for transparent squares and switching shape, after the visible art.
            foreach (var load in underlays) pendingCovers.Enqueue(load);
            var workers = Math.Min(pendingCovers.Count, MaxCoverDecodes - coverWorkers);
            for (var i = 0; i < workers; i++) LoadPendingCovers();
        }

        private async void LoadPendingCovers()
        {
            coverWorkers++;
            try
            {
                while (pendingCovers.Count > 0)
                {
                    var load = pendingCovers.Dequeue();
                    try { await load(); }
                    catch (Exception error) { NagiLog.Error("Home: cover failed", error); }
                }
            }
            finally { coverWorkers--; }
        }

        private async Task DecodeCover(HomeGame game, string path, string key, int width, bool square, bool fallback = false)
        {
            var version = coverVersion;
            var image = await Task.Run(() => ArtLoader.Decode(path, width));
            if (image == null) return;
            coverCache.Add(key, image);
            if (fallback) squares.RememberFallback(path, key, image);
            if (version != coverVersion) return;
            if (!square) game.Cover = image;
            else if (game.Square == null) game.Square = image;
        }

        public IList<Game> ShelfGames => model.Games.Select(g => g.Game).ToList();

        public ThemePreview ThemePreview()
        {
            var path = wantedArt ?? model.Art;
            var showArt = model.Selected != null && path != null && !ArtHidden && (!wantedArtIsCover || string.IsNullOrEmpty(settings()?.Wallpaper));
            var image = showArt && !artLoadTimedOut && path == previewArtPath ? previewArt : null;
            var preview = new ThemePreview(model.Selected, model.Games, model.Tabs.ToArray(), model.EmptyMessage, image, Layout, firstVisible)
                { ArtIsCover = wantedArtIsCover };
            if (showArt && image == null)
                _ = preview.LoadArt(path, ThemePreviewArtWidth);
            return preview;
        }

        // Turning Square tiles off brings the covers back at once: they stay loaded and only the tile's width changes.
        public void ApplyTiles(NagiSettings current)
        {
            if (host == null) return;
            var shapeChanged = current.SquareTiles != squareTiles;
            if (shapeChanged || current.HomeLayout != Layout.Mode)
            {
                squareTiles = current.SquareTiles;
                model.Layout = new HomeShelfLayout(current.HomeLayout, squareTiles, host.ActualWidth);
                PublishTileSize();
                if (shapeChanged)
                {
                    foreach (var game in model.Games) game.Square = null;
                    LoadCovers(model.Games, index);
                }
                SlideShelf(false, snap: true);
                if (Layout.IsLeft) _ = LoadSpotlightArt();
                else if (model.Selected != null) model.Selected.SpotlightArt = null;
            }

            if (squareTiles) squares?.Prefer(ShelfGames);
        }

        private void SquareArrived(Guid id)
        {
            if (!squareTiles) return;
            var game = model.Games.FirstOrDefault(g => g.Game.Id == id);
            var path = game == null ? null : squares.FileFor(id);
            if (path == null) return;
            var key = ArtLoader.CoverKey(path, SquareDecodeWidth);
            var version = coverVersion;
            Task.Run(() =>
            {
                var art = ArtLoader.Decode(path, SquareDecodeWidth);
                if (art == null) return;
                host.Dispatcher.BeginInvoke(new Action(() =>
                {
                    coverCache.Add(key, art);
                    if (version != coverVersion || !squareTiles) return;
                    game.Square = art;
                    FadeInSquare(game);
                }));
            });
        }

        private void FadeInSquare(HomeGame game)
        {
            var at = model.Games.IndexOf(game);
            if (at < 0 || !(Shelf?.ItemContainerGenerator.ContainerFromIndex(at) is DependencyObject container)) return;
            var layer = VisualTree.Descendants(container).OfType<FrameworkElement>().FirstOrDefault(e => e.Name == SquareLayerName);
            if (layer == null) return;
            var fade = motion.Paced(new DoubleAnimation(0, 1, motion.Profile.Focus) { EasingFunction = motion.MoveEase });
            fade.Freeze();
            layer.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private void LoadTrophies()
        {
            var reader = achievements;
            if (reader == null) return;
            var games = model.Games.ToList();
            Task.Run(() =>
            {
                foreach (var game in games)
                {
                    var count = reader.For(game.Game.Id)?.Count;
                    if (count != null) host.Dispatcher.BeginInvoke(new Action(() => game.Trophies = count));
                }
            }).ContinueWith(t => NagiLog.Error("Home: trophies failed", t.Exception), TaskContinuationOptions.OnlyOnFaulted);
        }

        private void LoadTimes()
        {
            var reader = hltb;
            if (reader == null) return;
            var games = model.Games.ToList();
            Task.Run(() =>
            {
                foreach (var game in games)
                {
                    var times = reader.Read(game.Game.Id);
                    if (times == null) continue;
                    host.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        game.Beat = times;
                        game.ShowTimes(settings().HltbTimes);
                    }));
                }
            }).ContinueWith(t => NagiLog.Error("Home: HowLongToBeat times failed", t.Exception), TaskContinuationOptions.OnlyOnFaulted);
        }

        public void ShowTimes(HltbTimes mode)
        {
            foreach (var game in model.Games) game.ShowTimes(mode);
        }

        internal void RefreshAgeRating() =>
            model.Info?.ApplyAgeRating(settings().ShowAgeRating, id => api.Database.AgeRatings.Get(id)?.Name);

        private void Select(int wanted, bool focus, bool repeating = false)
        {
            if (model.Games.Count == 0) return;
            var next = Math.Max(0, Math.Min(model.Games.Count - 1, wanted));
            var selected = model.Games[next];
            var changed = selected != model.Selected;
            if (changed) settledTrailerGame = null;
            if (selected.Game.Id != model.Selected?.Game.Id)
            {
                if (model.Selected != null) quietStartupGame = false;
                EndTrailerPreviewVisit();
            }
            if (changed && Layout.IsLeft && !snapShelf && model.Selected != null && model.Games.Contains(model.Selected))
            {
                var duration = ShelfDuration(repeating);
                AnimateSpotlight(ShelfButton(index), motion, duration, model.Selected);
                AnimateSpotlight(ShelfButton(next), motion, duration, null);
            }
            index = next;
            model.Selected = selected;
            SlideShelf(repeating);
            if (focus) FocusCover(index);
            if (!changed) return;
            ShelfHintsChanged?.Invoke();
            if (!repeating)
            {
                ShowSelected();
                return;
            }

            HideText();
            settle.Stop();
            settle.Start();
        }

        private void ShowSelected()
        {
            settle?.Stop();
            ShowArt(model.Selected);
            ShowText(model.Selected);
            settledTrailerGame = model.Selected;
            RefreshTrailerPreview();
            ArtworkSelected?.Invoke(model.Selected?.Game);
        }

        internal void ApplyTrailerPreviewSettings(NagiSettings effective)
        {
            trailerPreviewsEnabled = TrailerPreviewVisit.Enabled(effective, TrailerAutoplay.Home);
            if (trailerPreview != null) trailerPreview.StartAudible = effective.TrailerPreviewSound;
            trailerFocus?.UseSettings(FadesForTrailers(effective));
            var selected = model.Selected;
            if (selected != null && selected == settledTrailerGame) selected.PreviewPath = PreviewPathFor(selected.Game.Id);
            RefreshTrailerPreview();
        }

        private string PreviewPathFor(Guid gameId) =>
            GameTrailer.PreviewPath(api.Paths.ConfigurationPath, gameId, settings().TrailerPreviewVideo);

        private static bool FadesForTrailers(NagiSettings settings) =>
            settings.TrailerPreviewFade && SettingsCatalog.TrailerFadeApplies(settings);

        // True when the press only brought back the interface a full-screen trailer had moved aside.
        internal bool TakeTrailerFocusInput(NagiInput input) => trailerFocus?.Take(input) == true;

        internal void RefreshTrailerPreview()
        {
            if (trailerPreview == null) return;
            var path = trailerPreviewsEnabled && settledTrailerGame == model.Selected ? settledTrailerGame?.PreviewPath : null;
            if (path == null || !previewInFront() || !PreviewGameHasFocus())
            {
                trailerPreview.Interrupt();
                return;
            }

            if (quietStartupGame)
            {
                quietStartupGame = false;
                trailerPreview.Interrupt(manual: true);
                return;
            }

            if (trailerPreviewHost?.IsLoaded != true)
                trailerPreviewHost = VisualTree.Named<Grid>(artHost, TrailerPreviewHostName);
            trailerPreview.Watch(trailerPreviewHost, path, mayStart: true);
        }

        private bool PreviewGameHasFocus()
        {
            if (model.Selected == null || !(Keyboard.FocusedElement is FrameworkElement focused) ||
                !VisualTree.IsInside(host, focused)) return false;

            return CoverAt(focused) == model.Selected.Game.Id ||
                (model.Info?.Game.Id == model.Selected.Game.Id && ActionAt(focused.Name) >= 0);
        }

        internal void RefreshTrailer(Guid gameId)
        {
            var selected = model.Selected;
            var info = model.Info;
            if (selected?.Game.Id != gameId && info?.Game.Id != gameId) return;
            var path = GameTrailer.ActivePath(api.Paths.ConfigurationPath, gameId);
            if (info?.Game.Id == gameId) info.TrailerPath = path;
            if (selected?.Game.Id != gameId) return;
            selected.TrailerPath = path;
            selected.PreviewPath = PreviewPathFor(gameId);
            quietStartupGame = false;
            EndTrailerPreviewVisit();
            RefreshTrailerPreview();
        }

        internal void EndTrailerPreviewVisit()
        {
            trailerPreview?.EndVisit();
            trailerFocus?.RestoreNow();
        }

        internal void InterruptTrailerPreview() => trailerPreview?.Interrupt();

        internal void ReleaseTrailerPreview()
        {
            trailerPreview?.Dispose();
            trailerFocus?.RestoreNow();
            trailerPreview = null;
            trailerPreviewHost = null;
        }

        // WPF tries the first Home button when a focused menu page is detached. Only the
        // original control may regain keyboard focus while the menu changes pages.
        private void KeepGameMenuOrigin(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (playnite?.GameMenuPending == true && e.NewFocus is FrameworkElement target && !target.IsFocused)
                e.Handled = true;
        }

        private void OnFocused(object sender, RoutedEventArgs e)
        {
            if (!(e.OriginalSource is FrameworkElement element)) return;
            var action = ActionAt(element.Name);
            onActions = action >= 0;
            if (onActions)
            {
                focusedAction = Actions[action];
                EndHeldMove();
                return;
            }

            // During the text fade the action buttons still inherit the previous game's data.
            if (!(element.DataContext is HomeGame game) || !VisualTree.IsInside(Shelf, element)) return;
            var focused = model.Games.IndexOf(game);
            if (focused >= 0 && focused != index) Select(focused, false);
        }

        private ItemsControl shelf;
        private ItemsControl Shelf => shelf ?? (shelf = VisualTree.Named<ItemsControl>(host, ShelfName));

        internal Guid? CoverAt(DependencyObject element)
        {
            if (!VisualTree.IsInside(host, element)) return null;
            var control = Shelf;
            var container = control == null ? null : ItemsControl.ContainerFromElement(control, element);
            return container is FrameworkElement cover && cover.IsVisible && cover.DataContext is HomeGame game
                ? game.Game.Id : (Guid?)null;
        }

        private void FocusCover(int at) => ShelfButton(at)?.Focus();

        private void MoveToTopBar(bool inTopBar)
        {
            if (model.InTopBar == inTopBar) return;
            if (Layout.IsLeft && host.IsVisible && model.Selected != null && model.Games.Contains(model.Selected))
                AnimateSpotlight(ShelfButton(index), motion, motion.Profile.Move, null);
            model.InTopBar = inTopBar;
        }

        private Duration ShelfDuration(bool repeating) => repeating
            ? new Duration(TimeSpan.FromTicks(motion.Profile.Focus.TimeSpan.Ticks / 2))
            : motion.Profile.Move;

        private Button ShelfButton(int at)
        {
            var container = Shelf?.ItemContainerGenerator.ContainerFromIndex(at);
            return container == null ? null : VisualTree.Descendants(container).OfType<Button>().FirstOrDefault();
        }

        // Start at the current pose, even mid-scroll. The template supplies the destination
        // values as soon as IsSelected changes, including the square thumbnail dimensions.
        internal static void AnimateSpotlight(Button button, MotionPublisher motion, Duration duration, HomeGame leaving)
        {
            if (button?.Template == null || !motion.Profile.Slide)
            {
                if (leaving != null) leaving.SpotlightArt = null;
                return;
            }

            void Animate(string part, DependencyProperty property)
            {
                if (!(button.Template.FindName(part, button) is FrameworkElement element)) return;
                var animation = motion.Paced(new DoubleAnimation
                {
                    From = (double)element.GetValue(property),
                    Duration = duration,
                    EasingFunction = motion.MoveEase,
                    FillBehavior = FillBehavior.Stop
                });
                if (part == "SpotlightBanner" && leaving != null)
                    animation.Completed += (s, e) => { if (!leaving.IsSelected) leaving.SpotlightArt = null; };
                MotionPublisher.Start(element, property, animation);
            }

            Animate("SpotlightRow", FrameworkElement.HeightProperty);
            Animate("SpotlightBanner", UIElement.OpacityProperty);
            Animate("SpotlightThumb", FrameworkElement.WidthProperty);
            Animate("SpotlightThumb", FrameworkElement.HeightProperty);
            Animate("SpotlightStatus", FrameworkElement.HeightProperty);
            Animate("SpotlightStatus", UIElement.OpacityProperty);
        }

        private async Task LoadSpotlightArt()
        {
            var game = model.Selected;
            var path = wantedArt;
            if (!Layout.IsLeft || game == null || path == null || wantedArtIsCover) return;
            if (!artLoadTimedOut && path == previewArtPath && previewArt != null)
            {
                ShowSpotlightArt(game, previewArt);
                return;
            }

            // FadeImage may miss a source notification or finish after its timeout.
            // Give it the first chance, then decode just a card-sized copy for the resting game.
            await Task.Delay(SettleDelay);
            if (!Layout.IsLeft || game != model.Selected || game.SpotlightArt != null || path != wantedArt) return;
            const int width = 720;
            var key = ArtLoader.CoverKey(path, width);
            if (key == null) return;
            var picture = coverCache.Get(key);
            if (picture == null)
            {
                picture = await Task.Run(() => ArtLoader.Decode(path, width));
                if (picture == null) return;
                coverCache.Add(key, picture);
            }
            if (path == wantedArt) ShowSpotlightArt(game, picture);
        }

        private void ShowSpotlightArt(HomeGame game, ImageSource picture)
        {
            if (!Layout.IsLeft || game == null || game != model.Selected || game.SpotlightArt != null ||
                wantedArt != FullPath(game.Game.BackgroundImage)) return;
            game.SpotlightArt = picture;
            RevealSpotlightArt(ShelfButton(index), motion);
        }

        internal static void RevealSpotlightArt(Button button, MotionPublisher motion)
        {
            if (!motion.Profile.Slide || !(button?.Template?.FindName("SpotlightBanner", button) is Grid banner)) return;

            // Replace the row's in-progress fade so the picture and its shading start together.
            MotionPublisher.Start(banner, UIElement.OpacityProperty, motion.Tween(0, 1, motion.Profile.Focus,
                ease: new SineEase { EasingMode = EasingMode.EaseInOut }));
            if (!motion.Profile.Zoom || !(button.Template.FindName("SpotlightArt", button) is Border art) ||
                !(art.Background is ImageBrush brush) || brush.IsFrozen) return;
            var scale = new ScaleTransform(1, 1, 0.7, 0.5);
            brush.RelativeTransform = scale;
            var zoom = motion.Tween(1.06, 1, motion.Profile.HomeListZoom, ease: new SineEase { EasingMode = EasingMode.EaseOut });
            MotionPublisher.Start(scale, ScaleTransform.ScaleXProperty, zoom);
            MotionPublisher.Start(scale, ScaleTransform.ScaleYProperty, zoom);
        }


        // A held direction repeats faster than a full move, so repeated steps slide in half a focus duration to keep the
        // focused cover at the anchor instead of trailing it.
        private void SlideShelf(bool repeating, bool snap = false)
        {
            firstVisible = Layout.FirstVisible(index, model.Games.Count, firstVisible);
            var shelf = Shelf;
            if (shelf == null) return;
            for (var i = 0; i < model.Games.Count; i++)
            {
                if (shelf.ItemContainerGenerator.ContainerFromIndex(i) is UIElement container) Panel.SetZIndex(container, i == index ? 1 : 0);
            }

            if (!(shelf.RenderTransform is TranslateTransform slide)) return;
            if (slide.IsFrozen)
            {
                slide = slide.Clone();
                shelf.RenderTransform = slide;
            }

            var axis = Layout.IsVertical ? TranslateTransform.YProperty : TranslateTransform.XProperty;
            var target = Layout.IsVertical ? -(firstVisible / Layout.Columns) * Layout.RowStride
                : -Math.Min(Math.Max(0, index - 1) * Layout.Stride, LastSlide());
            if (snap)
            {
                var other = Layout.IsVertical ? TranslateTransform.XProperty : TranslateTransform.YProperty;
                slide.BeginAnimation(other, null);
                slide.SetValue(other, 0d);
            }
            if (!motion.Profile.Slide || snapShelf || snap)
            {
                slide.BeginAnimation(axis, null);
                slide.SetValue(axis, target);
                return;
            }

            var duration = ShelfDuration(repeating);
            if (Layout.IsLeft) glass?.Follow(duration.TimeSpan);
            var animation = motion.Paced(new DoubleAnimation(target, duration) { EasingFunction = motion.MoveEase });
            animation.Freeze();
            slide.BeginAnimation(axis, animation);
        }

        // At the end of the row the anchor gives way so the last cover rests at the right inset instead of leaving a gap.
        private double LastSlide()
        {
            var visible = host.ActualWidth - 2 * HomeShelfLayout.Inset;
            if (visible <= 0) return double.MaxValue;
            return Math.Max(0, model.Games.Count * Layout.Stride - HomeShelfLayout.Gap - visible);
        }

        private void HideText()
        {
            textVersion++;
            var fadeOut = motion.Paced(new DoubleAnimation(0, new Duration(motion.Profile.TextDelay)) { EasingFunction = motion.MoveEase });
            VisualTree.Named<FrameworkElement>(host, InfoName)?.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        }

        // The old text fades out while the new art starts; the new text follows once the art has a head start.
        private void ShowText(HomeGame game)
        {
            var version = ++textVersion;
            if (game != null)
            {
                game.TrailerPath = GameTrailer.ActivePath(api.Paths.ConfigurationPath, game.Game.Id);
                game.PreviewPath = PreviewPathFor(game.Game.Id);
            }
            PrepareText(game);
            Friends?.Apply(game);
            Counts?.Show(PlayerCounts.Home, game, model.Games.Select(g => g.Game).ToList(), game == null ? -1 : model.Games.IndexOf(game));
            var info = VisualTree.Named<FrameworkElement>(host, InfoName);
            if (info == null || model.Info == null)
            {
                if (info != null) entrance.Settle(info);
                model.Info = game;
                RefreshAgeRating();
                return;
            }

            var profile = motion.Profile;
            var fadeOut = motion.Paced(new DoubleAnimation(0, new Duration(profile.TextDelay)) { EasingFunction = motion.MoveEase });
            fadeOut.Completed += (s, e) =>
            {
                if (version != textVersion) return;
                model.Info = game;
                RefreshAgeRating();
                entrance.Play(info);
            };
            info.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        }

        private static void PrepareText(HomeGame game)
        {
            if (game == null) return;
            game.RefreshMeta(DateTime.Now);
            game.RefreshAction();
            game.LoadLogo();
        }

        private void ShowArt(HomeGame game)
        {
            var background = FullPath(game?.Game.BackgroundImage);
            var cover = FullPath(game?.Game.CoverImage);
            var kind = HomeShelves.ArtFor(ArtLoader.IsLocalFile(background), ArtLoader.IsLocalFile(cover));
            wantedArtIsCover = kind == ArtKind.Cover;
            wantedArt = kind == ArtKind.Background ? background : kind == ArtKind.Cover ? cover : null;
            if (!artLoading) PassArt();
            if (Layout.IsLeft) _ = LoadSpotlightArt();
            Drift();
        }

        // Playnite's FadeImage loads each new source on its own task, so a slow picture asked for first can land after a
        // quick one asked for later and stay on screen. It gets one picture at a time: the next waits until the last
        // shows (one of its two Images takes it) or a second has passed.
        // While Game art is Hidden the screen gets no art and shows the wallpaper; wantedArt still feeds the Left shelf's row.
        private void PassArt()
        {
            var hidden = ArtHidden;
            var shown = hidden ? null : wantedArt;
            var shownIsCover = !hidden && wantedArtIsCover;
            if (shown == model.Art && shownIsCover == model.ArtIsCover) return;
            var newPicture = shown != model.Art;
            WatchArtImages();
            model.ArtIsCover = shownIsCover;
            model.Art = shown;
            ShowArtPicture();
            if (!newPicture || shown == null) return;
            artLoading = true;
            artTimeout.Stop();
            artTimeout.Start();
        }

        private void ShowArtPicture()
        {
            var path = model.Art;
            var blurred = model.ArtIsCover && path != null ? CoverBackdrop.Cached(path) : null;
            if (!model.ArtIsCover || path == null || blurred != null)
            {
                model.ArtPicture = blurred ?? path;
                return;
            }

            _ = BlurCover(path);
        }

        private async Task BlurCover(string path)
        {
            var blurred = await Task.Run(() => CoverBackdrop.For(path));
            if (model.Art == path && model.ArtIsCover) model.ArtPicture = blurred ?? path;
        }

        private bool ArtHidden => settings()?.HideGameArt == true;

        // Game art changed in Look: a picture still loading passes the new choice on when it shows.
        internal void RefreshGameArt()
        {
            if (host != null && !artLoading) PassArt();
        }

        private void ArtShown()
        {
            if (!artLoading) return;
            artLoading = false;
            artTimeout.Stop();
            PassArt();
        }

        private void WatchArtImages()
        {
            artSettle?.Watch();
            foreach (var image in VisualTree.Descendants(artHost).OfType<Image>())
            {
                if (!watchedArtImages.Add(image)) continue;
                ImageSourceProperty.AddValueChanged(image, (s, e) =>
                {
                    if (!artLoadTimedOut && artLoading && image.Source != null)
                    {
                        previewArtPath = model.Art;
                        previewArt = image.Source;
                        if (previewArtPath == wantedArt && !wantedArtIsCover) ShowSpotlightArt(model.Selected, previewArt);
                    }
                    ArtShown();
                });
            }
        }

        // The slow zoom is the one linear motion; it turns around at each new picture instead of jumping back.
        private void Drift()
        {
            if (!(VisualTree.Named<FrameworkElement>(artHost, ArtZoomName) is FrameworkElement zoom) || !(zoom.RenderTransform is ScaleTransform scale)) return;
            if (scale.IsFrozen)
            {
                scale = scale.Clone();
                zoom.RenderTransform = scale;
            }

            if (!motion.Profile.Zoom)
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                scale.ScaleX = scale.ScaleY = 1;
                return;
            }

            var target = scale.ScaleX < (1 + ZoomedScale) / 2 ? ZoomedScale : 1.0;
            var animation = motion.Paced(new DoubleAnimation(target, ZoomDuration));
            animation.Freeze();
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }
    }
}
