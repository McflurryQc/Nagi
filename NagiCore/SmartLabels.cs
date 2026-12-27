using System.Linq;

namespace Nagi.Core
{
    internal static class SmartLabels
    {
        internal static readonly string[] Templates =
        {
            "NagiCoreTextSmartReady", "NagiCoreTextSmartAgain", "NagiCoreTextSmartShort",
            "NagiCoreTextSmartAlmost", "NagiCoreTextRecentlyAdded", "NagiCoreTextSmartCoop", "NagiCoreTextSmartBlank"
        };
        internal static readonly int[] Icons = { 5, 6, 10, 4, 0, 2, 14 };
        internal static readonly string[] Fields =
        {
            "NagiCoreTextSmartInstallation", "NagiCoreTextSmartPlaytime", "NagiCoreTextLastPlayed",
            "NagiCoreTextCompletionStatus", "NagiCoreTextMainStoryLabel", "NagiCoreTextAchievements",
            "NagiCoreTextSmartAdded", "NagiCoreTextFeatures"
        };
        internal static readonly string[] Sorts = { "NagiCoreTextLastPlayed", "NagiCoreTextNameAZ", "NagiCoreTextSmartShortest" };

        internal static string Value(SmartRule r)
        {
            int v = r.Option;
            switch (r.Field)
            {
                case SmartField.Installation: return Words.Say(v == 0 ? "NagiCoreTextLibraryFilterInstalled" : "NagiCoreTextNotInstalled");
                case SmartField.Playtime: return Words.Say(v == 0 ? "NagiCoreTextNeverPlayed" : "NagiCoreTextSmartPlayed");
                case SmartField.LastPlayed: return Words.Say("NagiCoreTextSmartDays", v == 0 ? 30 : v == 1 ? 90 : 180);
                case SmartField.Completion: return Words.Say(v == 0 ? "NagiCoreTextSmartUnfinished" : "NagiCoreTextSmartCompleted");
                case SmartField.Story: return Words.Say("NagiCoreTextSmartHours", (v + 1) * 5);
                case SmartField.Achievements: return Words.Say("NagiCoreTextSmartUnlocked", v == 0 ? "80–99" : "100");
                case SmartField.Added: return Words.Say(v == 0 ? "NagiCoreTextLast7Days" : "NagiCoreTextLast30Days");
                default: return Words.Say(v == 0 ? "NagiCoreTextSmartLocalCoop" : "NagiCoreTextSmartSolo");
            }
        }

        internal static string Summary(SmartDefinition d) => string.Join(" · ", d.Rules.Select(Value));

        internal static string Problem(SmartSnapshot snapshot, SmartDefinition d)
        {
            if (d == null) return Words.Say("NagiCoreTextSmartUnavailable");
            if (snapshot == null) return Words.Say("NagiCoreTextLoading");
            if (d.Rules.Count == 0) return Words.Say("NagiCoreTextSmartRuleRequired");
            var missing = d.Rules.FirstOrDefault(r => !snapshot.Mapped(r));
            if (missing != null)
                return Words.Say(missing.Field == SmartField.Feature ? "NagiCoreTextSmartSetupFeature" : "NagiCoreTextSmartSetupStatuses");
            if (!snapshot.HasStories && (d.Sort == SmartSort.Story || d.Rules.Any(r => r.Field == SmartField.Story)))
                return Words.Say("NagiCoreTextHubNeedHltb");
            if (!snapshot.HasAchievements && d.Rules.Any(r => r.Field == SmartField.Achievements))
                return Words.Say("NagiCoreTextSmartNeedsAchievements");
            return null;
        }

        internal static string Facts(SmartSnapshot snapshot, SmartDefinition d, SmartGame g)
        {
            return string.Join(" · ", d.Rules.Where(r => snapshot.Mapped(r) && r.Matches(g, snapshot.Today)).Select(r =>
            {
                switch (r.Field)
                {
                    case SmartField.LastPlayed: return Words.Say("NagiCoreTextLastPlayed0", g.Last.Value.ToString("d", Words.Culture));
                    case SmartField.Added: return Words.Say("NagiCoreTextAddedToYourLibrary0", g.Added.Value.ToString("d", Words.Culture));
                    case SmartField.Story: return Words.Say("NagiCoreTextSmartEstimate", HltbText.Number(g.Seconds));
                    case SmartField.Achievements: return Words.Say("NagiCoreTextAchievements") + " " + g.Unlocked + "/" + g.Total;
                    case SmartField.Completion: return snapshot.Statuses[g.Status];
                    case SmartField.Feature: return snapshot.Features[r.Mapping.First(id => g.Features.Contains(id))];
                    default: return Value(r);
                }
            }));
        }
    }
}
