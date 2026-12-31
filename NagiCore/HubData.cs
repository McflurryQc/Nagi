using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    internal sealed class HubCard
    {
        public Widget Id;
        public Guid GameId;
        public string Title, Detail, Art;
        public double[] Bars;
        public double Progress;
        public StorageVolume Drive;
        public ulong Friend;
        public string DiscordId;
        public int DiscordSession;
        public MediaTrack Track;
        public DiscordItem Voice;

        public bool SameConversation(HubCard other) => other != null && Friend == other.Friend &&
            DiscordId == other.DiscordId && DiscordSession == other.DiscordSession;
        public StoreGame Offer;
        public Capture[] Captures;
        public SteamFriend[] Playing;
        public ReplayPreview Replay;

        internal bool SameDisplay(HubCard previous)
        {
            if (ReferenceEquals(this, previous)) return true;
            if (previous == null || Id != previous.Id || Title != previous.Title || Detail != previous.Detail ||
                Art != previous.Art || GameId != previous.GameId || Progress != previous.Progress ||
                !SameConversation(previous) || Voice?.Avatar != previous.Voice?.Avatar) return false;
            // A new track brings a new card, with its own artwork.
            if (Id == Widget.Music) return false;
            // Cards are read again on each visit, so everything a tile draws is compared.
            return Running == previous.Running && VoiceState == previous.VoiceState && Offer?.Picture == previous.Offer?.Picture &&
                Same(Bars, previous.Bars) && Same(Captures?.Select(c => c.Path), previous.Captures?.Select(c => c.Path)) &&
                Same(Playing?.Select(f => new { f.SteamId, f.Name, f.AppId, f.AvatarUrl }),
                    previous.Playing?.Select(f => new { f.SteamId, f.Name, f.AppId, f.AvatarUrl })) &&
                (Drive == null ? previous.Drive == null : previous.Drive != null && Drive.Id == previous.Drive.Id &&
                    Drive.Label == previous.Drive.Label && Drive.Root == previous.Drive.Root &&
                    Drive.Total == previous.Drive.Total && Drive.Available == previous.Drive.Available) &&
                (Replay == null ? previous.Replay == null : Replay.SameDisplay(previous.Replay));
        }

        private static bool Same<T>(IEnumerable<T> one, IEnumerable<T> other) =>
            one == null ? other == null : other != null && one.SequenceEqual(other);

        public string VoiceState;
        // Continue's button says Play or Return to game.
        public bool Running;

        public HubCard(Widget id, string title, string detail = null)
        {
            Id = id;
            Title = title;
            Detail = detail;
        }

        public HubCard(Widget id, Game game, string detail = null) : this(id, game.Name, detail)
        {
            GameId = game.Id;
            Art = game.BackgroundImage ?? game.CoverImage;
        }
    }

    internal enum HubTarget { Play, Friends, Activity, Achievements, Details, Store, Viewer, News, Chat, Voice, Music, Storage, Battery, Replay }

    internal enum HubState { Board, GettingReady, NeedsSetup, NothingYet }

    // What Hub says about itself: the board with its hidden widgets, or the card that replaces an empty board.
    internal sealed class HubStatus
    {
        public const int RowLimit = 6;
        public HubState State;
        public bool Updating;
        public List<Widget> Hidden = new List<Widget>();
        public List<Widget> Rows = new List<Widget>();
        public int More;
        public bool NeedsAddon;

        public string Key => State + "|" + Updating + "|" + NeedsAddon + "|" + string.Join(",", Hidden) + "|" + string.Join(",", Rows);
    }

    internal static class HubData
    {
        public static readonly TimeSpan LibraryQuiet = TimeSpan.FromSeconds(2);
        public static readonly TimeSpan LibraryCeiling = TimeSpan.FromSeconds(10);

        // The widgets whose content comes from the Playnite library, read again when it changes.
        public static readonly Widget[] LibraryWidgets =
        {
            Widget.Continue, Widget.Suggestion, Widget.Short, Widget.Together, Widget.Week, Widget.Replay,
            Widget.Latest, Widget.Almost, Widget.News, Widget.Captures
        };

        // An import changes the library once per game: read once it goes quiet, and now and then while it lasts.
        public static DateTime LibraryReadAt(DateTime firstChange, DateTime lastChange)
        {
            var quiet = lastChange + LibraryQuiet;
            var ceiling = firstChange + LibraryCeiling;
            return quiet < ceiling ? quiet : ceiling;
        }

        // A widget still being read is neither shown nor hidden. An empty board waits for the library reads before
        // it says there is nothing, so a first visit doesn't flash the wrong message.
        public static HubStatus Status(IEnumerable<Widget> saved, ICollection<Widget> shown, ICollection<Widget> pending,
            bool updating, Func<Widget, bool> needsSetup, Func<Widget, bool> needsAddon)
        {
            var order = saved.ToList();
            var status = new HubStatus { Updating = updating };
            status.Hidden = order.Where(id => !shown.Contains(id) && !pending.Contains(id)).ToList();
            if (order.Any(shown.Contains)) status.State = HubState.Board;
            else if (updating || pending.Any(LibraryWidgets.Contains))
            {
                status.State = HubState.GettingReady;
                return status;
            }
            else status.State = status.Hidden.Any(needsSetup) ? HubState.NeedsSetup : HubState.NothingYet;
            status.NeedsAddon = status.Hidden.Any(needsAddon);
            status.Rows = status.Hidden.Take(HubStatus.RowLimit).ToList();
            status.More = status.Hidden.Count - status.Rows.Count;
            return status;
        }

        public static HubTarget Target(Widget id, bool details = false)
        {
            switch (id)
            {
                case Widget.Continue: return details ? HubTarget.Details : HubTarget.Play;
                case Widget.Friends: return HubTarget.Friends;
                case Widget.Week: return HubTarget.Activity;
                case Widget.Latest: case Widget.Almost: return HubTarget.Achievements;
                case Widget.Deals: case Widget.Upcoming: return HubTarget.Store;
                case Widget.Captures: return HubTarget.Viewer;
                case Widget.News: return HubTarget.News;
                case Widget.Messages: return HubTarget.Chat;
                case Widget.Voice: return HubTarget.Voice;
                case Widget.Music: return HubTarget.Music;
                case Widget.Storage: return HubTarget.Storage;
                case Widget.Battery: return HubTarget.Battery;
                case Widget.Replay: return HubTarget.Replay;
                case Widget.Short: case Widget.Together: case Widget.Suggestion: return HubTarget.Details;
                default: throw new ArgumentOutOfRangeException(nameof(id));
            }
        }

        internal static bool CanResume(DateTime loaded, DateTime now, string profile, string current,
            string country, string region, ulong account, ulong signedIn) =>
            now >= loaded && now - loaded < TimeSpan.FromMinutes(1) && loaded.Date == now.Date &&
            SameOwner(profile, current, country, region, account, signedIn);

        // The cards on screen still belong to this profile, Steam account and Store region, so they can stay while they are read again.
        internal static bool SameOwner(string profile, string current, string country, string region, ulong account, ulong signedIn) =>
            profile == current && country == region && account == signedIn;

        // A finished read replaces the cards it covers: what it found is shown, what it no longer finds goes.
        internal static bool Settle(Dictionary<Widget, HubCard> cards, IEnumerable<Widget> covered, IEnumerable<HubCard> found)
        {
            var kept = new Dictionary<Widget, HubCard>();
            foreach (var card in found) if (card != null) kept[card.Id] = card;
            var changed = false;
            foreach (var id in covered) if (!kept.ContainsKey(id)) changed |= cards.Remove(id);
            foreach (var card in kept.Values)
            {
                changed |= !cards.TryGetValue(card.Id, out var shown) || !card.SameDisplay(shown);
                cards[card.Id] = card;
            }
            return changed;
        }

        // Keeps the suggestion the player is looking at first, so reading again does not swap it.
        internal static List<HubCard> KeepShown(List<HubCard> picks, HubCard shown)
        {
            var index = shown == null ? -1 : picks.FindIndex(p => p.GameId == shown.GameId);
            if (index <= 0) return picks;
            var ordered = new List<HubCard>(picks);
            ordered.RemoveAt(index);
            ordered.Insert(0, picks[index]);
            return ordered;
        }

        public static bool Accept(bool active, System.Threading.CancellationToken token,
            string profile, string current, string country, string region, ulong account, ulong signedIn) =>
            active && !token.IsCancellationRequested && profile == current && country == region && account == signedIn;

        public static bool SocialAllowed(bool friendsVisible, bool signedIn, bool online) =>
            friendsVisible && signedIn && online;

        public static bool VoiceAllowed(bool friendsVisible, bool showDiscord, bool localVoice) =>
            friendsVisible && showDiscord && localVoice;

        public static HubCard Music(MediaTrack track) => string.IsNullOrWhiteSpace(track?.Title) ? null :
            new HubCard(Widget.Music, track.Title, string.Join(" · ", new[] { track.Artist, track.Player }
                .Where(value => !string.IsNullOrWhiteSpace(value)))) { Track = track };

        public static Game Resume(IEnumerable<Game> games) => games
            .Where(g => !g.Hidden && (g.IsRunning || g.IsInstalled && g.LastActivity.HasValue))
            .OrderByDescending(g => g.IsRunning).ThenByDescending(g => g.LastActivity).FirstOrDefault();

        public static IEnumerable<HubCard> Suggestions(Game[] games, Game current, DateTime now)
        {
            var recent = games.Where(g => !g.Hidden && g.Playtime > 0).OrderByDescending(g => g.Playtime).Take(10).ToList();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (current != null) seen.Add(current.Name);
            var candidates = games.Where(g => !g.Hidden && g.IsInstalled && g != current)
                .OrderBy(g => g.Name).ThenBy(g => g.Id).ToArray();
            foreach (Func<Game, List<Guid>> ids in new Func<Game, List<Guid>>[]
                { g => g.SeriesIds, g => g.DeveloperIds, g => g.GenreIds })
            {
                foreach (var source in recent)
                {
                    var tags = ids(source);
                    if (tags == null || tags.Count == 0) continue;
                    foreach (var game in candidates)
                    {
                        if (game.Name == source.Name || ids(game)?.Any(tags.Contains) != true || !seen.Add(game.Name)) continue;
                        yield return new HubCard(Widget.Suggestion, game, Words.Say("NagiCoreTextHubBecause", source.Name));
                    }
                }
            }
            foreach (var game in candidates.Where(g => g.Playtime >= 3600 && g.LastActivity <= now.AddDays(-45)))
                if (seen.Add(game.Name)) yield return new HubCard(Widget.Suggestion, game, MetaText.LastPlayed(game.LastActivity, now));
            foreach (var game in candidates.Where(g => g.Playtime == 0 && !g.LastActivity.HasValue && (g.CommunityScore ?? g.CriticScore) >= 80))
                if (seen.Add(game.Name)) yield return new HubCard(Widget.Suggestion, game, Words.Say("NagiCoreTextHubRated"));
        }

        public static bool Short(Game game, long seconds) => game.IsInstalled && !game.Hidden && game.Playtime == 0 &&
            !game.LastActivity.HasValue && seconds > 0 && seconds <= 18000;

        public static double[] Week(IEnumerable<PlaySession> sessions, DateTime today)
        {
            var start = today.Date.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            var values = new double[7];
            foreach (var s in sessions)
            {
                if (s.Start >= start.AddDays(7) || s.Seconds == 0) continue;
                var end = s.Seconds >= (ulong)(DateTime.MaxValue - s.Start).TotalSeconds ? DateTime.MaxValue : s.Start.AddSeconds(s.Seconds);
                if (end <= start) continue;
                for (int i = 0; i < 7; i++)
                {
                    var a = start.AddDays(i);
                    var b = a.AddDays(1);
                    values[i] += Math.Max(0, ((end < b ? end : b) - (s.Start > a ? s.Start : a)).TotalSeconds);
                }
            }
            return values;
        }

        public static IEnumerable<HubCard> Progress(IEnumerable<TrophySet> sets, IDictionary<Guid, Game> games)
        {
            var visible = sets.Where(t => t.Total > 0 && games.ContainsKey(t.GameId)).ToList();
            var latest = visible.Where(t => t.LastUnlock.HasValue).OrderByDescending(t => t.LastUnlock).FirstOrDefault();
            if (latest != null)
            {
                var trophy = latest.Trophies.FirstOrDefault(t => t.Unlocked && t.UnlockedAt == latest.LastUnlock);
                if (trophy != null) yield return new HubCard(Widget.Latest, games[latest.GameId], latest.Name + " · " + latest.Count.Text)
                    { Title = trophy.Name, Progress = latest.Count.Fraction, Art = trophy.Icon };
            }
            var close = visible.Where(t => t.Total > t.Unlocked && t.Total - t.Unlocked <= 3)
                .OrderByDescending(t => t.Count.Fraction).FirstOrDefault();
            if (close != null) yield return new HubCard(Widget.Almost, games[close.GameId], close.Count.Text)
                { Progress = close.Count.Fraction };
        }

        public static bool Deal(StoreGame g, DateTime now) => g.Discount > 0 && !string.IsNullOrWhiteSpace(g.Price)
            && (!g.SaleEnds.HasValue || g.SaleEnds > now);

        public static DateTime? ReleaseDay(StoreGame game) => (game.ReleaseDate ?? Release(game.Release))?.Date;

        public static DateTime? Release(string date)
        {
            if (string.IsNullOrWhiteSpace(date)) return null;
            if (DateTime.TryParseExact(date, new[] { "MMM d, yyyy", "d MMM, yyyy", "d MMM yyyy", "yyyy-MM-dd", "MMMM d, yyyy" },
                CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out DateTime result)) return result;
            return null;
        }

        internal static HubCard Battery(ControllerBatteryShown status) => status?.Visible != true ? null :
            new HubCard(Widget.Battery, status.Name, string.Join(" · ", new[] { status.ConnectionText, status.ChargeText }
                .Where(value => !string.IsNullOrWhiteSpace(value)))) { Progress = status.Cells / 4d };

        internal static StorageVolume SelectedDrive(IReadOnlyList<StorageVolume> drives, string id, string path)
        {
            var chosen = drives.FirstOrDefault(d => d.Id == id);
            if (chosen != null) return chosen;
            var folder = StorageGame.LocalPath(path);
            return drives.SelectMany(d => d.Roots.Select(root => new { root, drive = d }))
                .Where(p => folder?.StartsWith(p.root, StringComparison.OrdinalIgnoreCase) == true)
                .OrderByDescending(p => p.root.Length).FirstOrDefault()?.drive ?? drives.FirstOrDefault();
        }
    }
}
