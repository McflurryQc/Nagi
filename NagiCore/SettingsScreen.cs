using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Nagi.Core
{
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

        public SettingsModel(IReadOnlyList<SettingsGroup> groups)
        {
            Groups = groups;
        }

        public IReadOnlyList<SettingsGroup> Groups { get; }

        public SettingsGroup Group
        {
            get => group;
            set => Set(ref group, value);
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
        private readonly StreamingSettings streaming;
        private SettingsGroup devicePage;
        private int deviceReturnRow;
        private ContentControl host;
        private int groupIndex;
        private int rowIndex;
        private bool inRows;

        public SettingsScreen(ResourceDictionary resources, SettingsStore store, MotionPublisher motion, IEnumerable<Palette> palettes, string version,
            Func<NagiSettings, KeySource> keys = null, Func<string> steamAccount = null, Func<SecretPurpose, bool> keyRefused = null,
            StreamDevices streams = null)
        {
            this.resources = resources;
            this.store = store;
            this.motion = motion;
            groups = SettingsCatalog.Build(palettes, version, keys, steamAccount, keyRefused);
            if (streams != null)
            {
                streaming = new StreamingSettings(streams, OpenDevice);
                groups.Insert(groups.Count - 1, streaming.Group);
                streams.Changed += RefreshStreaming;
            }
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

            model = new SettingsModel(groups);
            store.Changed += (s, e) => Refresh();
            RefreshStreaming();
            Refresh();
            ShowFocus();
            resources["NagiSettingsVisibility"] = Visibility.Collapsed;
        }

        public event Action Closed;

        public event Action FocusMoved;

        // A on Palette: the Themes screen opens over this one.
        public event Action ThemesRequested;

        public bool IsOpen { get; private set; }

        public StreamingSettings Streaming => streaming;

        public SettingRow Row(string label) => groups.SelectMany(g => g.Rows).FirstOrDefault(r => r.Key == label);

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
                if (!inRows) return HintPlace.SettingsGroups;
                if (CurrentRow.IsAction) return HintPlace.SettingsOpen;
                if (CurrentRow.IsInfo) return HintPlace.SettingsInfo;
                if (CurrentRow.IsLink) return HintPlace.SettingsLink;
                if (CurrentRow.IsEntry) return HintPlace.SettingsEntry;
                return CurrentRow.IsSwitch ? HintPlace.SettingsSwitch : HintPlace.SettingsValue;
            }
        }

        public bool CanReset => inRows && CurrentRow.IsChanged;

        public string HintAction => inRows && CurrentRow.IsEntry ? CurrentRow.ActionLabel?.Invoke() : null;

        private SettingsGroup CurrentGroup => devicePage ?? groups[groupIndex];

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
            switch (input.Action)
            {
                case NagiAction.QuickMenu:
                    if (press) Close();
                    return true;
                case NagiAction.Back:
                    if (!press) return true;
                    if (devicePage != null)
                    {
                        devicePage = null;
                        rowIndex = deviceReturnRow;
                    }
                    else if (inRows) inRows = false;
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
                    else ActivateRow();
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
            devicePage = null;
            ShowFocus();
            resources["NagiSettingsVisibility"] = Visibility.Visible;
            var fade = motion.Paced(new DoubleAnimation(0, 1, motion.Profile.Move) { EasingFunction = motion.MoveEase });
            host.BeginAnimation(UIElement.OpacityProperty, fade);
            NagiLog.Info("Settings: opened");
        }

        public void Close()
        {
            if (!IsOpen) return;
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
            devicePage = null;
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
            if (row.SaveDeviceValue != null) row.SaveDeviceValue(value);
            else store.Update(s => row.Write(s, value));
            NagiLog.Info($"Settings: {row.Label} is now {row.ValueText}");
        }

        private void PickGroup(int at)
        {
            if (!IsOpen) return;
            devicePage = null;
            groupIndex = at;
            rowIndex = 0;
            inRows = false;
            ShowFocus();
        }

        private void PickRow(int groupAt, int rowAt)
        {
            if (!IsOpen) return;
            devicePage = null;
            groupIndex = groupAt;
            rowIndex = rowAt;
            inRows = true;
            ActivateRow();
            ShowFocus();
        }

        private void ActivateRow()
        {
            if (CurrentRow.OpensThemes) ThemesRequested?.Invoke();
            else if (CurrentRow.IsLink) OpenLink(CurrentRow);
            else if (CurrentRow.IsEntry || CurrentRow.IsAction) CurrentRow.Open?.Invoke();
            else Change(CurrentRow.Activated());
        }

        private void OpenDevice(SettingsGroup page)
        {
            deviceReturnRow = rowIndex;
            devicePage = page;
            rowIndex = 0;
            for (var i = 0; i < page.Rows.Count; i++)
            {
                var at = i;
                page.Rows[i].Pick = new ActionCommand(() =>
                {
                    if (!IsOpen || devicePage != page) return;
                    rowIndex = at;
                    ActivateRow();
                    ShowFocus();
                });
                page.Rows[i].Refresh(store.Current);
            }
        }

        private void RefreshStreaming()
        {
            if (streaming == null) return;
            var at = groups.IndexOf(streaming.Group);
            streaming.AddDevices((row, index) => row.Pick = new ActionCommand(() => PickRow(at, index)));
            foreach (var row in streaming.Group.Rows) row.Refresh(store.Current);
            if (devicePage != null)
            {
                devicePage.RefreshName();
                foreach (var row in devicePage.Rows) row.Refresh(store.Current);
            }
            if (IsOpen && groupIndex == at) ShowFocus();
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
                for (var r = 0; r < groups[g].Rows.Count; r++)
                    groups[g].Rows[r].IsFocused = devicePage == null && inRows && g == groupIndex && r == rowIndex;
            }

            if (devicePage != null)
                for (var r = 0; r < devicePage.Rows.Count; r++) devicePage.Rows[r].IsFocused = r == rowIndex;

            model.Group = CurrentGroup;
            if (!IsOpen) return;
            FocusMoved?.Invoke();
            if (!inRows || groups[groupIndex] != streaming?.Group) return;
            var row = CurrentRow;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsOpen && inRows && CurrentRow == row)
                    VisualTree.Descendants(host).OfType<Button>().FirstOrDefault(button => button.DataContext == row)?.BringIntoView();
            }), DispatcherPriority.Loaded);
        }
    }
}
