using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Nagi.Core
{
    internal sealed class CollectionOrder
    {
        internal int At { get; private set; }
        internal int Start { get; private set; } = -1;
        internal bool Moving => Start >= 0;
        internal int First { get; private set; }
        internal int Count { get; }

        internal CollectionOrder(int count, int at)
        {
            Count = count;
            Select(at);
        }

        internal void Select(int at)
        {
            At = Math.Max(0, Math.Min(at, Count - 1));
            if (At < First) First = At / 3 * 3;
            else if (At >= First + 6) First = (At / 3 - 1) * 3;
        }
        internal void Begin() { if (Count > 1) Start = At; }
        internal void Cancel()
        {
            if (Moving) Select(Start);
            Start = -1;
        }

        internal int Source(int slot)
        {
            if (!Moving) return slot;
            if (slot == At) return Start;
            if (slot >= Start && slot < At) return slot + 1;
            if (slot <= Start && slot > At) return slot - 1;
            return slot;
        }

        internal void Step(PadButton key)
        {
            if (key == PadButton.Up && At >= 3) Select(At - 3);
            if (key == PadButton.Down && At / 3 < (Count - 1) / 3) Select(At + 3);
            if (key == PadButton.Left && (Moving || At % 3 > 0)) Select(At - 1);
            if (key == PadButton.Right && (Moving || At % 3 < 2)) Select(At + 1);
        }
    }

    internal sealed partial class CollectionManager
    {
        private enum Pane { Lists, Header, Games, Actions }
        private readonly List<Button> listButtons = new List<Button>();
        private readonly List<Button> listActions = new List<Button>();
        private readonly List<Button> gameButtons = new List<Button>();
        private readonly List<Button> gameActions = new List<Button>();
        private List<Game> games = new List<Game>();
        private CollectionOrder order;
        private UniformGrid tiles;
        private DockPanel details;
        private Pane pane;
        private int row;
        private int action;

        private static string CountLabel(int count) => Words.Count(count, "NagiCoreText0Game", "NagiCoreText0Games");

        private void ShowLists(int at, bool enter)
        {
            draft = null;
            ClearPanels();
            games = Data.Resolve(listId, id => api.Database.Games.Get(id));
            order = new CollectionOrder(games.Count, at);
            Rows(left, 34, 72, 92, 0, 84);
            Put(left, 0, Label(owner.Name));
            Put(left, 1, Label(Words.Say("NagiCoreTextManageCollections"), 36));
            var create = ActionButton("+  " + Words.Say("NagiCoreTextCreateCollection"), () => EditCollection(true));
            listButtons.Add(create);
            Put(left, 2, create);
            var stack = new StackPanel();
            Put(left, 3, new ScrollViewer { Content = stack, Focusable = false, CanContentScroll = true,
                Margin = new Thickness(0, 16, 0, 16), VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
            AddList(stack, Guid.Empty, Words.Say("NagiCoreTextPinnedGames"), -1);
            foreach (var item in Data.Lists) AddList(stack, item.Id, item.Name, item.Icon);
            var done = ActionButton(Words.Say("NagiCoreTextDone"), Close);
            listButtons.Add(done);
            Put(left, 4, done);

            Rows(right, 74, 84, 0, 115);
            var title = new DockPanel();
            var back = ActionButton(Words.Say("NagiCoreTextBack"), Return);
            DockPanel.SetDock(back, Dock.Right);
            title.Children.Add(back);
            var count = Label(CountLabel(games.Count), 26);
            count.Margin = new Thickness(18, 0, 26, 0);
            DockPanel.SetDock(count, Dock.Right);
            title.Children.Add(count);
            var heading = Label(ListName, 46);
            heading.MaxWidth = 1400;
            title.Children.Add(new Viewbox { Child = heading, StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left });
            Put(right, 0, title);
            listActions.Add(ActionButton("+  " + Words.Say("NagiCoreTextAddCollectionGames"), StartPicker));
            if (listId != Guid.Empty)
            {
                listActions.Add(ActionButton(Words.Say("NagiCoreTextCollectionRename"), () => EditCollection(false)));
                listActions.Add(ActionButton(Words.Say("NagiCoreTextCollectionChangeIcon"), () => EditCollection(false, true)));
                listActions.Add(ActionButton(Words.Say("NagiCoreTextCollectionDelete"), DeleteList));
            }
            var actions = new UniformGrid { Rows = 1 };
            foreach (var button in listActions) actions.Children.Add(button);
            Put(right, 1, actions);
            tiles = new UniformGrid { Columns = 3, Rows = 2, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 12, 0, 12) };
            Put(right, 2, tiles);
            details = new DockPanel { Margin = new Thickness(22, 8, 22, 8) };
            Put(right, 3, Card(details));
            if (games.Count == 0)
            {
                var message = Label(Words.Say("NagiCoreTextCollectionNoGames"), 30);
                message.HorizontalAlignment = HorizontalAlignment.Center;
                Put(right, 2, message);
            }
            DrawTiles();
            row = Data.Lists.Count == 0 && games.Count == 0 ? 0 : Data.Lists.FindIndex(c => c.Id == listId) + 2;
            if (enter)
            {
                var selected = listButtons[row];
                selected.Loaded += (sender, args) => selected.BringIntoView();
            }
            SetPane(enter ? Pane.Games : Pane.Lists);
        }

        private void AddList(StackPanel stack, Guid id, string name, int icon)
        {
            var button = ActionButton(name, () =>
            {
                if (order.Moving) return;
                listId = id;
                ShowLists(0, true);
            });
            button.Height = 72;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var content = new DockPanel();
            var symbol = Icon(icon, 29);
            symbol.Margin = new Thickness(4, 0, 18, 0);
            content.Children.Add(symbol);
            var count = Label(Words.Number(Data.Resolve(id, key => api.Database.Games.Get(key)).Count, "N0"));
            count.Margin = new Thickness(14, 0, 4, 0);
            DockPanel.SetDock(count, Dock.Right);
            content.Children.Add(count);
            content.Children.Add(Label(name, 25));
            button.Content = content;
            button.ToolTip = name;
            button.SetResourceReference(ToolTipService.IsEnabledProperty, MouseFeedback.Key);
            if (listId == id)
            {
                var marker = new Border { CornerRadius = new CornerRadius(3), Width = 5, Height = 55, HorizontalAlignment = HorizontalAlignment.Left };
                marker.SetResourceReference(Border.BackgroundProperty, "NagiAccentBrush");
                stack.Children.Add(new Grid { Children = { marker, button } });
            }
            else stack.Children.Add(button);
            listButtons.Add(button);
        }

        private void DrawTiles()
        {
            tiles.Children.Clear();
            gameButtons.Clear();
            int limit = Math.Min(order.First + 6, games.Count);
            for (int i = order.First; i < limit; i++)
            {
                var slot = i;
                var game = games[order.Source(slot)];
                var button = ActionButton(game.Name, () =>
                {
                    order.Select(slot);
                    if (order.Moving) CommitMove();
                    else SetPane(Pane.Actions);
                });
                button.SetResourceReference(FrameworkElement.StyleProperty, "NagiCollectionCoverButton");
                button.Margin = new Thickness(12);
                button.Padding = new Thickness(0);
                button.Width = button.Height = 304;
                var face = CoverTile(304);
                face.SetResourceReference(Panel.BackgroundProperty, "NagiQuickSurfaceBrush");
                var title = Label(game.Name, 25);
                title.TextWrapping = TextWrapping.Wrap;
                title.TextAlignment = TextAlignment.Center;
                title.Margin = new Thickness(18);
                face.Children.Add(title);
                var image = new Image { Stretch = Stretch.UniformToFill };
                face.Children.Add(image);
                LoadArt(image, game);
                if (Data.Pins.Contains(game.Id))
                {
                    var pin = Icon(-1, 24);
                    pin.Stroke = Brushes.White;
                    face.Children.Add(new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(22),
                        Height = 44, Width = 44, Margin = new Thickness(13), Child = pin, HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Top });
                }
                if (order.Moving && order.At == i) face.Opacity = 0.74;
                button.Content = face;
                gameButtons.Add(button);
                tiles.Children.Add(button);
            }
        }

        private void Details()
        {
            details.Children.Clear();
            gameActions.Clear();
            if (games.Count == 0)
            {
                details.Children.Add(Label(Words.Say("NagiCoreTextAddCollectionGames")));
                return;
            }
            var game = games[order.Source(order.At)];
            bool pinned = Data.Pins.Contains(game.Id);
            if (!order.Moving)
            {
                gameActions.Add(ActionButton(Words.Say(pinned ? "NagiCoreTextUnpinGame" : "NagiCoreTextPinGame"), ToggleGame));
                if (games.Count > 1) gameActions.Add(ActionButton(Words.Say("NagiCoreTextCollectionMove"), BeginMove));
                if (listId != Guid.Empty) gameActions.Add(ActionButton(Words.Say("NagiCoreTextRemove"), RemoveGame));
                var options = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                foreach (var b in gameActions) options.Children.Add(b);
                DockPanel.SetDock(options, Dock.Right);
                details.Children.Add(options);
            }
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Label(game.Name, 28));
            var position = Words.Say("NagiCoreTextCollectionPosition", order.At + 1, games.Count);
            if (pinned) position = Words.Say("NagiCoreTextPinnedGames") + " · " + position;
            if (order.Moving) position += " · " + Words.Say("NagiCoreTextCollectionMoving");
            else if (pinned && listId != Guid.Empty) position += " · " + Words.Say("NagiCoreTextCollectionPinOrder");
            text.Children.Add(Label(position, 20));
            details.Children.Add(text);
        }

        private void SetPane(Pane next, int at = 0)
        {
            pane = games.Count == 0 && (next == Pane.Games || next == Pane.Actions) ? Pane.Header : next;
            Details();
            var choices = pane == Pane.Games ? gameButtons : pane == Pane.Lists ? listButtons :
                pane == Pane.Header ? listActions : gameActions;
            action = Math.Max(0, Math.Min(choices.Count - 1, at));
            Focus(choices[pane == Pane.Lists ? row : pane == Pane.Games ? order.At - order.First : action]);
            ManagerHints();
        }

        private void ManagerHints()
        {
            var keys = new List<Hint> { Key(PadButton.A, order.Moving ? "NagiCoreTextCollectionSave" : "NagiCoreTextSelect") };
            if (pane == Pane.Games && !order.Moving)
            {
                if (games.Count > 1) keys.Add(Key(PadButton.X, "NagiCoreTextCollectionMove"));
                keys.Add(Key(PadButton.Y, Data.Pins.Contains(games[order.At].Id) ? "NagiCoreTextUnpinGame" : "NagiCoreTextPinGame"));
            }
            keys.Add(Key(PadButton.B, order.Moving ? "NagiCoreTextCancel" : "NagiCoreTextBack"));
            ShowHints(keys.ToArray());
        }

        private void BeginMove()
        {
            order.Begin();
            DrawTiles();
            SetPane(Pane.Games);
        }

        private void CommitMove()
        {
            var ids = games.Select(g => g.Id).ToList();
            if (Save(d => PersonalGames.Move(d.Members(listId), ids, order.Start, order.At)))
                ShowLists(order.At, true);
        }

        private void ToggleGame()
        {
            if (Save(d => d.Toggle(games[order.At].Id))) ShowLists(order.At, true);
        }

        private void RemoveGame()
        {
            if (Save(d => d.Members(listId).Remove(games[order.At].Id))) ShowLists(order.At, true);
        }

        private void DeleteList()
        {
            var cancel = new MessageBoxOption(Words.Say("NagiCoreTextCancel"), true, true);
            var delete = new MessageBoxOption(Words.Say("NagiCoreTextCollectionDelete"));
            dialog = true;
            try
            {
                var answer = api.Dialogs.ShowMessage(Words.Say("NagiCoreTextCollectionDeleteConfirm", ListName),
                    Words.Say("NagiCoreTextManageCollections"), MessageBoxImage.None, new List<MessageBoxOption> { cancel, delete });
                if (answer != delete || !IsOpen) return;
            }
            finally { input.Forget(); dialog = false; }
            if (!Save(d => d.Lists.RemoveAll(c => c.Id == listId))) return;
            listId = Guid.Empty;
            ShowLists(0, false);
        }

        private void Return()
        {
            if (order.Moving)
            {
                order.Cancel();
                DrawTiles();
                SetPane(Pane.Games);
            }
            else if (pane == Pane.Lists) Close();
            else SetPane(pane == Pane.Actions ? Pane.Games : Pane.Lists);
        }

        private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        private void HandleManager(PadButton key)
        {
            if (key == PadButton.B) { Return(); return; }
            int dx = key == PadButton.Left ? -1 : key == PadButton.Right ? 1 : 0;
            int dy = key == PadButton.Up ? -1 : key == PadButton.Down ? 1 : 0;
            switch (pane)
            {
                case Pane.Lists:
                    if (key == PadButton.A || dx > 0) Click(listButtons[row]);
                    else if (dy != 0)
                    {
                        row = Math.Max(0, Math.Min(listButtons.Count - 1, row + dy));
                        Focus(listButtons[row]);
                    }
                    break;
                case Pane.Header:
                case Pane.Actions:
                    if (key == PadButton.A) Click((pane == Pane.Header ? listActions : gameActions)[action]);
                    else if (dx < 0 && action == 0) SetPane(Pane.Lists);
                    else if (dx != 0) SetPane(pane, action + dx);
                    else if (dy == 1 && pane == Pane.Header || dy == -1 && pane == Pane.Actions) SetPane(Pane.Games);
                    break;
                case Pane.Games:
                    if (key == PadButton.A)
                    {
                        if (order.Moving) CommitMove();
                        else SetPane(Pane.Actions);
                    }
                    else if (key == PadButton.X && !order.Moving) BeginMove();
                    else if (key == PadButton.Y && !order.Moving) ToggleGame();
                    else if (dy < 0 && order.At < 3 && !order.Moving) SetPane(Pane.Header);
                    else if (dy > 0 && order.At / 3 == (games.Count - 1) / 3 && !order.Moving) SetPane(Pane.Actions);
                    else if (dx < 0 && order.At % 3 == 0 && !order.Moving) SetPane(Pane.Lists);
                    else if (dx != 0 || dy != 0)
                    {
                        var first = order.First;
                        order.Step(key);
                        if (first != order.First || order.Moving) DrawTiles();
                        SetPane(Pane.Games);
                    }
                    break;
            }
        }
    }
}
