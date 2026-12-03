using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace Nagi.Core
{
    public sealed class SettingsModel : Observable
    {
        private SettingsGroup group;

        public SettingsModel(IReadOnlyList<SettingsGroup> groups) => Groups = groups;

        public IReadOnlyList<SettingsGroup> Groups { get; }

        public SettingsGroup Group
        {
            get => group;
            set => Set(ref group, value);
        }
    }

    // Nagi settings over the whole screen (NagiSettingsHost, shown through NagiSettingsVisibility): groups on the left,
    // the current group's rows on the right. Guide opens it until the Quick menu exists; B goes back to the groups, then
    // closes. Every change goes through the settings store, which saves it and applies it at once.
    public sealed class SettingsScreen
    {
        public const string HostName = "NagiSettingsHost";

        private readonly ResourceDictionary resources;
        private readonly SettingsStore store;
        private readonly MotionPublisher motion;
        private readonly List<SettingsGroup> groups;
        private readonly SettingsModel model;
        private ContentControl host;
        private int groupIndex;
        private int rowIndex;
        private bool inRows;

        public SettingsScreen(ResourceDictionary resources, SettingsStore store, MotionPublisher motion, IEnumerable<Palette> palettes, string version)
        {
            this.resources = resources;
            this.store = store;
            this.motion = motion;
            groups = SettingsCatalog.Build(palettes, version);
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
            Refresh();
            ShowFocus();
            resources["NagiSettingsVisibility"] = Visibility.Collapsed;
        }

        public event Action Closed;

        public event Action FocusMoved;

        public bool IsOpen { get; private set; }

        public HintPlace HintPlace
        {
            get
            {
                if (!inRows) return HintPlace.SettingsGroups;
                if (CurrentRow.IsLink) return HintPlace.SettingsLink;
                return CurrentRow.IsSwitch ? HintPlace.SettingsSwitch : HintPlace.SettingsValue;
            }
        }

        public bool CanReset => inRows && CurrentRow.IsChanged;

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

        public bool Owns(PadButton button) => IsOpen || button == PadButton.Guide;

        public bool Handle(NagiInput input)
        {
            if (host == null) return false;
            if (!IsOpen)
            {
                if (input.Action != NagiAction.QuickMenu) return false;
                if (input.Kind == InputKind.Press) Open();
                return true;
            }

            var press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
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
                    else if (CurrentRow.IsLink) OpenLink(CurrentRow);
                    else Change(CurrentRow.Activated());
                    break;
                case NagiAction.GameMenu:
                    if (press && CanReset) Change(CurrentRow.DefaultValue);
                    break;
                case NagiAction.PreviousSection:
                case NagiAction.NextSection:
                    if (!press) return true;
                    SelectGroup(groupIndex + (input.Action == NagiAction.NextSection ? 1 : -1));
                    break;
                default:
                    return true;
            }

            ShowFocus();
            return true;
        }

        private void Open()
        {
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

        private void Close()
        {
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
            if (CurrentRow.IsLink) OpenLink(CurrentRow);
            else Change(CurrentRow.Activated());
            ShowFocus();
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

            model.Group = CurrentGroup;
            if (IsOpen) FocusMoved?.Invoke();
        }
    }
}
