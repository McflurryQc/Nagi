using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    internal enum ReplayWhen { ThisMonth, LastMonth, ThisYear, LastYear }

    // One period's figures for an Activity card or the Hub widget, taken from the same ReplayStats as the landing page.
    public sealed class ReplayPreview
    {
        private ReplayPreview(ReplayWhen when, ReplayStats stats)
        {
            When = when;
            Period = stats.Period;
            Seconds = stats.Total.Seconds;
            Games = stats.Games;
            Top = stats.Top[0].Game;
        }

        internal ReplayWhen When { get; }
        internal ReplayPeriod Period { get; }
        internal ulong Seconds { get; }
        internal int Games { get; }
        internal ActivityGame Top { get; }
        public BitmapSource Art { get; internal set; }

        public string Label => Words.Say(Keys[(int)When]);
        public string Title => Words.Capitalized(Period.ToString());
        public string Caption => MetaText.Duration(Seconds) + " · " + Words.Count(Games, "NagiCoreText0Game", "NagiCoreText0Games");

        private static readonly string[] Keys =
            { "NagiCoreTextReplayThisMonth", "NagiCoreTextReplayLastMonth", "NagiCoreTextReplayThisYear", "NagiCoreTextReplayLastYear" };

        internal bool SameDisplay(ReplayPreview other) => other != null && When == other.When && Period.Equals(other.Period) &&
            Seconds == other.Seconds && Games == other.Games && Top.SameDisplay(other.Top) && Top.BackdropPath == other.Top.BackdropPath;

        // January has barely begun, so the year card looks back at the year that just ended.
        internal static ReplayWhen[] Shelf(DateTime now) => now.Month == 1
            ? new[] { ReplayWhen.ThisMonth, ReplayWhen.LastMonth, ReplayWhen.LastYear }
            : new[] { ReplayWhen.ThisMonth, ReplayWhen.LastMonth, ReplayWhen.ThisYear };

        // The first week of a month looks back at the month, or in January the year, that just ended.
        internal static ReplayWhen Widget(DateTime now) =>
            now.Day > 7 ? ReplayWhen.ThisMonth : now.Month == 1 ? ReplayWhen.LastYear : ReplayWhen.LastMonth;

        internal static ReplayPeriod Of(ReplayWhen when, DateTime now)
        {
            var last = now.AddMonths(-1);
            switch (when)
            {
                case ReplayWhen.LastMonth: return new ReplayPeriod(last.Year, last.Month);
                case ReplayWhen.ThisYear: return new ReplayPeriod(now.Year);
                case ReplayWhen.LastYear: return new ReplayPeriod(now.Year - 1);
                default: return new ReplayPeriod(now.Year, now.Month);
            }
        }

        // A game with a session in a period was last started, and had its session file written, no earlier than that
        // period. Either date is enough, since Playnite's and GameActivity's records can disagree after a restore.
        private static IEnumerable<ActivityGame> Candidates(IEnumerable<ActivityGame> games, DateTime since,
            Func<Guid, DateTime?> written, CancellationToken token)
        {
            foreach (var game in games)
            {
                if (token.IsCancellationRequested) yield break;
                if (game.LastPlayed >= since || written?.Invoke(game.Id) >= since) yield return game;
            }
        }

        internal static List<ReplayPreview> Read(ReplayHistory.Reader read, IEnumerable<ActivityGame> games,
            IReadOnlyList<ReplayWhen> periods, DateTime now, CancellationToken token, Func<Guid, DateTime?> written = null)
        {
            var since = periods.Select(when => Of(when, now).Start).Min();
            var history = ReplayHistory.Read(read, Candidates(games, since, written, token), now, token);
            if (history == null || token.IsCancellationRequested) return null;
            var week = Words.Culture.DateTimeFormat.FirstDayOfWeek;
            var result = new List<ReplayPreview>();
            foreach (var when in periods)
            {
                if (token.IsCancellationRequested) return null;
                var stats = new ReplayStats(history, Of(when, now), week);
                if (stats.Top.Length == 0) continue;
                result.Add(new ReplayPreview(when, stats));
            }
            return result;
        }
    }
}
