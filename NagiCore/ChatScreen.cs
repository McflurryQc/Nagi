using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Nagi.Core
{
    public enum ChatKeyKind { Text, Caps, Space, Erase, Send }

    public sealed class ChatKey : Observable
    {
        public const double Unit = 64;
        public const double Gap = 8;
        private string label;
        private bool isFocused;
        private bool isOn;

        public ChatKey(string text, ChatKeyKind kind, int row, int column, int span)
        {
            Text = text;
            Kind = kind;
            Row = row;
            Column = column;
            Span = span;
            label = text;
        }

        public string Text { get; }
        public ChatKeyKind Kind { get; }
        public int Row { get; }
        public int Column { get; }
        public int Span { get; }
        public double Width => Span * Unit + (Span - 1) * Gap;
        public double Center => Column + Span / 2.0;

        public string Label { get => label; set => Set(ref label, value); }
        public bool IsFocused { get => isFocused; set => Set(ref isFocused, value); }
        public bool IsOn { get => isOn; set => Set(ref isOn, value); }
    }

    // Nagi's on-screen keyboard: ten units a row, the last row Caps, !, Space, Erase and Send.
    public static class ChatKeyboard
    {
        public const int LeaveLeft = -1;
        public const int LeaveUp = -2;
        private static readonly string[] Rows = { "1234567890", "qwertyuiop", "asdfghjkl'", "zxcvbnm,.?" };

        public static List<ChatKey> Build(string submit = "NagiCoreTextSend")
        {
            var keys = new List<ChatKey>();
            for (var row = 0; row < Rows.Length; row++)
            {
                for (var column = 0; column < Rows[row].Length; column++) keys.Add(new ChatKey(Rows[row][column].ToString(), ChatKeyKind.Text, row, column, 1));
            }

            var last = Rows.Length;
            keys.Add(new ChatKey("⇧", ChatKeyKind.Caps, last, 0, 2));
            keys.Add(new ChatKey("!", ChatKeyKind.Text, last, 2, 1));
            keys.Add(new ChatKey(Words.Say("NagiCoreTextSpace"), ChatKeyKind.Space, last, 3, 4));
            keys.Add(new ChatKey("⌫", ChatKeyKind.Erase, last, 7, 1));
            keys.Add(new ChatKey(Words.Say(submit), ChatKeyKind.Send, last, 8, 2));
            return keys;
        }

        // The key a move lands on, or LeaveLeft / LeaveUp when it leaves the keyboard on that side.
        public static int Step(IReadOnlyList<ChatKey> keys, int index, NagiAction action)
        {
            var key = keys[index];
            var lastRow = keys.Max(k => k.Row);
            switch (action)
            {
                case NagiAction.MoveLeft:
                    if (key.Column == 0) return LeaveLeft;
                    return IndexOf(keys, k => k.Row == key.Row && k.Column + k.Span == key.Column, index);
                case NagiAction.MoveRight:
                    return IndexOf(keys, k => k.Row == key.Row && k.Column == key.Column + key.Span, index);
                case NagiAction.MoveUp:
                    if (key.Row == 0) return LeaveUp;
                    return Under(keys, key.Row - 1, key.Center, index);
                case NagiAction.MoveDown:
                    return key.Row == lastRow ? index : Under(keys, key.Row + 1, key.Center, index);
                default:
                    return index;
            }
        }

        public static int Under(IReadOnlyList<ChatKey> keys, int row, double center, int fallback) =>
            IndexOf(keys, k => k.Row == row && k.Column <= center && center < k.Column + k.Span, fallback);

        private static int IndexOf(IReadOnlyList<ChatKey> keys, Func<ChatKey, bool> match, int fallback)
        {
            for (var i = 0; i < keys.Count; i++)
            {
                if (match(keys[i])) return i;
            }

            return fallback;
        }
    }

    public sealed class ChatReply : Observable
    {
        private bool isFocused;

        public ChatReply(string text) => Text = text;

        public string Text { get; }
        public bool IsFocused { get => isFocused; set => Set(ref isFocused, value); }
    }

    public sealed class ChatRow : Observable
    {
        private string text;
        private string time;
        private bool sending;
        private bool failed;
        private bool isFocused;

        public ChatRow(long id, bool mine)
        {
            Id = id;
            Mine = mine;
        }

        public long Id { get; }
        public bool Mine { get; }
        public string Text { get => text; set => Set(ref text, value); }
        public string Time { get => time; set => Set(ref time, value); }
        public bool Sending { get => sending; set => Set(ref sending, value); }
        public bool Failed { get => failed; set => Set(ref failed, value); }
        public bool IsFocused { get => isFocused; set => Set(ref isFocused, value); }
    }

    public enum ChatZone { Keys, Replies, Messages }

    public sealed class ChatModel : Observable
    {
        private FriendFace face;
        private string name;
        private string line;
        private bool inGame;
        private IReadOnlyList<ChatRow> rows = new ChatRow[0];
        private string draft = "";
        private string status;
        private string notice;
        private bool newBelow;
        private ChatZone zone;

        public FriendFace Face { get => face; set => Set(ref face, value); }
        public string Name { get => name; set => Set(ref name, value); }
        public string Line { get => line; set => Set(ref line, value); }
        public bool InGame { get => inGame; set => Set(ref inGame, value); }
        public IReadOnlyList<ChatRow> Rows { get => rows; set => Set(ref rows, value); }
        public string Status { get => status; set => Set(ref status, value); }
        public string Notice { get => notice; set => Set(ref notice, value); }
        public bool NewBelow { get => newBelow; set => Set(ref newBelow, value); }
        public IReadOnlyList<ChatReply> Replies { get; } = ChatText.Replies.Select(r => new ChatReply(Words.Say(r))).ToList();
        public IReadOnlyList<ChatKey> Keys { get; } = ChatKeyboard.Build();
        public string Placeholder => Words.Say("NagiCoreTextWriteAMessage");

        public string Draft
        {
            get => draft;
            set
            {
                Set(ref draft, value);
                Notify(nameof(DraftEmpty));
            }
        }

        public bool DraftEmpty => string.IsNullOrEmpty(draft);

        public ChatZone Zone { get => zone; set => Set(ref zone, value); }
    }

    public static class ChatText
    {
        public static readonly string[] Replies = { "NagiCoreTextOnMyWay", "NagiCoreTextGiveMe5Minutes", "NagiCoreTextSoundsGood", "NagiCoreTextCantRightNowLater", "NagiCoreTextGG", "NagiCoreTextBrb" };

        public static string When(DateTime utc, DateTime now)
        {
            var local = utc.ToLocalTime();
            var time = local.ToString("t", Words.Culture);
            if (local.Date == now.Date) return time;
            if (local.Date == now.Date.AddDays(-1)) return Dates.WithTime(Words.Say("NagiCoreTextYesterday"), local);
            return Dates.DayAndTime(local, now);
        }
    }

    // A conversation with a Steam friend (NagiChatHost, shown through NagiLive.ChatVisibility), over whatever was on screen:
    // the friend at the top, the messages on the left, what is being written under them, quick replies and Nagi's
    // keyboard on the right. It takes every button but Guide while open; a physical keyboard writes into it.
    public sealed class ChatScreen : ITextEntry
    {
        public const string HostName = "NagiChatHost";
        public const string ScrollName = "NagiChatScroll";
        public const string RowsName = "NagiChatRows";
        private const int ReplyColumns = 2;

        private readonly LiveState live;
        private readonly SteamAccount steam;
        private readonly FriendsOnGames names;
        private readonly InputRouter input;
        private readonly Func<bool> inFront;
        private readonly ChatModel model = new ChatModel();
        private ContentControl host;
        private OverlayMotion transition;
        private ScrollViewer scroll;
        private ulong friend;
        private int keyIndex;
        private int replyIndex;
        private int rowIndex;
        private bool caps;
        private double fromBottom;
        private long newestShown;

        public ChatScreen(LiveState live, SteamAccount steam, FriendsOnGames names, InputRouter input, Func<bool> inFront)
        {
            this.live = live;
            this.steam = steam;
            this.names = names;
            this.input = input;
            this.inFront = inFront;
            live.ChatVisibility = Visibility.Collapsed;
            steam.Chat.Changed += () => Refresh();
            steam.Connection.Changed += () => Refresh();
            steam.Connection.LoginChanged += () => Close();
        }

        public event Action Closed;

        public event Action FocusMoved;

        public bool IsOpen { get; private set; }

        public HintPlace HintPlace
        {
            get
            {
                switch (model.Zone)
                {
                    case ChatZone.Replies: return HintPlace.ChatReplies;
                    case ChatZone.Messages:
                        if (FocusedRow?.Failed == true) return HintPlace.ChatRetry;
                        return steam.Chat.HistoryState(friend) == ChatHistoryState.Failed ? HintPlace.ChatLoadAgain : HintPlace.ChatMessages;
                    default: return HintPlace.ChatKeys;
                }
            }
        }

        private ChatRow FocusedRow => model.Zone == ChatZone.Messages && rowIndex < model.Rows.Count ? model.Rows[rowIndex] : null;

        public void Attach(Window window, MotionPublisher motion)
        {
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null)
            {
                NagiLog.Info($"Chat: the theme has no {HostName}");
                return;
            }

            host.Content = model;
            transition = new OverlayMotion(motion, host, () => live.ChatVisibility = Visibility.Collapsed);
        }

        public bool Owns(PadButton button) => Active && button != PadButton.Guide;

        public bool Active => IsOpen && inFront();

        public void Open(ulong friendId)
        {
            if (host == null || !steam.SignedIn || !SteamRules.IsPerson(friendId)) return;
            var alreadyOpen = IsOpen;
            friend = friendId;
            IsOpen = true;
            caps = false;
            fromBottom = 0;
            newestShown = 0;
            model.Draft = "";
            model.NewBelow = false;
            model.Rows = new ChatRow[0];
            model.Zone = ChatZone.Keys;
            keyIndex = ChatKeyboard.Under(model.Keys, 1, 0.5, 0);
            replyIndex = 0;
            steam.Chat.OnScreen = friend;
            if (steam.Chat.HistoryState(friend) != ChatHistoryState.Loaded) steam.Chat.Load(friend);
            steam.Chat.MarkRead(friend);
            input.TextEntry = this;
            live.ChatVisibility = Visibility.Visible;
            if (!alreadyOpen) transition.Show();
            Refresh();
            ShowFocus();
            host.Dispatcher.BeginInvoke(new Action(FindScroll), DispatcherPriority.Loaded);
            NagiLog.Info("Chat: a conversation opened");
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            steam.Chat.OnScreen = 0;
            if (input.TextEntry == this) input.TextEntry = null;
            transition.Hide();
            model.Draft = "";
            NagiLog.Info("Chat: the conversation closed");
            Closed?.Invoke();
        }

        public bool Handle(NagiInput nagiInput)
        {
            if (!IsOpen || !inFront()) return false;
            if (nagiInput.Action == NagiAction.QuickMenu) return false;
            var press = nagiInput.Kind == InputKind.Press;
            if (!press && nagiInput.Kind != InputKind.Repeat) return true;
            switch (nagiInput.Action)
            {
                case NagiAction.Back:
                    if (press) Close();
                    return true;
                case NagiAction.SwitchScreen:
                    if (press) OpenInSteam();
                    return true;
                case NagiAction.GameMenu:
                    Erase();
                    return true;
                case NagiAction.Search:
                    Type(" ");
                    return true;
                case NagiAction.LetterJump:
                    if (press) SwitchCaps();
                    return true;
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                    ScrollBy(nagiInput.Action == NagiAction.PreviousTab ? 1 : -1);
                    return true;
                case NagiAction.Confirm:
                    if (press) Confirm();
                    return true;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    Move(nagiInput.Action);
                    return true;
            }

            return true;
        }

        public void Type(string text)
        {
            if (!IsOpen || string.IsNullOrEmpty(text)) return;
            if (caps && text.Length == 1 && char.IsLetter(text[0]))
            {
                text = text.ToUpper(Words.Culture);
                SwitchCaps();
            }

            var room = SteamRules.MaxMessage - model.Draft.Length;
            if (room <= 0) return;
            model.Draft += text.Length > room ? text.Substring(0, room) : text;
        }

        public void Erase()
        {
            if (!IsOpen || model.Draft.Length == 0) return;
            var cut = char.IsLowSurrogate(model.Draft[model.Draft.Length - 1]) && model.Draft.Length > 1 ? 2 : 1;
            model.Draft = model.Draft.Substring(0, model.Draft.Length - cut);
        }

        public void Submit() => SendDraft();

        private void SendDraft()
        {
            if (!SteamRules.Sendable(model.Draft)) return;
            if (steam.Chat.Send(friend, model.Draft) == null) return;
            model.Draft = "";
            PinToBottom();
        }

        private void Confirm()
        {
            switch (model.Zone)
            {
                case ChatZone.Keys:
                    Press(model.Keys[keyIndex]);
                    break;
                case ChatZone.Replies:
                    if (steam.Chat.Send(friend, model.Replies[replyIndex].Text) != null) PinToBottom();
                    break;
                case ChatZone.Messages:
                    var row = FocusedRow;
                    if (row != null && row.Failed) steam.Chat.Retry(friend, row.Id);
                    else if (steam.Chat.HistoryState(friend) == ChatHistoryState.Failed) steam.Chat.Load(friend);
                    break;
            }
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
                    SendDraft();
                    break;
            }
        }

        private void SwitchCaps()
        {
            caps = !caps;
            foreach (var key in model.Keys)
            {
                if (key.Kind == ChatKeyKind.Text) key.Label = caps ? key.Text.ToUpper(Words.Culture) : key.Text;
                if (key.Kind == ChatKeyKind.Caps) key.IsOn = caps;
            }
        }

        private void Move(NagiAction action)
        {
            switch (model.Zone)
            {
                case ChatZone.Keys:
                    var next = ChatKeyboard.Step(model.Keys, keyIndex, action);
                    if (next == ChatKeyboard.LeaveUp)
                    {
                        model.Zone = ChatZone.Replies;
                        replyIndex = model.Keys[keyIndex].Center < 5 ? model.Replies.Count - ReplyColumns : model.Replies.Count - 1;
                    }
                    else if (next == ChatKeyboard.LeaveLeft) ToMessages();
                    else keyIndex = next;
                    break;
                case ChatZone.Replies:
                    MoveInReplies(action);
                    break;
                case ChatZone.Messages:
                    if (action == NagiAction.MoveRight) model.Zone = ChatZone.Keys;
                    else if (action == NagiAction.MoveUp && rowIndex > 0) rowIndex--;
                    else if (action == NagiAction.MoveDown && rowIndex < model.Rows.Count - 1) rowIndex++;
                    BringRowIntoView();
                    break;
            }

            ShowFocus();
        }

        private void MoveInReplies(NagiAction action)
        {
            var column = replyIndex % ReplyColumns;
            var count = model.Replies.Count;
            switch (action)
            {
                case NagiAction.MoveLeft:
                    if (column == 0) ToMessages();
                    else replyIndex--;
                    break;
                case NagiAction.MoveRight:
                    if (column < ReplyColumns - 1 && replyIndex + 1 < count) replyIndex++;
                    break;
                case NagiAction.MoveUp:
                    if (replyIndex >= ReplyColumns) replyIndex -= ReplyColumns;
                    break;
                case NagiAction.MoveDown:
                    if (replyIndex + ReplyColumns < count) replyIndex += ReplyColumns;
                    else
                    {
                        model.Zone = ChatZone.Keys;
                        keyIndex = ChatKeyboard.Under(model.Keys, 0, column == 0 ? 2.5 : 7.5, keyIndex);
                    }

                    break;
            }
        }

        private void ToMessages()
        {
            model.Zone = ChatZone.Messages;
            rowIndex = Math.Max(0, model.Rows.Count - 1);
            BringRowIntoView();
        }

        private void ShowFocus()
        {
            for (var i = 0; i < model.Keys.Count; i++) model.Keys[i].IsFocused = model.Zone == ChatZone.Keys && i == keyIndex;
            for (var i = 0; i < model.Replies.Count; i++) model.Replies[i].IsFocused = model.Zone == ChatZone.Replies && i == replyIndex;
            for (var i = 0; i < model.Rows.Count; i++) model.Rows[i].IsFocused = model.Zone == ChatZone.Messages && i == rowIndex;
            FocusMoved?.Invoke();
        }

        private void Refresh()
        {
            if (!IsOpen) return;
            ShowFriend();
            var messages = steam.Chat.Conversation(friend);
            var had = model.Rows.ToDictionary(r => r.Id);
            var now = DateTime.Now;
            var rows = messages.Select(m =>
            {
                if (!had.TryGetValue(m.Id, out var row)) row = new ChatRow(m.Id, m.Mine);
                row.Text = m.Text;
                row.Sending = m.State == ChatSendState.Sending;
                row.Failed = m.State == ChatSendState.Failed;
                row.Time = row.Sending ? Words.Say("NagiCoreTextSending") : row.Failed ? Words.Say("NagiCoreTextNotSent") : ChatText.When(m.At, now);
                return row;
            }).ToList();
            var newest = messages.Count == 0 ? 0 : messages.Max(m => m.Id);
            var arrived = newestShown != 0 && newest > newestShown && messages.Any(m => m.Id > newestShown && !m.Mine);
            newestShown = Math.Max(newestShown, newest);
            if (!model.Rows.Select(r => r.Id).SequenceEqual(rows.Select(r => r.Id))) model.Rows = rows;
            if (arrived && fromBottom > 1) model.NewBelow = true;
            rowIndex = Math.Min(rowIndex, Math.Max(0, rows.Count - 1));
            var state = steam.Chat.HistoryState(friend);
            model.Status = state == ChatHistoryState.Loading || state == ChatHistoryState.NotAsked ? (rows.Count == 0 ? Words.Say("NagiCoreTextLoadingMessages") : null)
                : state == ChatHistoryState.Failed ? Words.Say("NagiCoreTextMessagesCouldntBeLoaded")
                : rows.Count == 0 ? Words.Say("NagiCoreTextNoRecentMessages") : null;
            model.Notice = steam.Connection.State == SteamState.Reconnecting ? Words.Say("NagiCoreTextReconnectingToSteam") : null;
            KeepScroll();
            ShowFocus();
        }

        private void ShowFriend()
        {
            var found = steam.Friends.List().FirstOrDefault(f => f.SteamId == friend);
            if (found != null && found.InGame) found.GameName = names.GameNameOf(found);
            var shown = found ?? new SteamFriend { SteamId = friend, Name = Words.Say("NagiCoreTextSteamUser") };
            if (model.Face == null || model.Face.SteamId != friend || model.Face.Ring != FriendFace.RingOf(shown))
                model.Face = new FriendFace(shown, steam.Avatars);
            model.Name = shown.Name;
            model.Line = found == null ? null : FriendsText.StateLine(found, DateTime.Now);
            model.InGame = found != null && found.InGame;
        }

        private void FindScroll()
        {
            if (host == null || scroll != null) return;
            scroll = VisualTree.Named<ScrollViewer>(host, ScrollName);
            if (scroll == null) return;
            if (VisualTree.Named<ScrollViewer>(host, "NagiChatDraftScroll") is ScrollViewer draft)
            {
                draft.ScrollChanged += (s, e) =>
                {
                    if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0)
                        draft.ScrollToEnd();
                };
                draft.ScrollToEnd();
            }
            scroll.ScrollChanged += (s, e) =>
            {
                if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0)
                {
                    KeepScroll();
                    return;
                }

                fromBottom = Math.Max(0, scroll.ExtentHeight - scroll.ViewportHeight - scroll.VerticalOffset);
                if (fromBottom <= 1) model.NewBelow = false;
            };
            KeepScroll();
        }

        // The view stays at the newest message, or as far from it as the player scrolled back.
        private void KeepScroll()
        {
            if (scroll == null) return;
            if (fromBottom <= 1) scroll.ScrollToEnd();
            else scroll.ScrollToVerticalOffset(Math.Max(0, scroll.ExtentHeight - scroll.ViewportHeight - fromBottom));
        }

        private void PinToBottom()
        {
            fromBottom = 0;
            model.NewBelow = false;
            host?.Dispatcher.BeginInvoke(new Action(KeepScroll), DispatcherPriority.Loaded);
        }

        private void ScrollBy(int pagesBack)
        {
            if (scroll == null) return;
            var step = Math.Max(120, scroll.ViewportHeight * 0.8);
            scroll.ScrollToVerticalOffset(Math.Max(0, Math.Min(scroll.ScrollableHeight, scroll.VerticalOffset - pagesBack * step)));
        }

        private void BringRowIntoView()
        {
            if (host == null) return;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                var rows = VisualTree.Named<ItemsControl>(host, RowsName);
                if (rows?.ItemContainerGenerator.ContainerFromIndex(rowIndex) is FrameworkElement row) row.BringIntoView();
            }), DispatcherPriority.Loaded);
        }

        private void OpenInSteam()
        {
            try
            {
                Process.Start("steam://friends/message/" + friend);
                NagiLog.Info("Chat: opened in Steam");
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException)
            {
                NagiLog.Info("Chat: Steam's chat could not be opened (" + e.GetType().Name + ")");
            }
        }
    }
}
