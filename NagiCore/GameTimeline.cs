using System;
using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    public sealed class TimelineDay
    {
        public DateTime Date { get; set; }

        // Null when no session was recorded that day, which is not the same as no play.
        public ulong? PlayedSeconds { get; set; }

        public List<Trophy> Unlocks { get; } = new List<Trophy>();

        // Oldest first.
        public List<Capture> Captures { get; } = new List<Capture>();

        // Days back to the next older entry (day or library line), when far enough apart for a "later" line.
        public int? GapBelow { get; set; }

        public bool FirstPlayed { get; set; }
        public bool FirstTrophy { get; set; }
    }

    public sealed class GameHistory
    {
        public GameHistory(IReadOnlyList<TimelineDay> days, DateTime? added)
        {
            Days = days;
            Added = added;
        }

        // Newest first.
        public IReadOnlyList<TimelineDay> Days { get; }

        // The day the game came into the library, when it ends the timeline.
        public DateTime? Added { get; }
    }

    // Rules for a game's days, after Keven's timeline in his Selene fork (commit 90edc7f).
    public static class GameTimeline
    {
        public const int GapDays = 30;
        public const ulong ShortSession = 60;
        public const ulong ShortDay = 30 * 60;

        public static GameHistory Build(IEnumerable<PlaySession> sessions, IEnumerable<Trophy> trophies, ulong totalPlaytime, DateTime? added,
            IEnumerable<Capture> captures = null)
        {
            var byDate = new Dictionary<DateTime, TimelineDay>();
            TimelineDay DayOf(DateTime date)
            {
                if (!byDate.TryGetValue(date, out var day)) byDate[date] = day = new TimelineDay { Date = date };
                return day;
            }

            foreach (var session in sessions ?? Enumerable.Empty<PlaySession>())
            {
                if (session.Seconds < ShortSession) continue;
                var day = DayOf(session.Start.Date);
                day.PlayedSeconds = (day.PlayedSeconds ?? 0) + session.Seconds;
            }

            foreach (var trophy in trophies ?? Enumerable.Empty<Trophy>())
                if (trophy != null && trophy.Unlocked && trophy.UnlockedAt.HasValue) DayOf(Local(trophy.UnlockedAt.Value).Date).Unlocks.Add(trophy);

            foreach (var capture in captures ?? Enumerable.Empty<Capture>())
                if (capture != null && capture.Taken.Year >= 1990) DayOf(capture.Taken.Date).Captures.Add(capture);

            var days = byDate.Values.OrderByDescending(d => d.Date).ToList();
            foreach (var day in days) day.Captures.Sort((a, b) => a.Taken.CompareTo(b.Taken));
            foreach (var day in days) day.Unlocks.Sort((a, b) => a.UnlockedAt.Value != b.UnlockedAt.Value ? a.UnlockedAt.Value.CompareTo(b.UnlockedAt.Value) : a.Order.CompareTo(b.Order));

            if (days.Count > 0)
            {
                var recorded = days.Aggregate(0UL, (sum, d) => sum + (d.PlayedSeconds ?? 0));
                var slack = Math.Max(600UL, totalPlaytime / 10);
                var oldest = days[days.Count - 1];
                oldest.FirstPlayed = oldest.PlayedSeconds.HasValue && recorded + slack >= totalPlaytime;
            }

            days.RemoveAll(d => d.Unlocks.Count == 0 && d.Captures.Count == 0 && !d.FirstPlayed && (d.PlayedSeconds ?? 0) < ShortDay);
            var firstTrophy = days.LastOrDefault(d => d.Unlocks.Count > 0);
            if (firstTrophy != null) firstTrophy.FirstTrophy = true;

            DateTime? end = null;
            if (days.Count > 0 && added.HasValue)
            {
                var addedDay = Local(added.Value).Date;
                if (addedDay.Year >= 1990 && addedDay <= days[days.Count - 1].Date) end = addedDay;
            }

            for (var i = 0; i < days.Count; i++)
            {
                var older = i + 1 < days.Count ? days[i + 1].Date : end;
                var gap = older.HasValue ? (int)(days[i].Date - older.Value).TotalDays : 0;
                days[i].GapBelow = gap > GapDays ? gap : (int?)null;
            }

            return new GameHistory(days, end);
        }

        public static string Title(DateTime date, DateTime today)
        {
            var back = (today.Date - date.Date).TotalDays;
            if (back == 0) return Words.Say("NagiCoreTextToday");
            if (back == 1) return Words.Say("NagiCoreTextYesterday");
            return date.ToString(Words.Say(date.Year == today.Year ? "NagiCoreTextMonthAndDay" : "NagiCoreTextFullDate"), Words.Culture);
        }

        // Rounded down, so the line never claims more time than passed.
        public static string GapText(DateTime newer, DateTime older)
        {
            var days = (int)(newer.Date - older.Date).TotalDays;
            if (days < 60) return Words.Count(days / 7, "NagiCoreText0WeekLater", "NagiCoreText0WeeksLater");
            var months = (newer.Year - older.Year) * 12 + newer.Month - older.Month - (newer.Day < older.Day ? 1 : 0);
            if (months < 24) return Words.Count(months, "NagiCoreText0MonthLater", "NagiCoreText0MonthsLater");
            return Words.Count(months / 12, "NagiCoreText0YearLater", "NagiCoreText0YearsLater");
        }

        public static string PlayedText(TimelineDay day) =>
            day.PlayedSeconds.HasValue ? Words.Say("NagiCoreTextPlayed0", MetaText.Duration(day.PlayedSeconds.Value)) : null;

        public static string UnlockedText(TimelineDay day) =>
            day.Unlocks.Count > 0 ? Words.Count(day.Unlocks.Count, "NagiCoreTextUnlocked0Achievement", "NagiCoreTextUnlocked0Achievements") : null;

        public static string CapturedText(TimelineDay day) => day.Captures.Count > 0 ? CaptureText.Count(day.Captures.Count) : null;

        private static DateTime Local(DateTime time) => time.Kind == DateTimeKind.Utc ? time.ToLocalTime() : time;
    }
}
