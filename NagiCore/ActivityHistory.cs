using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Imaging;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public enum ActivityHistoryState { Ready, MissingAddon, Unreadable, Incomplete }
    public enum ActivityShelfKind { MostPlayed, Recent, PickUpAgain, Longest, AllTime }

    public sealed class ActivityGame
    {
        private ActivityGame(Game game, Func<string, string> resolve)
        {
            Id = game.Id;
            Name = game.Name;
            Playtime = game.Playtime;
            CoverPath = string.IsNullOrEmpty(game.CoverImage) ? null : resolve?.Invoke(game.CoverImage);
        }

        public Guid Id { get; }
        public string Name { get; }
        internal ulong Playtime { get; }
        internal string CoverPath { get; }

        public static bool IsVisible(Game game) => game != null && !game.Hidden;

        public static ActivityGame[] Capture(IEnumerable<Game> games, Func<string, string> resolve = null) =>
            games.Where(IsVisible).Select(game => new ActivityGame(game, resolve)).ToArray();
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
        public string StartText => Start.ToString("g", Words.Culture);
        public string Duration => MetaText.Duration(Seconds);

        internal bool SameSession(ActivitySession other) =>
            GameId == other.GameId && StartUtc == other.StartUtc && Seconds == other.Seconds && occurrence == other.occurrence;
    }

    public sealed class ActivityTile
    {
        private readonly ActivitySession session;
        private readonly ActivityGame game;
        private readonly int rank;

        private static readonly PictureCache<BitmapSource> Covers = new PictureCache<BitmapSource>(64);

        internal ActivityTile(ActivitySession session, ulong seconds, ActivityShelfKind kind)
        {
            this.session = session;
            game = session.Game;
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

        public Guid GameId => game.Id;
        public string Name => game.Name;
        // The virtualized tile template requests this property with a WPF asynchronous binding.
        public BitmapSource Cover
        {
            get
            {
                var path = game.CoverPath;
                if (!ArtLoader.IsLocalFile(path)) return null;
                var key = path + "|" + System.IO.File.GetLastWriteTimeUtc(path).Ticks;
                lock (Covers)
                {
                    var cached = Covers.Get(key);
                    if (cached != null) return cached;
                    var image = ArtLoader.Decode(path, 240);
                    Covers.Add(key, image);
                    return image;
                }
            }
        }
        public ulong Seconds { get; }
        public ActivityShelfKind Kind { get; }
        public string Duration => MetaText.Duration(Seconds);
        public string Caption => Kind == ActivityShelfKind.Recent || Kind == ActivityShelfKind.PickUpAgain ? session.StartText : Duration;

        public string Detail
        {
            get
            {
                switch (Kind)
                {
                    case ActivityShelfKind.AllTime: return rank == 1 ? Words.Say("Your top game · {0} played", Duration)
                        : Words.Say("Rank {0} all time · {1} played", rank, Duration);
                    case ActivityShelfKind.MostPlayed: return Words.Say("{0} played in the last 30 days", Duration);
                    case ActivityShelfKind.PickUpAgain: return Words.Say("Last played {0}", session.StartText);
                    default: return Words.Say("{0} played · {1}", Duration, session.StartText);
                }
            }
        }

        internal bool SameTile(ActivityTile other) => Kind == ActivityShelfKind.Recent || Kind == ActivityShelfKind.Longest
            ? session.SameSession(other.session) : GameId == other.GameId;
    }

    public sealed class ActivityHistory
    {
        private ActivityHistory(ActivityHistoryState state, ActivitySession[] sessions, ulong week, ulong month, DateTime weekStart, IReadOnlyList<ActivityGame> games)
        {
            State = state;
            AllTime = games.Where(game => game.Playtime > 0).OrderByDescending(game => game.Playtime)
                .ThenBy(game => game.Name, StringComparer.OrdinalIgnoreCase).ThenBy(game => game.Id)
                .Select((game, index) => new ActivityTile(game, index + 1)).ToArray();
            Sessions = sessions;
            Week = week;
            Month = month;
            var byGame = sessions.GroupBy(s => s.GameId).ToArray();
            MostPlayed = byGame.Select(g => new ActivityTile(g.First(), g.Aggregate(0UL, (sum, s) => AddSeconds(sum, s.Seconds)), ActivityShelfKind.MostPlayed))
                .OrderByDescending(tile => tile.Seconds).ToArray();
            Recent = sessions.Select(s => new ActivityTile(s, s.Seconds, ActivityShelfKind.Recent)).ToArray();
            PickUpAgain = byGame.Select(game => game.First()).Where(s => s.Start < weekStart)
                .Select(s => new ActivityTile(s, s.Seconds, ActivityShelfKind.PickUpAgain)).ToArray();
            Longest = sessions.OrderByDescending(s => s.Seconds)
                .Select(s => new ActivityTile(s, s.Seconds, ActivityShelfKind.Longest)).ToArray();
        }

        public ActivityHistoryState State { get; }
        public IReadOnlyList<ActivitySession> Sessions { get; }
        public IReadOnlyList<ActivityTile> AllTime { get; }
        public IReadOnlyList<ActivityTile> MostPlayed { get; }
        public IReadOnlyList<ActivityTile> Recent { get; }
        public IReadOnlyList<ActivityTile> PickUpAgain { get; }
        public IReadOnlyList<ActivityTile> Longest { get; }
        public ulong Week { get; }
        public ulong Month { get; }

        internal static ActivityHistory Unavailable(ActivityHistoryState state, IReadOnlyList<ActivityGame> games = null) =>
            new ActivityHistory(state, Array.Empty<ActivitySession>(), 0, 0, DateTime.MinValue, games ?? Array.Empty<ActivityGame>());

        public static ActivityHistory Read(PlaySessions source, IReadOnlyList<ActivityGame> games, DateTime today)
        {
            if (source == null) return Unavailable(ActivityHistoryState.MissingAddon, games);

            var rows = new List<ActivitySession>();
            var monthStart = today.Date.AddDays(-29);
            var weekStart = today.Date.AddDays(-6);
            var tomorrow = today.Date.AddDays(1);
            var errors = false;
            var readable = false;
            ulong week = 0, month = 0;

            foreach (var game in games)
            {
                var state = source.Read(game.Id, out var sessions);
                errors |= state == PlaySessionFileState.Unreadable;
                readable |= state == PlaySessionFileState.Readable;
                var recent = sessions.Where(s => s.Seconds >= 60 && s.Start >= monthStart && s.Start < tomorrow);
                foreach (var group in recent.GroupBy(s => new { StartUtc = s.Start.ToUniversalTime(), s.Seconds }))
                {
                    var occurrence = 0;
                    foreach (var session in group)
                    {
                        rows.Add(new ActivitySession(game, session, occurrence++));
                        month = AddSeconds(month, session.Seconds);
                        if (session.Start >= weekStart) week = AddSeconds(week, session.Seconds);
                    }
                }
            }

            if (errors && !readable) return Unavailable(ActivityHistoryState.Unreadable, games);
            return new ActivityHistory(errors ? ActivityHistoryState.Incomplete : ActivityHistoryState.Ready,
                rows.OrderByDescending(row => row.StartUtc).ThenBy(row => row.GameId).ThenBy(row => row.Seconds).ToArray(), week, month, weekStart, games);
        }

        private static ulong AddSeconds(ulong total, ulong seconds) => seconds > ulong.MaxValue - total ? ulong.MaxValue : total + seconds;
    }
}
