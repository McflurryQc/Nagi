using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK;

namespace Nagi.Core
{
    public sealed class ActivityShelf : Observable
    {
        private Visibility visibility = Visibility.Collapsed;
        private IReadOnlyList<ActivityTile> tiles = Array.Empty<ActivityTile>();

        internal ActivityShelf(string title) => Title = title;

        public string Title { get; }
        public IReadOnlyList<ActivityTile> Tiles { get => tiles; internal set => Set(ref tiles, value); }
        public Visibility Visibility { get => visibility; internal set => Set(ref visibility, value); }

        internal ListBox List { get; set; }
        internal int Index { get; set; }
        internal double? TileOffset { get; set; }
        internal ActivityTile Selected => Tiles.ElementAtOrDefault(Index);

        private ScrollViewer Scroll => List == null ? null : VisualTree.Named<ScrollViewer>(List, "NagiActivityScroll");

        internal void SaveScroll()
        {
            if (TileOffset.HasValue || List?.SelectedItem == null) return;
            var scroll = Scroll;
            if (scroll != null) TileOffset = List.SelectedIndex - scroll.HorizontalOffset;
        }

        internal void RestoreScroll()
        {
            if (!TileOffset.HasValue) return;
            Scroll?.ScrollToHorizontalOffset(Math.Max(0, Index - TileOffset.Value));
            TileOffset = null;
        }

        internal void Update(IReadOnlyList<ActivityTile> contents)
        {
            var previous = Selected;
            Tiles = contents ?? Array.Empty<ActivityTile>();
            if (previous != null)
            {
                for (var index = 0; index < Tiles.Count; index++)
                {
                    if (!previous.SameTile(Tiles[index])) continue;
                    Index = index;
                    return;
                }
            }

            Index = Math.Max(0, Math.Min(Index, Tiles.Count - 1));
        }
    }

    public sealed class ActivityModel : Observable
    {
        private ActivityHistory history;
        private string note;
        private string openError;
        private ActivityTile focused;
        private BitmapSource art;

        public string Title => Words.Say("Activity");
        public string HistorySource => Words.Say("Recorded by GameActivity");
        public string WeekLabel => Words.Say("Last 7 days");
        public string MonthLabel => Words.Say("Last 30 days");
        public IReadOnlyList<ActivityShelf> Shelves { get; } = new[]
        {
            new ActivityShelf(Words.Say("Most played")), new ActivityShelf(Words.Say("Recent sessions")),
            new ActivityShelf(Words.Say("Pick up again")), new ActivityShelf(Words.Say("Longest sessions"))
        };
        internal ActivityShelf[] Available { get; private set; } = Array.Empty<ActivityShelf>();
        public string Week => Duration(history?.Week ?? 0);
        public string Month => Duration(history?.Month ?? 0);
        public IReadOnlyList<ActivitySession> Sessions => history?.Sessions ?? Array.Empty<ActivitySession>();
        public Visibility TotalsVisibility => history?.State == ActivityHistoryState.Ready || history?.State == ActivityHistoryState.Incomplete
            ? Visibility.Visible : Visibility.Collapsed;
        public Visibility SessionsVisibility => Sessions.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        public string Note => note == null ? openError : openError == null ? note : note + " " + openError;
        public Visibility NoteVisibility => string.IsNullOrEmpty(Note) ? Visibility.Collapsed : Visibility.Visible;
        public BitmapSource Art { get => art; set => Set(ref art, value); }

        public ActivityTile Focused
        {
            get => focused;
            set => Set(ref focused, value);
        }

        public void Show(ActivityHistory snapshot)
        {
            history = snapshot;
            Shelves[0].Update(snapshot?.MostPlayed);
            Shelves[1].Update(snapshot?.Recent);
            Shelves[2].Update(snapshot?.PickUpAgain);
            Shelves[3].Update(snapshot?.Longest);
            Available = Shelves.Where(shelf => shelf.Tiles.Count > 0).ToArray();
            openError = null;
            switch (snapshot?.State)
            {
                case ActivityHistoryState.MissingAddon: note = Words.Say("Install GameActivity to see your session history."); break;
                case ActivityHistoryState.Unreadable: note = Words.Say("Could not read your session history."); break;
                case ActivityHistoryState.Incomplete: note = Words.Say("Some session history could not be read."); break;
                case ActivityHistoryState.Ready: note = Sessions.Count == 0 ? Words.Say("No sessions in the last 30 days.") : null; break;
                default: note = Words.Say("Reading session history…"); break;
            }

            Notify(null);
        }

        public void OpenFailed()
        {
            openError = Words.Say("Could not open this game's page.");
            Notify(nameof(Note));
            Notify(nameof(NoteVisibility));
        }

        private static string Duration(ulong seconds) => seconds == 0 ? Words.Say("{0} min", 0) : MetaText.Duration(seconds);
    }

    public sealed class ActivityScreen : IDisposable
    {
        public const string HostName = "NagiActivityHost";

        private readonly IPlayniteAPI api;
        private readonly ResourceDictionary resources;
        private readonly ActivityModel model = new ActivityModel();
        private ContentControl host;
        private ItemsControl shelves;
        private ActivityShelf active;
        private int firstVisible;
        private ActivityRefresh refresh;
        private DispatcherTimer artDelay;
        private Guid? artGame;
        private bool shown;

        public ActivityScreen(IPlayniteAPI api, ResourceDictionary resources)
        {
            this.api = api;
            this.resources = resources;
            active = model.Shelves[0];
        }

        public Func<Guid, bool> OpenGame { get; set; }
        public Func<bool> CanFocus { get; set; }
        public event Action FocusMoved;
        public event Action FocusEmpty;

        public bool AtTop => active == model.Shelves[0] || !HasGames;
        public bool HasGames => model.Sessions.Count > 0;

        public void Attach(Window window)
        {
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null) return;
            model.Show(null);
            host.Content = model;
            refresh = new ActivityRefresh(window.Dispatcher, Publish);
            artDelay = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(120) };
            artDelay.Tick += (sender, args) => LoadArt();
            window.Closed += (sender, args) => Dispose();
        }

        public void Show(bool visible)
        {
            if (visible == shown) return;
            if (!visible) active.SaveScroll();
            shown = visible;
            resources["NagiActivityVisibility"] = shown ? Visibility.Visible : Visibility.Collapsed;
            if (shown) Refresh();
            else
            {
                refresh?.Hide();
                artDelay?.Stop();
                artGame = null;
                model.Art = null;
            }
        }

        public void Refresh()
        {
            if (!shown || refresh == null) return;
            var source = PlaySessions.Find(api);
            var games = ActivityGame.Capture(api.Database.Games, path => api.Database.GetFullFilePath(path));
            var today = DateTime.Today;
            refresh.Request(() => ActivityHistory.Read(source, games, today));
        }

        public void Focus()
        {
            if (!shown) return;
            if (!HasGames)
            {
                FocusEmpty?.Invoke();
                return;
            }

            if (shelves == null || active.List == null)
            {
                host.UpdateLayout();
                if (shelves == null)
                {
                    shelves = VisualTree.Named<ItemsControl>(host, "NagiActivityShelves");
                    if (shelves == null) return;
                    shelves.PreviewMouseWheel += (sender, args) =>
                    {
                        StepShelf(args.Delta > 0 ? -1 : 1);
                        args.Handled = true;
                    };
                }
            }

            foreach (var shelf in model.Available.Where(shelf => shelf.Visibility == Visibility.Visible)) Bind(shelf);
            var list = active.List;
            if (list == null) return;
            list.SelectedIndex = active.Index;
            list.ScrollIntoView(list.SelectedItem);
            list.UpdateLayout();
            if (list.ItemContainerGenerator.ContainerFromIndex(active.Index) is ListBoxItem item) item.Focus();
            else list.Focus();

            active.RestoreScroll();
            Preview();
            FocusMoved?.Invoke();
        }

        public bool Handle(NagiInput input)
        {
            if (!HasGames || (input.Kind != InputKind.Press && input.Kind != InputKind.Repeat)) return true;
            switch (input.Action)
            {
                case NagiAction.MoveUp: StepShelf(-1); break;
                case NagiAction.MoveDown: StepShelf(1); break;
                case NagiAction.MoveLeft: MoveTo(active.Index - 1); break;
                case NagiAction.MoveRight: MoveTo(active.Index + 1); break;
                case NagiAction.JumpToFirst: MoveTo(0); break;
                case NagiAction.Confirm:
                    if (input.Kind == InputKind.Press) Open();
                    break;
            }

            return true;
        }

        public void Dispose()
        {
            refresh?.Dispose();
            refresh = null;
            artDelay?.Stop();
            shown = false;
        }

        private void Publish(ActivityHistory history)
        {
            var focusContent = !HasGames || active.List?.IsKeyboardFocusWithin == true;
            var previousShelf = Array.IndexOf(model.Available, active);
            foreach (var shelf in model.Available) shelf.SaveScroll();
            model.Show(history);
            if (active.Tiles.Count == 0 && model.Available.Length > 0)
            {
                active = model.Available[Math.Max(0, Math.Min(previousShelf, model.Available.Length - 1))];
            }
            ShowShelfWindow();
            Preview();
            if (focusContent && CanFocus?.Invoke() == true) Focus();
        }

        private void Bind(ActivityShelf shelf)
        {
            if (shelf.List != null) return;
            var container = shelves.ItemContainerGenerator.ContainerFromItem(shelf);
            if (container == null) return;
            shelf.List = VisualTree.Named<ListBox>(container, "NagiActivityShelf");
            if (shelf.List == null) return;

            shelf.List.GotKeyboardFocus += (sender, args) =>
            {
                if (!(args.NewFocus is ListBoxItem item)) return;
                var index = shelf.List.ItemContainerGenerator.IndexFromContainer(item);
                if (index < 0) return;
                active = shelf;
                shelf.Index = index;
                shelf.List.SelectedIndex = index;
                Preview();
                FocusMoved?.Invoke();
            };
            shelf.List.MouseDoubleClick += (sender, args) =>
            {
                if (args.ChangedButton != MouseButton.Left || !(args.OriginalSource is DependencyObject source)
                    || !(ItemsControl.ContainerFromElement(shelf.List, source) is ListBoxItem item)) return;
                item.Focus();
                args.Handled = true;
                Open();
            };
        }

        private void ShowShelfWindow()
        {
            var at = Array.IndexOf(model.Available, active);
            firstVisible = Math.Max(0, Math.Min(firstVisible, model.Available.Length - 2));
            if (at >= 0) firstVisible = Math.Max(at - 1, Math.Min(firstVisible, at));
            foreach (var shelf in model.Shelves)
            {
                var index = Array.IndexOf(model.Available, shelf);
                shelf.Visibility = index >= firstVisible && index < firstVisible + 2 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void StepShelf(int direction)
        {
            var available = model.Available;
            if (available.Length == 0) return;
            var at = Array.IndexOf(available, active);
            var shelf = available[Math.Max(0, Math.Min(at + direction, available.Length - 1))];
            if (shelf == active) return;
            active.SaveScroll();
            active = shelf;
            ShowShelfWindow();
            Focus();
        }

        private void MoveTo(int index)
        {
            active.Index = Math.Max(0, Math.Min(index, active.Tiles.Count - 1));
            active.TileOffset = null;
            Focus();
        }

        private void Preview()
        {
            model.Focused = active.Selected;
            var gameId = model.Focused?.GameId;
            if (gameId == artGame) return;
            artGame = gameId;
            model.Art = null;
            artDelay.Stop();
            if (gameId.HasValue) artDelay.Start();
        }

        private void LoadArt()
        {
            artDelay.Stop();
            if (!shown || !artGame.HasValue) return;
            var id = artGame.Value;
            var background = api.Database.Games.Get(id)?.BackgroundImage;
            if (string.IsNullOrEmpty(background)) return;
            var path = api.Database.GetFullFilePath(background);
            Task.Run(() => ArtLoader.Decode(path, 1600)).ContinueWith(task =>
            {
                if (task.IsFaulted) NagiLog.Error("Activity: background read failed", task.Exception);
                if (task.Status != TaskStatus.RanToCompletion) return;
                host.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (shown && artGame == id) model.Art = task.Result;
                }));
            }, TaskScheduler.Default);
        }

        private void Open()
        {
            var tile = active.Selected;
            if (tile == null) return;
            if (!ActivityGame.IsVisible(api.Database.Games.Get(tile.GameId)))
            {
                Refresh();
                return;
            }

            active.SaveScroll();
            if (OpenGame?.Invoke(tile.GameId) == true) return;
            model.OpenFailed();
            Focus();
        }
    }
}
