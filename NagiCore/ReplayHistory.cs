using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Media;

namespace Nagi.Core
{
    internal sealed class ReplayHistory
    {
        internal readonly List<ActivitySession> Sessions = new List<ActivitySession>();
        internal readonly HashSet<Guid> Visible = new HashSet<Guid>();
        internal readonly DateTime Now;
        internal bool Incomplete;
        internal DateTime? First { get; private set; }

        internal ReplayHistory(DateTime now) => Now = now;

        internal delegate PlaySessionFileState Reader(Guid id, out IReadOnlyList<PlaySession> sessions);

        internal static ReplayHistory Read(Reader read, IEnumerable<ActivityGame> games, DateTime now, CancellationToken token)
        {
            var history = new ReplayHistory(now);
            foreach (var game in games)
            {
                if (token.IsCancellationRequested) return null;
                history.Visible.Add(game.Id);
                if (read(game.Id, out var items) == PlaySessionFileState.Unreadable) history.Incomplete = true;
                foreach (var item in items)
                {
                    if (item.Seconds < ActivityHistory.MinimumSeconds || item.Start == DateTime.MinValue ||
                        item.Start.ToUniversalTime() > now.ToUniversalTime()) continue;
                    history.Sessions.Add(new ActivitySession(game, item, 0));
                    if (!history.First.HasValue || item.Start < history.First.Value) history.First = item.Start.Date;
                }
            }
            return history;
        }

        internal IEnumerable<ReplayPeriod> Periods()
        {
            if (!First.HasValue) yield break;
            for (int year = First.Value.Year; year <= Now.Year; year++)
            {
                yield return new ReplayPeriod(year);
                for (var month = year == First.Value.Year ? First.Value.Month : 1; month <= (year == Now.Year ? Now.Month : 12); month++)
                    yield return new ReplayPeriod(year, month);
            }
        }
    }

    internal struct ReplayPeriod
    {
        internal readonly int Year, Month;
        internal ReplayPeriod(int year, int month = 0) { Year = year; Month = month; }
        internal DateTime Start => new DateTime(Year, Math.Max(1, Month), 1);
        internal int Length => Month == 0 ? (DateTime.IsLeapYear(Year) ? 366 : 365) : DateTime.DaysInMonth(Year, Month);
        internal bool Contains(DateTime date) => date.Year == Year && (Month == 0 || date.Month == Month);
        public override string ToString() => Start.ToString(Month == 0 ? "yyyy" : "Y", Words.Culture);
    }

    internal sealed class ReplayTotal
    {
        internal readonly ActivityGame Game;
        internal readonly ulong Seconds;
        internal readonly int Sessions, Days;

        internal ReplayTotal(IEnumerable<ActivitySession> items)
        {
            var dates = new HashSet<DateTime>();
            foreach (var item in items)
            {
                Game = item.Game;
                Seconds = ActivityHistory.AddSeconds(Seconds, item.Seconds);
                Sessions++;
                dates.Add(item.Start.Date);
            }
            Days = dates.Count;
        }
    }

    internal sealed class ReplayStats
    {
        internal readonly ReplayPeriod Period;
        internal readonly ReplayTotal Total;
        internal readonly ReplayTotal[] Top;
        internal readonly Dictionary<DateTime, ReplayTotal> Dates;
        internal readonly ulong Longest;
        internal readonly int Streak, Block, Games;
        internal readonly DateTime Peak;
        internal readonly ActivityGame PeakGame;
        internal readonly ulong[] Bars;
        internal readonly int PeakBar;
        internal readonly int[] Levels;
        internal readonly int Offset, Columns;
        internal readonly DateTime? First;
        internal readonly bool Incomplete;
        internal int Share => Total.Seconds == 0 ? 0 : (int)Math.Round(100m * Top[0].Seconds / Total.Seconds);
        internal ulong Average => Total.Days == 0 ? 0 : Total.Seconds / (ulong)Total.Days;

        internal ReplayStats(ReplayHistory history, ReplayPeriod period, DayOfWeek weekStart)
        {
            Period = period;
            First = history.First;
            Incomplete = history.Incomplete;
            var items = history.Sessions.Where(s => period.Contains(s.Start)).ToArray();
            Total = new ReplayTotal(items);
            Games = items.Select(s => s.GameId).Distinct().Count();
            Top = items.GroupBy(s => s.GameId).Select(group => new ReplayTotal(group))
                .OrderByDescending(g => g.Seconds).ThenBy(g => g.Game.Name, StringComparer.Create(Words.Culture, true))
                .ThenBy(g => g.Game.Id).Take(5).ToArray();
            Dates = items.GroupBy(s => s.Start.Date).ToDictionary(g => g.Key, g => new ReplayTotal(g));
            Longest = items.Select(s => s.Seconds).DefaultIfEmpty().Max();
            Block = items.GroupBy(s => s.Start.Hour / 6).OrderByDescending(g => new ReplayTotal(g).Seconds)
                .ThenBy(g => g.Key).Select(g => g.Key).FirstOrDefault();
            Offset = ((int)period.Start.DayOfWeek - (int)weekStart + 7) % 7;
            Columns = (Offset + period.Length + 6) / 7;
            Bars = new ulong[period.Month == 0 ? 12 : period.Length];
            Levels = new int[period.Length];
            int run = 0;
            ulong peak = 0;
            for (int i = 0; i < Levels.Length; i++)
            {
                var date = period.Start.AddDays(i);
                if (!Dates.TryGetValue(date, out var day))
                {
                    run = 0;
                    Levels[i] = date > history.Now.Date ? -2 : date < First ? -1 : 0;
                    continue;
                }
                Streak = Math.Max(Streak, ++run);
                if (day.Seconds > peak) { Peak = date; peak = day.Seconds; }
                Levels[i] = 1 + (int)Math.Min(3UL, day.Seconds / 3600);
                var index = period.Month == 0 ? date.Month - 1 : i;
                Bars[index] = ActivityHistory.AddSeconds(Bars[index], day.Seconds);
            }
            PeakBar = Array.IndexOf(Bars, Bars.Max());
            var peakDay = Peak;
            PeakGame = items.Where(s => s.Start.Date == peakDay).GroupBy(s => s.GameId).Select(group => new ReplayTotal(group))
                .OrderByDescending(g => g.Seconds).ThenBy(g => g.Game.Id).FirstOrDefault()?.Game;
        }
    }

    internal sealed class ReplayExtras
    {
        internal int? Unlocks;
        internal int Games, Highest, Days;
        internal Guid HighestGame, Newest;
        internal readonly List<KeyValuePair<string, ImageSource>> Pictures = new List<KeyValuePair<string, ImageSource>>();

        internal bool SameUnlocks(ReplayExtras other) => other != null &&
            Unlocks == other.Unlocks && Days == other.Days && Games == other.Games &&
            Highest == other.Highest && HighestGame == other.HighestGame;

        internal void Count(ReplayHistory history, ReplayPeriod period, IEnumerable<TrophySet> sets)
        {
            if (sets == null) return;
            var dates = new HashSet<DateTime>();
            Unlocks = 0;
            foreach (var set in sets.Where(s => history.Visible.Contains(s.GameId)))
            {
                int count = 0;
                foreach (var trophy in set.Trophies)
                {
                    if (!trophy.Unlocked || !(trophy.UnlockedAt is DateTime stamp) || stamp == DateTime.MinValue ||
                        stamp.ToUniversalTime() > history.Now.ToUniversalTime()) continue;
                    var date = stamp.ToLocalTime().Date;
                    if (!period.Contains(date)) continue;
                    dates.Add(date);
                    count++;
                }
                if (count > 0) Games++;
                if (count > Highest) HighestGame = set.GameId;
                Highest = Math.Max(Highest, count);
                Unlocks += count;
            }
            Days = dates.Count;
        }

        internal void Preview(ReplayHistory history, ReplayPeriod period, IEnumerable<GalleryFile> files,
            Func<Capture, ImageSource> decode, CancellationToken token)
        {
            foreach (var file in files.Where(f => f.Game != null && history.Visible.Contains(f.Game.Id)
                && f.Media.Taken != DateTime.MinValue && f.Media.Taken <= history.Now && period.Contains(f.Media.Taken))
                .OrderByDescending(f => f.Media.Taken))
            {
                if (token.IsCancellationRequested) return;
                var image = decode(file.Media);
                if (image == null) continue;
                if (Pictures.Count == 0) Newest = file.Game.Id;
                Pictures.Add(new KeyValuePair<string, ImageSource>(file.Game.Name, image));
                if (Pictures.Count == 3) break;
            }
        }
    }
}
