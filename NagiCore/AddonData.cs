using Playnite.SDK;

namespace Nagi.Core
{
    // The other add-ons Nagi reads, looked up once Playnite has loaded them; any may be missing.
    public sealed class AddonData
    {
        public AddonData(TrophyStore achievements, HltbReader hltb, PlaySessions sessions = null)
        {
            Achievements = achievements;
            Hltb = hltb;
            Sessions = sessions;
        }

        // Null unless Playnite Achievements is there and readable.
        public TrophyStore Achievements { get; }
        public HltbReader Hltb { get; }
        public PlaySessions Sessions { get; }

        public static AddonData Find(IPlayniteAPI api, TrophyStore trophies) =>
            new AddonData(trophies.Availability == TrophyAvailability.Ready ? trophies : null, HltbReader.Find(api), PlaySessions.Find(api));
    }
}
