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
                return added == null ? "Never played" : "Never played · Added " + DaysAgo(added.Value, now);
            }

            var time = PlayedTime(playtimeSeconds);
            var last = lastPlayed == null ? null : "Last played " + Ago(lastPlayed.Value, now);
            if (time == null) return last;
            return last == null ? time : time + " · " + last;
        }

        public static string PlayedTime(ulong seconds)
        {
            if (seconds < 60) return null;
            if (seconds < 3600) return seconds / 60 + " min played";
            return seconds / 3600 + " h played";
        }

        public static string Ago(DateTime then, DateTime now)
        {
            var elapsed = now - then;
            if (elapsed < TimeSpan.FromMinutes(1)) return "just now";
            if (elapsed < TimeSpan.FromHours(1)) return (int)elapsed.TotalMinutes + " min ago";
            if (elapsed < TimeSpan.FromHours(24) && then.Date == now.Date) return (int)elapsed.TotalHours + " h ago";
            return DaysAgo(then, now);
        }

        // By calendar day, so a game added last night reads "yesterday" this morning.
        public static string DaysAgo(DateTime then, DateTime now)
        {
            var days = (now.Date - then.Date).Days;
            if (days <= 0) return "today";
            if (days == 1) return "yesterday";
            if (days < 7) return days + " days ago";
            if (days < 14) return "last week";
            if (days < 30) return days / 7 + " weeks ago";
            if (days < 60) return "last month";
            if (days < 365) return days / 30 + " months ago";
            if (days < 730) return "last year";
            return days / 365 + " years ago";
        }
    }
}
