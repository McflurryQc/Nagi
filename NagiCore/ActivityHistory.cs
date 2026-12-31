using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public enum ActivityHistoryState { Ready, MissingAddon, Unreadable, Incomplete }
    public enum ActivityShelfKind { ThisWeek, MostPlayed, AllTime }

    public sealed class ActivityGame
    {
        private ActivityGame(Game game, Func<string, string> resolve)
        {
            Id = game.Id;
            Name = game.Name;
            Playtime = game.Playtime;
            LastPlayed = game.LastActivity;
            CoverPath = string.IsNullOrEmpty(game.CoverImage) ? null : resolve?.Invoke(game.CoverImage);
            BackdropPath = game.BackgroundImage;
        }

        public Guid Id { get; }
        public string Name { get; }
        internal ulong Playtime { get; }
        internal DateTime? LastPlayed { get; }
        internal string CoverPath { get; }
        internal string BackdropPath { get; }

        internal bool SameDisplay(ActivityGame other) =>
            Id == other.Id && Name == other.Name && CoverPath == other.CoverPath && LastPlayed == other.LastPlayed;

        public static bool IsVisible(Game game) => game != null && !game.Hidden;

        public static ActivityGame[] Capture(IEnumerable<Game> games, Func<string, string> resolve = null) =>
            games.Where(IsVisible).Select(game => new ActivityGame(game, resolve)).ToArray();
    }

    // Game updates can arrive on a worker. Only the dispatcher reads the library and replaces its snapshot.
    internal sealed class ActivityLibrary
    {
        private int revision;
        private int captured = -1;
        private ActivityGame[] snapshot;

        internal int Revision => Volatile.Read(ref revision);
        internal void Invalidate() => Interlocked.Increment(ref revision);

        internal ActivityGame[] Capture(IEnumerable<Game> games, Func<string, string> resolve)
        {
            var current = Revision;
            if (captured != current)
            {
                snapshot = ActivityGame.Capture(games, resolve);
                captured = current;
            }
            return snapshot;
        }

        internal static bool Changed(Game before, Game after) =>
            before.Hidden != after.Hidden || before.Name != after.Name || before.CoverImage != after.CoverImage ||
            before.BackgroundImage != after.BackgroundImage || before.LastActivity != after.LastActivity || before.Playtime != after.Playtime;
    }

    public sealed class ActivitySession
    {
        private readonly int occurrence;

        internal ActivitySession(ActivityGame game, PlaySession session, int occurrence)
        {
            Game = game;
            Start = session.Start;
            StartUtc = Start.ToUniversalTime();
            Seconds = session.Seconds;
            this.occurrence = occurrence;
        }

        internal ActivityGame Game { get; }
        public Guid GameId => Game.Id;
        public string Name => Game.Name;
        public DateTime Start { get; }
        public DateTime StartUtc { get; }
        public ulong Seconds { get; }
        public string Duration => MetaText.Duration(Seconds);

        public string When(DateTime now) => When(Start, now);

        internal static string When(DateTime start, DateTime now)
        {
            var days = (now.Date - start.Date).Days;
            var date = days == 0 ? Words.Say("NagiCoreTextToday") : days == 1 ? Words.Say("NagiCoreTextYesterday")
                : Dates.Day(start, now);
            return Dates.WithTime(date, start);
        }

        internal bool SameSession(ActivitySession other) =>
            GameId == other.GameId && StartUtc == other.StartUtc && Seconds == other.Seconds && occurrence == other.occurrence;

        internal bool SameDisplay(ActivitySession other) =>
            SameSession(other) && Start == other.Start && Game.SameDisplay(other.Game);
    }

    public sealed class ActivityArtwork
    {
        internal ActivityArtwork(BitmapSource image) => Image = image;

        public BitmapSource Image { get; }
        public bool Missing => Image == null;
    }

    public sealed class ActivityTile
    {
        private readonly ActivityGame game;
        private readonly int rank;
        private ActivityArtwork preparedArtwork;

        private static readonly PictureCache<BitmapSource> Covers = new PictureCache<BitmapSource>(64);

        internal ActivityTile(ActivityGame game, ulong seconds, ActivityShelfKind kind)
        {
            this.game = game;
            Seconds = seconds;
            Kind = kind;
        }

        internal ActivityTile(ActivityGame game, int rank)
        {
            this.game = game;
            this.rank = rank;
            Seconds = game.Playtime;
            Kind = ActivityShelfKind.AllTime;
        }

        internal ActivityTile(ActivityGame game, ActivityMilestone milestone)
        {
            this.game = game;
            Milestone = milestone;
        }

        internal ActivityTile(ReplayPreview replay)
        {
            game = replay.Top;
            Replay = replay;
            Seconds = replay.Seconds;
        }

        public ActivityMilestone Milestone { get; }
        public ReplayPreview Replay { get; }
        public Guid GameId => game.Id;
        public string Name => game.Name;
        public BitmapSource Cover => ReadCover(game, 240);
        // A priority binding uses prepared art immediately and loads other realized tiles on demand.
        public object PreparedArtwork => (object)preparedArtwork ?? DependencyProperty.UnsetValue;
        public ActivityArtwork Artwork => preparedArtwork ?? new ActivityArtwork(Cover);

        internal void PrepareArtwork() => preparedArtwork = Artwork;

        internal static BitmapSource ReadCover(ActivityGame game, int width)
        {
            var path = game.CoverPath;
            if (!ArtLoader.IsLocalFile(path)) return null;
            string key;
            try { key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks + "|" + width; }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return null; }
            lock (Covers)
            {
                var cached = Covers.Get(key);
                if (cached != null) return cached;
                var image = ArtLoader.Decode(path, width);
                Covers.Add(key, image);
                return image;
            }
        }
        public ulong Seconds { get; }
        public ActivityShelfKind Kind { get; }
        public string Duration => MetaText.Duration(Seconds);
        public string Caption => Replay?.Caption ?? Duration;

        internal bool SameDisplay(ActivityTile other) => Replay != null ? Replay.SameDisplay(other.Replay)
            : Seconds == other.Seconds && game.SameDisplay(other.game);

        internal bool SameSelection(ActivityTile other) => Replay != null ? Replay.When == other.Replay?.When : Milestone == null
            ? GameId == other.GameId : Milestone.SameEvent(other.Milestone);

        public string Detail
        {
            get
            {
                if (Replay != null) return Words.Say("NagiCoreTextReplayFavorite");
                switch (Kind)
                {
                    // The cover's caption already gives the playtime, so the focus line adds what it does not say.
                    case ActivityShelfKind.AllTime: return rank == 1 ? Words.Say("NagiCoreTextYourTopGame")
                        : Words.Say("NagiCoreTextRank0AllTime", rank);
                    case ActivityShelfKind.ThisWeek: return MetaText.LastPlayed(game.LastPlayed, DateTime.Now) ?? Words.Say("NagiCoreText0ThisWeek", Duration);
                    default: return MetaText.LastPlayed(game.LastPlayed, DateTime.Now) ?? Words.Say("NagiCoreText0PlayedInTheLast30Days", Duration);
                }
            }
        }
    }

    public sealed class ActivityHistory
    {
        internal const ulong MinimumSeconds = 60;
        internal const ulong ListedMinimumSeconds = 15 * 60;
        internal const int ListedCount = 10;

        private ActivityHistory(ActivityHistoryState state, ActivitySession[] sessions, DateTime weekStart, IReadOnlyList<ActivityGame> games)
        {
            State = state;
            AllTime = games.Where(game => game.Playtime > 0).OrderByDescending(game => game.Playtime)
                .ThenBy(game => game.Name, StringComparer.OrdinalIgnoreCase).ThenBy(game => game.Id)
                .Select((game, index) => new ActivityTile(game, index + 1)).ToArray();
            Sessions = sessions;
            MostPlayed = RankGames(sessions, ActivityShelfKind.MostPlayed);
            GamesPlayed = MostPlayed.Count;
            ThisWeek = RankGames(sessions.Where(s => s.Start >= weekStart), ActivityShelfKind.ThisWeek);
            Week = ThisWeek.Aggregate(0UL, (sum, tile) => AddSeconds(sum, tile.Seconds));
            Month = MostPlayed.Aggregate(0UL, (sum, tile) => AddSeconds(sum, tile.Seconds));
            var listed = sessions.Where(s => s.Seconds > ListedMinimumSeconds).ToArray();
            Recent = listed.Take(ListedCount).ToArray();
            Longest = listed.OrderByDescending(s => s.Seconds).Take(ListedCount).ToArray();
        }

        public ActivityHistoryState State { get; }
        public IReadOnlyList<ActivitySession> Sessions { get; }
        public IReadOnlyList<ActivityTile> AllTime { get; }
        public IReadOnlyList<ActivityTile> MostPlayed { get; }
        public IReadOnlyList<ActivityTile> ThisWeek { get; }
        public IReadOnlyList<ActivitySession> Recent { get; }
        public IReadOnlyList<ActivitySession> Longest { get; }

        internal ActivityHistory PrepareArtwork(int visibleCount, int[] firstVisible)
        {
            var shelves = new[] { ThisWeek, MostPlayed, AllTime };
            for (var row = 0; row < shelves.Length; row++)
            {
                var tiles = shelves[row];
                var first = Math.Min(firstVisible[row], Math.Max(0, tiles.Count - visibleCount));
                foreach (var tile in tiles.Skip(first).Take(visibleCount)) tile.PrepareArtwork();
            }

            return this;
        }
        public int GamesPlayed { get; }
        public ulong Week { get; }
        public ulong Month { get; }

        internal bool SameDisplay(ActivityHistory other)
        {
            if (other == null || State != other.State || Week != other.Week || Month != other.Month
                || AllTime.Count != other.AllTime.Count || Sessions.Count != other.Sessions.Count) return false;
            for (var i = 0; i < AllTime.Count; i++)
                if (!AllTime[i].SameDisplay(other.AllTime[i])) return false;
            for (var i = 0; i < Sessions.Count; i++)
                if (!Sessions[i].SameDisplay(other.Sessions[i])) return false;
            return true;
        }

        internal static ActivityHistory Unavailable(ActivityHistoryState state, IReadOnlyList<ActivityGame> games = null) =>
            new ActivityHistory(state, Array.Empty<ActivitySession>(), DateTime.MinValue, games ?? Array.Empty<ActivityGame>());

        public static ActivityHistory Read(PlaySessions source, IReadOnlyList<ActivityGame> games, DateTime today)
        {
            if (source == null) return Unavailable(ActivityHistoryState.MissingAddon, games);

            var rows = new List<ActivitySession>();
            var monthStart = today.Date.AddDays(-29);
            var weekStart = today.Date.AddDays(-6);
            var tomorrow = today.Date.AddDays(1);
            var errors = false;
            var readable = false;

            foreach (var game in games)
            {
                var state = source.Read(game.Id, out var sessions);
                errors |= state == PlaySessionFileState.Unreadable;
                readable |= state == PlaySessionFileState.Readable;
                var recent = sessions.Where(s => s.Seconds >= MinimumSeconds && s.Start >= monthStart && s.Start < tomorrow);
                foreach (var group in recent.GroupBy(s => new { StartUtc = s.Start.ToUniversalTime(), s.Seconds }))
                {
                    var occurrence = 0;
                    foreach (var session in group)
                        rows.Add(new ActivitySession(game, session, occurrence++));
                }
            }

            if (errors && !readable) return Unavailable(ActivityHistoryState.Unreadable, games);
            return new ActivityHistory(errors ? ActivityHistoryState.Incomplete : ActivityHistoryState.Ready,
                rows.OrderByDescending(row => row.StartUtc).ThenBy(row => row.GameId).ThenBy(row => row.Seconds).ToArray(), weekStart, games);
        }

        private static ActivityTile[] RankGames(IEnumerable<ActivitySession> sessions, ActivityShelfKind kind) =>
            sessions.GroupBy(s => s.GameId)
                .Select(group => new ActivityTile(group.First().Game, group.Aggregate(0UL, (sum, s) => AddSeconds(sum, s.Seconds)), kind))
                .OrderByDescending(tile => tile.Seconds).ToArray();

        internal static ulong AddSeconds(ulong total, ulong seconds) => seconds > ulong.MaxValue - total ? ulong.MaxValue : total + seconds;
    }
}
