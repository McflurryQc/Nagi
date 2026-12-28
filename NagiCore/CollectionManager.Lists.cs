using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

using static Nagi.Core.SectionControls;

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
            EndSmart();
            draft = null;
            ClearPanels();
            games = Data.Resolve(listId, id => api.Database.Games.Get(id));
            order = new CollectionOrder(games.Count, at);
            PageHeader(returnLabelKey, Words.Say("NagiCoreTextManageCollections"), Close);
            Rows(left, 68, 0);
            var create = ActionButton("+  " + Words.Say("NagiCoreTextCreateCollection"), ChooseType);
            listButtons.Add(create);
            Put(left, 0, create);
            var stack = new StackPanel();
            Put(left, 1, new ScrollViewer { Content = stack, Focusable = false, CanContentScroll = true,
                Margin = new Thickness(0, 16, 0, 16), VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
            AddList(stack, Guid.Empty, Words.Say("NagiCoreTextFavorites"), -1);
            foreach (var item in Data.Lists) AddList(stack, item.Id, item.Name, item.Icon);

            BuildListPanel(ListName, games.Count);
            if (games.Count > 0) DrawTiles();
            row = Data.Lists.Count == 0 && games.Count == 0 ? 0 : Data.Lists.FindIndex(c => c.Id == listId) + 2;
            if (enter)
            {
                var selected = listButtons[row];
                selected.Loaded += (sender, args) => selected.BringIntoView();
            }
            SetPane(enter ? Pane.Games : Pane.Lists);
        }

        internal void BuildListPanel(string name, int gameCount)
        {
            Rows(right, 52, 68, 0);
            var title = new DockPanel { Margin = new Thickness(12, 0, 12, 0) };
            var count = Caption(CountLabel(gameCount));
            count.Margin = new Thickness(18, 0, 0, 0);
            DockPanel.SetDock(count, Dock.Right);
            title.Children.Add(count);
            var heading = Label(name, "NagiSectionHeadingText");
            heading.MaxWidth = 1400;
            title.Children.Add(new Viewbox { Child = heading, StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left });
            Put(right, 0, title);
            if (IsSmart)
            {
                if (CurrentList.Definition != null)
                {
                    listActions.Add(ActionButton(Words.Say("NagiCoreTextSmartEdit"), () => StartSmart(CurrentList.Copy())));
                    if (gameCount > 0) listActions.Add(ActionButton(Words.Say("NagiCoreTextSmartPreview"), PreviewSaved));
                }
            }
            else listActions.Add(ActionButton("+  " + Words.Say("NagiCoreTextAddCollectionGames"), StartPicker));
            if (listId != Guid.Empty)
            {
                listActions.Add(ActionButton(Words.Say("NagiCoreTextCollectionRename"), () => EditCollection(false)));
                listActions.Add(ActionButton(Words.Say("NagiCoreTextCollectionChangeIcon"), () => EditCollection(false, true)));
                listActions.Add(ActionButton(Words.Say("NagiCoreTextCollectionDelete"), DeleteList));
            }
            var actions = new UniformGrid { Rows = 1 };
            foreach (var button in listActions) actions.Children.Add(button);
            Put(right, 1, actions);
            if (gameCount == 0)
            {
                var message = Caption(IsSmart ? SmartEmpty() : Words.Say("NagiCoreTextCollectionNoGames"));
                message.HorizontalAlignment = HorizontalAlignment.Center;
                Put(right, 2, message);
                return;
            }

            Rows(right, 88);
            tiles = new UniformGrid { Columns = 3, Rows = 2 };
            Put(right, 2, new Viewbox { Child = tiles, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(0, 8, 0, 8) });
            details = new DockPanel { Margin = new Thickness(22, 8, 22, 8) };
            Put(right, 3, Card(details));
        }

        private void AddList(StackPanel stack, Guid id, string name, int icon)
        {
            var button = CollectionButton(name, () =>
            {
                if (order.Moving) return;
                listId = id;
                ShowLists(0, true);
            });
            button.Height = 56;
            if (listId == id) button.SetResourceReference(Control.BackgroundProperty, "NagiQuickEdgeBrush");
            else button.Background = Brushes.Transparent;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var content = new DockPanel();
            var symbol = Icon(icon, 24);
            symbol.Margin = new Thickness(4, 0, 18, 0);
            content.Children.Add(symbol);
            var count = Label(Words.Number(Data.Resolve(id, key => api.Database.Games.Get(key)).Count, "N0"), "NagiLabelText");
            count.Margin = new Thickness(14, 0, 4, 0);
            DockPanel.SetDock(count, Dock.Right);
            content.Children.Add(count);
            if (Data.Lists.Any(c => c.Id == id && c.Smart != null))
            {
                var tag = Label(Words.Say("NagiCoreTextSmartTag"), "NagiLabelText");
                DockPanel.SetDock(tag, Dock.Right);
                content.Children.Add(tag);
            }
            content.Children.Add(Label(name, "NagiDialogActionText"));
            button.Content = content;
            button.ToolTip = name;
            button.SetResourceReference(ToolTipService.IsEnabledProperty, MouseFeedback.Key);
            stack.Children.Add(button);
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
                var button = CollectionButton(game.Name, () =>
                {
                    order.Select(slot);
                    if (order.Moving) CommitMove();
                    else SetPane(Pane.Actions);
                }, "NagiCollectionCoverButton");
                button.Margin = new Thickness(12);
                button.Padding = new Thickness(0);
                button.Width = button.Height = CoverSize;
                var face = CoverTile(CoverSize);
                face.SetResourceReference(Panel.BackgroundProperty, "NagiQuickSurfaceBrush");
                var title = Label(game.Name);
                title.TextWrapping = TextWrapping.Wrap;
                title.TextAlignment = TextAlignment.Center;
                title.Margin = new Thickness(18);
                face.Children.Add(title);
                var image = new Image { Stretch = Stretch.UniformToFill };
                face.Children.Add(image);
                LoadArt(image, game);
                if (listId != Guid.Empty && Data.IsFavorite(game.Id))
                {
                    var heart = Icon(-1, 24);
                    heart.Stroke = Brushes.White;
                    face.Children.Add(new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(22),
                        Height = 44, Width = 44, Margin = new Thickness(13), Child = heart, HorizontalAlignment = HorizontalAlignment.Left,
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
            if (games.Count == 0) return;
            details.Children.Clear();
            gameActions.Clear();
            var game = games[order.Source(order.At)];
            bool favorite = Data.IsFavorite(game.Id);
            if (!order.Moving)
            {
                gameActions.Add(ActionButton(Words.Say(FavoriteActionKey(favorite)), ToggleGame));
                if (!IsSmart && games.Count > 1) gameActions.Add(ActionButton(Words.Say("NagiCoreTextCollectionMove"), BeginMove));
                if (!IsSmart && listId != Guid.Empty) gameActions.Add(ActionButton(Words.Say("NagiCoreTextRemove"), RemoveGame));
                var options = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                foreach (var b in gameActions) options.Children.Add(b);
                DockPanel.SetDock(options, Dock.Right);
                details.Children.Add(options);
            }
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Label(game.Name, "NagiDialogActionText"));
            var position = Words.Say("NagiCoreTextCollectionPosition", order.At + 1, games.Count);
            if (favorite && listId != Guid.Empty) position = Words.Say("NagiCoreTextFavorite") + " · " + position;
            if (order.Moving) position += " · " + Words.Say("NagiCoreTextCollectionMoving");
            text.Children.Add(Caption(position));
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
                if (!IsSmart && games.Count > 1) keys.Add(Key(PadButton.X, "NagiCoreTextCollectionMove"));
                keys.Add(Key(PadButton.Y, FavoriteActionKey(Data.IsFavorite(games[order.At].Id))));
            }
            keys.Add(Key(PadButton.B, order.Moving ? "NagiCoreTextCancel" : "NagiCoreTextBack"));
            ShowHints(keys.ToArray());
        }

        private void BeginMove()
        {
            if (IsSmart) return;
            order.Begin();
            DrawTiles();
            SetPane(Pane.Games);
        }

        private void CommitMove()
        {
            if (IsSmart) return;
            var ids = games.Select(g => g.Id).ToList();
            if (Save(d => PersonalGames.Move(d.Members(listId), ids, order.Start, order.At)))
                ShowLists(order.At, true);
        }

        private static string FavoriteActionKey(bool favorite) => favorite ? "NagiCoreTextRemoveFavorite" : "NagiCoreTextAddFavorite";

        private void ToggleGame()
        {
            var id = games[order.At].Id;
            bool favorite = false;
            if (!Save(d => favorite = d.ToggleFavorite(id))) return;
            MarkFavorite(new[] { id }, favorite);
            ShowLists(order.At, true);
        }

        private void RemoveGame()
        {
            if (IsSmart) return;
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
                    else if (key == PadButton.X && !IsSmart && !order.Moving) BeginMove();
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
