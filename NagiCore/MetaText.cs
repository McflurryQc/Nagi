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
                return added == null ? Words.Say("Never played") : Words.Say("Never played · Added {0}", DaysAgo(added.Value, now));
            }

            var time = PlayedTime(playtimeSeconds);
            var last = lastPlayed == null ? null : Words.Say("Last played {0}", Ago(lastPlayed.Value, now));
            if (time == null) return last;
            return last == null ? time : time + " · " + last;
        }

        public static string Home(string meta, HltbShown times)
        {
            if (times == null) return meta;
            var label = times.Value + " " + times.Label;
            return string.IsNullOrEmpty(meta) ? label : meta + " · " + label;
        }

        public static string PlayedTime(ulong seconds)
        {
            if (seconds < 60) return null;
            if (seconds < 3600) return Words.Say("{0} min played", seconds / 60);
            return Words.Say("{0} h played", seconds / 3600);
        }

        // "45 min", "4 h", "1 h 20 min"
        public static string Duration(ulong seconds)
        {
            var minutes = Math.Max(1UL, seconds / 60);
            if (minutes < 60) return Words.Say("{0} min", minutes);
            return minutes % 60 == 0 ? Words.Say("{0} h", minutes / 60) : Words.Say("{0} h {1} min", minutes / 60, minutes % 60);
        }

        public static string Ago(DateTime then, DateTime now)
        {
            var elapsed = now - then;
            if (elapsed < TimeSpan.FromMinutes(1)) return Words.Say("just now");
            if (elapsed < TimeSpan.FromHours(1)) return Words.Say("{0} min ago", (int)elapsed.TotalMinutes);
            if (elapsed < TimeSpan.FromHours(24) && then.Date == now.Date) return Words.Say("{0} h ago", (int)elapsed.TotalHours);
            return DaysAgo(then, now);
        }

        // Library's band: "27 h played · Last played 2 days ago · PC · 2025 · 30 h main story · 38 / 49 trophies", each
        // fact left out when the game has no data for it.
        public static List<string> BandFacts(ulong playtimeSeconds, DateTime? lastPlayed, string platform, int? releaseYear,
            HltbShown hltb, TrophyCount trophies, DateTime now)
        {
            var facts = new List<string>();
            if (lastPlayed == null && playtimeSeconds == 0) facts.Add(Words.Say("Never played"));
            else
            {
                var time = PlayedTime(playtimeSeconds);
                if (time != null) facts.Add(time);
                if (lastPlayed != null) facts.Add(Words.Say("Last played {0}", Ago(lastPlayed.Value, now)));
            }

            if (!string.IsNullOrWhiteSpace(platform)) facts.Add(platform.Trim());
            if (releaseYear > 0) facts.Add(releaseYear.Value.ToString(CultureInfo.InvariantCulture));
            if (hltb != null) facts.Add(hltb.Value + " " + hltb.Label);
            if (trophies != null && trophies.Total > 0) facts.Add(Words.Say("{0} trophies", trophies.Text));
            return facts;
        }

        public static string GameCount(int count) =>
            Words.Count(count, "{0} game", "{0} games");

        // By calendar day, so a game added last night reads "yesterday" this morning.
        public static string DaysAgo(DateTime then, DateTime now)
        {
            var days = (now.Date - then.Date).Days;
            if (days <= 0) return Words.Say("today");
            if (days == 1) return Words.Say("yesterday");
            if (days < 7) return Words.Say("{0} days ago", days);
            if (days < 14) return Words.Say("last week");
            if (days < 30) return Words.Say("{0} weeks ago", days / 7);
            if (days < 60) return Words.Say("last month");
            if (days < 365) return Words.Say("{0} months ago", days / 30);
            if (days < 730) return Words.Say("last year");
            return Words.Say("{0} years ago", days / 365);
        }
    }
}
