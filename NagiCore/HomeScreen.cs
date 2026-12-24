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
    public sealed class HomeScreen
    {
        public const string HostName = "NagiHomeHost";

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

        private const double CoverGap = 24;
        private const double CoverWidth = 184;
        private const double SquareSide = 276;
        private const double ShelfInset = 96;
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

        // A square tile is as tall as a cover, so the shelf's height and the info block's place stay.
        private double TileWidth => squareTiles ? SquareSide : CoverWidth;

        private double Stride => TileWidth + CoverGap;

        // The tile's width, and the rectangle its rounded clip cuts.
        private void PublishTileSize()
        {
            ResourceWriter.Set(resources, "NagiHomeTileWidth", TileWidth);
            ResourceWriter.Set(resources, "NagiHomeTileRect", new Rect(0, 0, TileWidth, SquareSide));
        }

        // Details opens Playnite's own view; the shell gives focus back when it closes.
        public event Action HandedToPlaynite;
        public event Action<Guid> AchievementsRequested;

        public TrailerPlayer Trailer { get; set; }
        internal Action SilenceGameMusic { get; set; }
        internal string TrailerBrowserFolder { get; set; }
        internal bool TrailerPreviewAudible => trailerPreview?.IsAudible == true;
        internal string TrailerAudioHint => trailerPreview?.AudioHint;

        public event Action ShelfHintsChanged;

        public bool OnActions => onActions;

        internal string SelectedBackground => model.Selected?.Game.BackgroundImage;
        public string ShelfActionLabel => model.Selected?.MainActionKey;

        // Up from here leaves Home's content for the top bar: from the actions, or from an empty tab.
        public bool AtTop => onActions || model.Games.Count == 0;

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
            host.AddHandler(UIElement.GotFocusEvent, new RoutedEventHandler(OnFocused));
            host.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnClicked));
            achievements = addons.Achievements;
            hltb = addons.Hltb;
            squareTiles = settings().SquareTiles;
            PublishTileSize();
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

            if (onActions) return HandleActions(input);
            if (HomeActions.ForShelfInput(input) is HomeAction action)
            {
                Activate(action);
                return true;
            }

            if (input.Action == NagiAction.MoveUp)
            {
                if (input.Kind == InputKind.Press && model.Games.Count > 0)
                {
                    FocusAction(HomeAction.Main);
                }

                return true;
            }

            if (input.Action == NagiAction.Back && input.Kind == InputKind.Press) FocusCover(index);
            var direction = input.Action == NagiAction.MoveLeft || input.Action == NagiAction.MoveRight;
            if (direction && input.Kind == InputKind.Release) EndHeldMove(input);
            if (input.Kind == InputKind.Release || !direction) return true;
            if (input.Kind == InputKind.Press)
            {
                heldFrom = index;
                meter.Start();
            }

            Select(index + (input.Action == NagiAction.MoveLeft ? -1 : 1), true, input.Kind == InputKind.Repeat);
            return true;
        }

        private bool HandleActions(NagiInput input)
        {
            var press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            switch (input.Action)
            {
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    var actions = Actions;
                    var at = Array.IndexOf(actions, focusedAction);
                    var next = at + (input.Action == NagiAction.MoveRight ? 1 : -1);
                    FocusAction(actions[Math.Max(0, Math.Min(actions.Length - 1, next))]);
                    break;
                case NagiAction.MoveDown:
                    FocusCover(index);
                    break;
                case NagiAction.Back:
                    if (press) FocusCover(index);
                    break;
                case NagiAction.Confirm:
                    if (press && Actions.Contains(focusedAction)) Activate(focusedAction);
                    break;
            }

            return true;
        }

        private HomeAction[] Actions => HomeActions.For(model.Info?.TrailerPath != null, model.Info?.HasAchievements == true);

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

        private void EndHeldMove(NagiInput input)
        {
            if (settle.IsEnabled) ShowSelected();
            var stats = meter.Stop(motion.FrameRate);
            var moved = heldFrom < 0 ? 0 : Math.Abs(index - heldFrom);
            heldFrom = -1;
            if (moved < 2) return;
            var managedMb = GC.GetTotalMemory(false) / (1024 * 1024);
            NagiLog.Info($"Frames: held {input.Button} for {stats.Seconds:0.0} s across {moved} games, {stats}; managed memory {managedMb} MB");
        }

        private void BuildTabs(TabSource source)
        {
            var previous = tabs.ToDictionary(t => t.Key);
            tabSource = source;
            tabs = LibraryFilters.BuildTabs(api, source, home: true).Select(CreateTab).ToList();
            foreach (var tab in tabs)
            {
                if (!previous.TryGetValue(tab.Key, out var old)) continue;
                tab.RememberedGame = old.RememberedGame;
                tab.RememberedIndex = old.RememberedIndex;
            }

            foreach (var tab in tabs) tab.Labels = presetLabels;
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
                case "Favorites":
                    return BuiltInTab(tab.Key, tab.DisplayLabel, "NagiCoreTextHomeFavoritesEmpty",
                        HomeShelves.Favorites, HomeShelves.IsFavorite);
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
                foreach (var tab in tabs) tab.Labels = presetLabels;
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

        private void UpdateVisibleTabs() => LibraryFilters.UpdateVisible(tabs, model.Tabs, currentTab, t => t.Count);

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
            var shelfWidth = host.ActualWidth > 2 * ShelfInset ? host.ActualWidth : 1920;
            var visible = (int)Math.Ceiling((shelfWidth - 2 * ShelfInset + CoverGap) / Stride);
            var underlays = new List<Func<Task>>();
            foreach (var at in HomeShelves.CoverOrder(games.Count, selected, visible))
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
            var visibleCovers = (int)Math.Ceiling((1920 - 2 * ShelfInset + CoverGap) / Stride);
            var firstCover = Math.Max(0, Math.Min(index - 1, model.Games.Count - visibleCovers));
            var path = wantedArt ?? model.Art;
            var showArt = model.Selected != null && path != null && (!wantedArtIsCover || string.IsNullOrEmpty(settings()?.Wallpaper));
            var image = showArt && !artLoadTimedOut && path == previewArtPath ? previewArt : null;
            var preview = new ThemePreview(model.Selected, model.Games.Skip(firstCover), model.Tabs.ToArray(), model.EmptyMessage, image) { ArtIsCover = wantedArtIsCover };
            if (showArt && image == null)
                _ = preview.LoadArt(path, ThemePreviewArtWidth);
            return preview;
        }

        // Turning Square tiles off brings the covers back at once: they stay loaded and only the tile's width changes.
        public void ApplyTiles(NagiSettings current)
        {
            if (host == null) return;
            if (current.SquareTiles != squareTiles)
            {
                squareTiles = current.SquareTiles;
                PublishTileSize();
                foreach (var game in model.Games) game.Square = null;
                LoadCovers(model.Games, index);
                snapShelf = true;
                SlideShelf(false);
                snapShelf = false;
                NagiLog.Info("Home: square tiles " + (squareTiles ? "on" : "off"));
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
            RefreshTrailerPreview();
        }

        private static bool FadesForTrailers(NagiSettings settings) =>
            settings.TrailerPreviewFade && SettingsCatalog.TrailerFadeApplies(settings);

        // True when the press only brought back the interface a full-screen trailer had moved aside.
        internal bool TakeTrailerFocusInput(NagiInput input) => trailerFocus?.Take(input) == true;

        internal void RefreshTrailerPreview()
        {
            if (trailerPreview == null) return;
            var path = trailerPreviewsEnabled && settledTrailerGame == model.Selected ? settledTrailerGame?.TrailerPath : null;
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
            if (onActions) focusedAction = Actions[action];
            if (!(element.DataContext is HomeGame game)) return;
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

        private void FocusCover(int at)
        {
            var shelf = Shelf;
            if (!(shelf?.ItemContainerGenerator.ContainerFromIndex(at) is DependencyObject container)) return;
            VisualTree.Descendants(container).OfType<Control>().FirstOrDefault(c => c.Focusable)?.Focus();
        }

        // A held direction repeats faster than a full move, so repeated steps slide in half a focus duration to keep the
        // focused cover at the anchor instead of trailing it.
        private void SlideShelf(bool repeating)
        {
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

            var target = -Math.Min(Math.Max(0, index - 1) * Stride, LastSlide());
            if (!motion.Profile.Slide || snapShelf)
            {
                slide.BeginAnimation(TranslateTransform.XProperty, null);
                slide.X = target;
                return;
            }

            var duration = repeating ? new Duration(TimeSpan.FromTicks(motion.Profile.Focus.TimeSpan.Ticks / 2)) : motion.Profile.Move;
            var animation = motion.Paced(new DoubleAnimation(target, duration) { EasingFunction = motion.MoveEase });
            animation.Freeze();
            slide.BeginAnimation(TranslateTransform.XProperty, animation);
        }

        // At the end of the row the anchor gives way so the last cover rests at the right inset instead of leaving a gap.
        private double LastSlide()
        {
            var visible = host.ActualWidth - 2 * ShelfInset;
            if (visible <= 0) return double.MaxValue;
            return Math.Max(0, model.Games.Count * Stride - CoverGap - visible);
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
            if (game != null) game.TrailerPath = GameTrailer.ActivePath(api.Paths.ConfigurationPath, game.Game.Id);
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
            Drift();
        }

        // Playnite's FadeImage loads each new source on its own task, so a slow picture asked for first can land after a
        // quick one asked for later and stay on screen. It gets one picture at a time: the next waits until the last
        // shows (one of its two Images takes it) or a second has passed.
        private void PassArt()
        {
            if (wantedArt == model.Art && wantedArtIsCover == model.ArtIsCover) return;
            var newPicture = wantedArt != model.Art;
            WatchArtImages();
            model.ArtIsCover = wantedArtIsCover;
            model.Art = wantedArt;
            ShowArtPicture();
            if (!newPicture) return;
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
