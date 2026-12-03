using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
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

    public static class GridMoves
    {
        // Left and Right move along the row and Up and Down by a whole row; all stop at the edges of the list.
        public static int Step(int at, int count, int columns, int dx, int dy)
        {
            if (count == 0) return 0;
            var column = at % columns;
            if (dx != 0 && (column + dx < 0 || column + dx >= columns)) return at;
            var next = at + dx + dy * columns;
            return next < 0 || next >= count ? at : next;
        }
    }

    public sealed class SettingsModel : Observable
    {
        private SettingsGroup group;
        private bool showingPalettes;

        public SettingsModel(IReadOnlyList<SettingsGroup> groups, IReadOnlyList<PaletteItem> palettes)
        {
            Groups = groups;
            Palettes = palettes;
        }

        public IReadOnlyList<SettingsGroup> Groups { get; }

        public IReadOnlyList<PaletteItem> Palettes { get; }

        public SettingsGroup Group
        {
            get => group;
            set => Set(ref group, value);
        }

        public bool ShowingPalettes
        {
            get => showingPalettes;
            set => Set(ref showingPalettes, value);
        }
    }

    // Nagi settings over the whole screen (NagiSettingsHost, shown through NagiSettingsVisibility): groups on the left,
    // the current group's rows on the right. The Quick menu opens it; B goes back to the groups, then closes. Every change goes through the settings store, which saves it and applies it at once.
    public sealed class SettingsScreen
    {
        public const string HostName = "NagiSettingsHost";

        private readonly ResourceDictionary resources;
        private readonly SettingsStore store;
        private readonly MotionPublisher motion;
        private readonly List<SettingsGroup> groups;
        private readonly SettingsModel model;
        private readonly Action<NagiSettings> preview;
        private readonly List<PaletteItem> paletteItems;
        private ContentControl host;
        private int groupIndex;
        private int rowIndex;
        private bool inRows;
        private int paletteIndex;

        public const int PaletteColumns = 3;

        public SettingsScreen(ResourceDictionary resources, SettingsStore store, MotionPublisher motion, IEnumerable<Palette> palettes, string version,
            Action<NagiSettings> preview, Func<NagiSettings, KeySource> keys = null)
        {
            this.resources = resources;
            this.store = store;
            this.motion = motion;
            this.preview = preview;
            var paletteList = palettes.ToList();
            paletteItems = paletteList.Select(p => new PaletteItem(p)).ToList();
            for (var i = 0; i < paletteItems.Count; i++)
            {
                var at = i;
                paletteItems[i].Pick = new ActionCommand(() => PickPalette(at));
            }

            groups = SettingsCatalog.Build(paletteList, version, keys);
            for (var g = 0; g < groups.Count; g++)
            {
                var groupAt = g;
                groups[g].Pick = new ActionCommand(() => PickGroup(groupAt));
                for (var r = 0; r < groups[g].Rows.Count; r++)
                {
                    var rowAt = r;
                    groups[g].Rows[r].Pick = new ActionCommand(() => PickRow(groupAt, rowAt));
                }
            }

            model = new SettingsModel(groups, paletteItems);
            store.Changed += (s, e) => Refresh();
            Refresh();
            ShowFocus();
            resources["NagiSettingsVisibility"] = Visibility.Collapsed;
        }

        public event Action Closed;

        public event Action FocusMoved;

        public bool IsOpen { get; private set; }

        public SettingRow Row(string label) => groups.SelectMany(g => g.Rows).FirstOrDefault(r => r.Label == label);

        // After an entry row's outcome, so its hints and value show the new state.
        public void Refresh(SettingRow row)
        {
            row.Refresh(store.Current);
            if (IsOpen) FocusMoved?.Invoke();
        }

        public HintPlace HintPlace
        {
            get
            {
                if (model.ShowingPalettes) return HintPlace.SettingsPalettes;
                if (!inRows) return HintPlace.SettingsGroups;
                if (CurrentRow.IsLink) return HintPlace.SettingsLink;
                if (CurrentRow.IsEntry) return HintPlace.SettingsEntry;
                return CurrentRow.IsSwitch ? HintPlace.SettingsSwitch : HintPlace.SettingsValue;
            }
        }

        public bool CanReset => inRows && !model.ShowingPalettes && CurrentRow.IsChanged;

        private SettingsGroup CurrentGroup => groups[groupIndex];

        private SettingRow CurrentRow => CurrentGroup.Rows[rowIndex];

        public bool Attach(Window window)
        {
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null)
            {
                NagiLog.Info($"Settings: the theme has no {HostName}; Nagi settings stay off");
                return false;
            }

            host.Content = model;
            return true;
        }

        public bool Owns(PadButton button) => IsOpen;

        public bool Handle(NagiInput input)
        {
            if (host == null || !IsOpen) return false;

            var press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            if (model.ShowingPalettes)
            {
                HandlePalettes(input.Action, press);
                return true;
            }

            switch (input.Action)
            {
                case NagiAction.QuickMenu:
                    if (press) Close();
                    return true;
                case NagiAction.Back:
                    if (!press) return true;
                    if (inRows) inRows = false;
                    else
                    {
                        Close();
                        return true;
                    }

                    break;
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    Move(input.Action == NagiAction.MoveDown ? 1 : -1);
                    break;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    var by = input.Action == NagiAction.MoveRight ? 1 : -1;
                    if (inRows) Change(CurrentRow.Stepped(by));
                    else if (by > 0) EnterRows();
                    break;
                case NagiAction.Confirm:
                    if (!press) return true;
                    if (!inRows) EnterRows();
                    else if (CurrentRow.OpensPaletteList) OpenPalettes();
                    else if (CurrentRow.IsLink) OpenLink(CurrentRow);
                    else if (CurrentRow.IsEntry) CurrentRow.Open?.Invoke();
                    else Change(CurrentRow.Activated());
                    break;
                case NagiAction.GameMenu:
                    if (!press || !CanReset) break;
                    if (CurrentRow.IsEntry) ClearEntry(CurrentRow);
                    else Change(CurrentRow.DefaultValue);
                    break;
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                    if (!press) return true;
                    SelectGroup(groupIndex + (input.Action == NagiAction.NextTab ? 1 : -1));
                    break;
                default:
                    return true;
            }

            ShowFocus();
            return true;
        }

        public void Open()
        {
            if (host == null || IsOpen) return;
            IsOpen = true;
            groupIndex = 0;
            rowIndex = 0;
            inRows = false;
            ShowFocus();
            resources["NagiSettingsVisibility"] = Visibility.Visible;
            var fade = motion.Paced(new DoubleAnimation(0, 1, motion.Profile.Move) { EasingFunction = motion.MoveEase });
            host.BeginAnimation(UIElement.OpacityProperty, fade);
            NagiLog.Info("Settings: opened");
        }

        private void HandlePalettes(NagiAction action, bool press)
        {
            switch (action)
            {
                case NagiAction.QuickMenu:
                    if (press) Close();
                    return;
                case NagiAction.Back:
                    if (press) ClosePalettes(false);
                    break;
                case NagiAction.Confirm:
                    if (press) ClosePalettes(true);
                    break;
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    var dx = action == NagiAction.MoveRight ? 1 : action == NagiAction.MoveLeft ? -1 : 0;
                    var dy = action == NagiAction.MoveDown ? 1 : action == NagiAction.MoveUp ? -1 : 0;
                    var next = GridMoves.Step(paletteIndex, paletteItems.Count, PaletteColumns, dx, dy);
                    if (next == paletteIndex) return;
                    paletteIndex = next;
                    PreviewPalette();
                    break;
                default:
                    return;
            }

            ShowFocus();
        }

        private void OpenPalettes()
        {
            if (paletteItems.Count == 0) return;
            var current = paletteItems.FindIndex(p => p.Id == store.Current.Palette);
            paletteIndex = Math.Max(0, current);
            foreach (var item in paletteItems) item.IsCurrent = item.Id == store.Current.Palette;
            model.ShowingPalettes = true;
            NagiLog.Info("Settings: palette list opened on " + paletteItems[paletteIndex].Id);
        }

        private void PreviewPalette()
        {
            var trial = store.Current.Clone();
            trial.Palette = paletteItems[paletteIndex].Id;
            preview(trial);
        }

        // Moving through the list only previews; A saves the focused palette and B puts back the saved one.
        private void ClosePalettes(bool apply)
        {
            model.ShowingPalettes = false;
            var chosen = paletteItems[paletteIndex].Id;
            if (apply && chosen != store.Current.Palette)
            {
                store.Update(s => s.Palette = chosen);
                NagiLog.Info("Settings: Palette is now " + chosen);
            }
            else
            {
                preview(store.Current);
                if (!apply) NagiLog.Info("Settings: palette list cancelled, " + store.Current.Palette + " kept");
            }
        }

        private void PickPalette(int at)
        {
            if (!model.ShowingPalettes) return;
            paletteIndex = at;
            ClosePalettes(true);
            ShowFocus();
        }

        private void Close()
        {
            if (model.ShowingPalettes) ClosePalettes(false);
            IsOpen = false;
            resources["NagiSettingsVisibility"] = Visibility.Collapsed;
            Closed?.Invoke();
        }

        private void Move(int by)
        {
            if (inRows) rowIndex = Math.Max(0, Math.Min(CurrentGroup.Rows.Count - 1, rowIndex + by));
            else SelectGroup(groupIndex + by);
        }

        private void SelectGroup(int wanted)
        {
            var next = Math.Max(0, Math.Min(groups.Count - 1, wanted));
            if (next == groupIndex) return;
            groupIndex = next;
            rowIndex = 0;
            if (CurrentGroup.Rows.Count == 0) inRows = false;
        }

        private void EnterRows()
        {
            if (CurrentGroup.Rows.Count == 0) return;
            inRows = true;
            rowIndex = 0;
        }

        private void Change(object value)
        {
            var row = CurrentRow;
            if (Equals(value, row.Value)) return;
            store.Update(s => row.Write(s, value));
            NagiLog.Info($"Settings: {row.Label} is now {row.ValueText}");
        }

        private void PickGroup(int at)
        {
            if (!IsOpen) return;
            groupIndex = at;
            rowIndex = 0;
            inRows = false;
            ShowFocus();
        }

        private void PickRow(int groupAt, int rowAt)
        {
            if (!IsOpen) return;
            groupIndex = groupAt;
            rowIndex = rowAt;
            inRows = true;
            if (CurrentRow.OpensPaletteList) OpenPalettes();
            else if (CurrentRow.IsLink) OpenLink(CurrentRow);
            else if (CurrentRow.IsEntry) CurrentRow.Open?.Invoke();
            else Change(CurrentRow.Activated());
            ShowFocus();
        }

        private void ClearEntry(SettingRow row)
        {
            store.Update(s => row.Write(s, null));
            NagiLog.Info($"Settings: {row.Label} removed, now {row.ValueText}");
        }

        private static void OpenLink(SettingRow row)
        {
            try
            {
                Process.Start(new ProcessStartInfo(row.Url) { UseShellExecute = true });
                NagiLog.Info("Settings: opened " + row.Url);
            }
            catch (Exception e) when (e is Win32Exception || e is InvalidOperationException)
            {
                NagiLog.Error("Settings: could not open " + row.Url, e);
            }
        }

        private void Refresh()
        {
            foreach (var group in groups)
            {
                foreach (var row in group.Rows) row.Refresh(store.Current);
            }

            if (IsOpen) FocusMoved?.Invoke();
        }

        private void ShowFocus()
        {
            for (var g = 0; g < groups.Count; g++)
            {
                groups[g].IsCurrent = g == groupIndex;
                groups[g].IsFocused = !inRows && g == groupIndex;
                for (var r = 0; r < groups[g].Rows.Count; r++) groups[g].Rows[r].IsFocused = inRows && g == groupIndex && r == rowIndex;
            }

            for (var i = 0; i < paletteItems.Count; i++) paletteItems[i].IsFocused = model.ShowingPalettes && i == paletteIndex;

            model.Group = CurrentGroup;
            if (IsOpen) FocusMoved?.Invoke();
        }
    }
}
