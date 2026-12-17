using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace Nagi.Core
{
    public enum StoreSearchZone { Keys, Results }

    // Steam is asked once typing pauses for half a second, and an answer for older text is dropped.
    public sealed class StoreSearchPause
    {
        public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(500);

        private DateTime? typedAt;
        private int asked;

        public void Typed(DateTime now)
        {
            typedAt = now;
            asked++;
        }

        public bool Due(DateTime now)
        {
            if (typedAt == null || now - typedAt.Value < Pause) return false;
            typedAt = null;
            return true;
        }

        public int Ask() => ++asked;

        public bool Latest(int ask) => ask == asked;
    }

    public sealed class StoreSearchModel : Observable
    {
        private string text = "";
        private string note;
        private StoreSearchZone zone;
        private bool active = true;

        public StoreSearchModel()
        {
            Results = new StoreRowView(new StoreRow { Key = "search", Title = Words.Say("NagiCoreTextResults") });
            Rows = new[] { Results };
        }

        public string Title => Words.Say("NagiCoreTextSearch");
        public string Placeholder => Words.Say("NagiCoreTextSearchSteamsStore");
        public IReadOnlyList<ChatKey> Keys { get; } = ChatKeyboard.Build("NagiCoreTextSearch");
        public StoreRowView Results { get; }
        public IReadOnlyList<StoreRowView> Rows { get; }

        public string Text
        {
            get => text;
            set
            {
                Set(ref text, value);
                Notify(nameof(TextEmpty));
            }
        }

        public bool TextEmpty => text.Length == 0;
        public string Note { get => note; set => Set(ref note, value); }
        public StoreSearchZone Zone { get => zone; set => Set(ref zone, value); }
        public bool Active { get => active; set => Set(ref active, value); }
    }

    // The Store's search over the section (NagiLive.StoreSearchVisibility): the text, Nagi's keyboard with Search on its last
    // key, a real keyboard through ITextEntry, and the results as tiles above the keys. What is typed is never logged.
    public sealed class StoreSearch : ITextEntry
    {
        private const int MaxText = 60;

        private readonly LiveState live;
        private readonly StoreClient client;
        private readonly Func<string> country;
        private readonly Func<StoreGame, bool> owned;
        private readonly Action<List<StoreTile>> loadPictures;
        private readonly InputRouter input;
        private readonly Func<bool> canType;
        private readonly Dispatcher dispatcher;
        private readonly StoreSearchPause pause = new StoreSearchPause();
        private readonly DispatcherTimer ticker;
        private int keyIndex;
        private int resultIndex;
        private bool caps;
        private bool waitingForResults;
        private bool focusResultsOnArrival;

        public StoreSearch(LiveState live, StoreClient client, Func<string> country, Func<StoreGame, bool> owned,
            Action<List<StoreTile>> loadPictures, InputRouter input, Func<bool> canType, Dispatcher dispatcher)
        {
            this.live = live;
            this.client = client;
            this.country = country;
            this.owned = owned;
            this.loadPictures = loadPictures;
            this.input = input;
            this.canType = canType;
            this.dispatcher = dispatcher;
            live.StoreSearchVisibility = Visibility.Collapsed;
            ticker = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
            ticker.Tick += (s, e) =>
            {
                if (pause.Due(DateTime.UtcNow)) Ask(Model.Text);
            };
        }

        public event Action Changed;

        public event Action<StoreTile> ResultRequested;

        public StoreSearchModel Model { get; } = new StoreSearchModel();

        public bool IsOpen { get; private set; }

        public bool Active => IsOpen && canType();

        public int ResultIndex => Model.Zone == StoreSearchZone.Results ? resultIndex : -1;

        public HintPlace HintPlace => Model.Zone == StoreSearchZone.Results ? HintPlace.StoreSearchResults : HintPlace.StoreSearchKeys;

        public void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            caps = true;
            SwitchCaps();
            Model.Text = "";
            Model.Note = null;
            Model.Results.Tiles.Clear();
            Model.Zone = StoreSearchZone.Keys;
            waitingForResults = false;
            focusResultsOnArrival = false;
            keyIndex = ChatKeyboard.Under(Model.Keys, 1, 0.5, 0);
            resultIndex = 0;
            pause.Ask();
            input.TextEntry = this;
            live.StoreSearchVisibility = Visibility.Visible;
            ticker.Start();
            ShowFocus();
            NagiLog.Info("Store: search opened");
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            ticker.Stop();
            pause.Ask();
            if (input.TextEntry == this) input.TextEntry = null;
            live.StoreSearchVisibility = Visibility.Collapsed;
            Changed?.Invoke();
        }

        // The page opened from a result closed: typing goes to the search again.
        public void Resume()
        {
            if (IsOpen) input.TextEntry = this;
        }

        public void Handle(NagiInput nagiInput)
        {
            var press = nagiInput.Kind == InputKind.Press;
            switch (nagiInput.Action)
            {
                case NagiAction.Back:
                    if (press) Close();
                    return;
                case NagiAction.GameMenu:
                    Erase();
                    return;
                case NagiAction.Search:
                    Type(" ");
                    return;
                case NagiAction.Confirm:
                    if (!press) return;
                    if (Model.Zone == StoreSearchZone.Keys) Press(Model.Keys[keyIndex]);
                    else if (resultIndex < Model.Results.Tiles.Count) ResultRequested?.Invoke(Model.Results.Tiles[resultIndex]);
                    return;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    Move(nagiInput.Action);
                    return;
            }
        }

        public void Type(string text)
        {
            if (!IsOpen || string.IsNullOrEmpty(text)) return;
            if (caps && text.Length == 1 && char.IsLetter(text[0]))
            {
                text = text.ToUpper(Words.Culture);
                SwitchCaps();
            }

            var room = MaxText - Model.Text.Length;
            if (room <= 0) return;
            Model.Text += text.Length > room ? text.Substring(0, room) : text;
            QueueSearch();
        }

        public void Erase()
        {
            if (!IsOpen || Model.Text.Length == 0) return;
            var cut = char.IsLowSurrogate(Model.Text[Model.Text.Length - 1]) && Model.Text.Length > 1 ? 2 : 1;
            Model.Text = Model.Text.Substring(0, Model.Text.Length - cut);
            QueueSearch();
        }

        public void Submit()
        {
            if (!IsOpen) return;
            if (pause.Due(DateTime.MaxValue)) Ask(Model.Text);
            if (waitingForResults)
            {
                focusResultsOnArrival = true;
                return;
            }
            if (Model.Results.Tiles.Count == 0) return;
            Model.Zone = StoreSearchZone.Results;
            ShowFocus();
        }

        private void QueueSearch()
        {
            pause.Typed(DateTime.UtcNow);
            waitingForResults = !string.IsNullOrWhiteSpace(Model.Text);
            focusResultsOnArrival = false;
            if (Model.Results.Tiles.Count != 0) Model.Results.Tiles.Clear();
            Model.Note = waitingForResults ? Words.Say("NagiCoreTextSearchingSteam") : null;
            Model.Zone = StoreSearchZone.Keys;
            ShowFocus();
        }

        private void Press(ChatKey key)
        {
            if (key.Kind != ChatKeyKind.Send) input.Typed();
            switch (key.Kind)
            {
                case ChatKeyKind.Text:
                    Type(key.Text);
                    break;
                case ChatKeyKind.Caps:
                    SwitchCaps();
                    break;
                case ChatKeyKind.Space:
                    Type(" ");
                    break;
                case ChatKeyKind.Erase:
                    Erase();
                    break;
                case ChatKeyKind.Send:
                    Submit();
                    break;
            }
        }

        private void SwitchCaps()
        {
            caps = !caps;
            foreach (var key in Model.Keys)
            {
                if (key.Kind == ChatKeyKind.Text) key.Label = caps ? key.Text.ToUpper(Words.Culture) : key.Text;
                if (key.Kind == ChatKeyKind.Caps) key.IsOn = caps;
            }
        }

        private void Move(NagiAction action)
        {
            if (Model.Zone == StoreSearchZone.Keys)
            {
                var next = ChatKeyboard.Step(Model.Keys, keyIndex, action);
                if (next == ChatKeyboard.LeaveUp)
                {
                    if (Model.Results.Tiles.Count > 0) Model.Zone = StoreSearchZone.Results;
                }
                else if (next >= 0) keyIndex = next;
            }
            else if (action == NagiAction.MoveDown) Model.Zone = StoreSearchZone.Keys;
            else if (action == NagiAction.MoveLeft) resultIndex = Math.Max(0, resultIndex - 1);
            else if (action == NagiAction.MoveRight) resultIndex = Math.Min(Model.Results.Tiles.Count - 1, resultIndex + 1);

            ShowFocus();
        }

        private void Ask(string text)
        {
            var term = text.Trim();
            var ask = pause.Ask();
            if (term.Length == 0)
            {
                Show(new List<StoreGame>(), null);
                return;
            }

            client.Search("term=" + Uri.EscapeDataString(term), 0, country(), "search by name").ContinueWith(task =>
            {
                var page = task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? task.Result : null;
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!IsOpen || !pause.Latest(ask)) return;
                    if (page == null) Show(new List<StoreGame>(), Words.Say("NagiCoreTextSteamsSearchCantBeReachedRightNow"));
                    else Show(page.Games, page.Games.Count == 0 ? Words.Say("NagiCoreTextNoGamesFound") : null);
                    NagiLog.Info("Store: search answered, " + (page == null ? "unreachable" : page.Games.Count + " games"));
                }));
            });
        }

        private void Show(List<StoreGame> games, string note)
        {
            waitingForResults = false;
            var tiles = Model.Results.Tiles;
            var results = games.Select(game => new StoreTile(game, owned(game))).ToList();
            loadPictures(results);
            tiles.Clear();
            foreach (var tile in results) tiles.Add(tile);
            Model.Note = note;
            resultIndex = 0;
            if (tiles.Count == 0) Model.Zone = StoreSearchZone.Keys;
            else if (focusResultsOnArrival) Model.Zone = StoreSearchZone.Results;
            focusResultsOnArrival = false;
            ShowFocus();
        }

        private void ShowFocus()
        {
            for (var i = 0; i < Model.Keys.Count; i++) Model.Keys[i].IsFocused = Model.Zone == StoreSearchZone.Keys && i == keyIndex;
            var tiles = Model.Results.Tiles;
            if (tiles.Count > 0) resultIndex = Math.Max(0, Math.Min(tiles.Count - 1, resultIndex));
            for (var i = 0; i < tiles.Count; i++) tiles[i].IsFocused = Model.Zone == StoreSearchZone.Results && i == resultIndex;
            Changed?.Invoke();
        }
    }
}
