using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    public sealed class RecentGame
    {
        public int AppId { get; set; }
        public string Name { get; set; }
        public int TwoWeeksMinutes { get; set; }
        public int TotalMinutes { get; set; }
    }

    public sealed class FriendRecent
    {
        public DateTime At { get; set; }
        public List<RecentGame> Games { get; set; } = new List<RecentGame>();
        public int Failures { get; set; }
        public DateTime RetryAt { get; set; }
    }

    public static class SteamWeb
    {
        public const string Api = "https://api.steampowered.com/";

        public static object Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        public static object At(object node, params string[] path)
        {
            foreach (var key in path)
            {
                if (!(node is Dictionary<string, object> map) || !map.TryGetValue(key, out node)) return null;
            }

            return node;
        }

        public static long Number(object value)
        {
            if (value == null) return 0;
            return long.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        }

        public static string NameIn(IDictionary<ulong, FriendRecent> recent, uint appId) =>
            appId == 0 || recent == null ? null : recent.Values.SelectMany(r => r.Games).FirstOrDefault(g => g.AppId == appId && !string.IsNullOrWhiteSpace(g.Name))?.Name;

        public static List<RecentGame> RecentGames(object answer)
        {
            var games = At(answer, "response", "games") as IEnumerable;
            if (games == null) return new List<RecentGame>();
            return games.Cast<object>().Select(g => new RecentGame
            {
                AppId = (int)Number(At(g, "appid")),
                Name = Convert.ToString(At(g, "name"), CultureInfo.InvariantCulture),
                TwoWeeksMinutes = (int)Number(At(g, "playtime_2weeks")),
                TotalMinutes = (int)Number(At(g, "playtime_forever"))
            }).Where(g => g.AppId > 0).ToList();
        }
    }

    // Each friend's games of the last two weeks, asked in the background one friend at a time and kept in
    // friend-games.json per Steam account; asked again after six hours. A failure or rate limit doubles that
    // friend's wait, up to 5 minutes.
    public sealed class FriendGames
    {
        public static readonly TimeSpan Fresh = TimeSpan.FromHours(6);
        public static readonly TimeSpan Pace = TimeSpan.FromSeconds(3);
        public static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(5);

        private readonly SteamConnection connection;
        private readonly SteamFriends friends;
        private readonly string path;
        private readonly Func<DateTime> now;
        private readonly object gate = new object();
        private Dictionary<string, Dictionary<string, FriendRecent>> accounts;
        private bool walking;
        private int saveCount;

        public FriendGames(SteamConnection connection, SteamFriends friends, string path, Func<DateTime> now = null)
        {
            this.connection = connection;
            this.friends = friends;
            this.path = path;
            this.now = now ?? (() => DateTime.UtcNow);
            accounts = Load(path);
            connection.Changed += Walk;
        }

        public event Action Changed;

        public Dictionary<ulong, FriendRecent> Snapshot()
        {
            var me = connection.Login?.SteamId ?? 0;
            lock (gate)
            {
                if (me == 0 || !accounts.TryGetValue(me.ToString(CultureInfo.InvariantCulture), out var mine)) return new Dictionary<ulong, FriendRecent>();
                return mine.Where(p => ulong.TryParse(p.Key, out _)).ToDictionary(p => ulong.Parse(p.Key, CultureInfo.InvariantCulture), p => p.Value);
            }
        }

        public static bool Due(FriendRecent recent, DateTime at) =>
            recent == null || (recent.Failures > 0 ? at >= recent.RetryAt : at - recent.At >= Fresh);

        public static TimeSpan WaitAfter(int failures) =>
            TimeSpan.FromSeconds(Math.Min(MaxWait.TotalSeconds, 15 * Math.Pow(2, Math.Max(0, failures - 1))));

        private void Walk()
        {
            if (connection.State != SteamState.Online || !friends.HasList) return;
            lock (gate)
            {
                if (walking) return;
                walking = true;
            }

            Task.Run(WalkAsync);
        }

        private async Task WalkAsync()
        {
            var asked = 0;
            try
            {
                while (connection.State == SteamState.Online)
                {
                    var me = connection.Login?.SteamId ?? 0;
                    if (me == 0) break;
                    var known = Snapshot();
                    var at = now();
                    var next = friends.List().Select(f => f.SteamId).FirstOrDefault(id => Due(known.TryGetValue(id, out var r) ? r : null, at));
                    if (next == 0) break;
                    await Ask(me, next, known.TryGetValue(next, out var old) ? old : null).ConfigureAwait(false);
                    asked++;
                    await Task.Delay(Pace).ConfigureAwait(false);
                }
            }
            catch (Exception e)
            {
                NagiLog.Error("Steam friends: the recent games walk stopped", e);
            }
            finally
            {
                lock (gate) walking = false;
                if (asked > 0)
                {
                    Save();
                    NagiLog.Info("Steam friends: recent games asked for " + asked + (asked == 1 ? " friend" : " friends"));
                }
            }
        }

        private async Task Ask(ulong me, ulong friend, FriendRecent old)
        {
            var answer = await connection.WebGetAsync(token => SteamWeb.Api + "IPlayerService/GetRecentlyPlayedGames/v1/?access_token=" + Uri.EscapeDataString(token)
                + "&steamid=" + friend, "a friend's recent games").ConfigureAwait(false);
            FriendRecent recent;
            if (answer.Answered) recent = new FriendRecent { At = now(), Games = SteamWeb.RecentGames(SteamWeb.Parse(answer.Text)).Where(g => g.TwoWeeksMinutes > 0).ToList() };
            else
            {
                var failures = (old?.Failures ?? 0) + 1;
                recent = new FriendRecent { At = old?.At ?? DateTime.MinValue, Games = old?.Games ?? new List<RecentGame>(), Failures = failures, RetryAt = now() + WaitAfter(failures) };
            }

            lock (gate)
            {
                var key = me.ToString(CultureInfo.InvariantCulture);
                if (!accounts.TryGetValue(key, out var mine)) accounts[key] = mine = new Dictionary<string, FriendRecent>();
                mine[friend.ToString(CultureInfo.InvariantCulture)] = recent;
            }

            if (Interlocked.Increment(ref saveCount) % 10 == 0) Save();
            if (answer.Answered) connection.RaiseChanged();
            Changed?.Invoke();
        }

        private void Save()
        {
            string json;
            lock (gate) json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(accounts);
            try
            {
                File.WriteAllText(path, json);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Info("Steam friends: " + path + " could not be saved (" + e.GetType().Name + ")");
            }
        }

        private static Dictionary<string, Dictionary<string, FriendRecent>> Load(string path)
        {
            try
            {
                if (File.Exists(path))
                    return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, Dictionary<string, FriendRecent>>>(File.ReadAllText(path))
                        ?? new Dictionary<string, Dictionary<string, FriendRecent>>();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                NagiLog.Info("Steam friends: " + path + " unreadable (" + e.GetType().Name + ")");
            }

            return new Dictionary<string, Dictionary<string, FriendRecent>>();
        }
    }

    public sealed class FriendOfGame
    {
        public SteamFriend Friend { get; set; }
        public bool PlayingNow { get; set; }
        public int TotalMinutes { get; set; }
    }

    public static class GameFriends
    {
        // Playing now first, then those who played it in the last two weeks, each group by name.
        public static List<FriendOfGame> For(int appId, IEnumerable<SteamFriend> friends, IDictionary<ulong, FriendRecent> recent)
        {
            if (appId <= 0) return new List<FriendOfGame>();
            var list = new List<FriendOfGame>();
            foreach (var friend in friends)
            {
                var game = recent != null && recent.TryGetValue(friend.SteamId, out var r) ? r.Games.FirstOrDefault(g => g.AppId == appId) : null;
                var now = friend.InGame && friend.AppId == appId;
                if (!now && (game == null || game.TwoWeeksMinutes <= 0)) continue;
                list.Add(new FriendOfGame { Friend = friend, PlayingNow = now, TotalMinutes = game?.TotalMinutes ?? 0 });
            }

            return list.OrderBy(f => f.PlayingNow ? 0 : 1).ThenBy(f => f.Friend.Name ?? "", StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }
}
