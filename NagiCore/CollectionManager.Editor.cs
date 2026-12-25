using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Nagi.Core
{
    internal sealed partial class CollectionManager
    {
        private readonly List<Button> editButtons = new List<Button>();
        private GameCollection draft;
        private TextBlock problem;
        private int editIndex;

        private void EditCollection(bool create, bool chooseIcon = false)
        {
            draft = create ? new GameCollection { Name = "" } : CurrentList.Copy();
            editIndex = chooseIcon ? draft.Icon + 1 : 0;
            ClearPanels();
            Rows(left, 34, 72, 76, 86, 70, 322, 0, 94, 88);
            Put(left, 0, Label(owner.Name));
            Put(left, 1, Label(Words.Say(create ? "NagiCoreTextCreateCollection" : "NagiCoreTextEditCollection"), 36));
            var prompt = Words.Say("NagiCoreTextCollectionTitle");
            Put(left, 2, Label(prompt));
            var name = ActionButton(prompt, EditName);
            editButtons.Add(name);
            Put(left, 3, name);
            Put(left, 4, Label(Words.Say("NagiCoreTextIcon")));
            var choices = new UniformGrid { Columns = 5, Rows = 3 };
            Put(left, 5, choices);
            for (int i = 0; i < 15; i++)
            {
                var icon = i;
                var option = ActionButton(Words.Say("NagiCoreTextCollectionIconNumber", i + 1), () =>
                {
                    editIndex = icon + 1;
                    draft.Icon = icon;
                    Preview();
                });
                option.Padding = new Thickness(4);
                var selected = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6) };
                selected.SetResourceReference(Border.BackgroundProperty, "NagiAccentBrush");
                option.Content = new Grid { Height = 72, Children = { Icon(i, 38), selected } };
                option.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                editButtons.Add(option);
                choices.Children.Add(option);
            }
            problem = Label("", 21);
            problem.TextWrapping = TextWrapping.Wrap;
            Put(left, 6, problem);
            var save = ActionButton(Words.Say(create ? "NagiCoreTextCollectionCreateGames" : "NagiCoreTextCollectionSave"), SaveDraft);
            var cancel = ActionButton(Words.Say("NagiCoreTextCancel"), CancelDraft);
            editButtons.Add(save);
            editButtons.Add(cancel);
            Put(left, 7, save);
            Put(left, 8, cancel);
            Rows(right, 74, 0, 130);
            EditorHints();
            Preview();
        }

        private void EditorHints() =>
            ShowHints(Key(PadButton.A, "NagiCoreTextSelect"), Key(PadButton.X, "NagiCoreTextCollectionEditName"),
                Key(PadButton.Y, draft.Id == Guid.Empty ? "NagiCoreTextCollectionCreateGames" : "NagiCoreTextCollectionSave"),
                Key(PadButton.B, "NagiCoreTextBack"));

        private void EditName()
        {
            var name = ReadText(Words.Say("NagiCoreTextCollectionTitle"), draft.Name);
            if (draft == null || name == null) return;
            draft.Name = name.Trim();
            problem.Text = "";
            editIndex = draft.Icon + 1;
            Preview();
        }

        private void SaveDraft()
        {
            if (!Data.Valid(draft.Name, draft.Id))
            {
                problem.Text = Words.Say("NagiCoreTextCollectionNameError");
                editIndex = 0;
                Focus(editButtons[0]);
                return;
            }
            bool create = draft.Id == Guid.Empty;
            var target = create ? Guid.NewGuid() : draft.Id;
            if (!Save(d =>
            {
                var item = create ? new GameCollection { Id = target } : d.Lists.Single(c => c.Id == target);
                item.Name = draft.Name;
                item.Icon = draft.Icon;
                if (create) d.Lists.Add(item);
            })) return;
            listId = target;
            if (create) StartPicker();
            else ShowLists(order.At, false);
        }

        private void CancelDraft() => ShowLists(order.At, false);

        private void Preview()
        {
            var name = draft.Name.Length == 0 ? Words.Say("NagiCoreTextCreateCollection") : draft.Name;
            editButtons[0].Content = Label(name, 26);
            for (int i = 1; i <= 15; i++)
                ((Grid)editButtons[i].Content).Children[1].Visibility = draft.Icon + 1 == i ? Visibility.Visible : Visibility.Collapsed;
            right.Children.Clear();
            var heading = new DockPanel();
            var back = ActionButton(Words.Say("NagiCoreTextBack"), CancelDraft);
            DockPanel.SetDock(back, Dock.Right);
            heading.Children.Add(back);
            heading.Children.Add(Label(Words.Say("NagiCoreTextCollectionPreview"), 42));
            Put(right, 0, heading);
            var sample = new Grid();
            sample.SizeChanged += (s, e) => sample.Clip = new RectangleGeometry(new Rect(e.NewSize), CornerSize, CornerSize);
            var frame = Card(sample);
            frame.Margin = new Thickness(0, 12, 0, 18);
            Put(right, 1, frame);
            var wallpaper = new Image { Stretch = Stretch.UniformToFill };
            wallpaper.SetResourceReference(Image.SourceProperty, "NagiWallpaper");
            sample.Children.Add(wallpaper);
            var shade = new Border { Opacity = 0.6 };
            shade.SetResourceReference(Border.BackgroundProperty, "NagiBackgroundBrush");
            sample.Children.Add(shade);
            var layout = new Grid { Margin = new Thickness(46, 22, 46, 38) };
            sample.Children.Add(layout);
            Rows(layout, 62, 0, 77, 212);
            var home = Label(Words.Say("NagiCoreTextHome"), 23);
            home.Margin = new Thickness(24, 8, 24, 8);
            var tab = Card(home);
            tab.SetResourceReference(Border.BackgroundProperty, "NagiBackgroundBrush");
            tab.HorizontalAlignment = HorizontalAlignment.Left;
            Put(layout, 0, tab);

            var members = draft.Id == Guid.Empty ? new List<Playnite.SDK.Models.Game>() :
                Data.Promote(Data.Resolve(draft.Id, id => api.Database.Games.Get(id)));
            if (members.Count > 0) Put(layout, 1, Label(members[0].Name, 50));
            var strip = new StackPanel { Orientation = Orientation.Horizontal };
            var view = Label(Words.Say("NagiCoreTextCollectionView"), 21);
            view.Margin = new Thickness(20, 10, 20, 10);
            var selector = Card(view);
            selector.SetResourceReference(Border.BackgroundProperty, "NagiBackgroundBrush");
            selector.VerticalAlignment = VerticalAlignment.Center;
            selector.Margin = new Thickness(0, 0, 14, 0);
            strip.Children.Add(selector);
            var chip = new DockPanel();
            var symbol = Icon(draft.Icon, 24);
            symbol.Margin = new Thickness(0, 0, 12, 0);
            chip.Children.Add(symbol);
            chip.Children.Add(Label(name, 22));
            var active = new Border { Child = chip, CornerRadius = new CornerRadius(26), Padding = new Thickness(22, 10, 22, 10),
                MaxWidth = 740, VerticalAlignment = VerticalAlignment.Center };
            active.SetResourceReference(Border.BackgroundProperty, "NagiFocusBrush");
            active.SetResourceReference(TextBlock.ForegroundProperty, "NagiOnFocusBrush");
            strip.Children.Add(active);
            Put(layout, 2, strip);
            if (members.Count == 0)
            {
                var empty = Label(Words.Say("NagiCoreTextCollectionNoGames"), 30);
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                Put(layout, 3, Card(empty));
            }
            else
            {
                var covers = new StackPanel { Orientation = Orientation.Horizontal };
                Put(layout, 3, covers);
                foreach (var game in members.Take(5))
                {
                    var tile = CoverTile(208);
                    tile.Margin = new Thickness(0, 0, 20, 0);
                    var image = new Image { Stretch = Stretch.UniformToFill };
                    tile.Children.Add(Label(game.Name));
                    tile.Children.Add(image);
                    covers.Children.Add(tile);
                    LoadArt(image, game, 240);
                }
            }
            var summary = new DockPanel { Margin = new Thickness(30, 12, 30, 12) };
            var emblem = Icon(draft.Icon, 56);
            emblem.Margin = new Thickness(0, 0, 28, 0);
            summary.Children.Add(emblem);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(Label(name, 32));
            info.Children.Add(Label(CountLabel(members.Count)));
            summary.Children.Add(info);
            Put(right, 2, Card(summary));
            Focus(editButtons[editIndex]);
        }

        private void HandleEditor(PadButton key)
        {
            switch (key)
            {
                case PadButton.B: CancelDraft(); return;
                case PadButton.X: EditName(); return;
                case PadButton.A: Click(editButtons[editIndex]); return;
                case PadButton.Y: SaveDraft(); return;
                case PadButton.Up:
                    editIndex = editIndex == 17 ? 16 : editIndex == 16 ? 11 + draft.Icon % 5 : Math.Max(0, editIndex - 5);
                    break;
                case PadButton.Down:
                    editIndex = editIndex == 0 ? draft.Icon + 1 : editIndex >= 16 ? 17 : Math.Min(16, editIndex + 5);
                    break;
                case PadButton.Left:
                    if (editIndex > 1 && editIndex <= 15 && editIndex % 5 != 1) editIndex--;
                    break;
                case PadButton.Right:
                    if (editIndex >= 1 && editIndex < 15 && editIndex % 5 != 0) editIndex++;
                    break;
            }
            Focus(editButtons[editIndex]);
        }
    }
}
