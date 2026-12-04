using System;
using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    public sealed class SteamFriend
    {
        public ulong SteamId { get; set; }
        public string Name { get; set; }
        public string AvatarUrl { get; set; }

        // False while the player hides (Invisible, Offline): Steam then sends nobody's state.
        public bool StateKnown { get; set; }
        public FriendState State { get; set; }
        public uint AppId { get; set; }
        public string GameName { get; set; }
        public DateTime? LastOnline { get; set; }

        public bool InGame => StateKnown && State != FriendState.Offline && (AppId != 0 || GameName != null);

        public bool IsOnline => StateKnown && State != FriendState.Offline;
    }

    public enum FriendActivityKind { Online, Game }

    public static class FriendOrder
    {
        public static int Rank(SteamFriend friend)
        {
            if (friend.InGame) return 0;
            if (!friend.StateKnown) return 3;
            switch (friend.State)
            {
                case FriendState.Online: return 1;
                case FriendState.Away:
                case FriendState.Busy: return 2;
                default: return 3;
            }
        }

        public static List<SteamFriend> Sort(IEnumerable<SteamFriend> friends) =>
            friends.OrderBy(Rank).ThenBy(f => f.Name ?? "", StringComparer.CurrentCultureIgnoreCase).ToList();

        // Coming online already in a game counts as starting a game.
        public static FriendActivityKind? Activity(SteamFriend before, SteamFriend now)
        {
            if (!before.InGame && now.InGame) return FriendActivityKind.Game;
            if (!before.IsOnline && now.IsOnline) return FriendActivityKind.Online;
            return null;
        }
    }

    // The signed-in profile's Steam friends from Nagi's connection. Steam sends the friend list at logon; Nagi asks for
    // names, avatars and last seen. States come only from Steam's pushes once the session has a status: then Steam
    // pushes everyone online, then each change. Asking for Status as well answers every state as 0 (seen in Keven's
    // fork), so the request leaves it out. While reconnecting, friends keep their last state.
    public sealed class SteamFriends
    {
        private const uint ClientPersonaState = 766, ClientFriendsList = 767, ClientRequestFriendData = 815;
        private const uint DataFlags = 2 | 8 | 16 | 64 | 256;
        private const uint StatusFlag = 1;
        private const uint FriendRelationship = 3;
        private static readonly TimeSpan Burst = TimeSpan.FromSeconds(15);

        private sealed class Person
        {
            public ulong SteamId;
            public string Name;
            public string AvatarHash;
            public string GameName;
            public uint State;
            public uint AppId;
            public bool Pushed;
            public DateTime? LastLogoff;

            public Person Copy() => (Person)MemberwiseClone();
        }

        private readonly SteamConnection connection;
        private readonly object gate = new object();
        private readonly Dictionary<ulong, Person> people = new Dictionary<ulong, Person>();
        private HashSet<ulong> friends = new HashSet<ulong>();
        private bool hasList;
        private bool statesShown;
        private DateTime burstUntil = DateTime.MaxValue;

        public SteamFriends(SteamConnection connection)
        {
            this.connection = connection;
            connection.Received += OnPacket;
            connection.LoggedOn += () =>
            {
                StartOver();
                Request(null);
            };
            connection.StatusSet += () =>
            {
                lock (gate)
                {
                    statesShown = true;
                    burstUntil = DateTime.UtcNow + Burst;
                }
            };
            connection.LoginChanged += Clear;
        }

        // On the socket's thread; the pop-ups move it to the UI thread.
        public event Action<SteamFriend, FriendActivityKind> Activity;

        public bool HasList { get { lock (gate) return hasList; } }

        public List<SteamFriend> List()
        {
            lock (gate) return FriendOrder.Sort(friends.Select(id => ToFriend(people.TryGetValue(id, out var p) ? p : new Person { SteamId = id })));
        }

        public SteamFriend Self()
        {
            var me = connection.SteamId;
            lock (gate) return people.TryGetValue(me, out var p) ? ToFriend(p) : null;
        }

        // Not pushed means offline; while the player hides, nobody has a state.
        private SteamFriend ToFriend(Person p)
        {
            var known = statesShown || p.Pushed;
            return new SteamFriend
            {
                SteamId = p.SteamId,
                Name = p.Name,
                AvatarUrl = SteamRules.AvatarUrl(p.AvatarHash),
                StateKnown = known,
                State = known ? SteamRules.StateOf(p.State) : FriendState.Offline,
                AppId = known && p.State != 0 ? p.AppId : 0,
                GameName = known && p.State != 0 ? p.GameName : null,
                LastOnline = p.LastLogoff
            };
        }

        private void OnPacket(SteamPacket packet)
        {
            if (packet.EMsg == ClientFriendsList) OnList(SteamProto.Parse(packet.Body));
            else if (packet.EMsg == ClientPersonaState) OnPersonas(SteamProto.Parse(packet.Body));
        }

        private void OnList(SteamProto list)
        {
            var incremental = list.Bool(1);
            var added = new List<ulong>();
            int count;
            lock (gate)
            {
                if (!incremental) friends = new HashSet<ulong>();
                foreach (var entry in list.All(2).Select(SteamProto.Parse))
                {
                    var id = entry.U64(1);
                    if (!SteamRules.IsPerson(id)) continue;
                    if (entry.U32(2) == FriendRelationship)
                    {
                        if (friends.Add(id)) added.Add(id);
                    }
                    else friends.Remove(id);
                }

                hasList = true;
                count = friends.Count;
            }

            NagiLog.Info("Steam friends: " + (incremental ? "the list changed (" + added.Count + " added), " : "list: ") + count + " friends");
            Request(incremental ? added : null);
            connection.RaiseChanged();
        }

        private void OnPersonas(SteamProto message)
        {
            var withStatus = (message.U32(1) & StatusFlag) != 0;
            var me = connection.SteamId;
            var news = new List<KeyValuePair<SteamFriend, FriendActivityKind>>();
            lock (gate)
            {
                var burst = DateTime.UtcNow < burstUntil;
                foreach (var entry in message.All(2).Select(SteamProto.Parse))
                {
                    var id = entry.U64(1);
                    if (id == 0) continue;
                    people.TryGetValue(id, out var old);
                    var now = old?.Copy() ?? new Person { SteamId = id };
                    if (withStatus)
                    {
                        now.State = entry.U32(2);
                        now.AppId = entry.U32(3);
                        now.GameName = Clean(entry.Str(55));
                        now.Pushed = true;
                    }

                    if (entry.Has(15)) now.Name = Clean(entry.Str(15));
                    if (entry.Has(31)) now.AvatarHash = SteamRules.HexHash(entry.Bytes(31));
                    if (entry.Has(45) && entry.U32(45) != 0) now.LastLogoff = SteamRules.FromUnix(entry.U32(45));
                    people[id] = now;
                    if (burst || !withStatus || old == null || !old.Pushed || id == me || !friends.Contains(id)) continue;
                    var before = ToFriend(old);
                    var after = ToFriend(now);
                    var kind = FriendOrder.Activity(before, after);
                    if (kind != null) news.Add(new KeyValuePair<SteamFriend, FriendActivityKind>(after, kind.Value));
                }
            }

            connection.RaiseChanged();
            foreach (var item in news)
            {
                NagiLog.Info("Steam friends: a friend " + (item.Value == FriendActivityKind.Game ? "started a game" : "came online"));
                Activity?.Invoke(item.Key, item.Value);
            }
        }

        private void StartOver()
        {
            lock (gate)
            {
                statesShown = false;
                burstUntil = DateTime.UtcNow + Burst;
                foreach (var p in people.Values)
                {
                    p.State = 0;
                    p.AppId = 0;
                    p.GameName = null;
                    p.Pushed = false;
                }
            }
        }

        // Null asks for every friend and the player.
        private void Request(List<ulong> ids)
        {
            var me = connection.SteamId;
            if (me == 0) return;
            if (ids == null)
            {
                lock (gate)
                {
                    if (!hasList) return;
                    ids = friends.ToList();
                }

                ids.Add(me);
            }

            if (ids.Count == 0) return;
            var writer = new SteamProtoWriter().Varint(1, DataFlags);
            foreach (var id in ids) writer.Fixed64(2, id);
            _ = connection.SendAsync(ClientRequestFriendData, writer.ToArray());
        }

        private void Clear()
        {
            lock (gate)
            {
                people.Clear();
                friends = new HashSet<ulong>();
                hasList = false;
                statesShown = false;
                burstUntil = DateTime.MaxValue;
            }

            connection.RaiseChanged();
        }

        private static string Clean(string text)
        {
            if (text == null) return null;
            text = text.Trim();
            return text.Length == 0 ? null : text;
        }
    }
}
