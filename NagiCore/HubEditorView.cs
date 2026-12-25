using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Nagi.Core
{
    internal sealed partial class HubScreen
    {
        private static readonly string[] PresetNames = { "NagiCoreTextHubBalanced", "NagiCoreTextHubMinimal", "NagiCoreTextHubSocial", "NagiCoreTextHubCompletionist", "NagiCoreTextHubCustom" };
        private static readonly string[] PresetInfo = { "NagiCoreTextHubBalanceHelp", "NagiCoreTextHubMinimalHelp", "NagiCoreTextHubSocialHelp", "NagiCoreTextHubCompleteHelp", "NagiCoreTextHubCustomHelp" };
        private static readonly string[] Categories = { "NagiCoreTextHubAll", "NagiCoreTextHubDiscovery", "NagiCoreTextHubSocial", "NagiCoreTextHubProgress", "NagiCoreTextStore", "NagiCoreTextHubSystem" };
        private static readonly string[] Questions = { "NagiCoreTextHubConfirmRemove", "NagiCoreTextHubConfirmReset", "NagiCoreTextHubConfirmDiscard", "NagiCoreTextHubConfirmOverwrite" };

        private string lastList;
        private int lastRow = -1;

        private void HighlightRow(Border row, string list, int index, int selected)
        {
            var wasSelected = lastList == list && lastRow == index;
            var focused = index == selected;
            if (!wasSelected && !focused) return;
            Highlight(row, wasSelected, false, row: true);
            if (wasSelected != focused) Highlight(row, focused, true, row: true);
            if (focused)
            {
                var tint = Put((Canvas)row.Child, new Border { Opacity = .16, IsHitTestVisible = false },
                    1, 1, row.Width - 4, row.Height - 4);
                tint.SetResourceReference(Border.BackgroundProperty, "NagiFocusBrush");
                tint.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
            }
        }

        private void DrawEditor()
        {
            var mode = editor.Mode;
            bool moving = mode == EditMode.Move;
            bool picker = mode == EditMode.Picker;
            bool presets = mode == EditMode.Layouts;
            var panel = PanelAt(canvas, 68, 44, 552, 966);
            var side = (Canvas)panel.Child;
            Label(side, Words.Say("NagiCoreTextHubProfile", profile()), 28, 22, 490, 23, true, "NagiAccentBrush");
            Label(side, Words.Say(picker ? editor.Replacing ? "NagiCoreTextHubReplace" : "NagiCoreTextHubAdd" : "NagiCoreTextHubEdit"), 28, 60, 503, 40, true);
            Label(canvas, Words.Say(moving ? "NagiCoreTextHubMoveTitle" : "NagiCoreTextHubLive"), 670, 60, 1000, 42, true);
            if (!moving && mode != EditMode.Confirm)
                ButtonAt(canvas, Words.Say("NagiCoreTextBack"), 1610, 56, 230, 62, false, () => Press(PadButton.B));
            if (picker)
            {
                DrawPicker(side);
                return;
            }
            var canTab = mode == EditMode.Widgets || presets;
            ButtonAt(side, Words.Say("NagiCoreTextHubWidgets"), 26, 140, 232, 63, !presets, canTab ? (Action)(() => { editor.Tab(false); Render(); }) : null);
            ButtonAt(side, Words.Say("NagiCoreTextHubLayouts"), 266, 140, 252, 63, presets, canTab ? (Action)(() => { editor.Tab(true); Render(); }) : null);
            if (presets)
            {
                DrawPresets(side);
                return;
            }

            Label(side, Words.Say("NagiCoreTextHubOn"), 30, 226, 395, 25, true);
            Label(side, editor.Slots.Count.ToString(Words.Culture), 468, 226, 60);
            var rows = editor.Slots.Select(s => s.Id).ToArray();
            DrawList(side, rows, editor.Index, false);
            var add = editor.Slots.Count;
            bool full = add == HubLayout.Catalog.Length;
            ButtonAt(side, full ? Words.Say("NagiCoreTextHubFull") : "+  " + Words.Say("NagiCoreTextHubAdd"), 26, 864, 494, 73,
                editor.Index == add, mode == EditMode.Widgets && !full ? (Action)(() => Choose(add)) : null, full ? 18 : 24);
            Board(editor.Slots, 652, 150, 1200, 650, editor.OnCard ? editor.Index : -1);
            if (moving)
            {
                var prompt = Words.Say("NagiCoreTextHubMoving", Name(editor.Slots[editor.Selected].Id));
                MessageStrip(prompt, Words.Say("NagiCoreTextHubMoveHelp"), Words.Say("NagiCoreTextHubPlace"), () => Press(PadButton.A), true);
                return;
            }
            if (mode == EditMode.Confirm)
            {
                var prompt = Words.Say(Questions[(int)editor.Prompt], Name(editor.Slots[editor.Selected].Id));
                Label(canvas, prompt, 674, 803, 1170, 29, true);
                var yes = new[] { "NagiCoreTextRemove", "NagiCoreTextReset", "NagiCoreTextHubDiscard", "NagiCoreTextHubReplace" };
                ButtonAt(canvas, Words.Say("NagiCoreTextHubKeep"), 674, 881, 550, 74, !editor.Yes, () => Choose(0));
                ButtonAt(canvas, Words.Say(yes[(int)editor.Prompt]), 1244, 881, 580, 74, editor.Yes, () => Choose(1));
                return;
            }
            if (editor.OnCard)
            {
                var actions = new[] { Words.Say("NagiCoreTextHubMove"), Words.Say("NagiCoreTextHubSize") + "  ‹ " + SizeName(editor.Slots[editor.Index].Size) + " ›",
                    Words.Say("NagiCoreTextHubReplace"), Words.Say("NagiCoreTextRemove") };
                for (int i = 0; i < actions.Length; i++)
                {
                    int pos = i;
                    bool allowed = (i != 3 || add > 1) && (i != 2 || !full);
                    ButtonAt(canvas, actions[i], 664 + 298 * i, 808, 282, 74, mode == EditMode.Actions && editor.ActionIndex == i,
                        allowed ? (Action)(() =>
                        {
                            if (editor.Mode == EditMode.Widgets) editor.Press(PadButton.A);
                            Choose(pos);
                        }) : null, 21);
                }
            }
            if (editor.Failed) Label(canvas, Words.Say("NagiCoreTextHubFailed"), 670, 809, 1170, 24, true);
            ButtonAt(canvas, Words.Say("NagiCoreTextDone"), 905, 912, 252, 68, editor.Index == add + 1,
                () => { editor.Tab(false); Choose(add + 1); });
            ButtonAt(canvas, Words.Say("NagiCoreTextHubReset"), 1185, 912, 426, 68, editor.Index == add + 2,
                () => { editor.Tab(false); Choose(add + 2); });
        }

        private void Choose(int index)
        {
            editor.Select(index);
            Press(PadButton.A);
        }

        private void DrawList(Canvas side, Widget[] rows, int selected, bool picker)
        {
            var height = picker ? 645 : 565;
            var list = picker ? "Picker" + editor.Category : "Widgets";
            var area = new Canvas { Width = 500, Height = rows.Length * 70 + 6, VerticalAlignment = VerticalAlignment.Top };
            var scroll = Put(side, new ScrollViewer { Content = area, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }, 24, 276, 500, height);
            for (int i = 0; i < rows.Length; i++)
            {
                int pos = i;
                var id = rows[pos];
                var row = PanelAt(area, 2, 2 + pos * 70, 494, 62);
                HighlightRow(row, list, pos, selected);
                var line = (Canvas)row.Child;
                var icon = Put(line, new Path { Stretch = Stretch.Uniform, StrokeThickness = 2 }, 20, 14, 29, 29);
                icon.SetResourceReference(Path.DataProperty, "NagiIcon" + Icons[(int)id]);
                icon.SetResourceReference(Shape.StrokeProperty, "NagiInkBrush");
                Label(line, Name(id), 72, 11, 361, 23, true);
                if (Unavailable(id) != null) Label(line, "!", 440, 11, 34, 22, true);
                else if (!picker) Label(line, "⠿", 440, 11, 34, 22);
                if (editor.Mode == EditMode.Widgets || picker) Click(row, Name(id), () =>
                {
                    editor.Select(pos);
                    if (picker) LoadPreview();
                    Render();
                });
            }
            lastList = list;
            lastRow = selected;
            scroll.ScrollToVerticalOffset(Math.Max(0, (selected + 1) * 70 + 6 - height));
        }

        private void DrawPresets(Canvas side)
        {
            Label(side, Words.Say("NagiCoreTextHubPresets"), 30, 224, 482, 26, true);
            for (int i = 0; i < PresetNames.Length; i++)
            {
                var preset = (HubPreset)i;
                var list = editor.Preview(preset);
                var box = PanelAt(side, 24, 274 + i * 132, 500, 120);
                HighlightRow(box, "Layouts", i, (int)editor.Highlighted);
                var line = (Canvas)box.Child;
                var tiny = HubGrid.Pack(list, 163, 55);
                var scale = 80 / tiny.Last().Bottom;
                foreach (var cell in tiny)
                {
                    var chip = Put(line, new Border { CornerRadius = new CornerRadius(4), Opacity = .8 },
                        cell.X + 17, cell.Y * scale + 16, cell.Width, cell.Height * scale);
                    chip.SetResourceReference(Border.BackgroundProperty, "NagiAccentBrush");
                }
                var title = Words.Say(PresetNames[i]);
                Label(line, title, 196, 20, 248, 23, true);
                Label(line, Words.Count(list.Count, "NagiCoreTextHubOne", "NagiCoreTextHubMany"), 196, 61, 245, 21);
                if (editor.Applied == preset) Label(line, "✓", 445, 33, 43, 30, true);
                Click(box, title, () => { editor.Select((int)preset); LoadPreview(); Render(); });
            }
            lastList = "Layouts";
            var target = lastRow = (int)editor.Highlighted;
            Board(editor.Preview(editor.Highlighted), 656, 151, 1192, 640, -1);
            MessageStrip(Words.Say(PresetNames[target]), Words.Say(PresetInfo[target]), Words.Say("NagiCoreTextHubApply"), () => Press(PadButton.A));
        }

        private void MessageStrip(string title, string detail, string action, Action run, bool cancel = false)
        {
            var panel = (Canvas)PanelAt(canvas, 664, 812, 1180, 155).Child;
            var w = cancel ? 605 : 785;
            Label(panel, title, 30, 20, w, 30, true);
            Label(panel, detail, 30, 67, w, 22, false, "NagiInkBrush", 2);
            ButtonAt(panel, action, w + 45, 42, 312, 70, true, run, 23);
            if (cancel) ButtonAt(panel, Words.Say("NagiCoreTextCancel"), 973, 42, 180, 70, false, () => Press(PadButton.B));
        }

        private void DrawPicker(Canvas side)
        {
            ButtonAt(side, "‹", 26, 140, 60, 62, false, () => Press(PadButton.LB));
            ButtonAt(side, Words.Say(Categories[editor.Category]), 90, 140, 366, 62, false, () => Press(PadButton.RB), 22);
            ButtonAt(side, "›", 460, 140, 60, 62, false, () => Press(PadButton.RB));
            Label(side, Words.Say("NagiCoreTextHubAvailable"), 28, 222, 495, 24, true);
            DrawList(side, editor.Choices, editor.PickIndex, true);
            if (!editor.Pick.HasValue)
            {
                Label(canvas, Words.Say("NagiCoreTextHubNone"), 705, 425, 1100, 30);
                ButtonAt(canvas, Words.Say("NagiCoreTextBack"), 1060, 722, 320, 72, true, () => Press(PadButton.B));
                return;
            }
            var id = editor.Pick.Value;
            var size = editor.Size;
            var width = size == CoverSize.Large ? 1120 : size == CoverSize.Medium ? 810 : 560;
            var h = size == CoverSize.Large ? 365 : size == CoverSize.Medium ? 290 : 198;
            Card(canvas, new HubSlot(id, size), new Rect(1252 - width / 2, 415 - h / 2, width, h), false, false, null);
            for (int i = 0; i < 3; i++)
            {
                var option = (CoverSize)i;
                ButtonAt(canvas, SizeName(option), 835 + i * 284, 680, 268, 68, size == option,
                    () => { editor.Resize(option); Render(); });
            }
            var missing = Unavailable(id);
            MessageStrip(Name(id), missing ?? Words.Say(Descriptions[(int)id]), Words.Say(editor.Replacing ? "NagiCoreTextHubReplace" : "NagiCoreTextHubAddTo"),
                missing == null ? (Action)(() => Press(PadButton.A)) : null);
        }
    }
}
