using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace Nagi.Core
{
    public sealed class FriendProfile
    {
        public DateTime At { get; set; }
        public bool Failed { get; set; }
        public bool Public { get; set; }
        public int Level { get; set; }
        public int Badges { get; set; }
        public List<RecentGame> Recent { get; set; } = new List<RecentGame>();
    }

    // A friend's profile from the web API with Nagi's access token, loaded when opened and kept 24 hours; a failure can
    // be tried again after a minute. "Friends since" comes once per logon from the friend list, the only place Steam
    // gives it.
    public sealed class SteamProfiles
    {
        public static readonly TimeSpan Keep = TimeSpan.FromHours(24);
        public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1);

        private readonly SteamConnection connection;
        private readonly Func<DateTime> now;
        private readonly object gate = new object();
        private readonly Dictionary<ulong, FriendProfile> profiles = new Dictionary<ulong, FriendProfile>();
        private readonly HashSet<ulong> loading = new HashSet<ulong>();
        private Dictionary<ulong, DateTime> since = new Dictionary<ulong, DateTime>();

        public SteamProfiles(SteamConnection connection, Func<DateTime> now = null)
        {
            this.connection = connection;
            this.now = now ?? (() => DateTime.UtcNow);
            connection.LoggedOn += () => Task.Run(LoadFriendsSince);
            connection.LoginChanged += () =>
            {
                lock (gate)
                {
                    profiles.Clear();
                    since = new Dictionary<ulong, DateTime>();
                }
            };
        }

        public bool IsFresh(FriendProfile profile, DateTime at) =>
            profile != null && (profile.Failed ? at - profile.At < RetryAfter : at - profile.At < Keep);

        public void Load(ulong id, bool again = false)
        {
            lock (gate)
            {
                if (loading.Contains(id)) return;
                if (!again && profiles.TryGetValue(id, out var kept) && IsFresh(kept, now())) return;
                loading.Add(id);
            }

            NagiLog.Info("Steam profiles: loading a profile");
            Task.Run(() => LoadAsync(id));
        }

        public bool Loading(ulong id)
        {
            lock (gate) return loading.Contains(id);
        }

        public FriendProfile For(ulong id)
        {
            lock (gate) return profiles.TryGetValue(id, out var profile) ? profile : null;
        }

        public DateTime? FriendsSince(ulong id)
        {
            lock (gate) return since.TryGetValue(id, out var at) ? at : (DateTime?)null;
        }

        private async Task LoadAsync(ulong id)
        {
            var profile = new FriendProfile { At = now() };
            try
            {
                var sid = id.ToString(CultureInfo.InvariantCulture);
                var summary = await connection.WebGetAsync(t => SteamWeb.Api + "ISteamUserOAuth/GetUserSummaries/v2/?access_token=" + Uri.EscapeDataString(t) + "&steamids=" + sid, "profile summary").ConfigureAwait(false);
                var badges = await connection.WebGetAsync(t => SteamWeb.Api + "IPlayerService/GetBadges/v1/?access_token=" + Uri.EscapeDataString(t) + "&steamid=" + sid, "profile badges").ConfigureAwait(false);
                var recent = await connection.WebGetAsync(t => SteamWeb.Api + "IPlayerService/GetRecentlyPlayedGames/v1/?access_token=" + Uri.EscapeDataString(t) + "&steamid=" + sid + "&count=5", "profile recent games").ConfigureAwait(false);
                if (!summary.Answered && !badges.Answered && !recent.Answered) profile.Failed = true;
                else Fill(profile, SteamWeb.Parse(summary.Text), SteamWeb.Parse(badges.Text), SteamWeb.Parse(recent.Text));
            }
            catch (Exception e)
            {
                profile.Failed = true;
                NagiLog.Info("Steam profiles: a profile failed (" + e.GetType().Name + ")");
            }

            lock (gate)
            {
                profiles[id] = profile;
                loading.Remove(id);
            }

            connection.RaiseChanged();
        }

        public static void Fill(FriendProfile profile, object summary, object badges, object recent)
        {
            var players = (SteamWeb.At(summary, "players") ?? SteamWeb.At(summary, "response", "players")) as IEnumerable;
            var player = players?.Cast<object>().FirstOrDefault();
            profile.Public = SteamWeb.Number(SteamWeb.At(player, "communityvisibilitystate")) == 3;
            profile.Level = (int)SteamWeb.Number(SteamWeb.At(badges, "response", "player_level"));
            profile.Badges = (SteamWeb.At(badges, "response", "badges") as IEnumerable)?.Cast<object>().Count() ?? 0;
            profile.Recent = SteamWeb.RecentGames(recent).Where(g => g.TwoWeeksMinutes > 0).Take(5).ToList();
        }

        private async Task LoadFriendsSince()
        {
            var answer = await connection.WebGetAsync(t => SteamWeb.Api + "ISteamUserOAuth/GetFriendList/v1/?access_token=" + Uri.EscapeDataString(t), "friends since").ConfigureAwait(false);
            if (!answer.Answered) return;
            var root = SteamWeb.Parse(answer.Text);
            var list = (SteamWeb.At(root, "friends") ?? SteamWeb.At(root, "friendslist", "friends")) as IEnumerable;
            if (list == null) return;
            var map = new Dictionary<ulong, DateTime>();
            foreach (var friend in list)
            {
                var at = SteamWeb.Number(SteamWeb.At(friend, "friend_since"));
                if (ulong.TryParse(Convert.ToString(SteamWeb.At(friend, "steamid"), CultureInfo.InvariantCulture), out var id) && at > 0) map[id] = SteamRules.FromUnix(at);
            }

            lock (gate) since = map;
            NagiLog.Info("Steam profiles: friends-since dates for " + map.Count + " friends");
            connection.RaiseChanged();
        }
    }
}
