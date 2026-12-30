using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Nagi.Core
{
    public sealed class PaletteItem : Observable
    {
        private bool isFocused;
        private bool isApplied;
        private BitmapSource thumbnail;
        private bool loading;
        private readonly WallhavenPicture first;
        public BitmapSource Thumbnail { get => thumbnail; private set => Set(ref thumbnail, value); }

        internal bool NeedsThumbnail => !loading && Thumbnail == null && first != null;

        internal async Task Visible(Wallhaven online)
        {
            if (!NeedsThumbnail || online == null) return;
            loading = true;
            var path = await online.FileFor(Id, first, false);
            Thumbnail = await Task.Run(() => WallpaperPictures.Thumbnail(path));
            loading = false;
        }

        public PaletteItem(Palette palette)
        {
            Id = palette.Id;
            Name = palette.Name;
            IsLight = palette.IsLight;
            first = palette.Wallpapers.FirstOrDefault();
            var background = BrushOf(palette, "Background");
            var accent = BrushOf(palette, "Accent");
            Background = background;
            Surface = BrushOf(palette, "Surface");
            Accent = accent;
            Ink = BrushOf(palette, "Ink");
            var shade = background.Color;
            ThumbnailVeil = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(240, shade.R, shade.G, shade.B), 0),
                new GradientStop(Color.FromArgb(153, shade.R, shade.G, shade.B), 0.45),
                new GradientStop(Color.FromArgb(0, shade.R, shade.G, shade.B), 0.85)
            }, new Point(), new Point(1, 0));
            Swatch = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(background.Color, 0.5), new GradientStop(accent.Color, 0.5)
            }, new Point(), new Point(1, 1));
            ThumbnailVeil.Freeze();
            Swatch.Freeze();
        }

        public string Id { get; }

        public string Name { get; }

        public Brush Background { get; }
        public Brush Surface { get; }

        public Brush Accent { get; }

        public bool IsLight { get; }
        public Brush Ink { get; }
        public Brush ThumbnailVeil { get; }
        public Brush Swatch { get; }

        public ICommand Pick { get; set; }

        public bool IsFocused
        {
            get => isFocused;
            set => Set(ref isFocused, value);
        }

        public bool IsApplied
        {
            get => isApplied;
            set => Set(ref isApplied, value);
        }

        private static SolidColorBrush BrushOf(Palette palette, string role)
        {
            var brush = new SolidColorBrush(palette.Colors.TryGetValue(role, out var color) ? color : Colors.Gray);
            brush.Freeze();
            return brush;
        }
    }

    public sealed class ThemeTile : Observable
    {
        private bool isFocused;
        private bool isEditing;

        public ThemeTile(SettingRow row)
        {
            Row = row;
        }

        public SettingRow Row { get; }

        public ICommand Pick { get; set; }
        public ICommand Previous { get; set; }
        public ICommand Next { get; set; }

        public bool IsFocused
        {
            get => isFocused;
            set => Set(ref isFocused, value);
        }

        public bool IsEditing
        {
            get => isEditing;
            set => Set(ref isEditing, value);
        }
    }

    public sealed class ThemeCover
    {
        public ThemeCover(HomeGame game, bool isSelected)
        {
            Game = game;
            IsSelected = isSelected;
        }

        public HomeGame Game { get; }

        public bool IsSelected { get; }
    }

    // The small Home drawn on the Themes screen: the game Home shows and covers from its shelf.
    public sealed class ThemePreview : Observable
    {
        private bool showsSection;
        private string videoStatus;
        public string VideoStatus { get => videoStatus; internal set => Set(ref videoStatus, value); }
        private ImageSource art;
        public bool ShowsSection { get => showsSection; internal set => Set(ref showsSection, value); }

        public string SectionTitle => Words.Say("NagiCoreTextFriends");
        public const string NoGameName = "Nagi";

        public ThemePreview(HomeGame info, IList<HomeGame> games, IReadOnlyList<ShelfTab> tabs, string emptyMessage,
            ImageSource art = null, HomeShelfLayout layout = null, int firstVisible = 0)
        {
            this.art = art;
            Info = info;
            Tabs = tabs;
            EmptyMessage = emptyMessage;
            // The miniature always uses a 1920-wide canvas, even on an ultrawide display.
            Layout = layout == null ? new HomeShelfLayout(HomeLayout.BottomShelf, false)
                : layout.IsVertical ? layout : new HomeShelfLayout(layout.Mode, layout.Square);
            var selected = Math.Max(0, games.IndexOf(info));
            var first = Layout.FirstVisible(selected, games.Count, firstVisible);
            Covers = games.Skip(first).Take(Layout.Capacity).Select(game => new ThemeCover(game, game == info)).ToList();
            if (!Layout.IsVertical && selected > first + 1)
            {
                var width = Covers.Count * Layout.Stride - HomeShelfLayout.Gap;
                CoverOffset = Math.Min(0, 1920 - 2 * HomeShelfLayout.Inset - width);
            }
        }

        public static ThemePreview Empty => new ThemePreview(null, Array.Empty<HomeGame>(), Array.Empty<ShelfTab>(), null);

        public HomeGame Info { get; }
        public string GameName => Info?.Name ?? NoGameName;
        public IReadOnlyList<ShelfTab> Tabs { get; }
        public string EmptyMessage { get; }

        internal bool ArtIsCover { get; set; }
        public ImageSource Art => art;

        public Visibility ArtVisibility => Art == null ? Visibility.Collapsed : Visibility.Visible;

        public HomeShelfLayout Layout { get; }
        public double CoverOffset { get; }
        public IReadOnlyList<ThemeCover> Covers { get; }

        internal async Task LoadArt(string path, int width)
        {
            var picture = await Task.Run(() => ArtLoader.Decode(path, width));
            if (picture == null) return;
            Set(ref art, picture, nameof(Art));
            Notify(nameof(ArtVisibility));
        }
    }

    public enum ThemesMode { List, Tiles, Editing, Picker }

    public struct ThemesFocus
    {
        public ThemesFocus(ThemesMode mode, int palette, int tile)
        {
            Mode = mode;
            Palette = palette;
            Tile = tile;
        }

        public ThemesMode Mode { get; }

        public int Palette { get; }

        public int Tile { get; }
    }

    public static class ThemesMoves
    {
        public const int Columns = 3;

        public static ThemesFocus Move(ThemesFocus at, int palettes, int tiles, int dx, int dy)
        {
            switch (at.Mode)
            {
                case ThemesMode.List:
                    var next = GridMoves.Step(at.Palette, palettes, Columns, dx, dy);
                    return new ThemesFocus(ThemesMode.List, next, at.Tile);
                case ThemesMode.Tiles:
                    var done = tiles - 1;
                    if (dx < 0 && (at.Tile % Columns == 0 || at.Tile == done))
                        return new ThemesFocus(ThemesMode.Picker, at.Palette, at.Tile);
                    var tile = at.Tile;
                    if (dy > 0 && tile < done)
                        tile = tile < Columns ? Math.Min(tile + Columns, done - 1) : done;
                    else if (dy < 0 && tile >= Columns)
                        tile = tile == done ? Columns + Columns / 2 : tile - Columns;
                    else if (dx != 0 && tile < done)
                        tile = GridMoves.Step(tile, done, Columns, dx, 0);
                    return new ThemesFocus(ThemesMode.Tiles, at.Palette, tile);
                default:
                    return at;
            }
        }
    }

    public sealed class ThemesModel : Observable
    {
        private WallpaperMenu wallpaperDialog;
        public WallpaperMenu WallpaperDialog { get => wallpaperDialog; internal set => Set(ref wallpaperDialog, value); }
        private WallpaperPicker picker;
        public WallpaperPicker Picker { get => picker; internal set => Set(ref picker, value); }
        private bool customize;
        public bool IsCustomizeStep
        {
            get => customize;
            internal set { Set(ref customize, value); Notify(nameof(IsThemeStep)); Notify(nameof(Title)); Notify(nameof(WizardSteps)); }
        }
        public IReadOnlyList<bool> WizardSteps =>
            Core.WizardSteps.At(!FirstSetup ? 0 : IsThemeStep ? Core.WizardSteps.Theme : Core.WizardSteps.Wallpaper);
        public bool IsThemeStep => !IsCustomizeStep;
        public string Title => IsThemeStep ? Words.Say(FirstSetup ? "NagiCoreTextChooseYourTheme" : "NagiCoreTextThemes") :
            FirstSetup ? Words.Say("NagiCoreTextChooseYourWallpaper") : Words.Say("NagiCoreTextCustomize") + " · " + FocusedPalette.Name;
        private bool firstSetup;
        public bool FirstSetup
        {
            get => firstSetup;
            internal set { Set(ref firstSetup, value); Notify(nameof(Title)); Notify(nameof(WizardSteps)); }
        }

        private string setupProblem;
        public string SetupProblem
        {
            get => setupProblem;
            internal set => Set(ref setupProblem, value);
        }
        private PaletteItem focusedPalette;
        public PaletteItem FocusedPalette { get => focusedPalette; internal set => Set(ref focusedPalette, value); }
        public SolidColorBrush PreviewAccent { get; } = new SolidColorBrush();
        public IReadOnlyList<ThemeTile> FirstTileRow => Tiles.Take(ThemesMoves.Columns).ToList();
        public IReadOnlyList<ThemeTile> SecondTileRow => Tiles.Skip(ThemesMoves.Columns).Where(tile => !tile.Row.IsAction).ToList();
        public ThemeTile DoneTile => Tiles.LastOrDefault(tile => tile.Row.IsAction);

        private string heading;
        private string backLabel;
        private ThemePreview preview = ThemePreview.Empty;

        // Where B returns, for the page header's pill. None during first-time setup, which keeps its wizard header.
        public string BackLabel
        {
            get => backLabel;
            internal set => Set(ref backLabel, value);
        }

        public ICommand GoBack { get; internal set; }

        public ThemesModel(IReadOnlyList<PaletteItem> palettes, IReadOnlyList<ThemeTile> tiles)
        {
            Palettes = palettes;
            Tiles = tiles;
        }

        public IReadOnlyList<PaletteItem> Palettes { get; }

        public IReadOnlyList<ThemeTile> Tiles { get; }

        public string Heading
        {
            get => heading;
            set => Set(ref heading, value);
        }

        public ThemePreview Preview
        {
            get => preview;
            set => Set(ref preview, value);
        }
    }

    // The Themes screen (NagiThemesHost, shown through NagiLive.ThemesVisibility) over Nagi settings. Moving through the
    // palettes and changing a tile only preview a copy of the signed-in profile's settings; A saves the one value
    // chosen, and leaving puts the saved look back.
    public sealed partial class ThemesScreen
    {
        public const string HostName = "NagiThemesHost";
        internal const string PanelName = "NagiThemesContent";
        internal const string BackdropName = "NagiThemesBackdrop";
        private const string ChoicesName = "NagiThemesChoices";
        private const string ThemePreviewName = "ThemePreview";
        private const string CustomizePreviewName = "CustomizePreview";
        public static readonly string[] TileRows = { "NagiCoreTextAccent", "NagiCoreTextCorners", "NagiCoreTextMotion" };

        private readonly LiveState live;
        private readonly SettingsStore store;
        private readonly MotionPublisher motion;
        private readonly Action<TimeSpan> follow;
        private readonly Action<NagiSettings> preview;
        private readonly Func<string> profileName;
        private readonly Func<ThemePreview> homePreview;
        private readonly List<PaletteItem> palettes;
        private readonly List<ThemeTile> tiles;
        private readonly ThemesModel model;
        private ContentControl host;
        private OverlayMotion transition;
        private Func<string, string, bool> finishSetup;
        private Action setupComplete;
        private Action setupBack;
        private NagiSettings setupStart;
        private ThemesFocus focus;
        private NagiSettings trial;
        private readonly IReadOnlyList<Palette> paletteList;
        private readonly WallpaperSources sources;
        private readonly Wallhaven online;
        private WallpaperBackdrop pickerBackdrop;
        internal AppearancePublisher Appearance { get; set; }
        private ResourceDictionary previewColors;
        private FrameworkElement previewGlass;
        private List<WallpaperSource> own = new List<WallpaperSource>();
        private List<WallpaperSource> games = new List<WallpaperSource>();
        private int catalogueVersion;
        private bool openingPicker;
        private CancellationTokenSource clipScan;
        private LiveWallpaper Playback => sources?.Playback;
        private bool previewed;
        private bool fromSettings;
        private bool viewportQueued;
        private bool bringFocus;
        private ScrollViewer viewport;
        private TranslateTransform viewportShift;
        private bool animateScroll;
        private double? destination;
        private object shownFocus;
        private DispatcherTimer viewportRefresh;
        private DispatcherTimer thumbnailTimer;
        private readonly Queue<PaletteItem> pendingThumbnails = new Queue<PaletteItem>();
        private DispatcherTimer previewRest;
        private const int EditPreviewRestMs = 140;
        private const double RingRoom = 12;
        public const string ThemeScrollName = "NagiThemeScroll";
        public const string PickerScrollName = "NagiWallpaperScroll";

        public ThemesScreen(LiveState live, SettingsStore store, MotionPublisher motion, IEnumerable<Palette> palettes,
            Action<NagiSettings> preview, Func<string> profileName, Func<ThemePreview> homePreview,
            WallpaperSources sources = null, Wallhaven online = null, Action<TimeSpan> follow = null)
        {
            this.live = live;
            this.store = store;
            this.motion = motion;
            this.follow = follow;
            this.preview = preview;
            this.profileName = profileName;
            this.homePreview = homePreview;
            this.sources = sources;
            this.online = online;
            paletteList = palettes.ToList();
            this.palettes = paletteList.Select(p => new PaletteItem(p)).ToList();
            for (var i = 0; i < this.palettes.Count; i++)
            {
                var at = i;
                this.palettes[i].Pick = new ActionCommand(() => PickPalette(at));
            }

            var rows = SettingsCatalog.Build(paletteList).SelectMany(g => g.Rows).ToList();
            tiles = TileRows.Select(label => rows.FirstOrDefault(r => r.LabelKey == label)).Where(r => r != null).Select(r => new ThemeTile(r)).ToList();
            tiles.Add(new ThemeTile(SettingRow.Slider("NagiCoreTextWallpaperBlur", "",
                s => s.WallpaperBlur, (s, v) => s.WallpaperBlur = v, 0, 100, 5, v => Words.Say("NagiCoreTextPercent", v))));
            tiles.Add(new ThemeTile(SettingRow.Choice("NagiCoreTextVeil", "", s => s.WallpaperVeil, (s, v) => s.WallpaperVeil = v,
                new SettingOption(WallpaperVeil.Off, "NagiCoreTextOff"), new SettingOption(WallpaperVeil.Low, "NagiCoreTextLow"),
                new SettingOption(WallpaperVeil.Normal, "NagiCoreTextNormal"),
                new SettingOption(WallpaperVeil.High, "NagiCoreTextHigh"))));
            tiles.Add(new ThemeTile(SettingRow.Info("NagiCoreTextShuffleMyWallpapers", "", () => own.Count == 0 ? Words.Say("NagiCoreTextNoPicturesYet") :
                store.Current.ShuffleWallpapers ? Words.Say("NagiCoreTextOn") : Words.Say("NagiCoreTextOff"))));
            tiles.Add(new ThemeTile(SettingRow.ActionRow(() => Words.Say("NagiCoreTextDone"), () => "", () => Finish())));
            for (var i = 0; i < tiles.Count; i++)
            {
                var at = i;
                tiles[i].Pick = new ActionCommand(() => PickTile(at));
                tiles[i].Previous = new ActionCommand(() => ClickStep(at, -1));
                tiles[i].Next = new ActionCommand(() => ClickStep(at, 1));
            }

            model = new ThemesModel(this.palettes, tiles)
            {
                GoBack = new ActionCommand(() => Handle(new NagiInput(PadButton.B, NagiAction.Back, InputKind.Press, InputSource.Keyboard)))
            };
            store.Changed += (s, e) =>
            {
                if (IsOpen && focus.Mode != ThemesMode.Editing) Refresh();
            };
            live.ThemesVisibility = Visibility.Collapsed;
        }

        public event Action Closed;
        // The screen under the Quick menu, which B returns to.
        internal Func<string> PlaceName { get; set; }

        public event Action LeftSettings;

        public event Action FocusMoved;

        public bool IsOpen { get; private set; }

        internal bool IsFirstSetupOpen => IsOpen && model.FirstSetup;

        internal bool WallpaperOpen => IsOpen && model.Picker != null;

        public HintPlace HintPlace =>
            model.WallpaperDialog?.Browser?.HasPages == true ? HintPlace.WallpaperBrowserPages :
            model.WallpaperDialog?.Importing == true ? HintPlace.WallpaperPicker :
            model.WallpaperDialog != null || (focus.Mode == ThemesMode.Picker && model.Picker?.Focused?.Key == null) ? HintPlace.ThemesList :
            focus.Mode == ThemesMode.Picker && model.Picker?.Focused?.Custom == true ? HintPlace.CustomWallpaper :
            focus.Mode == ThemesMode.Picker ? HintPlace.WallpaperPicker : focus.Mode == ThemesMode.Editing ? HintPlace.ThemesEditing :
            focus.Mode == ThemesMode.Tiles ? HintPlace.ThemesTile : model.FirstSetup && setupBack == null ? HintPlace.WizardTheme : HintPlace.ThemesList;

        internal string HintAction => focus.Mode == ThemesMode.Picker && model.Picker?.Focused?.Clip != null && Playback?.Playing == true
            ? Playback.Paused ? "NagiCoreTextResumePreview" : "NagiCoreTextPausePreview"
            : focus.Mode == ThemesMode.Tiles && tiles[focus.Tile].Row.IsAction ? "NagiCoreTextDone" : null;

        public bool Attach(DependencyObject root)
        {
            host = VisualTree.Named<ContentControl>(root, HostName);
            if (host == null)
            {
                NagiLog.Info($"Themes: the theme has no {HostName}; Palette stays in Nagi settings only");
                return false;
            }

            transition = new OverlayMotion(motion, host, () =>
            {
                live.ThemesVisibility = Visibility.Collapsed;
                ResetPicker();
            });
            host.Content = model;
            viewportRefresh = new DispatcherTimer(DispatcherPriority.Background, host.Dispatcher) { Interval = TimeSpan.FromMilliseconds(40) };
            viewportRefresh.Tick += (s, e) =>
            {
                viewportRefresh.Stop();
                CheckViewport();
            };
            thumbnailTimer = new DispatcherTimer(DispatcherPriority.Background, host.Dispatcher) { Interval = TimeSpan.FromMilliseconds(16) };
            thumbnailTimer.Tick += (s, e) => LoadThumbnailRow();
            host.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(ViewportMoved));
            host.PreviewMouseWheel += (s, e) => StopGlide();
            host.SizeChanged += (s, e) => QueueViewport(false);
            host.Dispatcher.BeginInvoke(new Action(Prewarm), DispatcherPriority.ApplicationIdle);
            return true;
        }

        private void Prewarm()
        {
            if (live.ThemesVisibility != Visibility.Collapsed || VisualTree.Named<FrameworkElement>(host, PanelName) != null) return;
            live.ThemesVisibility = Visibility.Hidden;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (live.ThemesVisibility == Visibility.Hidden) live.ThemesVisibility = Visibility.Collapsed;
            }), DispatcherPriority.Loaded);
        }

        public bool Owns(PadButton button) => IsOpen;

        public void Open() => Open(null, null, null, null, null, false);

        // Done then returns to Look in Nagi settings instead of closing them.
        public void OpenFromSettings()
        {
            if (!Open(null, null, null, null, null, false)) return;
            fromSettings = true;
            model.BackLabel = Words.Say("NagiCoreTextSettings");
        }

        internal bool OpenSetup(NagiSettings seed, string name, Func<string, string, bool> finish, Action completed, Action back,
            bool showWallpaper = false) => Open(seed, name, finish, completed, back, showWallpaper);

        internal void Focus() => host?.Focus();

        private bool Open(NagiSettings seed, string name, Func<string, string, bool> finish, Action completed, Action back, bool showWallpaper)
        {
            if (host == null || IsOpen || palettes.Count == 0) return false;
            fromSettings = false;
            ResetPicker();
            finishSetup = finish;
            setupComplete = completed;
            setupBack = back;
            setupStart = seed;
            model.FirstSetup = finish != null;
            model.BackLabel = model.FirstSetup ? null : PlaceName?.Invoke();
            model.SetupProblem = null;
            IsOpen = true;
            trial = (seed ?? store.Current).Clone();
            focus = new ThemesFocus(ThemesMode.List, Math.Max(0, palettes.FindIndex(p => p.Id == trial.Palette)), 0);
            if (model.FirstSetup) PreviewTrial();
            shownFocus = null;
            TintPreview(palettes[focus.Palette], animate: false);
            name = name ?? profileName?.Invoke();
            model.Heading = string.IsNullOrWhiteSpace(name) ? Words.Say("NagiCoreTextLook") : Words.Say("NagiCoreTextLook0", name);
            model.Preview = homePreview?.Invoke() ?? ThemePreview.Empty;
            Refresh();
            ShowFocus();
            live.ThemesVisibility = Visibility.Visible;
            if (model.FirstSetup) Focus();
            var content = VisualTree.Named<FrameworkElement>(host, PanelName);
            if (content == null && host.IsVisible)
            {
                host.UpdateLayout();
                content = VisualTree.Named<FrameworkElement>(host, PanelName);
            }
            var profile = motion.Profile;
            transition.Show(content, y: 12, shade: VisualTree.Named<FrameworkElement>(host, BackdropName),
                duration: profile.Themes, shadeOpacity: profile.Slide ? 0.66 : 0.32);
            if (showWallpaper) OpenPicker();
            NagiLog.Info($"Themes: opened on {palettes[focus.Palette].Id} for {model.Heading}");
            return true;
        }

        public bool Handle(NagiInput input)
        {
            if (host == null || !IsOpen) return false;
            var press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            if (model.WallpaperDialog != null)
            {
                model.WallpaperDialog.Handle(input.Action, press);
                return true;
            }
            switch (input.Action)
            {
                case NagiAction.QuickMenu:
                    if (press && !model.FirstSetup) Close(true);
                    return true;
                case NagiAction.Back:
                    if (!press) return true;
                    if (openingPicker) StopPickerRequests();
                    else if (focus.Mode == ThemesMode.Editing) StopEditing(false);
                    else if (focus.Mode == ThemesMode.Tiles) MoveTo(new ThemesFocus(ThemesMode.Picker, focus.Palette, 0));
                    else if (model.IsCustomizeStep) EndPicker();
                    else
                    {
                        if (!model.FirstSetup) Close(false);
                        else if (setupBack != null) LeaveSetup(setupBack);
                        return true;
                    }

                    break;
                case NagiAction.Search when focus.Mode == ThemesMode.Picker:
                    if (press && model.Picker?.Focused?.Custom == true) ConfirmDelete(model.Picker.Focused);
                    return true;
                case NagiAction.GameMenu when focus.Mode == ThemesMode.Picker:
                    if (press && HintAction != null) Playback.Toggle();
                    return true;
                case NagiAction.GameMenu when focus.Mode == ThemesMode.Tiles:
                    if (press) Finish();
                    return true;
                case NagiAction.Confirm:
                    if (!press || openingPicker) return true;
                    if (focus.Mode == ThemesMode.List) Apply();
                    else if (focus.Mode == ThemesMode.Tiles) StartEditing();
                    else if (focus.Mode == ThemesMode.Picker) _ = model.Picker?.Use();
                    else StopEditing(true);
                    break;
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    if (openingPicker) return true;
                    var dx = input.Action == NagiAction.MoveRight ? 1 : input.Action == NagiAction.MoveLeft ? -1 : 0;
                    var dy = input.Action == NagiAction.MoveDown ? 1 : input.Action == NagiAction.MoveUp ? -1 : 0;
                    if (focus.Mode == ThemesMode.Picker)
                    {
                        if (!model.FirstSetup && dx > 0 && model.Picker?.AtRowEnd == true)
                            MoveTo(new ThemesFocus(ThemesMode.Tiles, focus.Palette, 0));
                        else model.Picker?.Move(dx, dy);
                        break;
                    }
                    if (focus.Mode == ThemesMode.Editing)
                    {
                        if (dx != 0) Step(dx, input.Kind == InputKind.Repeat);
                        return true;
                    }

                    MoveTo(ThemesMoves.Move(focus, palettes.Count, tiles.Count, dx, dy));
                    break;
                default:
                    return true;
            }

            if (IsOpen) ShowFocus();
            return true;
        }

        private void MoveTo(ThemesFocus next)
        {
            var was = focus;
            focus = next;
            if (next.Mode == ThemesMode.List && (was.Mode != ThemesMode.List || next.Palette != was.Palette))
            {
                trial.Palette = palettes[next.Palette].Id;
                TintPreview(palettes[next.Palette], animate: true);
                if (model.FirstSetup) trial.Wallpaper = trial.Palette == setupStart.Palette ? setupStart.Wallpaper : "";
                QueuePreview();
            }
            if (was.Mode != next.Mode && (was.Mode == ThemesMode.Picker || next.Mode == ThemesMode.Picker))
            {
                if (Playback?.Paused == true) Playback.Toggle();
                model.Picker?.GridFocus(next.Mode == ThemesMode.Picker);
                if (next.Mode == ThemesMode.Picker) QueueViewport(true);
            }
        }

        private void TintPreview(PaletteItem palette, bool animate)
        {
            var brush = model.PreviewAccent;
            var from = brush.Color;
            var color = !SettingsCatalog.HidesAccent(trial.Accent, palette.IsLight) && Palette.TryParseColor(trial.Accent, out var accent)
                ? accent : ((SolidColorBrush)palette.Accent).Color;
            brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            brush.Color = color;
            if (!animate || !motion.Profile.Slide || color == from) return;
            MotionPublisher.Start(brush, SolidColorBrush.ColorProperty, motion.Paced(new ColorAnimation(from, color, motion.Profile.SettingsCategory)
            {
                FillBehavior = FillBehavior.Stop,
                EasingFunction = motion.MoveEase
            }));
        }

        // Publishing a palette restyles the whole screen, which takes a moment: while focus runs through the list the ring
        // moves at once and only the palette it rests on is previewed.
        private void QueuePreview()
        {
            if (previewRest == null)
            {
                previewRest = new DispatcherTimer(DispatcherPriority.Background, host.Dispatcher);
                previewRest.Tick += (s, e) =>
                {
                    previewRest.Stop();
                    if (!IsOpen) return;
                    PreviewTrial();
                    if (focus.Mode == ThemesMode.Editing && model.Picker != null) PreviewWallpaper(model.Picker.Focused);
                };
            }
            previewRest.Stop();
            // Let the ring and grid settle before a palette change invalidates every visible brush.
            // Repeated value edits keep the shorter delay and individual edits still apply immediately.
            previewRest.Interval = focus.Mode == ThemesMode.List
                ? motion.Profile.ThemesScroll.TimeSpan + motion.Profile.SettingsCategory.TimeSpan
                : TimeSpan.FromMilliseconds(EditPreviewRestMs);
            previewRest.Start();
        }

        private void PreviewTrial()
        {
            // A plain palette can be previewed in just this page. Wallpaper veils and setup
            // also affect the shared backdrop, so those still use the full display publisher.
            if (Appearance != null && !model.FirstSetup && focus.Mode == ThemesMode.List &&
                string.IsNullOrEmpty(trial.Wallpaper) && !trial.ShuffleWallpapers)
            {
                var palette = paletteList[focus.Palette];
                var colors = Appearance.PaletteResources(trial, palette);
                var layers = host.Resources.MergedDictionaries;
                if (previewColors == null) layers.Add(colors);
                else layers[layers.IndexOf(previewColors)] = colors;
                previewColors = colors;
                previewGlass = VisualTree.Named<FrameworkElement>(host, "NagiGlassBackdrop");
                if (previewGlass != null && !trial.PerformanceMode)
                    PageGlass.UseLocalTone(previewGlass, Appearance.ToneFor(palette, accent: AccentShades.Shown(palette, trial.Accent)));
                return;
            }

            ClearPalettePreview();
            previewed = true;
            preview(trial);
        }

        private void ClearPalettePreview()
        {
            if (previewColors == null) return;
            host.Resources.MergedDictionaries.Remove(previewColors);
            previewColors = null;
            if (previewGlass != null) PageGlass.UseLocalTone(previewGlass, null);
            previewGlass = null;
        }

        private void RestoreLook()
        {
            ClearPalettePreview();
            if (!previewed) return;
            previewed = false;
            preview(store.Current);
        }

        private bool CancelPreview()
        {
            var pending = previewRest?.IsEnabled == true;
            previewRest?.Stop();
            return pending;
        }

        private void Apply()
        {
            var pending = CancelPreview();
            var chosen = palettes[focus.Palette].Id;
            if (model.FirstSetup)
            {
                trial.Palette = chosen;
                PreviewTrial();
                OpenPicker();
                return;
            }

            if (chosen != store.Current.Palette)
                store.Update(s =>
                {
                    s.Palette = chosen;
                    s.Wallpaper = "";
                });
            else if (pending) PreviewTrial();
            ClearPalettePreview();
            trial = store.Current.Clone();
            OpenPicker();
        }

        private void StartEditing()
        {
            var row = tiles[focus.Tile].Row;
            if (row.IsAction) { row.Open(); return; }
            if (row.IsInfo) { ToggleShuffle(); return; }
            focus = new ThemesFocus(ThemesMode.Editing, focus.Palette, focus.Tile);
            NagiLog.Info("Themes: changing " + row.Label);
        }

        private void Step(int by, bool repeating)
        {
            var row = tiles[focus.Tile].Row;
            var value = row.Stepped(by);
            if (Equals(value, row.Value)) return;
            row.Write(trial, value);
            row.Refresh(trial);
            if (repeating)
            {
                QueuePreview();
                return;
            }
            CancelPreview();
            PreviewTrial();
            PreviewWallpaper(model.Picker.Focused);
        }

        private void StopEditing(bool keep)
        {
            CancelPreview();
            var row = tiles[focus.Tile].Row;
            focus = new ThemesFocus(ThemesMode.Tiles, focus.Palette, focus.Tile);
            var saved = row.ValueIn(store.Current);
            var chosen = row.Value;
            if (keep && !Equals(chosen, saved))
            {
                store.Update(s => row.Write(s, chosen));
                NagiLog.Info($"Themes: {row.Label} is now {row.ValueText}");
            }
            else if (!Equals(chosen, saved))
            {
                RestoreLook();
                NagiLog.Info($"Themes: {row.Label} change cancelled");
            }

            trial = store.Current.Clone();
            row.Refresh(store.Current);
            PreviewWallpaper(model.Picker.Focused);
        }

        private void ToggleShuffle()
        {
            if (own.Count > 0) store.Update(s => s.ShuffleWallpapers = !s.ShuffleWallpapers);
            trial = store.Current.Clone();
        }

        private async void OpenPicker()
        {
            if (openingPicker) return;
            openingPicker = true;
            var version = ++catalogueVersion;
            if (sources != null)
            {
                var files = await Task.Run(() => sources.Own());
                if (version != catalogueVersion || !IsOpen) return;
                own = files;
                games = sources.Games();
            }
            openingPicker = false;
            focus = new ThemesFocus(ThemesMode.Picker, focus.Palette, 0);
            Refresh();
            pickerBackdrop = new WallpaperBackdrop(host.Resources, sources?.Pictures ?? new WallpaperPictures(), motion,
                key => sources?.LocalPath(sources.Resolve(key)?.Path) ?? Task.FromResult<string>(null), sources, picker: true);
            if (Playback != null) Playback.Changed += PlaybackChanged;
            model.Picker = new WallpaperPicker(paletteList, trial.Palette, trial.Wallpaper, own, games,
                online, PreviewWallpaper, UseWallpaper, path => sources?.LocalPath(path) ?? Task.FromResult(path));
            model.Picker.Changed += PickerChanged;
            model.Picker.Clicked += FocusGrid;
            model.Picker.AddRequested += OpenImport;
            if (Playback != null)
            {
                model.Picker.CanUseClip = clip => sources.Resolve(clip.Source.Key) != null && !Playback.Failed;
                clipScan = new CancellationTokenSource();
                _ = LoadClips(model.Picker, trial.Wallpaper, clipScan.Token);
            }
            model.Preview.ShowsSection = true;
            model.IsCustomizeStep = true;
            RevealStep();
            QueueViewport(true);
            ShowFocus();
        }

        private async Task LoadClips(WallpaperPicker picker, string selected, CancellationToken token)
        {
            try
            {
                var videos = await Task.Run(() => sources.Videos(), token);
                foreach (var video in videos.OrderByDescending(v => v.Key == selected))
                {
                    token.ThrowIfCancellationRequested();
                    var clip = await sources.Clips.Read(video.Key, video, Playback.CanDecode, token);
                    token.ThrowIfCancellationRequested();
                    if (clip?.Source != null) picker.AddClip(clip, selected);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e) { NagiLog.Error("Wallpaper list could not load videos", e); }
            finally
            {
                if (!token.IsCancellationRequested && selected?.StartsWith("live:", StringComparison.Ordinal) == true)
                    picker.FinishClipScan();
            }
        }

        private void PlaybackChanged()
        {
            if (model.Picker == null) return;
            var item = model.Picker.Focused;
            model.Preview.VideoStatus = item?.Clip == null || item.IsUnavailable ? null :
                Playback.Failed ? Words.Say("NagiCoreTextNotAvailable") :
                !Playback.Playing ? Words.Say("NagiCoreTextStillPreview") :
                Playback.Paused ? Words.Say("NagiCoreTextPreviewPaused") : Words.Say("NagiCoreTextLivePreview");
            if (IsOpen) FocusMoved?.Invoke();
        }

        private void UseWallpaper(string key)
        {
            if (model.FirstSetup)
            {
                if (!finishSetup(trial.Palette, key))
                {
                    model.SetupProblem = Words.Say("NagiCoreTextWizardLookSaveFailed");
                    return;
                }

                // The saved look (or the new profile draft) owns the display at the next step.
                previewed = false;
                LeaveSetup(setupComplete);
                return;
            }

            store.Update(s => s.Wallpaper = key);
            trial = store.Current.Clone();
            model.Picker.MarkApplied();
            MoveTo(new ThemesFocus(ThemesMode.Tiles, focus.Palette, 0));
            ShowFocus();
        }

        private void LeaveSetup(Action next)
        {
            finishSetup = null;
            setupComplete = null;
            setupBack = null;
            setupStart = null;
            model.FirstSetup = false;
            Close(false);
            next?.Invoke();
        }

        private void FocusGrid()
        {
            if (focus.Mode == ThemesMode.Editing) StopEditing(false);
            MoveTo(new ThemesFocus(ThemesMode.Picker, focus.Palette, 0));
            ShowFocus();
        }

        private void PreviewWallpaper(WallpaperItem item)
        {
            if (item.Online != null && item.PreviewPath == null && !item.IsUnavailable)
            {
                pickerBackdrop.CancelPending();
            }
            else
            {
                var copy = trial.Clone();
                copy.Wallpaper = item.IsUnavailable ? "" : item.Key ?? trial.Wallpaper;
                var path = item.Key?.StartsWith("file:", StringComparison.Ordinal) == true ? item.Path : item.PreviewPath;
                _ = pickerBackdrop.Apply(copy, paletteList[focus.Palette], path, clip: item.Clip);
            }
            if (Playback != null) PlaybackChanged();
            else FocusMoved?.Invoke();
        }

        private void PickerChanged(bool focusMoved) => QueueViewport(focusMoved);

        private void QueueViewport(bool scroll)
        {
            if (!IsOpen) return;
            if (!scroll)
            {
                if (!viewportQueued && !viewportRefresh.IsEnabled) viewportRefresh.Start();
                return;
            }
            viewportRefresh.Stop();
            bringFocus |= scroll;
            if (viewportQueued) return;
            viewportQueued = true;
            host.Dispatcher.BeginInvoke(new Action(CheckViewport), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void CheckViewport()
        {
            viewportQueued = false;
            var picker = model.Picker;
            if (!IsOpen) return;
            var scroll = VisualTree.Named<ScrollViewer>(host, model.IsThemeStep ? ThemeScrollName : PickerScrollName);
            if (scroll == null) return;
            var initial = viewport != scroll;
            if (initial)
            {
                StopGlide();
                viewport = scroll;
                viewportShift = scroll.Content is FrameworkElement track ? MotionPublisher.TranslationOf(track) : null;
            }
            if (destination.HasValue && Math.Abs(destination.Value - scroll.VerticalOffset) < 0.5) destination = null;
            var entries = VisualTree.Descendants(scroll).OfType<ContentPresenter>()
                .Where(e => e.Content is WallpaperItem || e.Content is WallpaperGroup || e.Content is PaletteItem).ToList();
            if (bringFocus)
            {
                bringFocus = false;
                var target = model.IsThemeStep ? (object)model.FocusedPalette : picker?.Focused;
                var entry = entries.FirstOrDefault(e => ReferenceEquals(e.Content, target));
                if (entry != null && entry.ActualHeight > 0)
                {
                    RevealEntry(entry, initial);
                    if (!initial && !ReferenceEquals(shownFocus, target)) RevealFocus(entry, target);
                    shownFocus = target;
                }
                else bringFocus = target != null;
            }
            pendingThumbnails.Clear();
            foreach (var entry in entries)
            {
                if (!entry.IsVisible || entry.ActualHeight == 0) continue;
                var y = entry.TranslatePoint(new Point(), scroll).Y;
                var settledY = y - (viewportShift?.Y ?? 0);
                if ((y >= scroll.ActualHeight || y + entry.ActualHeight <= 0) &&
                    (settledY >= scroll.ActualHeight || settledY + entry.ActualHeight <= 0)) continue;
                if (entry.Content is PaletteItem tile && tile.NeedsThumbnail) pendingThumbnails.Enqueue(tile);
                if (picker != null && entry.Content is WallpaperGroup group) picker.Visible(group);
                if (picker != null && entry.Content is WallpaperItem item) _ = picker.Visible(item);
            }
            if (pendingThumbnails.Count > 0 && !thumbnailTimer.IsEnabled) thumbnailTimer.Start();
        }

        // A warm disk cache can otherwise deliver the entire grid to WPF during the opening transition.
        private void LoadThumbnailRow()
        {
            if (IsOpen && model.IsThemeStep)
            {
                for (var i = 0; i < ThemesMoves.Columns && pendingThumbnails.Count > 0; i++)
                    _ = pendingThumbnails.Dequeue().Visible(online);
            }
            if (pendingThumbnails.Count == 0 || !IsOpen || !model.IsThemeStep)
            {
                thumbnailTimer.Stop();
                pendingThumbnails.Clear();
            }
        }

        private void RevealEntry(FrameworkElement entry, bool initial)
        {
            var top = entry.TranslatePoint(new Point(), viewport).Y + viewport.VerticalOffset - (viewportShift?.Y ?? 0);
            var bottom = top + entry.ActualHeight;
            var at = destination ?? viewport.VerticalOffset;
            var target = Math.Max(0, Math.Min(viewport.ScrollableHeight, top - RingRoom < at ? top - RingRoom :
                Math.Max(at, bottom + RingRoom - viewport.ViewportHeight)));
            if (Math.Abs(target - at) < 0.5) return;
            destination = target;
            animateScroll = !initial && motion.Profile.Slide && viewportShift != null;
            viewport.ScrollToVerticalOffset(target);
        }

        private void ViewportMoved(object sender, ScrollChangedEventArgs e)
        {
            if (ReferenceEquals(e.OriginalSource, viewport) && Math.Abs(e.VerticalChange) > 0.01 && animateScroll)
            {
                animateScroll = false;
                // Keep the rendered track in place when the viewport jumps, then glide it to the new offset.
                MotionPublisher.Start(viewportShift, TranslateTransform.YProperty,
                    motion.Tween(viewportShift.Y + e.VerticalChange, 0, motion.Profile.ThemesScroll));
            }
            QueueViewport(false);
        }

        private void StopGlide()
        {
            animateScroll = false;
            if (viewportShift != null)
            {
                var shift = viewportShift.Y;
                viewportShift.BeginAnimation(TranslateTransform.YProperty, null);
                if (Math.Abs(shift) > 0.5) viewport.ScrollToVerticalOffset(Math.Max(0, viewport.VerticalOffset - shift));
            }
            destination = null;
        }

        private void RevealStep()
        {
            var profile = motion.Profile;
            foreach (var name in new[] { ChoicesName, model.IsThemeStep ? ThemePreviewName : CustomizePreviewName })
                motion.Reveal(VisualTree.Named<FrameworkElement>(host, name), y: profile.Slide ? 8 : 0, opacity: 0.62,
                    duration: profile.SettingsCategory);
            if (profile.Slide) follow?.Invoke(profile.SettingsCategory.TimeSpan);
        }

        private void RevealFocus(DependencyObject root, object target)
        {
            if (!motion.Profile.Lift) return;
            var button = VisualTree.Descendants(root).OfType<Button>().FirstOrDefault(item => ReferenceEquals(item.DataContext, target));
            if (button?.Template?.FindName("Ring", button) is FrameworkElement ring)
                motion.Reveal(ring, opacity: 0.55, duration: motion.Profile.SettingsCategory);
        }

        private void StopPickerRequests()
        {
            ++catalogueVersion;
            openingPicker = false;
            clipScan?.Cancel();
            clipScan?.Dispose();
            clipScan = null;
            if (Playback != null) Playback.Changed -= PlaybackChanged;
            pickerBackdrop?.CancelPending();
            if (model.Picker != null)
            {
                model.Picker.Changed -= PickerChanged;
                model.Picker.Clicked -= FocusGrid;
                model.Picker.AddRequested -= OpenImport;
                CloseWallpaperMenu();
                model.Picker.Close();
            }
        }

        private void ResetPicker()
        {
            model.Picker = null;
            if (pickerBackdrop != null)
            {
                pickerBackdrop.Detach();
                pickerBackdrop = null;
            }
            model.Preview.ShowsSection = false;
            if (model.IsCustomizeStep) model.IsCustomizeStep = false;
        }

        private void EndPicker()
        {
            StopPickerRequests();
            ResetPicker();
            focus = new ThemesFocus(ThemesMode.List, focus.Palette, 0);
            if (model.FirstSetup) model.SetupProblem = null;
            else trial = store.Current.Clone();
            TintPreview(palettes[focus.Palette], animate: false);
            Refresh();
            RevealStep();
            ShowFocus();
        }

        private void PickPalette(int at)
        {
            if (!IsOpen || !model.IsThemeStep || openingPicker) return;
            MoveTo(new ThemesFocus(ThemesMode.List, at, focus.Tile));
            Apply();
            ShowFocus();
        }

        private void PickTile(int at)
        {
            if (!IsOpen || model.FirstSetup || model.Picker == null) return;
            if (focus.Mode == ThemesMode.Editing && focus.Tile == at) StopEditing(true);
            else
            {
                if (focus.Mode == ThemesMode.Editing) StopEditing(false);
                MoveTo(new ThemesFocus(ThemesMode.Tiles, focus.Palette, at));
                StartEditing();
            }
            if (IsOpen) ShowFocus();
        }

        private void ClickStep(int at, int direction)
        {
            if (IsOpen && focus.Mode == ThemesMode.Editing && focus.Tile == at) Step(direction, repeating: false);
        }

        private void Finish() => Close(leaveSettings: !fromSettings);

        public void Close(bool leaveSettings)
        {
            if (!IsOpen || model.FirstSetup) return;
            StopPickerRequests();
            CancelPreview();
            RestoreLook();
            IsOpen = false;
            thumbnailTimer.Stop();
            pendingThumbnails.Clear();
            viewportRefresh.Stop();
            StopGlide();
            viewport = null;
            viewportShift = null;
            var profile = motion.Profile;
            transition.Hide(profile.ThemesExit);
            NagiLog.Info("Themes: closed with " + store.Current.Palette);
            Closed?.Invoke();
            if (leaveSettings) LeftSettings?.Invoke();
        }

        private void Refresh()
        {
            UpdateAppliedPalette();
            foreach (var tile in tiles) tile.Row.Refresh(store.Current);
            if (IsOpen) FocusMoved?.Invoke();
        }

        private void ShowFocus()
        {
            model.FocusedPalette = palettes[focus.Palette];
            if (model.IsThemeStep) QueueViewport(true);
            for (var i = 0; i < palettes.Count; i++) palettes[i].IsFocused = focus.Mode == ThemesMode.List && i == focus.Palette;
            for (var i = 0; i < tiles.Count; i++)
            {
                tiles[i].IsFocused = (focus.Mode == ThemesMode.Tiles || focus.Mode == ThemesMode.Editing) && i == focus.Tile;
                tiles[i].IsEditing = focus.Mode == ThemesMode.Editing && i == focus.Tile;
            }

            if (focus.Mode == ThemesMode.Tiles && !ReferenceEquals(shownFocus, tiles[focus.Tile]))
            {
                shownFocus = tiles[focus.Tile];
                RevealFocus(host, shownFocus);
            }

            UpdateAppliedPalette();
            if (IsOpen) FocusMoved?.Invoke();
        }

        private void UpdateAppliedPalette()
        {
            var applied = setupStart?.Palette ?? store.Current.Palette;
            foreach (var palette in palettes) palette.IsApplied = palette.Id == applied;
        }
    }
}
