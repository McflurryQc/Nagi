using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Nagi.Core
{
    public sealed class PaletteItem : Observable
    {
        private bool isFocused;
        private bool isCurrent;

        public PaletteItem(Palette palette)
        {
            Id = palette.Id;
            Name = palette.Name;
            Background = BrushOf(palette, "Background");
            Accent = BrushOf(palette, "Accent");
        }

        public string Id { get; }

        public string Name { get; }

        public Brush Background { get; }

        public Brush Accent { get; }

        public ICommand Pick { get; set; }

        public bool IsFocused
        {
            get => isFocused;
            set => Set(ref isFocused, value);
        }

        public bool IsCurrent
        {
            get => isCurrent;
            set => Set(ref isCurrent, value);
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
        public ThemeCover(ImageSource image, bool isFirst)
        {
            Image = image;
            IsFirst = isFirst;
        }

        public ImageSource Image { get; }

        public bool IsFirst { get; }
    }

    // The small Home drawn on the Themes screen: the game Home shows and covers from its shelf.
    public sealed class ThemePreview : Observable
    {
        private bool showsSection;
        public bool ShowsSection { get => showsSection; internal set => Set(ref showsSection, value); }

        public string SectionTitle => Words.Say("Friends");
        public const int CoverCount = 7;
        public const string NoGameName = "Nagi";

        public ThemePreview(string gameName, ImageSource art, IEnumerable<ImageSource> covers)
        {
            GameName = string.IsNullOrWhiteSpace(gameName) ? NoGameName : gameName;
            Art = art;
            var list = (covers ?? Enumerable.Empty<ImageSource>()).Take(CoverCount).ToList();
            while (list.Count < CoverCount) list.Add(null);
            Covers = list.Select((image, i) => new ThemeCover(image, i == 0)).ToList();
        }

        public static ThemePreview Empty => new ThemePreview(null, null, null);

        public string GameName { get; }

        public ImageSource Art { get; }

        public Visibility ArtVisibility => Art == null ? Visibility.Collapsed : Visibility.Visible;

        public IReadOnlyList<ThemeCover> Covers { get; }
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
        public const int Columns = 2;

        // The list is a 2-column grid; Right where the list cannot go further enters the tiles, Left from the first tile
        // goes back to the palette focused before. Editing a tile keeps focus where it is.
        public static ThemesFocus Move(ThemesFocus at, int palettes, int tiles, int dx, int dy)
        {
            switch (at.Mode)
            {
                case ThemesMode.List:
                    var next = GridMoves.Step(at.Palette, palettes, Columns, dx, dy);
                    if (next == at.Palette && dx > 0 && dy == 0 && tiles > 0) return new ThemesFocus(ThemesMode.Tiles, at.Palette, 0);
                    return new ThemesFocus(ThemesMode.List, next, at.Tile);
                case ThemesMode.Tiles:
                    if (dy != 0 && tiles > 4)
                    {
                        var vertical = dy > 0 && at.Tile < 4 ? Math.Min(4 + at.Tile, tiles - 1) :
                            dy < 0 && at.Tile >= 4 ? at.Tile - 4 : at.Tile;
                        return new ThemesFocus(ThemesMode.Tiles, at.Palette, vertical);
                    }
                    if (dx == 0 || at.Tile == 3 && dx > 0 || at.Tile == 4 && dx < 0) return at;
                    var tile = at.Tile + dx;
                    if (tile < 0) return new ThemesFocus(ThemesMode.List, at.Palette, at.Tile);
                    return tile >= tiles ? at : new ThemesFocus(ThemesMode.Tiles, at.Palette, tile);
                default:
                    return at;
            }
        }
    }

    public sealed class ThemesModel : Observable
    {
        private WallpaperPicker picker;
        public WallpaperPicker Picker { get => picker; internal set { Set(ref picker, value); Notify(nameof(IsPickerOpen)); } }
        public bool IsPickerOpen => Picker != null;
        public string PickerTitle => Words.Say("Wallpaper");
        public IReadOnlyList<ThemeTile> FirstTileRow => Tiles.Take(4).ToList();
        public IReadOnlyList<ThemeTile> SecondTileRow => Tiles.Skip(4).ToList();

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
        public static readonly string[] TileRows = { "Accent", "Corners", "Motion" };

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
            tiles = TileRows.Select(label => rows.FirstOrDefault(r => r.Key == label)).Where(r => r != null).Select(r => new ThemeTile(r)).ToList();
            tiles.Add(new ThemeTile(SettingRow.Info("Wallpaper", "", () => WallpaperLabel(store.Current.Wallpaper))));
            tiles.Add(new ThemeTile(SettingRow.Choice("Veil", "", s => s.WallpaperVeil, (s, v) => s.WallpaperVeil = v,
                new SettingOption(WallpaperVeil.Low, "Low"), new SettingOption(WallpaperVeil.Normal, "Normal"),
                new SettingOption(WallpaperVeil.High, "High"))));
            tiles.Add(new ThemeTile(SettingRow.Info("Shuffle my wallpapers", "", () => own.Count == 0 ? Words.Say("No pictures yet") :
                store.Current.ShuffleWallpapers ? Words.Say("On") : Words.Say("Off"))));
            for (var i = 0; i < tiles.Count; i++)
            {
                var at = i;
                tiles[i].Pick = new ActionCommand(() => PickTile(at));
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

        public HintPlace HintPlace =>
            focus.Mode == ThemesMode.Picker ? HintPlace.WallpaperPicker : focus.Mode == ThemesMode.Editing ? HintPlace.ThemesEditing : focus.Mode == ThemesMode.Tiles ? HintPlace.ThemesTile : HintPlace.ThemesList;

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

        public void Open()
        {
            if (host == null || IsOpen || palettes.Count == 0) return;
            IsOpen = true;
            ReadCatalogue();
            trial = store.Current.Clone();
            focus = new ThemesFocus(ThemesMode.List, Math.Max(0, palettes.FindIndex(p => p.Id == store.Current.Palette)), 0);
            var name = profileName?.Invoke();
            model.Heading = string.IsNullOrWhiteSpace(name) ? Words.Say("Look") : Words.Say("Look · {0}", name);
            model.Preview = homePreview?.Invoke() ?? ThemePreview.Empty;
            Refresh();
            ShowFocus();
            live.ThemesVisibility = Visibility.Visible;
            var fade = motion.Paced(new DoubleAnimation(0, 1, motion.Profile.Move) { EasingFunction = motion.MoveEase });
            host.BeginAnimation(UIElement.OpacityProperty, fade);
            NagiLog.Info($"Themes: opened on {palettes[focus.Palette].Id} for {model.Heading}");
        }

        public bool Handle(NagiInput input)
        {
            if (host == null || !IsOpen) return false;
            var press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            switch (input.Action)
            {
                case NagiAction.QuickMenu:
                    if (press) Close(true);
                    return true;
                case NagiAction.Back:
                    if (!press) return true;
                    if (focus.Mode == ThemesMode.Picker) EndPicker(null);
                    else if (focus.Mode == ThemesMode.Editing) StopEditing(false);
                    else
                    {
                        Close(false);
                        return true;
                    }

                    break;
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
                    if (focus.Mode == ThemesMode.Picker) { model.Picker?.Move(dx, dy); return true; }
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

            ShowFocus();
            return true;
        }

        private void MoveTo(ThemesFocus next)
        {
            var was = focus;
            focus = next;
            if (next.Mode == ThemesMode.List && (was.Mode != ThemesMode.List || next.Palette != was.Palette))
            {
                trial.Palette = palettes[next.Palette].Id;
                preview(trial);
            }
            else if (next.Mode == ThemesMode.Tiles && was.Mode == ThemesMode.List && trial.Palette != store.Current.Palette)
            {
                trial.Palette = store.Current.Palette;
                preview(trial);
            }
        }

        private void Apply()
        {
            var chosen = palettes[focus.Palette].Id;
            if (chosen == store.Current.Palette) return;
            store.Update(s => s.Palette = chosen);
            trial = store.Current.Clone();
            NagiLog.Info("Themes: Palette is now " + chosen);
        }

        private void StartEditing()
        {
            if (focus.Tile == 3) { OpenPicker(); return; }
            if (focus.Tile == 5) { ToggleShuffle(); return; }
            if (tiles.Count == 0) return;
            focus = new ThemesFocus(ThemesMode.Editing, focus.Palette, focus.Tile);
            NagiLog.Info("Themes: changing " + tiles[focus.Tile].Row.Label);
        }

        private void Step(int by)
        {
            var row = tiles[focus.Tile].Row;
            var value = row.Stepped(by);
            if (Equals(value, row.Value)) return;
            row.Write(trial, value);
            row.Refresh(trial);
            preview(trial);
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
        }

        private async void ToggleShuffle()
        {
            var version = catalogueVersion;
            await catalogue;
            if (!IsOpen || version != catalogueVersion || focus.Mode != ThemesMode.Tiles || focus.Tile != 5) return;
            if (own.Count > 0) store.Update(s => s.ShuffleWallpapers = !s.ShuffleWallpapers);
            trial = store.Current.Clone();
        }

        private Task catalogue;

        private void ReadCatalogue()
        {
            var version = ++catalogueVersion;
            catalogue = LoadCatalogue(version);
        }

        private async Task LoadCatalogue(int version)
        {
            if (sources == null) return;
            var files = await Task.Run(() => sources.Own());
            if (version != catalogueVersion || !IsOpen) return;
            own = files;
            games = sources.Games();
            Refresh();
        }

        private string WallpaperLabel(string key)
        {
            var local = own.Concat(games).FirstOrDefault(s => s.Key == key);
            if (local != null) return local.Label;
            var parts = (key ?? "").Split(':');
            if (parts.Length == 3 && parts[0] == "online")
            {
                var p = paletteList.FirstOrDefault(v => v.Id == parts[1]);
                var saved = online?.Saved(parts[1], parts[2]);
                if (p != null && saved != null) return saved.Label(p.Name);
            }
            return sources?.Resolve(key)?.Label ?? Words.Say("Palette's backdrop");
        }

        private async void OpenPicker()
        {
            if (sources == null || online == null) return;
            focus = new ThemesFocus(ThemesMode.Picker, focus.Palette, 3);
            ReadCatalogue();
            var version = catalogueVersion;
            await catalogue;
            if (version != catalogueVersion || !IsOpen || focus.Mode != ThemesMode.Picker) return;
            var palette = paletteList.FirstOrDefault(p => p.Id == store.Current.Palette) ?? paletteList.First();
            pickerBackdrop = new WallpaperBackdrop(host.Resources, sources.Pictures, motion,
                key => sources.LocalPath(sources.Resolve(key)?.Path));
            model.Preview.ShowsSection = true;
            model.Picker = new WallpaperPicker(paletteList, palette.Id, store.Current.Wallpaper, own, games,
                sources.Folder, online, item =>
                {
                    var copy = store.Current.Clone();
                    copy.Wallpaper = item.IsUnavailable || item.Key == null || item.Online != null && item.PreviewPath == null
                        ? "" : item.Key;
                    _ = pickerBackdrop.Apply(copy, palette.IsLight, item.PreviewPath);
                }, EndPicker, sources.LocalPath);
            model.Picker.Changed += PickerChanged;
            QueueViewport(true);
            ShowFocus();
        }

        private void PickerChanged(bool focusMoved) => QueueViewport(focusMoved);

        private void QueueViewport(bool scroll)
        {
            if (model.Picker == null) return;
            bringFocus |= scroll;
            if (viewportQueued) return;
            viewportQueued = true;
            host.Dispatcher.BeginInvoke(new Action(CheckViewport), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void CheckViewport()
        {
            viewportQueued = false;
            var picker = model.Picker;
            if (picker == null) return;
            var scroll = VisualTree.Named<ScrollViewer>(host, PickerScrollName);
            if (scroll == null) return;
            var entries = VisualTree.Descendants(scroll).OfType<ContentPresenter>()
                .Where(e => e.Content is WallpaperItem || e.Content is WallpaperGroup).ToList();
            if (bringFocus)
            {
                bringFocus = false;
                entries.FirstOrDefault(e => ReferenceEquals(e.Content, picker.Focused))?.BringIntoView();
            }
            foreach (var entry in entries)
            {
                if (!entry.IsVisible || entry.ActualHeight == 0) continue;
                var y = entry.TranslatePoint(new Point(), scroll).Y;
                if (y >= scroll.ActualHeight || y + entry.ActualHeight <= 0) continue;
                if (entry.Content is WallpaperGroup group) _ = picker.Visible(group);
                if (entry.Content is WallpaperItem item) _ = picker.Visible(item);
            }
        }

        private void EndPicker(string key)
        {
            ++catalogueVersion;
            if (model.Picker != null)
            {
                model.Picker.Changed -= PickerChanged;
                model.Picker.Close();
                model.Picker = null;
            }
            if (pickerBackdrop != null)
            {
                pickerBackdrop.Detach();
                pickerBackdrop = null;
            }
            model.Preview.ShowsSection = false;
            focus = new ThemesFocus(ThemesMode.Tiles, focus.Palette, 3);
            if (key != null) store.Update(s => s.Wallpaper = key);
            trial = store.Current.Clone();
            Refresh();
            ShowFocus();
        }

        private void PickPalette(int at)
        {
            if (!IsOpen || focus.Mode == ThemesMode.Picker) return;
            if (focus.Mode == ThemesMode.Editing) StopEditing(false);
            MoveTo(new ThemesFocus(ThemesMode.List, at, focus.Tile));
            Apply();
            ShowFocus();
        }

        private void PickTile(int at)
        {
            if (!IsOpen || focus.Mode == ThemesMode.Editing || focus.Mode == ThemesMode.Picker) return;
            MoveTo(new ThemesFocus(ThemesMode.Tiles, focus.Palette, at));
            ShowFocus();
        }

        private void Close(bool leaveSettings)
        {
            if (focus.Mode == ThemesMode.Picker) EndPicker(null);
            if (focus.Mode == ThemesMode.Editing) StopEditing(false);
            preview(store.Current);
            IsOpen = false;
            live.ThemesVisibility = Visibility.Collapsed;
            NagiLog.Info("Themes: closed with " + store.Current.Palette);
            Closed?.Invoke();
            if (leaveSettings) LeftSettings?.Invoke();
        }

        private void Refresh()
        {
            foreach (var palette in palettes) palette.IsCurrent = palette.Id == store.Current.Palette;
            foreach (var tile in tiles) tile.Row.Refresh(store.Current);
            if (IsOpen) FocusMoved?.Invoke();
        }

        private void ShowFocus()
        {
            for (var i = 0; i < palettes.Count; i++) palettes[i].IsFocused = focus.Mode == ThemesMode.List && i == focus.Palette;
            for (var i = 0; i < tiles.Count; i++)
            {
                tiles[i].IsFocused = focus.Mode != ThemesMode.List && i == focus.Tile;
                tiles[i].IsEditing = focus.Mode == ThemesMode.Editing && i == focus.Tile;
            }

            foreach (var palette in palettes) palette.IsCurrent = palette.Id == store.Current.Palette;
            if (IsOpen) FocusMoved?.Invoke();
        }
    }
}
