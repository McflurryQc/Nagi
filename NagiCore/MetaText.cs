using System;
using System.Collections.Generic;
using System.Globalization;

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

        // Library's band: "27 h played · Last played 2 days ago · PC · 2025 · 30 h main story · 38 / 49 trophies", each
        // fact left out when the game has no data for it.
        public static List<string> BandFacts(ulong playtimeSeconds, DateTime? lastPlayed, string platform, int? releaseYear,
            HltbShown hltb, TrophyCount trophies, DateTime now)
        {
            var facts = new List<string>();
            if (lastPlayed == null && playtimeSeconds == 0) facts.Add("Never played");
            else
            {
                var time = PlayedTime(playtimeSeconds);
                if (time != null) facts.Add(time);
                if (lastPlayed != null) facts.Add("Last played " + Ago(lastPlayed.Value, now));
            }

            if (!string.IsNullOrWhiteSpace(platform)) facts.Add(platform.Trim());
            if (releaseYear > 0) facts.Add(releaseYear.Value.ToString(CultureInfo.InvariantCulture));
            if (hltb != null) facts.Add(hltb.Value + " " + hltb.Label);
            if (trophies != null && trophies.Total > 0) facts.Add(trophies.Text + " trophies");
            return facts;
        }

        public static string GameCount(int count) =>
            count.ToString("N0", CultureInfo.GetCultureInfo("en-US")) + (count == 1 ? " game" : " games");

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
