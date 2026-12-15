using System;
using System.Collections.Generic;
using System.Linq;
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

        internal async Task Visible(Wallhaven online)
        {
            if (loading || Thumbnail != null || first == null || online == null) return;
            loading = true;
            var path = await online.FileFor(Id, first, false);
            Thumbnail = await Task.Run(() => WallpaperPictures.Thumbnail(path));
            loading = false;
        }

        public PaletteItem(Palette palette)
        {
            Id = palette.Id;
            Name = palette.Name;
            first = palette.Wallpapers.FirstOrDefault();
            Background = BrushOf(palette, "Background");
            Accent = BrushOf(palette, "Accent");
            Ink = BrushOf(palette, "Ink");
        }

        public string Id { get; }

        public string Name { get; }

        public Brush Background { get; }

        public Brush Accent { get; }
        public Brush Ink { get; }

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

        private static Brush BrushOf(Palette palette, string role)
        {
            var brush = new SolidColorBrush(palette.Colors.TryGetValue(role, out var color) ? color : Colors.Gray);
            brush.Freeze();
            return brush;
        }
    }

    // Accent, Corners or Motion: its own copy of the settings row, refreshed with the previewed settings while it changes.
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
        private ImageSource art;
        public bool ShowsSection { get => showsSection; internal set => Set(ref showsSection, value); }

        public string SectionTitle => Words.Say("NagiCoreTextFriends");
        public const int CoverCount = 10;
        public const string NoGameName = "Nagi";

        public ThemePreview(HomeGame info, IEnumerable<HomeGame> games, IReadOnlyList<ShelfTab> tabs, string emptyMessage)
        {
            Info = info;
            Tabs = tabs;
            EmptyMessage = emptyMessage;
            Covers = games.Take(CoverCount).Select(game => new ThemeCover(game, game == info)).ToList();
        }

        public static ThemePreview Empty => new ThemePreview(null, Array.Empty<HomeGame>(), Array.Empty<ShelfTab>(), null);

        public HomeGame Info { get; }
        public string GameName => Info?.Name ?? NoGameName;
        public IReadOnlyList<ShelfTab> Tabs { get; }
        public string EmptyMessage { get; }

        public ImageSource Art => art;

        public Visibility ArtVisibility => Art == null ? Visibility.Collapsed : Visibility.Visible;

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
                    if (dx < 0 && at.Tile % Columns == 0)
                        return new ThemesFocus(ThemesMode.Picker, at.Palette, at.Tile);
                    var tile = dy > 0 && at.Tile < Columns ? Math.Min(at.Tile + Columns, tiles - 1) :
                        GridMoves.Step(at.Tile, tiles, Columns, dx, dy);
                    return new ThemesFocus(ThemesMode.Tiles, at.Palette, tile);
                default:
                    return at;
            }
        }
    }

    public sealed class ThemesModel : Observable
    {
        private WallpaperPicker picker;
        public WallpaperPicker Picker { get => picker; internal set => Set(ref picker, value); }
        private bool customize;
        public bool IsCustomizeStep
        {
            get => customize;
            internal set { Set(ref customize, value); Notify(nameof(IsThemeStep)); Notify(nameof(Title)); }
        }
        public bool IsThemeStep => !IsCustomizeStep;
        public string Title => IsThemeStep ? Words.Say("NagiCoreTextChooseYourTheme") :
            FirstSetup ? Words.Say("NagiCoreTextChooseYourWallpaper") : Words.Say("NagiCoreTextCustomize") + " · " + FocusedPalette.Name;
        private bool firstSetup;
        public bool FirstSetup
        {
            get => firstSetup;
            internal set { Set(ref firstSetup, value); Notify(nameof(Title)); }
        }

        private string setupProblem;
        public string SetupProblem
        {
            get => setupProblem;
            internal set => Set(ref setupProblem, value);
        }
        private PaletteItem focusedPalette;
        public PaletteItem FocusedPalette { get => focusedPalette; internal set => Set(ref focusedPalette, value); }
        public IReadOnlyList<ThemeTile> FirstTileRow => Tiles.Take(3).ToList();
        public IReadOnlyList<ThemeTile> SecondTileRow => Tiles.Skip(3).ToList();

        private string heading;
        private ThemePreview preview = ThemePreview.Empty;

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
    public sealed class ThemesScreen
    {
        public const string HostName = "NagiThemesHost";
        public static readonly string[] TileRows = { "NagiCoreTextAccent", "NagiCoreTextCorners", "NagiCoreTextMotion" };

        private readonly LiveState live;
        private readonly SettingsStore store;
        private readonly MotionPublisher motion;
        private readonly Action<NagiSettings> preview;
        private readonly Func<string> profileName;
        private readonly Func<ThemePreview> homePreview;
        private readonly List<PaletteItem> palettes;
        private readonly List<ThemeTile> tiles;
        private readonly ThemesModel model;
        private ContentControl host;
        private Func<string, string, bool> finishSetup;
        private ThemesFocus focus;
        private NagiSettings trial;
        private readonly IReadOnlyList<Palette> paletteList;
        private readonly WallpaperSources sources;
        private readonly Wallhaven online;
        private WallpaperBackdrop pickerBackdrop;
        private List<WallpaperSource> own = new List<WallpaperSource>();
        private List<WallpaperSource> games = new List<WallpaperSource>();
        private int catalogueVersion;
        private bool viewportQueued;
        private bool bringFocus;
        private DispatcherTimer paletteRest;
        private const int PaletteRestMs = 140;
        private const double RingRoom = 12;
        public const string ThemeScrollName = "NagiThemeScroll";
        public const string PickerScrollName = "NagiWallpaperScroll";

        public ThemesScreen(LiveState live, SettingsStore store, MotionPublisher motion, IEnumerable<Palette> palettes,
            Action<NagiSettings> preview, Func<string> profileName, Func<ThemePreview> homePreview,
            WallpaperSources sources = null, Wallhaven online = null)
        {
            this.live = live;
            this.store = store;
            this.motion = motion;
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
            tiles.Add(new ThemeTile(SettingRow.Choice("NagiCoreTextVeil", "", s => s.WallpaperVeil, (s, v) => s.WallpaperVeil = v,
                new SettingOption(WallpaperVeil.Low, "NagiCoreTextLow"), new SettingOption(WallpaperVeil.Normal, "NagiCoreTextNormal"),
                new SettingOption(WallpaperVeil.High, "NagiCoreTextHigh"))));
            tiles.Add(new ThemeTile(SettingRow.Info("NagiCoreTextShuffleMyWallpapers", "", () => own.Count == 0 ? Words.Say("NagiCoreTextNoPicturesYet") :
                store.Current.ShuffleWallpapers ? Words.Say("NagiCoreTextOn") : Words.Say("NagiCoreTextOff"))));
            tiles.Add(new ThemeTile(SettingRow.ActionRow(() => Words.Say("NagiCoreTextDone"), () => "", () => Close(true))));
            for (var i = 0; i < tiles.Count; i++)
            {
                var at = i;
                tiles[i].Pick = new ActionCommand(() => PickTile(at));
                tiles[i].Previous = new ActionCommand(() => ClickStep(at, -1));
                tiles[i].Next = new ActionCommand(() => ClickStep(at, 1));
            }

            model = new ThemesModel(this.palettes, tiles);
            store.Changed += (s, e) =>
            {
                if (IsOpen && focus.Mode != ThemesMode.Editing) Refresh();
            };
            live.ThemesVisibility = Visibility.Collapsed;
        }

        public event Action Closed;

        public event Action LeftSettings;

        public event Action FocusMoved;

        public bool IsOpen { get; private set; }

        internal bool IsFirstSetupOpen => IsOpen && model.FirstSetup;

        public HintPlace HintPlace =>
            focus.Mode == ThemesMode.Picker ? HintPlace.WallpaperPicker : focus.Mode == ThemesMode.Editing ? HintPlace.ThemesEditing :
            focus.Mode == ThemesMode.Tiles ? HintPlace.ThemesTile : model.FirstSetup ? HintPlace.WizardTheme : HintPlace.ThemesList;

        internal string HintAction => focus.Mode == ThemesMode.Tiles && tiles[focus.Tile].Row.IsAction ? "NagiCoreTextDone" : null;

        public bool Attach(DependencyObject root)
        {
            host = VisualTree.Named<ContentControl>(root, HostName);
            if (host == null)
            {
                NagiLog.Info($"Themes: the theme has no {HostName}; Palette stays in Nagi settings only");
                return false;
            }

            host.Content = model;
            host.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => QueueViewport(false)));
            host.SizeChanged += (s, e) => QueueViewport(false);
            return true;
        }

        public bool Owns(PadButton button) => IsOpen;

        public void Open() => Open(null);

        internal bool OpenFirstSetup(Func<string, string, bool> finish) => Open(finish);

        internal void Focus() => host?.Focus();

        private bool Open(Func<string, string, bool> finish)
        {
            if (host == null || IsOpen || palettes.Count == 0) return false;
            finishSetup = finish;
            model.FirstSetup = finish != null;
            model.SetupProblem = null;
            IsOpen = true;
            trial = store.Current.Clone();
            focus = new ThemesFocus(ThemesMode.List, Math.Max(0, palettes.FindIndex(p => p.Id == store.Current.Palette)), 0);
            var name = profileName?.Invoke();
            model.Heading = string.IsNullOrWhiteSpace(name) ? Words.Say("NagiCoreTextLook") : Words.Say("NagiCoreTextLook0", name);
            model.Preview = homePreview?.Invoke() ?? ThemePreview.Empty;
            Refresh();
            ShowFocus();
            live.ThemesVisibility = Visibility.Visible;
            if (model.FirstSetup) Focus();
            var fade = motion.Paced(new DoubleAnimation(0, 1, motion.Profile.Move) { EasingFunction = motion.MoveEase });
            host.BeginAnimation(UIElement.OpacityProperty, fade);
            NagiLog.Info($"Themes: opened on {palettes[focus.Palette].Id} for {model.Heading}");
            return true;
        }

        public bool Handle(NagiInput input)
        {
            if (host == null || !IsOpen) return false;
            var press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            switch (input.Action)
            {
                case NagiAction.QuickMenu:
                    if (press && !model.FirstSetup) Close(true);
                    return true;
                case NagiAction.Back:
                    if (!press) return true;
                    if (focus.Mode == ThemesMode.Editing) StopEditing(false);
                    else if (focus.Mode == ThemesMode.Tiles) MoveTo(new ThemesFocus(ThemesMode.Picker, focus.Palette, 0));
                    else if (model.IsCustomizeStep) EndPicker();
                    else
                    {
                        if (!model.FirstSetup) Close(false);
                        return true;
                    }

                    break;
                case NagiAction.GameMenu when focus.Mode == ThemesMode.Tiles:
                    if (press) Close(true);
                    return true;
                case NagiAction.Confirm:
                    if (!press) return true;
                    if (focus.Mode == ThemesMode.List) Apply();
                    else if (focus.Mode == ThemesMode.Tiles) StartEditing();
                    else if (focus.Mode == ThemesMode.Picker) _ = model.Picker?.Use();
                    else StopEditing(true);
                    break;
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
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
                        if (dx != 0) Step(dx);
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
                if (model.FirstSetup) trial.Wallpaper = trial.Palette == store.Current.Palette ? store.Current.Wallpaper : "";
                QueuePalettePreview();
            }
            if (was.Mode != next.Mode && (was.Mode == ThemesMode.Picker || next.Mode == ThemesMode.Picker))
            {
                model.Picker?.GridFocus(next.Mode == ThemesMode.Picker);
                if (next.Mode == ThemesMode.Picker) QueueViewport(true);
            }
        }

        // Publishing a palette restyles the whole screen, which takes a moment: while focus runs through the list the ring
        // moves at once and only the palette it rests on is previewed.
        private void QueuePalettePreview()
        {
            if (paletteRest == null)
            {
                paletteRest = new DispatcherTimer(DispatcherPriority.Input, host.Dispatcher) { Interval = TimeSpan.FromMilliseconds(PaletteRestMs) };
                paletteRest.Tick += (s, e) =>
                {
                    paletteRest.Stop();
                    if (IsOpen) preview(trial);
                };
            }
            paletteRest.Stop();
            paletteRest.Start();
        }

        private bool CancelPalettePreview()
        {
            var pending = paletteRest?.IsEnabled == true;
            paletteRest?.Stop();
            return pending;
        }

        private void Apply()
        {
            var pending = CancelPalettePreview();
            var chosen = palettes[focus.Palette].Id;
            if (model.FirstSetup)
            {
                trial.Palette = chosen;
                preview(trial);
                OpenPicker();
                return;
            }

            if (chosen != store.Current.Palette)
                store.Update(s =>
                {
                    s.Palette = chosen;
                    s.Wallpaper = "";
                });
            else if (pending) preview(trial);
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

        private void Step(int by)
        {
            var row = tiles[focus.Tile].Row;
            var value = row.Stepped(by);
            if (Equals(value, row.Value)) return;
            row.Write(trial, value);
            row.Refresh(trial);
            preview(trial);
            PreviewWallpaper(model.Picker.Focused);
        }

        private void StopEditing(bool keep)
        {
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
                preview(store.Current);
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
            focus = new ThemesFocus(ThemesMode.Picker, focus.Palette, 0);
            model.FocusedPalette = palettes[focus.Palette];
            model.IsCustomizeStep = true;
            model.Preview.ShowsSection = true;
            var version = ++catalogueVersion;
            if (sources != null)
            {
                var files = await Task.Run(() => sources.Own());
                if (version != catalogueVersion || !IsOpen) return;
                own = files;
                games = sources.Games();
            }
            Refresh();
            pickerBackdrop = new WallpaperBackdrop(host.Resources, sources?.Pictures ?? new WallpaperPictures(), motion,
                key => sources?.LocalPath(sources.Resolve(key)?.Path) ?? Task.FromResult<string>(null));
            model.Picker = new WallpaperPicker(paletteList, trial.Palette, trial.Wallpaper, own, games,
                online, PreviewWallpaper, UseWallpaper, path => sources?.LocalPath(path) ?? Task.FromResult(path));
            model.Picker.Changed += PickerChanged;
            model.Picker.Clicked += FocusGrid;
            QueueViewport(true);
            ShowFocus();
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

                finishSetup = null;
                model.FirstSetup = false;
                Close(false);
                return;
            }

            store.Update(s => s.Wallpaper = key);
            trial = store.Current.Clone();
            model.Picker.MarkApplied();
            MoveTo(new ThemesFocus(ThemesMode.Tiles, focus.Palette, 0));
            ShowFocus();
        }

        private void FocusGrid()
        {
            if (focus.Mode == ThemesMode.Editing) StopEditing(false);
            MoveTo(new ThemesFocus(ThemesMode.Picker, focus.Palette, 0));
            ShowFocus();
        }

        private void PreviewWallpaper(WallpaperItem item)
        {
            var copy = trial.Clone();
            copy.Wallpaper = item.IsUnavailable || item.Key == null || item.Online != null && item.PreviewPath == null
                ? "" : item.Key;
            _ = pickerBackdrop.Apply(copy, paletteList[focus.Palette].IsLight, copy.Wallpaper.Length == 0 ? null : item.PreviewPath);
        }

        private void PickerChanged(bool focusMoved) => QueueViewport(focusMoved);

        private void QueueViewport(bool scroll)
        {
            if (!IsOpen) return;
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
            var entries = VisualTree.Descendants(scroll).OfType<ContentPresenter>()
                .Where(e => e.Content is WallpaperItem || e.Content is WallpaperGroup || e.Content is PaletteItem).ToList();
            if (bringFocus)
            {
                bringFocus = false;
                var target = model.IsThemeStep ? (object)model.FocusedPalette : picker?.Focused;
                var entry = entries.FirstOrDefault(e => ReferenceEquals(e.Content, target));
                entry?.BringIntoView(new Rect(0, -RingRoom, entry.ActualWidth, entry.ActualHeight + 2 * RingRoom));
            }
            foreach (var entry in entries)
            {
                if (!entry.IsVisible || entry.ActualHeight == 0) continue;
                var y = entry.TranslatePoint(new Point(), scroll).Y;
                if (y >= scroll.ActualHeight || y + entry.ActualHeight <= 0) continue;
                if (entry.Content is PaletteItem tile) _ = tile.Visible(online);
                if (picker != null && entry.Content is WallpaperGroup group) picker.Visible(group);
                if (picker != null && entry.Content is WallpaperItem item) _ = picker.Visible(item);
            }
        }

        private void EndPicker()
        {
            ++catalogueVersion;
            if (model.Picker != null)
            {
                model.Picker.Changed -= PickerChanged;
                model.Picker.Clicked -= FocusGrid;
                model.Picker.Close();
                model.Picker = null;
            }
            if (pickerBackdrop != null)
            {
                pickerBackdrop.Detach();
                pickerBackdrop = null;
            }
            model.Preview.ShowsSection = false;
            model.IsCustomizeStep = false;
            focus = new ThemesFocus(ThemesMode.List, focus.Palette, 0);
            if (model.FirstSetup) model.SetupProblem = null;
            else trial = store.Current.Clone();
            Refresh();
            ShowFocus();
        }

        private void PickPalette(int at)
        {
            if (!IsOpen || !model.IsThemeStep) return;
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
            if (IsOpen && focus.Mode == ThemesMode.Editing && focus.Tile == at) Step(direction);
        }

        public void Close(bool leaveSettings)
        {
            if (!IsOpen || model.FirstSetup) return;
            if (focus.Mode == ThemesMode.Editing) StopEditing(false);
            if (model.IsCustomizeStep) EndPicker();
            CancelPalettePreview();
            preview(store.Current);
            IsOpen = false;
            live.ThemesVisibility = Visibility.Collapsed;
            NagiLog.Info("Themes: closed with " + store.Current.Palette);
            Closed?.Invoke();
            if (leaveSettings) LeftSettings?.Invoke();
        }

        private void Refresh()
        {
            foreach (var palette in palettes) palette.IsApplied = palette.Id == store.Current.Palette;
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

            foreach (var palette in palettes) palette.IsApplied = palette.Id == store.Current.Palette;
            if (IsOpen) FocusMoved?.Invoke();
        }
    }
}
