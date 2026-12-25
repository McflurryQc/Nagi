using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed partial class CollectionManager
    {
        private const int PendingStart = 5;
        private const int PendingRows = 3;
        private const int ConfirmRow = PendingStart + PendingRows;
        private CollectionPicker picker;
        private readonly List<Button> pickerSide = new List<Button>();
        private readonly List<Button> pickerCovers = new List<Button>();
        private TextBlock pickerCount, pickerPending, pickerName, pickerDetail, pickerState;
        private Button pickerClear;
        private int pickerRow, pendingTop, pickerRevision;
        private bool pickerInGrid;

        private void OpenPicker()
        {
            picker = new CollectionPicker(api.Database.Games, Data.Members(listId),
                api.Database.Sources.ToDictionary(s => s.Id, s => s.Name),
                api.Database.Platforms.ToDictionary(p => p.Id, p => p.Name));
            api.Database.Games.ItemUpdated += PickerChanged;
            api.Database.Games.ItemCollectionChanged += PickerChanged;
            pickerRow = pendingTop = 0;
            pickerInGrid = picker.Results.Count != 0;
            BuildPickerSide();
            BuildPickerGrid();
            RenderPicker();
        }

        private void LeavePicker()
        {
            left.PreviewMouseWheel -= PickerWheel;
            api.Database.Games.ItemUpdated -= PickerChanged;
            api.Database.Games.ItemCollectionChanged -= PickerChanged;
            Interlocked.Increment(ref pickerRevision);
            picker = null;
            pickerSide.Clear();
            pickerCovers.Clear();
            pickerCount = pickerPending = pickerName = pickerDetail = pickerState = null;
            pickerClear = null;
        }

        private void PickerChanged(object sender, EventArgs args)
        {
            var revision = Interlocked.Increment(ref pickerRevision);
            left.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (revision != pickerRevision || picker == null || profiles.SignedIn != owner) return;
                picker.Refresh(api.Database.Games);
                foreach (var button in pickerSide.Concat(pickerCovers)) button.Tag = null;
                RenderPicker();
            }), DispatcherPriority.Background);
        }

        private static void PickerRow(Grid parent, FrameworkElement content, GridLength height)
        {
            Grid.SetRow(content, parent.RowDefinitions.Count);
            parent.RowDefinitions.Add(new RowDefinition { Height = height });
            parent.Children.Add(content);
        }

        private void BuildPickerSide()
        {
            PickerRow(left, Label(ListName, 21), GridLength.Auto);
            var title = Label(Words.Say("NagiCoreTextAddCollectionGames"), 36);
            title.Margin = new Thickness(0, 4, 0, 18);
            PickerRow(left, title, GridLength.Auto);
            for (var i = 0; i <= ConfirmRow; i++)
            {
                if (i == PendingStart)
                {
                    pickerPending = Label("", 23);
                    pickerPending.Margin = new Thickness(6, 14, 0, 4);
                    PickerRow(left, pickerPending, GridLength.Auto);
                }
                if (i == ConfirmRow) PickerRow(left, new Border(), new GridLength(1, GridUnitType.Star));

                int at = i;
                var button = ActionButton("", () =>
                {
                    pickerRow = at;
                    pickerInGrid = false;
                    PickerSideAction();
                });
                button.Margin = new Thickness(4, 5, 4, 5);
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.GotKeyboardFocus += (s, e) =>
                {
                    pickerInGrid = false;
                    pickerRow = at;
                    PickerHints();
                };
                PickerRow(left, button, new GridLength(at == ConfirmRow ? 76 : 66));
                pickerSide.Add(button);
            }
            left.PreviewMouseWheel += PickerWheel;
        }

        private void BuildPickerGrid()
        {
            var header = new DockPanel();
            var back = ActionButton(Words.Say("NagiCoreTextBack"), FinishPicker);
            DockPanel.SetDock(back, Dock.Right);
            header.Children.Add(back);
            header.Children.Add(Label(Words.Say("NagiCoreTextLibrary"), 38));
            pickerCount = Label("", 23);
            pickerCount.Margin = new Thickness(22, 0, 0, 0);
            header.Children.Add(pickerCount);
            PickerRow(right, header, new GridLength(68));

            var grid = new UniformGrid { Columns = CollectionPicker.Columns, Rows = 2 };
            var viewport = new Grid { Margin = new Thickness(0, 12, 0, 12) };
            viewport.Children.Add(grid);
            viewport.PreviewMouseWheel += PickerWheel;
            for (var i = 0; i < CollectionPicker.PageSize; i++)
            {
                int slot = i;
                var button = ActionButton("", () =>
                {
                    pickerInGrid = true;
                    picker.Select(picker.First + slot);
                    TogglePicker();
                });
                button.SetResourceReference(FrameworkElement.StyleProperty, "NagiCollectionCoverButton");
                button.Width = button.Height = 290;
                button.Margin = new Thickness(8);
                button.Padding = new Thickness(0);
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.VerticalContentAlignment = VerticalAlignment.Stretch;
                button.GotKeyboardFocus += (s, e) =>
                {
                    if (picker == null || slot >= picker.VisibleCount) return;
                    pickerInGrid = true;
                    picker.Select(picker.First + slot);
                    RenderPickerDetails();
                    PickerHints();
                };
                grid.Children.Add(button);
                pickerCovers.Add(button);
            }
            pickerClear = ActionButton(Words.Say("NagiCoreTextPickerClear"), () =>
            {
                picker.Clear();
                pickerInGrid = picker.Current != null;
                RenderPicker();
            });
            pickerClear.HorizontalAlignment = HorizontalAlignment.Center;
            pickerClear.VerticalAlignment = VerticalAlignment.Center;
            viewport.Children.Add(pickerClear);
            PickerRow(right, viewport, new GridLength(1, GridUnitType.Star));

            var description = new DockPanel { Margin = new Thickness(22, 0, 22, 0) };
            pickerState = Label("", 21);
            DockPanel.SetDock(pickerState, Dock.Right);
            description.Children.Add(pickerState);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            pickerName = Label("", 26);
            pickerDetail = Label("", 20);
            info.Children.Add(pickerName);
            info.Children.Add(pickerDetail);
            description.Children.Add(info);
            var card = new Border { Child = description, CornerRadius = new CornerRadius(14) };
            card.SetResourceReference(Border.BackgroundProperty, "NagiQuickSurfaceBrush");
            PickerRow(right, card, new GridLength(100));
        }

        private void PickerWheel(object sender, MouseWheelEventArgs e)
        {
            if (picker == null || e.Delta == 0) return;
            var by = e.Delta > 0 ? -1 : 1;
            if (sender == left)
            {
                pendingTop = Math.Max(0, Math.Min(picker.Pending.Count - PendingRows, pendingTop + by));
                RenderPickerSide();
            }
            else if (picker.Current != null)
            {
                pickerInGrid = true;
                picker.Select(picker.Index + by * CollectionPicker.Columns);
                RenderPickerGrid();
                FocusPicker();
            }
            e.Handled = true;
        }

        private string PickerConfirmText => Words.Count(picker.Pending.Count, "NagiCoreTextPickerAddGame", "NagiCoreTextPickerAddGames");

        private void RenderPickerSide()
        {
            var all = Words.Say("NagiCoreTextAll");
            var search = string.IsNullOrWhiteSpace(picker.Query) ? Words.Say("NagiCoreTextPickerSearch") : picker.Query;
            pickerSide[0].Content = Label(search);
            AutomationProperties.SetName(pickerSide[0], search);
            void Choice(int at, string label, string value)
            {
                var panel = new DockPanel();
                var current = Label(value + "  ›", 20);
                current.MaxWidth = 190;
                DockPanel.SetDock(current, Dock.Right);
                panel.Children.Add(current);
                panel.Children.Add(Label(label, 21));
                pickerSide[at].Content = panel;
                AutomationProperties.SetName(pickerSide[at], label + " " + value);
            }
            Choice(1, Words.Say("NagiCoreTextPickerSource"), picker.Source ?? all);
            Choice(2, Words.Say("NagiCoreTextPickerPlatform"), picker.Platform ?? all);
            var sort = new[] { Words.Say("NagiCoreTextNameAZ"), Words.Say("NagiCoreTextNameZA"),
                Words.Say("NagiCoreTextRecentlyAdded"), Words.Say("NagiCoreTextLastPlayed") };
            Choice(3, Words.Say("NagiCoreTextSortBy"), sort[(int)picker.Sort]);
            Choice(4, Words.Say("NagiCoreTextPickerInstalledOnly"), picker.Installed ? Words.Say("NagiCoreTextOn") : Words.Say("NagiCoreTextOff"));

            pickerPending.Text = Words.Say("NagiCoreTextPickerSelection", picker.Pending.Count);
            for (int row = PendingStart; row < ConfirmRow; row++)
            {
                var pending = pickerSide[row];
                int at = pendingTop + row - PendingStart;
                pending.Visibility = at < picker.Pending.Count ? Visibility.Visible : Visibility.Hidden;
                if (at >= picker.Pending.Count) continue;
                var id = picker.Pending[at];
                if (Equals(pending.Tag, id)) continue;
                pending.Tag = id;
                if (pending.Content is DockPanel previous)
                    foreach (var old in previous.Children.OfType<Image>()) old.Tag = null;
                var game = picker.Find(id);
                var panel = new DockPanel();
                var remove = Label("×");
                DockPanel.SetDock(remove, Dock.Right);
                panel.Children.Add(remove);
                if (game != null)
                {
                    var thumb = new Image { Width = 40, Height = 40, Stretch = Stretch.UniformToFill, Margin = new Thickness(0, 0, 12, 0) };
                    panel.Children.Add(thumb);
                    LoadArt(thumb, game, 80);
                }
                var title = game?.Name ?? Words.Say("NagiCoreTextPickerUnavailable");
                panel.Children.Add(Label(title, 20));
                pending.Content = panel;
                AutomationProperties.SetName(pending, Words.Say("NagiCoreTextRemove") + " " + title);
            }
            pickerSide[ConfirmRow].Content = Label(PickerConfirmText);
            pickerSide[ConfirmRow].HorizontalContentAlignment = HorizontalAlignment.Center;
            AutomationProperties.SetName(pickerSide[ConfirmRow], PickerConfirmText);
            pickerSide[ConfirmRow].IsEnabled = picker.Pending.Count > 0;
        }

        private void RenderPickerGrid()
        {
            pickerCount.Text = Words.Count(picker.Results.Count, "NagiCoreText0Game", "NagiCoreText0Games");
            pickerClear.Visibility = picker.Current == null ? Visibility.Visible : Visibility.Collapsed;
            for (int slot = 0; slot < pickerCovers.Count; slot++)
            {
                var button = pickerCovers[slot];
                button.Visibility = slot >= picker.VisibleCount ? Visibility.Hidden : Visibility.Visible;
                if (slot >= picker.VisibleCount) continue;
                var game = picker.Results[picker.First + slot];
                if (Equals(button.Tag, game.Id) && button.Content is Grid current)
                {
                    if (!picker.Contains(game.Id))
                        current.Children[1].Visibility = picker.Selected(game.Id) ? Visibility.Visible : Visibility.Collapsed;
                    continue;
                }
                button.Tag = game.Id;
                if (button.Content is Grid previous && previous.Children[0] is Grid oldFace)
                    foreach (var old in oldFace.Children.OfType<Image>()) old.Tag = null;
                var tile = CoverTile(290);
                var face = new Grid();
                tile.Children.Add(face);
                tile.SetResourceReference(Panel.BackgroundProperty, "NagiQuickSurfaceBrush");
                var fallback = Label(game.Name);
                fallback.Margin = new Thickness(14);
                fallback.TextWrapping = TextWrapping.Wrap;
                fallback.TextAlignment = TextAlignment.Center;
                face.Children.Add(fallback);
                var cover = new Image { Stretch = Stretch.UniformToFill };
                LoadArt(cover, game);
                face.Children.Add(cover);
                if (picker.Contains(game.Id))
                {
                    face.Opacity = 0.55;
                    var band = new Border
                    {
                        VerticalAlignment = VerticalAlignment.Bottom,
                        Padding = new Thickness(12, 9, 12, 9),
                        Child = Label(Words.Say("NagiCoreTextPickerInCollection"), 20)
                    };
                    band.SetResourceReference(Border.BackgroundProperty, "NagiSurfaceBrush");
                    tile.Children.Add(band);
                }
                else
                {
                    var mark = Label("✓", 30);
                    mark.HorizontalAlignment = HorizontalAlignment.Center;
                    mark.SetResourceReference(TextBlock.ForegroundProperty, "NagiOnFocusBrush");
                    var badge = new Border
                    {
                        Visibility = picker.Selected(game.Id) ? Visibility.Visible : Visibility.Collapsed,
                        Child = mark, Width = 44, Height = 44, CornerRadius = new CornerRadius(22),
                        Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top
                    };
                    badge.SetResourceReference(Border.BackgroundProperty, "NagiFocusBrush");
                    tile.Children.Add(badge);
                }
                button.Content = tile;
                AutomationProperties.SetName(button, game.Name ?? "");
            }
            RenderPickerDetails();
        }

        private void RenderPickerDetails()
        {
            var game = picker.Current;
            pickerName.Text = game?.Name ?? Words.Say("NagiCoreTextNoGamesFound");
            pickerDetail.Text = game == null ? "" : string.Join(" · ", new[] { picker.SourceName(game),
                game.IsInstalled ? Words.Say("NagiCoreTextLibraryFilterInstalled") : Words.Say("NagiCoreTextNotInstalled") }
                .Where(s => !string.IsNullOrEmpty(s)));
            pickerState.Text = game == null ? "" : picker.Contains(game.Id) ? Words.Say("NagiCoreTextPickerInCollection") :
                picker.Selected(game.Id) ? Words.Say("NagiCoreTextSelected") : "";
        }

        private void RenderPicker()
        {
            RenderPickerSide();
            RenderPickerGrid();
            FocusPicker();
        }

        private void FocusPicker()
        {
            var target = !pickerInGrid ? pickerSide[pickerRow] :
                picker.Current == null ? pickerClear : pickerCovers[picker.Index - picker.First];
            if (target.IsKeyboardFocused || target == pickerClear) PickerHints();
            Focus(target);
        }

        private void PickerHints()
        {
            var items = new List<Hint>();
            if (!pickerInGrid)
                items.Add(Key(PadButton.A, pickerRow == ConfirmRow ? "NagiCoreTextAdd" :
                    pickerRow >= PendingStart ? "NagiCoreTextRemove" : pickerRow == 0 ? "NagiCoreTextSearch" : "NagiCoreTextChange"));
            else if (picker.Current == null) items.Add(Key(PadButton.A, "NagiCoreTextPickerClear"));
            else if (!picker.Contains(picker.Current.Id))
                items.Add(Key(PadButton.A, picker.Selected(picker.Current.Id) ? "NagiCoreTextPickerDeselect" : "NagiCoreTextSelect"));
            items.Add(Key(PadButton.X, "NagiCoreTextSearch"));
            if (picker.Pending.Count > 0) items.Add(Key(PadButton.Y, PickerConfirmText));
            items.Add(Key(PadButton.B, "NagiCoreTextBack"));
            ShowHints(items.ToArray());
        }

        private void TogglePicker()
        {
            if (picker.Current == null || picker.Contains(picker.Current.Id)) return;
            picker.Toggle(picker.Current.Id);
            pendingTop = Math.Max(0, picker.Pending.Count - PendingRows);
            RenderPicker();
        }

        private void SearchPicker()
        {
            var title = Words.Say("NagiCoreTextPickerSearch");
            var text = ReadText(title, picker.Query ?? "");
            if (picker == null || text == null) return;
            picker.Query = text.Trim();
            picker.Apply();
            pickerInGrid = true;
            RenderPicker();
        }

        private void ConfirmPicker()
        {
            if (picker.Pending.Count == 0 || profiles.SignedIn != owner || Data.Members(listId) == null) return;
            var ids = picker.Available(Data.Members(listId), id => api.Database.Games.Get(id));
            var skipped = ids.Count < picker.Pending.Count;
            if (ids.Count > 0 && !Save(d => PersonalGames.Append(d.Members(listId), ids))) return;
            if (skipped)
            {
                dialog = true;
                try { api.Dialogs.ShowMessage(Words.Say("NagiCoreTextPickerSkipped"), Words.Say("NagiCoreTextAddCollectionGames")); }
                finally { input.Forget(); dialog = false; }
            }
            FinishPicker();
        }

        private void PickerSideAction()
        {
            string Next(string[] options, string current)
            {
                int next = Array.IndexOf(options, current) + 1;
                return next >= options.Length ? null : options[next];
            }
            switch (pickerRow)
            {
                case 0: SearchPicker(); return;
                case 1: picker.Source = Next(picker.Sources, picker.Source); break;
                case 2: picker.Platform = Next(picker.Platforms, picker.Platform); break;
                case 3: picker.Sort = (CollectionPicker.Order)(((int)picker.Sort + 1) % 4); break;
                case 4: picker.Installed = !picker.Installed; break;
                case ConfirmRow: ConfirmPicker(); return;
                default:
                    picker.Toggle(picker.Pending[pendingTop + pickerRow - PendingStart]);
                    pendingTop = Math.Min(pendingTop, Math.Max(0, picker.Pending.Count - PendingRows));
                    pickerRow = Math.Min(pickerRow, PendingStart + picker.Pending.Count - pendingTop - 1);
                    RenderPicker();
                    return;
            }
            picker.Apply();
            RenderPicker();
        }

        private void MovePickerSide(int by)
        {
            int end = PendingStart + Math.Min(PendingRows, picker.Pending.Count) - 1;
            if (pickerRow == PendingStart && by < 0 && pendingTop > 0)
            {
                pendingTop--;
                RenderPickerSide();
            }
            else if (pickerRow == end && by > 0 && pendingTop + PendingRows < picker.Pending.Count)
            {
                pendingTop++;
                RenderPickerSide();
            }
            else if (pickerRow == ConfirmRow && by < 0) pickerRow = end;
            else if (pickerRow == end && by > 0 && picker.Pending.Count != 0) pickerRow = ConfirmRow;
            else if (pickerRow + by >= 0 && pickerRow + by <= end) pickerRow += by;
            FocusPicker();
        }

        private bool HandlePicker(NagiInput input)
        {
            switch (input.Button)
            {
                case PadButton.B: FinishPicker(); return true;
                case PadButton.X: SearchPicker(); return true;
                case PadButton.Y: ConfirmPicker(); return true;
                case PadButton.A:
                    if (!pickerInGrid) PickerSideAction();
                    else if (picker.Current == null)
                    {
                        picker.Clear();
                        pickerInGrid = picker.Current != null;
                        RenderPicker();
                    }
                    else TogglePicker();
                    return true;
            }

            if (!pickerInGrid)
            {
                if (input.Button == PadButton.Right)
                {
                    pickerInGrid = true;
                    FocusPicker();
                }
                else if (input.Button == PadButton.Up) MovePickerSide(-1);
                else if (input.Button == PadButton.Down) MovePickerSide(1);
                return true;
            }

            int next = picker.Index;
            switch (input.Button)
            {
                case PadButton.Left:
                    if (next % CollectionPicker.Columns == 0)
                    {
                        pickerInGrid = false;
                        pickerRow = 0;
                        FocusPicker();
                        return true;
                    }
                    next--;
                    break;
                case PadButton.Right:
                    if (next % CollectionPicker.Columns != CollectionPicker.Columns - 1) next++;
                    break;
                case PadButton.Up:
                    if (next >= CollectionPicker.Columns) next -= CollectionPicker.Columns;
                    break;
                case PadButton.Down:
                    if ((next / CollectionPicker.Columns + 1) * CollectionPicker.Columns < picker.Results.Count)
                        next += CollectionPicker.Columns;
                    break;
                default: return true;
            }
            var first = picker.First;
            picker.Select(next);
            if (first != picker.First) RenderPickerGrid();
            FocusPicker();
            return true;
        }
    }
}
