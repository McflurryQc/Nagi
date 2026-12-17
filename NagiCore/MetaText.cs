using System;

namespace Nagi.Core
{
    // The muted line under Home's title: "41 h played · Last played 2 h ago", or "Never played · Added today".
    public static class MetaText
    {
        public static string For(ulong playtimeSeconds, DateTime? lastPlayed, DateTime? added, DateTime now)
        {
            if (lastPlayed == null && playtimeSeconds == 0)
            {
                return added == null ? Words.Say("NagiCoreTextNeverPlayed") : Words.Say("NagiCoreTextNeverPlayedAdded0", DaysAgo(added.Value, now));
            }

            var time = PlayedTime(playtimeSeconds);
            var last = LastPlayed(lastPlayed, now);
            if (time == null) return last;
            return last == null ? time : time + " · " + last;
        }

        public static string Home(string meta, HltbShown times)
        {
            return Append(meta, times == null ? null : times.Value + " " + times.Label);
        }

        internal static string Append(string meta, string entry)
        {
            if (string.IsNullOrEmpty(entry)) return meta;
            return string.IsNullOrEmpty(meta) ? entry : meta + " · " + entry;
        }

        public static string PlayedTime(ulong seconds)
        {
            if (seconds < 60) return null;
            if (seconds < 3600) return Words.Say("NagiCoreText0MinPlayed", seconds / 60);
            return Words.Say("NagiCoreText0HPlayed", seconds / 3600);
        }

        public static string LastPlayed(DateTime? lastPlayed, DateTime now)
        {
            if (!lastPlayed.HasValue) return null;
            var local = lastPlayed.Value.Kind == DateTimeKind.Utc ? lastPlayed.Value.ToLocalTime() : lastPlayed.Value;
            return Words.Say("NagiCoreTextLastPlayed0", Ago(local, now));
        }

        // "45 min", "4 h", "1 h 20 min"
        public static string Duration(ulong seconds)
        {
            var minutes = Math.Max(1UL, seconds / 60);
            if (minutes < 60) return Words.Say("NagiCoreTextMinutes", minutes);
            return minutes % 60 == 0 ? Words.Say("NagiCoreTextHours", minutes / 60) : Words.Say("NagiCoreText0H1Min", minutes / 60, minutes % 60);
        }

        public static string Ago(DateTime then, DateTime now)
        {
            var elapsed = now - then;
            if (elapsed < TimeSpan.FromMinutes(1)) return Words.Say("NagiCoreTextJustNow");
            if (elapsed < TimeSpan.FromHours(1)) return Words.Say("NagiCoreText0MinAgo", (int)elapsed.TotalMinutes);
            if (elapsed < TimeSpan.FromHours(24) && then.Date == now.Date) return Words.Say("NagiCoreText0HAgo", (int)elapsed.TotalHours);
            return DaysAgo(then, now);
        }

        // By calendar day, so a game added last night reads "yesterday" this morning.
        public static string DaysAgo(DateTime then, DateTime now)
        {
            var days = (now.Date - then.Date).Days;
            if (days <= 0) return Words.Say("NagiCoreTextToday2");
            if (days == 1) return Words.Say("NagiCoreTextYesterday2");
            if (days < 7) return Words.Say("NagiCoreText0DaysAgo", days);
            if (days < 14) return Words.Say("NagiCoreTextLastWeek");
            if (days < 30) return Words.Say("NagiCoreText0WeeksAgo", days / 7);
            if (days < 60) return Words.Say("NagiCoreTextLastMonth");
            if (days < 365) return Words.Say("NagiCoreText0MonthsAgo", days / 30);
            if (days < 730) return Words.Say("NagiCoreTextLastYear");
            return Words.Say("NagiCoreText0YearsAgo", days / 365);
        }
    }
}
