using System;
using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    internal enum EditMode { Widgets, Layouts, Actions, Move, Picker, Confirm }
    internal enum HubPrompt { Remove, Reset, Discard, Overwrite }

    internal sealed class HubEditor
    {
        private readonly Func<HubPreset, string, bool> save;
        private readonly Func<Widget, string> unavailable;
        private readonly string original, originalDrive;
        public string Drive { get; private set; }
        public IReadOnlyList<StorageVolume> Drives { get; set; } = Array.Empty<StorageVolume>();
        public bool CanChooseDrive => ShowActions && Slots[Selected].Id == Widget.Storage && Drives.Count > 0;
        private readonly HubPreset applied;
        private List<HubSlot> beforeMove;
        private int beforeIndex;
        private HubPreset beforePreset;
        private EditMode returnMode;
        private bool replacing;
        private string custom;

        public EditMode Mode { get; private set; }
        public HubPreset Preset { get; private set; }
        public HubPreset Highlighted { get; private set; }
        public List<HubSlot> Slots { get; private set; }
        public int Index { get; private set; }
        private int? footerOrigin;
        public int ActionIndex { get; private set; }
        public int Category { get; private set; }
        public int PickIndex { get; private set; }
        public CoverSize Size { get; private set; }
        public HubPrompt Prompt { get; private set; }
        public bool Yes { get; private set; }
        public bool Closed { get; private set; }
        public bool Failed { get; private set; }
        public bool Replacing => replacing;
        public HubPreset Applied => applied;
        public int Selected => footerOrigin ?? Math.Min(Index, Slots.Count - 1);
        public bool ShowActions => OnCard || footerOrigin.HasValue;
        public bool OnCard => Index < Slots.Count;
        public Widget[] Choices => HubLayout.Catalog.Where(id => Slots.All(s => s.Id != id)
            && (Category == 0 || Group(id) == Category)).ToArray();
        public Widget? Pick => Choices.Length == 0 ? (Widget?)null : Choices[PickIndex];
        public HintPlace Hints => Mode == EditMode.Move ? HintPlace.HubMove : Mode == EditMode.Layouts ? HintPlace.HubLayouts :
            Mode == EditMode.Picker ? HintPlace.HubPick : Mode == EditMode.Widgets && OnCard ? HintPlace.HubEdit : HintPlace.Confirmation;

        public HubEditor(NagiSettings settings, Widget focus, Func<HubPreset, string, bool> save, Func<Widget, string> unavailable)
        {
            this.save = save;
            Drive = originalDrive = settings.HubDrive;
            this.unavailable = unavailable;
            applied = Preset = Highlighted = settings.HubPreset;
            custom = original = string.Join(",", HubLayout.Preset(HubPreset.Custom, settings.HubWidgets));
            Slots = HubLayout.Preset(Preset, custom);
            Index = Math.Max(0, Slots.FindIndex(s => s.Id == focus));
        }

        public static int Group(Widget id)
        {
            switch (id)
            {
                case Widget.Friends: case Widget.Together: case Widget.Messages: case Widget.Voice: return 2;
                case Widget.Latest: case Widget.Week: case Widget.Almost: case Widget.Replay: return 3;
                case Widget.Deals: case Widget.Upcoming: return 4;
                case Widget.Music: case Widget.Storage: case Widget.Battery: return 5;
                default: return 1;
            }
        }

        private string Personal => Preset == HubPreset.Custom ? string.Join(",", Slots) : custom;
        public List<HubSlot> Preview(HubPreset target) => HubLayout.Preset(target, Personal);
        public bool Wants(Widget id) => Mode == EditMode.Picker ? Pick == id :
            (Mode == EditMode.Layouts ? Preview(Highlighted) : Slots).Any(s => s.Id == id);

        public void Select(int index)
        {
            if (Mode == EditMode.Layouts) Highlighted = (HubPreset)index;
            else if (Mode == EditMode.Picker) PickIndex = index;
            else if (Mode == EditMode.Widgets) { footerOrigin = null; Index = index; }
            else if (Mode == EditMode.Actions) ActionIndex = index;
            else if (Mode == EditMode.Confirm) Yes = index == 1;
        }

        public void Tab(bool layouts)
        {
            Mode = layouts ? EditMode.Layouts : EditMode.Widgets;
            Highlighted = Preset;
        }

        // B leaves from either tab, asking first when something changed.
        private void Leave()
        {
            if (Preset != applied || Personal != original || Drive != originalDrive) Ask(HubPrompt.Discard);
            else Closed = true;
        }

        private void Ask(HubPrompt prompt)
        {
            returnMode = Mode;
            Prompt = prompt;
            Yes = false;
            Mode = EditMode.Confirm;
        }

        private void Save()
        {
            Failed = !save(Preset, Personal);
            Closed = !Failed;
            Mode = EditMode.Widgets;
        }

        private void Confirm()
        {
            Mode = returnMode;
            if (!Yes) return;
            switch (Prompt)
            {
                case HubPrompt.Discard: Closed = true; return;
                case HubPrompt.Overwrite: Save(); return;
                case HubPrompt.Remove:
                    if (Slots.Count > 1) Slots.RemoveAt(Index);
                    Index = Selected;
                    break;
                case HubPrompt.Reset:
                    Drive = "";
                    footerOrigin = null;
                    Slots = HubLayout.Preset(HubPreset.Custom);
                    Index = 0;
                    break;
            }
            Preset = HubPreset.Custom;
            Mode = EditMode.Widgets;
        }

        private void Picker(bool replace)
        {
            if (Choices.Length == 0 && Slots.Count == HubLayout.Catalog.Length) return;
            replacing = replace;
            Size = replace ? Slots[Index].Size : CoverSize.Medium;
            PickIndex = Category = 0;
            Mode = EditMode.Picker;
        }

        private void Move()
        {
            beforeMove = Slots.ToList();
            beforeIndex = Index;
            beforePreset = Preset;
            Mode = EditMode.Move;
        }

        public void Resize(CoverSize size)
        {
            if (Mode == EditMode.Picker) Size = size;
            else if (OnCard)
            {
                Slots[Index] = new HubSlot(Slots[Index].Id, size);
                Preset = HubPreset.Custom;
            }
        }

        public void Press(PadButton key)
        {
            Failed = false;
            int dy = key == PadButton.Up ? -1 : key == PadButton.Down ? 1 : 0;
            int dx = key == PadButton.Left ? -1 : key == PadButton.Right ? 1 : 0;
            int tab = key == PadButton.LB ? -1 : key == PadButton.RB ? 1 : 0;
            bool a = key == PadButton.A, b = key == PadButton.B;
            switch (Mode)
            {
                case EditMode.Move:
                    if (b)
                    {
                        Slots = beforeMove;
                        Index = beforeIndex;
                        Preset = beforePreset;
                    }
                    if (a || b) { Mode = EditMode.Widgets; return; }
                    int next = HubGrid.Swap(Slots, Index, key, false);
                    if (next != Index) Preset = HubPreset.Custom;
                    Index = next;
                    break;
                case EditMode.Confirm:
                    if (dx != 0 || dy != 0) Yes = (dx + dy) > 0;
                    if (b) Mode = returnMode;
                    if (a) Confirm();
                    break;
                case EditMode.Layouts:
                    if (b) { Tab(false); Leave(); break; }
                    if (tab != 0) { Tab(false); break; }
                    Highlighted = (HubPreset)Math.Max(0, Math.Min(4, (int)Highlighted + dy));
                    if (a)
                    {
                        custom = Personal;
                        Slots = Preview(Highlighted);
                        Preset = Highlighted;
                        footerOrigin = null;
                        Index = 0;
                        Tab(false);
                    }
                    break;
                case EditMode.Picker:
                    if (b) { Mode = replacing ? EditMode.Actions : EditMode.Widgets; break; }
                    if (tab != 0) { Category = (Category + tab + 6) % 6; PickIndex = 0; }
                    PickIndex = Math.Max(0, Math.Min(Choices.Length - 1, PickIndex + dy));
                    if (key == PadButton.Y || dx != 0) Resize((CoverSize)(((int)Size + (dx < 0 ? 2 : 1)) % 3));
                    if (!a || !Pick.HasValue || unavailable(Pick.Value) != null) break;
                    var slot = new HubSlot(Pick.Value, Size);
                    if (replacing) Slots[Index] = slot;
                    else { Index = Slots.Count; Slots.Add(slot); }
                    Preset = HubPreset.Custom;
                    Mode = EditMode.Widgets;
                    break;
                case EditMode.Actions:
                    if (b || dy < 0) { Mode = EditMode.Widgets; break; }
                    if (dy > 0)
                    {
                        footerOrigin = Index;
                        Index = Slots.Count + (ActionIndex < 2 ? 1 : 2);
                        Mode = EditMode.Widgets;
                        break;
                    }
                    ActionIndex = Math.Max(0, Math.Min(CanChooseDrive ? 4 : 3, ActionIndex + dx));
                    if (!a) break;
                    if (ActionIndex == 0) Move();
                    else if (ActionIndex == 1) Resize((CoverSize)(((int)Slots[Index].Size + 1) % 3));
                    else if (ActionIndex == 2) Picker(true);
                    else if (ActionIndex == 4)
                    {
                        var index = Drives.ToList().FindIndex(d => d.Id == Drive);
                        Drive = Drives.ElementAtOrDefault(index + 1)?.Id ?? "";
                    }
                    else if (Slots.Count > 1) Ask(HubPrompt.Remove);
                    break;
                case EditMode.Widgets:
                    if (Index > Slots.Count && (dy < 0 || b && footerOrigin.HasValue))
                    {
                        Index = footerOrigin ?? Slots.Count;
                        if (footerOrigin.HasValue) Mode = EditMode.Actions;
                        footerOrigin = null;
                        break;
                    }
                    if (b) { Leave(); break; }
                    if (tab != 0) { Tab(true); break; }
                    Index = Index > Slots.Count
                        ? Math.Max(Slots.Count + 1, Math.Min(Slots.Count + 2, Index + dx))
                        : Math.Max(0, Index + dy);
                    if (OnCard)
                    {
                        if (key == PadButton.X) Move();
                        else if (key == PadButton.Y) Resize((CoverSize)(((int)Slots[Index].Size + 1) % 3));
                        else if (a || dx > 0) { ActionIndex = 0; Mode = EditMode.Actions; }
                    }
                    else if (a && Index == Slots.Count) Picker(false);
                    else if (a && Index == Slots.Count + 1)
                    {
                        if (applied != HubPreset.Custom && Personal != original && custom != "") Ask(HubPrompt.Overwrite);
                        else Save();
                    }
                    else if (a) Ask(HubPrompt.Reset);
                    break;
            }
        }
    }
}
