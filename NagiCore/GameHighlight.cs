using System;
using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    public sealed class HighlightDay
    {
        public HighlightDay(DateTime day, ulong seconds, ulong peak)
        {
            Label = day.ToString("ddd", Words.Culture);
            Seconds = seconds;
            Height = seconds == 0 ? 2 : Math.Max(5, 52.0 * seconds / peak);
        }

        public string Label { get; }
        public ulong Seconds { get; }
        public double Height { get; }
    }

    public sealed class GameHighlight
    {
        public string Title => Words.Say("NagiCoreTextLATESTHIGHLIGHT");
        public string Headline { get; private set; }
        public string Detail { get; private set; }
        public string Date { get; private set; }
        public CaptureItem Preview { get; private set; }
        public string Week { get; private set; }
        public TrophyRow Unlock { get; private set; }
        public IReadOnlyList<HighlightDay> Days { get; private set; }
        public bool HasChart => Days != null;

        public static GameHighlight For(IEnumerable<Trophy> trophies, IEnumerable<Capture> captures,
            IReadOnlyList<PlaySession> sessions, DateTime now)
        {
            var unlocks = (trophies ?? Enumerable.Empty<Trophy>()).Where(t => t.Unlocked && t.UnlockedAt.HasValue)
                .OrderByDescending(t => t.UnlockedAt.Value.ToUniversalTime()).ThenBy(t => t.Order).ToList();
            var media = (captures ?? Enumerable.Empty<Capture>()).OrderByDescending(c => c.Taken.ToUniversalTime()).ToList();
            var latest = new[] { unlocks.FirstOrDefault()?.UnlockedAt?.ToUniversalTime(), media.FirstOrDefault()?.Taken.ToUniversalTime() }.Max();
            var card = new GameHighlight();
            var start = now.Date.AddDays(-6);
            var totals = new ulong[7];
            var countToday = 0;
            foreach (var session in sessions ?? Array.Empty<PlaySession>())
            {
                var day = (session.Start.Date - start).Days;
                if (day < 0 || day >= totals.Length || session.Seconds < 60) continue;
                totals[day] = ActivityHistory.AddSeconds(totals[day], session.Seconds);
                if (day == 6) countToday++;
            }

            var week = totals.Aggregate(0UL, ActivityHistory.AddSeconds);
            if (week > 0) card.Week = Words.Say("NagiCoreText0ThisWeek", MetaText.Duration(week));
            if (latest.HasValue)
            {
                var session = sessions?.Where(s => Contains(s, latest.Value)).OrderByDescending(s => s.Start).FirstOrDefault();
                bool InHighlight(DateTime time) => session.HasValue && session.Value.Seconds > 0
                    ? Contains(session.Value, time.ToUniversalTime()) : time.ToUniversalTime() == latest.Value;
                var earned = unlocks.Where(t => InHighlight(t.UnlockedAt.Value)).ToList();
                var saved = media.Where(c => InHighlight(c.Taken)).ToList();
                var counts = new List<string>();
                if (earned.Count > 0)
                {
                    card.Unlock = new TrophyRow(earned[0], false);
                    card.Headline = card.Unlock.Name;
                    counts.Add(Words.Count(earned.Count, "NagiCoreTextUnlocked0Achievement", "NagiCoreTextUnlocked0Achievements"));
                }
                else
                {
                    card.Preview = new CaptureItem(saved[0], now);
                    card.Headline = saved[0].IsClip ? Words.Say("NagiCoreTextYourLatestClip") : Words.Say("NagiCoreTextYourLatestScreenshot");
                }

                if (saved.Count > 0) counts.Add(CaptureText.Count(saved.Count));
                card.Detail = string.Join(" · ", counts);
                card.Date = GameTimeline.Title(latest.Value.ToLocalTime(), now);
                return card;
            }

            if (sessions == null)
            {
                card.Headline = Words.Say("NagiCoreTextWeeklyActivityUnavailable");
                return card;
            }

            card.Headline = card.Week ?? Words.Say("NagiCoreText0ThisWeek", Words.Say("NagiCoreTextMinutes", 0));
            card.Week = null;
            var peak = totals.Max();
            card.Days = totals.Select((seconds, day) => new HighlightDay(start.AddDays(day), seconds, peak)).ToArray();
            card.Detail = Words.Count(countToday, "NagiCoreText0SessionToday", "NagiCoreText0SessionsToday");
            return card;
        }

        private static bool Contains(PlaySession session, DateTime utc)
        {
            var elapsed = (utc - session.Start.ToUniversalTime()).TotalSeconds;
            return session.Seconds > 0 && elapsed >= 0 && elapsed <= session.Seconds;
        }
    }
}