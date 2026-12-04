using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace Nagi.Core
{
    public enum ChatSendState { Delivered, Sending, Failed }

    public sealed class ChatMessage
    {
        public long Id { get; set; }
        public ulong Friend { get; set; }
        public string Text { get; set; }
        public bool Mine { get; set; }
        public DateTime At { get; set; }
        public uint ServerTime { get; set; }
        public uint Ordinal { get; set; }
        public ChatSendState State { get; set; }

        public ChatMessage Copy() => (ChatMessage)MemberwiseClone();
    }

    public enum ChatHistoryState { NotAsked, Loading, Loaded, Failed }

    // What ChatStore needs from the Steam session; SteamConnection in Nagi, a fake in tests.
    public interface ISteamChatLink
    {
        ulong SteamId { get; }
        bool IsOnline { get; }
        event Action<string, SteamProto> Notified;
        event Action<SteamPacket> Received;
        event Action LoggedOn;
        event Action LoginChanged;
        Task<SteamWebAnswer> WebGetAsync(Func<string, string> urlFor, string what);
        Task<SteamWebAnswer> WebPostAsync(string url, IDictionary<string, string> fields, string what);
        Task<SteamPacket> CallAsync(string method, byte[] body, int timeoutMs);
        Task<bool> NotifyAsync(string method, byte[] body);
    }

    // Ported from Keven's Selene fork (ChatData.cs), see NOTICE.md. Steam chat with friends, kept in memory only:
    //   unread at each logon      IFriendMessagesService/GetActiveMessageSessions
    //   a conversation's history  IFriendMessagesService/GetRecentMessages (the 50 newest), when it opens
    //   new messages and echoes   FriendMessagesClient.IncomingMessage#1 (typing ignored)
    //   sending                   FriendMessages.SendMessage#1 (sending, then delivered or failed)
    //   marking read              FriendMessages.AckMessage#1, or the web's MarkOfflineMessagesRead while closed
    //   read elsewhere            the AckMessageEcho notification, then Steam's unread summary (EMsg 7523)
    // Messages that came while the session was closed count as unread at the next logon, without Arrived.
    // Never logged: what a message says or who it is with.
    public sealed class ChatStore
    {
        public const int Most = 50;
        private const uint UnreadSummary = 7523;

        private readonly ISteamChatLink link;
        private readonly Action<Action> post;
        private readonly Func<DateTime> now;
        private readonly object gate = new object();
        private readonly Dictionary<ulong, List<ChatMessage>> talks = new Dictionary<ulong, List<ChatMessage>>();
        private readonly Dictionary<ulong, int> unread = new Dictionary<ulong, int>();
        private readonly Dictionary<ulong, uint> newestTheirs = new Dictionary<ulong, uint>();
        private readonly Dictionary<ulong, ChatHistoryState> history = new Dictionary<ulong, ChatHistoryState>();
        private long lastId;
        private ulong onScreen;

        public ChatStore(ISteamChatLink link, Action<Action> post, Func<DateTime> now = null)
        {
            this.link = link;
            this.post = post;
            this.now = now ?? (() => DateTime.UtcNow);
            link.Notified += OnNotified;
            link.Received += OnPacket;
            link.LoggedOn += () =>
            {
                lock (gate) history.Clear();
                Task.Run(LoadUnreadAsync);
            };
            link.LoginChanged += Clear;
        }

        public event Action Changed;

        // A friend's live message, not one of yours and not history: for the pop-up.
        public event Action<ChatMessage> Arrived;

        // The conversation on screen: its messages are read as they come and give no pop-up.
        public ulong OnScreen
        {
            get { lock (gate) return onScreen; }
            set { lock (gate) onScreen = value; }
        }

        public List<ChatMessage> Conversation(ulong friend)
        {
            lock (gate) return talks.TryGetValue(friend, out var list) ? list.Select(m => m.Copy()).ToList() : new List<ChatMessage>();
        }

        public int Unread(ulong friend)
        {
            lock (gate) return unread.TryGetValue(friend, out var count) ? count : 0;
        }

        public int UnreadFriends
        {
            get { lock (gate) return unread.Count(u => u.Value > 0); }
        }

        public ChatHistoryState HistoryState(ulong friend)
        {
            lock (gate) return history.TryGetValue(friend, out var state) ? state : ChatHistoryState.NotAsked;
        }

        public void Load(ulong friend)
        {
            var me = link.SteamId;
            if (!SteamRules.IsPerson(friend) || me == 0) return;
            lock (gate)
            {
                if (HistoryStateLocked(friend) == ChatHistoryState.Loading) return;
                history[friend] = ChatHistoryState.Loading;
            }

            RaiseChanged();
            Task.Run(async () =>
            {
                var answer = await link.WebGetAsync(token => SteamWeb.Api + "IFriendMessagesService/GetRecentMessages/v1/?access_token="
                    + Uri.EscapeDataString(token) + "&steamid1=" + me + "&steamid2=" + friend + "&count=" + Most
                    + "&most_recent_conversation=false", "chat history").ConfigureAwait(false);
                var loaded = answer.Answered ? ParseHistory(answer.Text, friend, SteamRules.AccountId(me)) : null;
                ApplyHistory(friend, loaded);
            });
        }

        public void ApplyHistory(ulong friend, List<ChatMessage> loaded)
        {
            lock (gate)
            {
                if (loaded == null)
                {
                    history[friend] = ChatHistoryState.Failed;
                }
                else
                {
                    history[friend] = ChatHistoryState.Loaded;
                    foreach (var m in loaded) m.Id = ++lastId;
                    talks.TryGetValue(friend, out var had);
                    talks[friend] = Merge(loaded, had);
                    var theirs = loaded.Where(m => !m.Mine).Select(m => m.ServerTime).DefaultIfEmpty(0u).Max();
                    if (theirs > Newest(friend)) newestTheirs[friend] = theirs;
                }
            }

            NagiLog.Info(loaded == null ? "Chat: the history could not be loaded" : "Chat: history of " + loaded.Count + " message(s)");
            RaiseChanged();
        }

        public static List<ChatMessage> ParseHistory(string json, ulong friend, uint myAccount)
        {
            var data = SteamWeb.Parse(json);
            if (SteamWeb.At(data, "response") == null) return null;
            var list = new List<ChatMessage>();
            if (!(SteamWeb.At(data, "response", "messages") is IEnumerable messages)) return list;
            foreach (var m in messages)
            {
                var at = (uint)SteamWeb.Number(SteamWeb.At(m, "timestamp"));
                list.Add(new ChatMessage
                {
                    Friend = friend,
                    Mine = (uint)SteamWeb.Number(SteamWeb.At(m, "accountid")) == myAccount,
                    Text = SteamRules.PlainText(Convert.ToString(SteamWeb.At(m, "message"), CultureInfo.InvariantCulture)),
                    ServerTime = at,
                    Ordinal = (uint)SteamWeb.Number(SteamWeb.At(m, "ordinal")),
                    At = SteamRules.FromUnix(at)
                });
            }

            return Order(list);
        }

        // The history, plus what it doesn't hold yet: yours being sent or failed, and pushes newer than it.
        public static List<ChatMessage> Merge(List<ChatMessage> loaded, List<ChatMessage> had)
        {
            var all = loaded.ToList();
            if (had != null)
            {
                var newest = loaded.Count > 0 ? loaded.Max(m => m.ServerTime) : 0;
                foreach (var m in had)
                {
                    if (m.State != ChatSendState.Delivered)
                    {
                        all.Add(m);
                        continue;
                    }

                    var known = loaded.Any(h => h.ServerTime == m.ServerTime && h.Mine == m.Mine && (h.Ordinal == m.Ordinal || h.Text == m.Text));
                    if (!known && m.ServerTime >= newest) all.Add(m);
                }
            }

            return Trim(Order(all));
        }

        // Steam's time and order; yours still being sent go last, as written.
        private static List<ChatMessage> Order(List<ChatMessage> list) =>
            list.OrderBy(m => m.ServerTime == 0 ? uint.MaxValue : m.ServerTime).ThenBy(m => m.Ordinal).ThenBy(m => m.At).ThenBy(m => m.Id).ToList();

        private static List<ChatMessage> Trim(List<ChatMessage> list)
        {
            var extra = list.Count(m => m.State == ChatSendState.Delivered) - Most;
            if (extra <= 0) return list;
            var kept = new List<ChatMessage>();
            foreach (var m in list)
            {
                if (extra > 0 && m.State == ChatSendState.Delivered)
                {
                    extra--;
                    continue;
                }

                kept.Add(m);
            }

            return kept;
        }

        private async Task LoadUnreadAsync()
        {
            var answer = await link.WebGetAsync(token => SteamWeb.Api + "IFriendMessagesService/GetActiveMessageSessions/v1/?access_token="
                + Uri.EscapeDataString(token) + "&only_sessions_with_messages=true", "unread messages").ConfigureAwait(false);
            if (answer.Answered) ApplySessions(answer.Text);
        }

        public void ApplySessions(string json)
        {
            var data = SteamWeb.Parse(json);
            if (SteamWeb.At(data, "response") == null) return;
            var fresh = new Dictionary<ulong, int>();
            var newest = new Dictionary<ulong, uint>();
            foreach (var session in SteamWeb.At(data, "response", "message_sessions") as IEnumerable ?? new object[0])
            {
                var account = SteamWeb.Number(SteamWeb.At(session, "accountid_friend"));
                if (account <= 0) continue;
                var friend = SteamRules.SteamIdBase + (ulong)account;
                var count = (int)SteamWeb.Number(SteamWeb.At(session, "unread_message_count"));
                if (count > 0) fresh[friend] = count;
                newest[friend] = (uint)SteamWeb.Number(SteamWeb.At(session, "last_message"));
            }

            ulong open;
            lock (gate)
            {
                unread.Clear();
                foreach (var u in fresh) unread[u.Key] = u.Value;
                foreach (var n in newest)
                {
                    if (n.Value > Newest(n.Key)) newestTheirs[n.Key] = n.Value;
                }

                open = onScreen;
            }

            NagiLog.Info("Chat: " + fresh.Count + " conversation(s) with unread messages");
            RaiseChanged();
            if (open != 0 && fresh.ContainsKey(open)) post(() => MarkRead(open));
        }

        // Read in Nagi and in Steam: when the conversation opens, or a message comes into it while open.
        public void MarkRead(ulong friend)
        {
            uint upTo;
            lock (gate)
            {
                if (!unread.TryGetValue(friend, out var count) || count == 0) return;
                unread.Remove(friend);
                upTo = Newest(friend);
            }

            RaiseChanged();
            if (upTo == 0) upTo = SteamRules.ToUnix(now());
            Task.Run(async () =>
            {
                var acked = link.IsOnline && await link.NotifyAsync("FriendMessages.AckMessage#1",
                    new SteamProtoWriter().Fixed64(1, friend).Varint(2, upTo).ToArray()).ConfigureAwait(false);
                if (acked)
                {
                    NagiLog.Info("Chat: read");
                    return;
                }

                var answer = await link.WebPostAsync(SteamWeb.Api + "IFriendMessagesService/MarkOfflineMessagesRead/v1/",
                    new Dictionary<string, string> { ["steamid_friend"] = friend.ToString(CultureInfo.InvariantCulture) }, "mark read").ConfigureAwait(false);
                NagiLog.Info(answer.Answered ? "Chat: read over the web" : "Chat: could not mark read");
            });
        }

        // Yours, shown at once as sending; null when there is nothing to send.
        public ChatMessage Send(ulong friend, string text)
        {
            if (!SteamRules.IsPerson(friend) || !SteamRules.Sendable(text)) return null;
            ChatMessage m;
            lock (gate)
            {
                m = new ChatMessage { Id = ++lastId, Friend = friend, Mine = true, Text = text.Trim(), At = now(), State = ChatSendState.Sending };
                if (!talks.TryGetValue(friend, out var list)) talks[friend] = list = new List<ChatMessage>();
                list.Add(m);
            }

            RaiseChanged();
            Deliver(m);
            return m.Copy();
        }

        public void Retry(ulong friend, long id)
        {
            ChatMessage m;
            lock (gate)
            {
                m = talks.TryGetValue(friend, out var list) ? list.FirstOrDefault(x => x.Id == id && x.State == ChatSendState.Failed) : null;
                if (m == null) return;
                m.State = ChatSendState.Sending;
            }

            RaiseChanged();
            Deliver(m);
        }

        private void Deliver(ChatMessage m)
        {
            string text;
            lock (gate) text = m.Text;
            var body = new SteamProtoWriter().Fixed64(1, m.Friend).Int(2, 1).String(3, text).Bool(4, false).Bool(5, true).ToArray();
            Task.Run(async () =>
            {
                var answer = link.IsOnline ? await link.CallAsync("FriendMessages.SendMessage#1", body, 15000).ConfigureAwait(false) : null;
                Delivered(m, answer);
            });
        }

        private void Delivered(ChatMessage m, SteamPacket answer)
        {
            var ok = answer != null && answer.EResult == 1;
            lock (gate)
            {
                if (!ok)
                {
                    m.State = ChatSendState.Failed;
                }
                else
                {
                    var p = SteamProto.Parse(answer.Body);
                    var at = p.U32(2);
                    // Its echo may have come first, with the same time: it was this message.
                    if (at != 0 && talks.TryGetValue(m.Friend, out var list))
                        list.RemoveAll(x => !ReferenceEquals(x, m) && x.Mine && x.State == ChatSendState.Delivered && x.ServerTime == at && x.Text == m.Text);
                    m.State = ChatSendState.Delivered;
                    m.ServerTime = at != 0 ? at : SteamRules.ToUnix(now());
                    if (p.Has(3)) m.Ordinal = p.U32(3);
                }
            }

            NagiLog.Info(ok ? "Chat: a message was sent" : answer == null ? "Chat: a message was not sent (no session or no answer)"
                : "Chat: a message was refused (result " + answer.EResult + ")");
            RaiseChanged();
        }

        private void OnNotified(string name, SteamProto p)
        {
            if (name == "FriendMessagesClient.IncomingMessage#1")
            {
                OnIncoming(p);
            }
            else if (name.EndsWith("AckMessageEcho#1", StringComparison.Ordinal))
            {
                bool had;
                lock (gate) had = unread.Remove(p.U64(1));
                if (!had) return;
                NagiLog.Info("Chat: read on another device");
                RaiseChanged();
            }
        }

        public void OnIncoming(SteamProto p)
        {
            if (p.I32(2) != 1) return;
            var friend = p.U64(1);
            if (!SteamRules.IsPerson(friend)) return;
            var at = p.U32(5);
            var echo = p.Bool(7);
            var text = (p.Has(8) ? p.Str(8) : SteamRules.PlainText(p.Str(4))) ?? "";
            var m = new ChatMessage { Friend = friend, Mine = echo, Text = text.Trim(), ServerTime = at, Ordinal = p.U32(6), At = at != 0 ? SteamRules.FromUnix(at) : now() };
            var added = true;
            var readNow = false;
            lock (gate)
            {
                if (!talks.TryGetValue(friend, out var list)) talks[friend] = list = new List<ChatMessage>();
                if (echo)
                {
                    var mine = list.FirstOrDefault(x => x.Mine && x.State == ChatSendState.Delivered && x.ServerTime == at && x.Text == m.Text)
                        ?? list.FirstOrDefault(x => x.Mine && x.State == ChatSendState.Sending && x.Text == m.Text);
                    if (mine != null)
                    {
                        added = false;
                        if (mine.State == ChatSendState.Sending)
                        {
                            mine.State = ChatSendState.Delivered;
                            mine.ServerTime = at;
                            mine.Ordinal = m.Ordinal;
                        }
                    }
                }
                else if (list.Any(x => !x.Mine && x.ServerTime == at && x.Ordinal == m.Ordinal))
                {
                    added = false;
                }

                if (added)
                {
                    m.Id = ++lastId;
                    list.Add(m);
                    talks[friend] = Trim(Order(list));
                    if (!echo)
                    {
                        newestTheirs[friend] = Math.Max(at, Newest(friend));
                        unread[friend] = (unread.TryGetValue(friend, out var count) ? count : 0) + 1;
                        readNow = onScreen == friend;
                    }
                }
            }

            RaiseChanged();
            if (!added) return;
            NagiLog.Info(echo ? "Chat: your message from another device" : "Chat: a message arrived");
            if (echo) return;
            var copy = m.Copy();
            post(() =>
            {
                if (readNow) MarkRead(friend);
                try
                {
                    Arrived?.Invoke(copy);
                }
                catch (Exception e)
                {
                    NagiLog.Error("Chat: a message listener failed", e);
                }
            });
        }

        // Steam's unread summary after a new message or any read: who has unread messages, not how many.
        private void OnPacket(SteamPacket packet)
        {
            if (packet.EMsg != UnreadSummary) return;
            ApplyUnreadSummary(SteamProto.Parse(packet.Body));
        }

        public void ApplyUnreadSummary(SteamProto p)
        {
            var from = new HashSet<ulong>(p.Numbers(2).Select(account => SteamRules.SteamIdBase + account));
            var changed = false;
            lock (gate)
            {
                foreach (var gone in unread.Keys.Where(k => !from.Contains(k) && k != onScreen).ToList())
                {
                    unread.Remove(gone);
                    changed = true;
                }

                foreach (var friend in from.Where(f => f != onScreen && !unread.ContainsKey(f)))
                {
                    unread[friend] = 1;
                    changed = true;
                }
            }

            if (changed) RaiseChanged();
        }

        private void Clear()
        {
            lock (gate)
            {
                talks.Clear();
                unread.Clear();
                newestTheirs.Clear();
                history.Clear();
                onScreen = 0;
            }

            RaiseChanged();
        }

        private ChatHistoryState HistoryStateLocked(ulong friend) => history.TryGetValue(friend, out var state) ? state : ChatHistoryState.NotAsked;

        private uint Newest(ulong friend) => newestTheirs.TryGetValue(friend, out var at) ? at : 0;

        private void RaiseChanged() => post(() =>
        {
            try
            {
                Changed?.Invoke();
            }
            catch (Exception e)
            {
                NagiLog.Error("Chat: a change listener failed", e);
            }
        });
    }
}
