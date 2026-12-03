using Playnite.SDK;

namespace Nagi.Core
{
    // The other add-ons Nagi reads, looked up once Playnite has loaded them; either may be missing.
    public sealed class AddonData
    {
        private AddonData(AchievementsReader achievements, HltbReader hltb)
        {
            Achievements = achievements;
            Hltb = hltb;
        }

        public AchievementsReader Achievements { get; }
        public HltbReader Hltb { get; }

        public static AddonData Find(IPlayniteAPI api) => new AddonData(AchievementsReader.Find(api), HltbReader.Find(api));
    }
}
