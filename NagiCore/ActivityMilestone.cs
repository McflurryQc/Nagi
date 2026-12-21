using System;
using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    internal enum MilestoneKind { Completion, UltraRare, Rare }

    public sealed class ActivityMilestone
    {
        private readonly MilestoneKind kind;
        private readonly Guid gameId;
        private readonly DateTime date;

        private ActivityMilestone(MilestoneKind kind, Guid gameId, DateTime date, Trophy achievement = null)
        {
            this.kind = kind;
            this.gameId = gameId;
            this.date = date;
            Achievement = achievement;
        }

        internal Trophy Achievement { get; }
        public string AchievementName => Achievement?.Name;
        public string Date => TrophyText.Date(date);
        public TrophyGrade Grade => Achievement?.Grade ?? TrophyGrade.Platinum;
        public string Label => Words.Say(kind == MilestoneKind.Completion ? "NagiCoreTextLatestAchievementCompletion"
            : kind == MilestoneKind.UltraRare ? "NagiCoreTextLatestUltraRareAchievement" : "NagiCoreTextLatestRareAchievement");

        internal bool SameEvent(ActivityMilestone other) => other != null && kind == other.kind && gameId == other.gameId
            && (Achievement == null ? other.Achievement == null
                : other.Achievement != null && TrophyListing.Key(Achievement) == TrophyListing.Key(other.Achievement));

        internal GamePageTab Destination(TrophySet current, out Trophy achievement)
        {
            achievement = Achievement == null ? null : current?.Trophies.FirstOrDefault(item =>
                item.Unlocked && TrophyListing.Key(item) == TrophyListing.Key(Achievement));
            return current?.Total > 0 ? GamePageTab.Trophies : GamePageTab.Overview;
        }

        internal static IReadOnlyList<ActivityTile> Select(TrophyAvailability availability, IReadOnlyList<TrophySet> sets,
            IReadOnlyDictionary<Guid, ActivityGame> games)
        {
            if (availability != TrophyAvailability.Ready) return Array.Empty<ActivityTile>();

            ActivityMilestone completion = null, ultraRare = null, rare = null;
            foreach (var set in sets)
            {
                if (set.Total == 0 || !games.ContainsKey(set.GameId)) continue;
                var allDated = set.Total == set.Unlocked;
                foreach (var achievement in set.Trophies)
                {
                    if (!achievement.Unlocked || !(achievement.UnlockedAt is DateTime unlocked))
                    {
                        allDated = false;
                        continue;
                    }

                    switch (Rarity(achievement))
                    {
                        case MilestoneKind.UltraRare:
                            if (IsLater(ultraRare, set.GameId, unlocked, achievement))
                                ultraRare = new ActivityMilestone(MilestoneKind.UltraRare, set.GameId, unlocked, achievement);
                            break;
                        case MilestoneKind.Rare:
                            if (IsLater(rare, set.GameId, unlocked, achievement))
                                rare = new ActivityMilestone(MilestoneKind.Rare, set.GameId, unlocked, achievement);
                            break;
                    }
                }

                if (allDated && set.LastUnlock is DateTime completed && IsLater(completion, set.GameId, completed))
                    completion = new ActivityMilestone(MilestoneKind.Completion, set.GameId, completed);
            }

            var tiles = new List<ActivityTile>(3);
            foreach (var milestone in new[] { completion, ultraRare, rare })
            {
                if (milestone == null) continue;
                var tile = new ActivityTile(games[milestone.gameId], milestone);
                tile.PrepareArtwork();
                tiles.Add(tile);
            }
            return tiles;
        }

        private static bool IsLater(ActivityMilestone current, Guid gameId, DateTime date, Trophy achievement = null)
        {
            if (current == null || date != current.date) return current == null || date > current.date;
            var gameOrder = gameId.CompareTo(current.gameId);
            return gameOrder < 0 || (gameOrder == 0 && achievement != null && achievement.Order < current.Achievement.Order);
        }

        private static MilestoneKind? Rarity(Trophy achievement)
        {
            switch (achievement.Tier)
            {
                case "UltraRare": return MilestoneKind.UltraRare;
                case "Rare": return MilestoneKind.Rare;
                case "Uncommon":
                case "Common": return null;
            }
            if (!(achievement.Rarity is double share) || !(share >= 0 && share < 25)) return null;
            return share < 5 ? MilestoneKind.UltraRare : MilestoneKind.Rare;
        }
    }
}
