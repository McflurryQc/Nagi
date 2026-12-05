using Playnite.SDK;

namespace Nagi.Core
{
    // The other add-ons Nagi reads, looked up once Playnite has loaded them; either may be missing.
    public sealed class AddonData
    {
        private AddonData(TrophyStore achievements, HltbReader hltb)
        {
            Achievements = achievements;
            Hltb = hltb;
        }

        // Null unless Playnite Achievements is there and readable.
        public TrophyStore Achievements { get; }
        public HltbReader Hltb { get; }

        public static AddonData Find(IPlayniteAPI api, TrophyStore trophies) =>
            new AddonData(trophies.Availability == TrophyAvailability.Ready ? trophies : null, HltbReader.Find(api));
    }
}
