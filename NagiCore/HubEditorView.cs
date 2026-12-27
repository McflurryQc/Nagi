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

        private enum RowState { Normal, Current, Focused }

        // Rows inside the side panel match Nagi's other panel rows (Settings, Quick menu): a flat surface on the panel's
        // glass, the row being edited lightly filled, and the focused row filled with the focus colour inside its ring.
        private static Border RowAt(Canvas parent, double x, double y, double width, double height, RowState state)
        {
            var row = Put(parent, new Border { Child = new Canvas(), BorderThickness = new Thickness(1) }, x, y, width, height);
            row.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadiusInner");
            row.SetResourceReference(Border.BorderBrushProperty, "NagiQuickEdgeBrush");
            row.SetResourceReference(Border.BackgroundProperty, state == RowState.Focused ? "NagiFocusBrush" : "NagiQuickSurfaceBrush");
            var content = (Canvas)row.Child;
            if (state == RowState.Current)
            {
                row.Background = null;
                var tint = Put(content, new Border { Opacity = .12, IsHitTestVisible = false }, -1, -1, width, height);
                tint.SetResourceReference(Border.BackgroundProperty, "NagiInkBrush");
                tint.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadiusInner");
            }
            else if (state == RowState.Focused)
            {
                var ring = Put(content, new Border { BorderThickness = new Thickness(3), IsHitTestVisible = false }, -5, -5, width + 8, height + 8);
                ring.SetResourceReference(Border.BorderBrushProperty, "NagiFocusBrush");
                ring.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadiusInner");
                Panel.SetZIndex(ring, 3);
            }
            return row;
        }

        private static string RowInk(RowState state) => state == RowState.Focused ? "NagiOnFocusBrush" : "NagiInkBrush";

        private void DrawEditor()
        {
            var mode = editor.Mode;
            bool moving = mode == EditMode.Move;
            bool picker = mode == EditMode.Picker;
            bool presets = mode == EditMode.Layouts;
            var back = new Button { Content = Words.Say(picker ? "NagiCoreTextHubEdit" : "NagiCoreTextHub") };
            back.SetResourceReference(FrameworkElement.StyleProperty, "NagiSectionBackButtonStyle");
            back.Click += (s, e) => { e.Handled = true; Press(PadButton.B); };
            Canvas.SetLeft(back, 96);
            Canvas.SetTop(back, 28);
            canvas.Children.Add(back);
            var title = Put(canvas, new TextBlock
            {
                Text = Words.Say(picker ? editor.Replacing ? "NagiCoreTextHubReplace" : "NagiCoreTextHubAdd" : "NagiCoreTextHubEdit"),
                TextTrimming = TextTrimming.CharacterEllipsis
            }, 96, 100, 1728, 80);
            title.SetResourceReference(FrameworkElement.StyleProperty, "NagiTitleText");
            var side = (Canvas)PanelAt(canvas, 96, 204, 552, 780).Child;
            Label(canvas, Words.Say(moving ? "NagiCoreTextHubMoveTitle" : "NagiCoreTextHubLive"), 684, 204, 1100, 24, true);
            if (picker)
            {
                DrawPicker(side);
                return;
            }
            var canTab = mode == EditMode.Widgets || presets;
            ButtonAt(side, Words.Say("NagiCoreTextHubWidgets"), 26, 24, 232, 56, !presets, canTab ? (Action)(() => { editor.Tab(false); Render(); }) : null, tab: true);
            ButtonAt(side, Words.Say("NagiCoreTextHubLayouts"), 274, 24, 246, 56, presets, canTab ? (Action)(() => { editor.Tab(true); Render(); }) : null, tab: true);
            if (presets)
            {
                DrawPresets(side);
                return;
            }

            Label(side, Words.Say("NagiCoreTextHubOn"), 30, 103, 395, 20, true);
            Label(side, editor.Slots.Count.ToString(Words.Culture), 468, 103, 60, 20);
            var rows = editor.Slots.Select(s => s.Id).ToArray();
            var focusedRow = mode == EditMode.Widgets && editor.OnCard ? editor.Index : -1;
            DrawList(side, rows, focusedRow, editor.ShowActions && focusedRow != editor.Selected ? editor.Selected : -1, false);
            var add = editor.Slots.Count;
            bool full = add == HubLayout.Catalog.Length;
            ButtonAt(side, full ? Words.Say("NagiCoreTextHubFull") : "+  " + Words.Say("NagiCoreTextHubAdd"), 26, 698, 494, 56,
                editor.Index == add, mode == EditMode.Widgets && !full ? (Action)(() => Choose(add)) : null, full ? 18 : 24);
            Board(editor.Slots, 668, 242, 1166, 559, editor.ShowActions ? editor.Selected : -1);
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
                ButtonAt(canvas, Words.Say("NagiCoreTextHubKeep"), 680, 888, 562, 56, !editor.Yes, () => Choose(0));
                ButtonAt(canvas, Words.Say(yes[(int)editor.Prompt]), 1260, 888, 562, 56, editor.Yes, () => Choose(1));
                return;
            }
            if (editor.ShowActions)
            {
                var actions = new List<string> { Words.Say("NagiCoreTextHubMove"), Words.Say("NagiCoreTextHubSize") + "  ‹ " + SizeName(editor.Slots[editor.Selected].Size) + " ›",
                    Words.Say("NagiCoreTextHubReplace"), Words.Say("NagiCoreTextRemove") };
                if (editor.CanChooseDrive)
                {
                    var chosen = editor.Drives.FirstOrDefault(d => d.Id == editor.Drive);
                    actions.Add(Words.Say("NagiCoreTextHubDrive", chosen?.Root ?? Words.Say("NagiCoreTextAutomatic")));
                }
                var step = 1160d / actions.Count;
                for (int i = 0; i < actions.Count; i++)
                {
                    int pos = i;
                    bool allowed = (i != 3 || add > 1) && (i != 2 || !full);
                    ButtonAt(canvas, actions[i], 680 + step * i, 820, step - 18, 56, mode == EditMode.Actions && editor.ActionIndex == i,
                        allowed ? (Action)(() =>
                        {
                            if (editor.Mode == EditMode.Widgets)
                            {
                                editor.Select(editor.Selected);
                                editor.Press(PadButton.A);
                            }
                            Choose(pos);
                        }) : null, 21);
                }
            }
            if (editor.Failed) Label(canvas, Words.Say("NagiCoreTextHubFailed"), 680, 882, 1144, 18, true);
            ButtonAt(canvas, Words.Say("NagiCoreTextDone"), 680, 912, 562, 56, editor.Index == add + 1,
                () => { editor.Tab(false); Choose(add + 1); });
            ButtonAt(canvas, Words.Say("NagiCoreTextHubReset"), 1260, 912, 562, 56, editor.Index == add + 2,
                () => { editor.Tab(false); Choose(add + 2); });
        }

        private void Choose(int index)
        {
            editor.Select(index);
            Press(PadButton.A);
        }

        private void DrawList(Canvas side, Widget[] rows, int focused, int current, bool picker)
        {
            const int pitch = 66;
            int visibleRows = picker ? 9 : 8;
            var height = visibleRows * pitch + 4;
            var area = new Canvas { Width = 512, Height = rows.Length * pitch + 4, VerticalAlignment = VerticalAlignment.Top };
            var scroll = Put(side, new ScrollViewer { Content = area, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }, 18, 146, 512, height);
            for (int i = 0; i < rows.Length; i++)
            {
                int pos = i;
                var id = rows[pos];
                var state = pos == focused ? RowState.Focused : pos == current ? RowState.Current : RowState.Normal;
                var ink = RowInk(state);
                var row = RowAt(area, 8, 8 + pos * pitch, 494, 54, state);
                var line = (Canvas)row.Child;
                var icon = Put(line, new Path { Stretch = Stretch.Uniform, StrokeThickness = 2 }, 20, 11, 29, 29);
                icon.SetResourceReference(Path.DataProperty, "NagiIcon" + Icons[(int)id]);
                icon.SetResourceReference(Shape.StrokeProperty, ink);
                Label(line, Name(id), 72, 11, 361, 20, true, ink);
                if (Unavailable(id) != null) Label(line, "!", 440, 11, 34, 22, true, ink);
                else if (!picker) Label(line, "⠿", 440, 11, 34, 22, false, ink);
                if (editor.Mode == EditMode.Widgets || picker) Click(row, Name(id), () =>
                {
                    editor.Select(pos);
                    if (picker) LoadPreview();
                    Render();
                });
            }
            // With focus on Add widget below the list, the list stays scrolled to its end.
            var anchor = focused >= 0 ? focused : current >= 0 ? current : picker ? -1 : editor.Index;
            var end = Math.Min(anchor + 1, rows.Length);
            scroll.ScrollToVerticalOffset(Math.Max(0, end - visibleRows) * pitch);
        }

        private void DrawPresets(Canvas side)
        {
            Label(side, Words.Say("NagiCoreTextHubPresets"), 30, 103, 482, 20, true);
            for (int i = 0; i < PresetNames.Length; i++)
            {
                var preset = (HubPreset)i;
                var list = editor.Preview(preset);
                var state = preset == editor.Highlighted ? RowState.Focused : RowState.Normal;
                var ink = RowInk(state);
                var box = RowAt(side, 24, 146 + i * 124, 500, 112, state);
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
                Label(line, title, 196, 20, 248, 23, true, ink);
                Label(line, Words.Count(list.Count, "NagiCoreTextHubOne", "NagiCoreTextHubMany"), 196, 61, 245, 21, false, ink);
                if (editor.Applied == preset) Label(line, "✓", 445, 33, 43, 30, true, ink);
                Click(box, title, () => { editor.Select((int)preset); LoadPreview(); Render(); });
            }
            var target = (int)editor.Highlighted;
            Board(editor.Preview(editor.Highlighted), 668, 242, 1166, 559, -1);
            MessageStrip(Words.Say(PresetNames[target]), Words.Say(PresetInfo[target]), Words.Say("NagiCoreTextHubApply"), () => Press(PadButton.A));
        }

        private void MessageStrip(string title, string detail, string action, Action run, bool cancel = false)
        {
            var panel = (Canvas)PanelAt(canvas, 680, 812, 1144, 155).Child;
            var w = cancel ? 605 : 785;
            Label(panel, title, 30, 20, w, 30, true);
            Label(panel, detail, 30, 67, w, 22, false, "NagiInkBrush", 2);
            ButtonAt(panel, action, w + 38, 48, 294, 56, true, run, 23);
            if (cancel) ButtonAt(panel, Words.Say("NagiCoreTextCancel"), 955, 48, 164, 56, false, () => Press(PadButton.B));
        }

        private void DrawPicker(Canvas side)
        {
            ButtonAt(side, "‹", 26, 24, 60, 56, false, () => Press(PadButton.LB));
            ButtonAt(side, Words.Say(Categories[editor.Category]), 96, 24, 354, 56, false, () => Press(PadButton.RB), 22);
            ButtonAt(side, "›", 460, 24, 60, 56, false, () => Press(PadButton.RB));
            Label(side, Words.Say("NagiCoreTextHubAvailable"), 28, 103, 495, 20, true);
            DrawList(side, editor.Choices, editor.PickIndex, -1, true);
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
            Card(canvas, new HubSlot(id, size), new Rect(1252 - width / 2, 450 - h / 2, width, h), false, false, null);
            for (int i = 0; i < 3; i++)
            {
                var option = (CoverSize)i;
                ButtonAt(canvas, SizeName(option), 835 + i * 284, 680, 268, 56, size == option,
                    () => { editor.Resize(option); Render(); });
            }
            var missing = Unavailable(id);
            MessageStrip(Name(id), missing ?? Words.Say(Descriptions[(int)id]), Words.Say(editor.Replacing ? "NagiCoreTextHubReplace" : "NagiCoreTextHubAddTo"),
                missing == null ? (Action)(() => Press(PadButton.A)) : null);
        }
    }
}
