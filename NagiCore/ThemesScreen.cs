using System;
using System.Collections.Generic;
using System.Linq;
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
    public sealed class ThemePreview
    {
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

    public enum ThemesMode { List, Tiles, Editing }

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
                    if (dx == 0) return at;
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

    // The Themes screen (NagiThemesHost, shown through NagiThemesVisibility) over Nagi settings. Moving through the
    // palettes and changing a tile only preview a copy of the signed-in profile's settings; A saves the one value
    // chosen, and leaving puts the saved look back.
    public sealed class ThemesScreen
    {
        public const string HostName = "NagiThemesHost";
        public static readonly string[] TileRows = { "Accent", "Corners", "Motion" };

        private readonly ResourceDictionary resources;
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

        public ThemesScreen(ResourceDictionary resources, SettingsStore store, MotionPublisher motion, IEnumerable<Palette> palettes,
            Action<NagiSettings> preview, Func<string> profileName, Func<ThemePreview> homePreview)
        {
            this.resources = resources;
            this.store = store;
            this.motion = motion;
            this.preview = preview;
            this.profileName = profileName;
            this.homePreview = homePreview;
            var paletteList = palettes.ToList();
            this.palettes = paletteList.Select(p => new PaletteItem(p)).ToList();
            for (var i = 0; i < this.palettes.Count; i++)
            {
                var at = i;
                this.palettes[i].Pick = new ActionCommand(() => PickPalette(at));
            }

            var rows = SettingsCatalog.Build(paletteList).SelectMany(g => g.Rows).ToList();
            tiles = TileRows.Select(label => rows.FirstOrDefault(r => r.Key == label)).Where(r => r != null).Select(r => new ThemeTile(r)).ToList();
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
            resources["NagiThemesVisibility"] = Visibility.Collapsed;
        }

        public event Action Closed;

        public event Action LeftSettings;

        public event Action FocusMoved;

        public bool IsOpen { get; private set; }

        public HintPlace HintPlace =>
            focus.Mode == ThemesMode.Editing ? HintPlace.ThemesEditing : focus.Mode == ThemesMode.Tiles ? HintPlace.ThemesTile : HintPlace.ThemesList;

        public bool Attach(Window window)
        {
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null)
            {
                NagiLog.Info($"Themes: the theme has no {HostName}; Palette stays in Nagi settings only");
                return false;
            }

            host.Content = model;
            return true;
        }

        public bool Owns(PadButton button) => IsOpen;

        public void Open()
        {
            if (host == null || IsOpen || palettes.Count == 0) return;
            IsOpen = true;
            trial = store.Current.Clone();
            focus = new ThemesFocus(ThemesMode.List, Math.Max(0, palettes.FindIndex(p => p.Id == store.Current.Palette)), 0);
            var name = profileName?.Invoke();
            model.Heading = string.IsNullOrWhiteSpace(name) ? Words.Say("Look") : Words.Say("Look · {0}", name);
            model.Preview = homePreview?.Invoke() ?? ThemePreview.Empty;
            Refresh();
            ShowFocus();
            resources["NagiThemesVisibility"] = Visibility.Visible;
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
                    if (focus.Mode == ThemesMode.Editing) StopEditing(false);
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
                    else StopEditing(true);
                    break;
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    var dx = input.Action == NagiAction.MoveRight ? 1 : input.Action == NagiAction.MoveLeft ? -1 : 0;
                    var dy = input.Action == NagiAction.MoveDown ? 1 : input.Action == NagiAction.MoveUp ? -1 : 0;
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

        private void PickPalette(int at)
        {
            if (!IsOpen) return;
            if (focus.Mode == ThemesMode.Editing) StopEditing(false);
            MoveTo(new ThemesFocus(ThemesMode.List, at, focus.Tile));
            Apply();
            ShowFocus();
        }

        private void PickTile(int at)
        {
            if (!IsOpen || focus.Mode == ThemesMode.Editing) return;
            MoveTo(new ThemesFocus(ThemesMode.Tiles, focus.Palette, at));
            ShowFocus();
        }

        private void Close(bool leaveSettings)
        {
            if (focus.Mode == ThemesMode.Editing) StopEditing(false);
            preview(store.Current);
            IsOpen = false;
            resources["NagiThemesVisibility"] = Visibility.Collapsed;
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
