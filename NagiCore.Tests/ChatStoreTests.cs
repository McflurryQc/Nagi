using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Nagi.Core.Tests
{
    public class ChatStoreTests
    {
        private const ulong Me = 76561198000000000UL;
        private const ulong Sam = 76561198000000123UL;
        private static readonly uint SamAccount = SteamRules.AccountId(Sam);
        private static readonly uint MyAccount = SteamRules.AccountId(Me);

        private sealed class FakeLink : ISteamChatLink
        {
            public ulong SteamId => Me;
            public bool IsOnline { get; set; } = true;
            public Func<string, Task<SteamPacket>> Answer = method => Task.FromResult<SteamPacket>(null);
            public readonly List<string> Notifications = new List<string>();
            public event Action<string, SteamProto> Notified;
            public event Action<SteamPacket> Received;
            public event Action LoggedOn;
            public event Action LoginChanged;

            public Task<SteamWebAnswer> WebGetAsync(Func<string, string> urlFor, string what) => Task.FromResult(SteamWebAnswer.Failed(0));
            public Task<SteamWebAnswer> WebPostAsync(string url, IDictionary<string, string> fields, string what) => Task.FromResult(SteamWebAnswer.Ok("{}"));
            public Task<SteamPacket> CallAsync(string method, byte[] body, int timeoutMs) => Answer(method);

            public Task<bool> NotifyAsync(string method, byte[] body)
            {
                lock (Notifications) Notifications.Add(method);
                return Task.FromResult(true);
            }

            public void Push(string name, SteamProto p) => Notified?.Invoke(name, p);
            public void Packet(SteamPacket packet) => Received?.Invoke(packet);
            public void SignOut() => LoginChanged?.Invoke();
            public void Logon() => LoggedOn?.Invoke();
        }

        private static ChatStore NewStore(FakeLink link) => new ChatStore(link, action => action(), () => new DateTime(2026, 12, 4, 20, 0, 0, DateTimeKind.Utc));

        private static SteamProto Incoming(ulong friend, string text, uint at, uint ordinal = 0, bool echo = false, int type = 1) =>
            SteamProto.Parse(new SteamProtoWriter().Fixed64(1, friend).Int(2, type).String(4, text).Varint(5, at).Varint(6, ordinal).Bool(7, echo).ToArray());

        private static void WaitFor(Func<bool> done)
        {
            var clock = Stopwatch.StartNew();
            while (!done() && clock.ElapsedMilliseconds < 3000) Thread.Sleep(10);
            Assert.True(done());
        }

        private static string HistoryJson(params (uint account, uint at, string text)[] messages) =>
            "{\"response\":{\"messages\":[" + string.Join(",", messages.Select(m =>
                "{\"accountid\":" + m.account + ",\"timestamp\":" + m.at + ",\"message\":\"" + m.text + "\",\"ordinal\":0}")) + "]}}";

        [Fact]
        public void HistoryIsOrderedPlainAndKnowsWhoWroteIt()
        {
            var list = ChatStore.ParseHistory(HistoryJson((SamAccount, 200, "[b]later[/b]"), (MyAccount, 100, "first")), Sam, MyAccount);
            Assert.Equal(new[] { "first", "later" }, list.Select(m => m.Text));
            Assert.True(list[0].Mine);
            Assert.False(list[1].Mine);
            Assert.Empty(ChatStore.ParseHistory("{\"response\":{}}", Sam, MyAccount));
            Assert.Null(ChatStore.ParseHistory("not json", Sam, MyAccount));
        }

        [Fact]
        public void MergeKeepsWhatTheHistoryDoesNotHold()
        {
            var history = new List<ChatMessage>
            {
                new ChatMessage { Text = "a", ServerTime = 100 },
                new ChatMessage { Text = "b", ServerTime = 200, Mine = true }
            };
            var had = new List<ChatMessage>
            {
                new ChatMessage { Text = "b", ServerTime = 200, Mine = true },
                new ChatMessage { Text = "pushed", ServerTime = 300 },
                new ChatMessage { Text = "old push", ServerTime = 50 },
                new ChatMessage { Text = "sending", State = ChatSendState.Sending },
                new ChatMessage { Text = "failed", State = ChatSendState.Failed }
            };
            var merged = ChatStore.Merge(history, had);
            Assert.Equal(new[] { "a", "b", "pushed", "sending", "failed" }, merged.Select(m => m.Text));
        }

        [Fact]
        public void AConversationKeepsTheFiftyNewest()
        {
            var store = NewStore(new FakeLink());
            store.ApplyHistory(Sam, Enumerable.Range(1, 50).Select(i => new ChatMessage { Friend = Sam, Text = "m" + i, ServerTime = (uint)i }).ToList());
            store.OnIncoming(Incoming(Sam, "newest", 100));
            var talk = store.Conversation(Sam);
            Assert.Equal(ChatStore.Most, talk.Count);
            Assert.Equal("m2", talk.First().Text);
            Assert.Equal("newest", talk.Last().Text);
        }

        [Fact]
        public void TypingAndRepeatsAreIgnored()
        {
            var store = NewStore(new FakeLink());
            store.OnIncoming(Incoming(Sam, "", 100, type: 2));
            Assert.Empty(store.Conversation(Sam));
            store.OnIncoming(Incoming(Sam, "hi", 100, 1));
            store.OnIncoming(Incoming(Sam, "hi", 100, 1));
            Assert.Single(store.Conversation(Sam));
            Assert.Equal(1, store.Unread(Sam));
        }

        [Fact]
        public void AnEchoConfirmsTheMessageBeingSent()
        {
            var link = new FakeLink { Answer = method => new TaskCompletionSource<SteamPacket>().Task };
            var store = NewStore(link);
            store.Send(Sam, "on my way");
            Assert.Equal(ChatSendState.Sending, store.Conversation(Sam).Single().State);
            store.OnIncoming(Incoming(Sam, "on my way", 500, 3, echo: true));
            var mine = store.Conversation(Sam).Single();
            Assert.Equal(ChatSendState.Delivered, mine.State);
            Assert.Equal(500u, mine.ServerTime);
            Assert.Equal(0, store.Unread(Sam));
        }

        [Fact]
        public void SendingIsConfirmedOrFailsAndCanBeRetried()
        {
            var link = new FakeLink { Answer = method => Task.FromResult(new SteamPacket { EResult = 1, Body = new SteamProtoWriter().Varint(2, 700).ToArray() }) };
            var store = NewStore(link);
            Assert.Null(store.Send(Sam, "   "));
            store.Send(Sam, "hi");
            WaitFor(() => store.Conversation(Sam).Single().State == ChatSendState.Delivered);
            Assert.Equal(700u, store.Conversation(Sam).Single().ServerTime);

            link.IsOnline = false;
            var failing = store.Send(Sam, "later");
            WaitFor(() => store.Conversation(Sam).Last().State == ChatSendState.Failed);
            link.IsOnline = true;
            store.Retry(Sam, failing.Id);
            WaitFor(() => store.Conversation(Sam).Last().State == ChatSendState.Delivered);
        }

        [Fact]
        public void UnreadComesFromTheSessionsAndSteamsSummary()
        {
            var link = new FakeLink();
            var store = NewStore(link);
            store.ApplySessions("{\"response\":{\"message_sessions\":[{\"accountid_friend\":" + SamAccount + ",\"last_message\":900,\"unread_message_count\":2},{\"accountid_friend\":5,\"last_message\":800,\"unread_message_count\":0}]}}");
            Assert.Equal(2, store.Unread(Sam));
            Assert.Equal(1, store.UnreadFriends);

            var other = SteamRules.SteamIdBase + 77;
            link.Packet(new SteamPacket { EMsg = 7523, Body = new SteamProtoWriter().Varint(1, 1).Varint(2, 77).ToArray() });
            Assert.Equal(0, store.Unread(Sam));
            Assert.Equal(1, store.Unread(other));

            link.Push("FriendMessagesClient.AckMessageEcho#1", SteamProto.Parse(new SteamProtoWriter().Fixed64(1, other).ToArray()));
            Assert.Equal(0, store.UnreadFriends);
        }

        [Fact]
        public void TheConversationOnScreenIsReadAtOnceWithoutArrived()
        {
            var link = new FakeLink();
            var store = NewStore(link);
            var arrived = new List<ChatMessage>();
            store.Arrived += arrived.Add;
            store.OnScreen = Sam;
            store.OnIncoming(Incoming(Sam, "brb", 100));
            Assert.Equal(0, store.Unread(Sam));
            WaitFor(() => { lock (link.Notifications) return link.Notifications.Contains("FriendMessages.AckMessage#1"); });
            Assert.Single(arrived);

            store.OnScreen = 0;
            store.OnIncoming(Incoming(Sam, "back", 200));
            Assert.Equal(1, store.Unread(Sam));
        }

        [Fact]
        public void SigningOutForgetsEverything()
        {
            var link = new FakeLink();
            var store = NewStore(link);
            store.OnIncoming(Incoming(Sam, "hi", 100));
            link.SignOut();
            Assert.Empty(store.Conversation(Sam));
            Assert.Equal(0, store.UnreadFriends);
        }

        [Fact]
        public void TheLogNeverHoldsWhatWasSaidOrWithWhom()
        {
            const string Secret = "meet me at the bridge";
            var lines = new List<string>();
            Action<string> listen = line => { lock (lines) lines.Add(line); };
            NagiLog.Written += listen;
            try
            {
                var link = new FakeLink { Answer = method => Task.FromResult(new SteamPacket { EResult = 1, Body = new byte[0] }) };
                var store = NewStore(link);
                store.ApplyHistory(Sam, ChatStore.ParseHistory(HistoryJson((SamAccount, 100, Secret)), Sam, MyAccount));
                store.ApplySessions("{\"response\":{\"message_sessions\":[{\"accountid_friend\":" + SamAccount + ",\"last_message\":900,\"unread_message_count\":2}]}}");
                store.OnIncoming(Incoming(Sam, Secret, 300));
                store.MarkRead(Sam);
                store.Send(Sam, Secret);
                WaitFor(() => store.Conversation(Sam).Last().State == ChatSendState.Delivered);
            }
            finally
            {
                NagiLog.Written -= listen;
            }

            lock (lines)
            {
                Assert.Contains(lines, l => l.Contains("Chat: a message was sent"));
                Assert.DoesNotContain(lines, l => l.Contains(Secret) || l.Contains(Sam.ToString()) || l.Contains(SamAccount.ToString()));
            }
        }
    }
}
