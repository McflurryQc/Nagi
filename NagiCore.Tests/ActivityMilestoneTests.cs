using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    [Collection("Words")]
    public sealed class ActivityMilestoneTests
    {
        private static readonly DateTime First = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime Later = First.AddDays(1);

        [Fact]
        public void TakesTheLatestOfEachCategoryAndUsesGameIdAndAchievementOrderForTies()
        {
            var first = Game(1);
            var second = Game(2);
            var hidden = Game(3, hidden: true);
            var newestCompletion = Set(first, Earned("Earlier ultra rare", First, 2), Earned("Later rare", Later, 5));
            var other = Set(second, Earned("Other ultra rare", First, 3), Earned("Other rare", First, 17));
            var excluded = Set(hidden, Earned("Hidden game", Later.AddDays(1), 1));
            var tiles = Select(new[] { first, second, hidden }, other, excluded, newestCompletion);
            Assert.Equal(new[] { first.Id, first.Id, first.Id }, tiles.Select(tile => tile.GameId));
            Assert.Equal(new[] { null, "Earlier ultra rare", "Later rare" }, tiles.Select(tile => tile.Milestone.AchievementName));

            var tie = Set(first, Earned("Listed second", First, 3, order: 2), Earned("Listed first", First, 4, order: 1));
            tiles = Select(new[] { first, second }, other, tie);
            Assert.Equal("Listed first", tiles[1].Milestone.AchievementName);
            Assert.Equal(first.Id, tiles[0].GameId);
        }

        [Fact]
        public void OmitsUndatedCompletionAndDoesNotTreatAPlatinumOrGoldGradeAsRarity()
        {
            var first = Game(1);
            var second = Game(2);
            var platinum = new Trophy { Name = "Platinum", SourceGrade = "platinum", Unlocked = true, UnlockedAt = Later };
            var commonGold = Earned("Common gold", First, 3, tier: "Common");
            commonGold.SourceGrade = "gold";
            var tiles = Select(new[] { first, second },
                Set(first, platinum, new Trophy()),
                Set(second, Earned("Undated", null, 1), commonGold, Earned("25 percent", Later, 25)));
            Assert.Empty(tiles);
        }

        [Theory]
        [InlineData(TrophyAvailability.Missing)]
        [InlineData(TrophyAvailability.Unsupported)]
        public void UnavailableAchievementsDoNotUseCachedMilestones(TrophyAvailability availability)
        {
            var game = Game(1);
            Assert.Empty(ActivityMilestone.Select(availability, new[] { Set(game, Earned("Ultra", First, 4)) }, Library(game)));
        }

        [Fact]
        public void ANewSnapshotAddsMilestonesWithoutAHistoryRefreshAndRetainsTheFocusedCategory()
        {
            var game = Game(1);
            var model = new ActivityModel();
            model.Show(null);
            model.ShowMilestones(Select(new[] { game }));
            Assert.False(model.HasGames);
            var ultra = Earned("Ultra", Later, 80, tier: "UltraRare");
            var rare = Earned("Rare", First, 5);
            model.ShowMilestones(Select(new[] { game }, Set(game, rare, new Trophy())));
            Assert.Same(model.Milestones, model.FocusedRow);
            Assert.Equal(Visibility.Visible, model.SessionsVisibility);
            Assert.Equal("Rare", model.FocusedMilestone.AchievementName);
            model.ShowMilestones(Select(new[] { game }, Set(game, ultra, rare)));
            Assert.Equal(2, model.FocusedIndex);
            Assert.Equal("Rare", model.FocusedMilestone.AchievementName);
            Assert.True(model.Move(NagiAction.MoveLeft));
            Assert.Equal("Ultra", model.FocusedMilestone.AchievementName);
            model.ShowMilestones(Select(new[] { game }, Set(game, rare, new Trophy())));
            Assert.Equal("Rare", model.FocusedMilestone.AchievementName);
            model.ShowMilestones(Array.Empty<ActivityTile>());
            Assert.Null(model.FocusedRow);
            Assert.Equal(Visibility.Collapsed, model.SessionsVisibility);
        }

        [Fact]
        public void AStaleUnlockOpensTheTabWithoutTargetingItAndMissingDataOpensOverview()
        {
            var game = Game(1);
            var rare = Earned("Rare", First, 5);
            var source = Set(game, rare, new Trophy());
            var milestone = Assert.Single(Select(new[] { game }, source)).Milestone;
            Assert.Equal(GamePageTab.Trophies, milestone.Destination(source, out var target));
            Assert.Same(rare, target);
            Assert.Equal(GamePageTab.Trophies, milestone.Destination(Set(game, new Trophy()), out target));
            Assert.Null(target);
            Assert.Equal(GamePageTab.Overview, milestone.Destination(null, out target));
            Assert.Null(target);
        }

        private static IReadOnlyList<ActivityTile> Select(Game[] games, params TrophySet[] sets) =>
            ActivityMilestone.Select(TrophyAvailability.Ready, sets, Library(games));

        private static IReadOnlyDictionary<Guid, ActivityGame> Library(params Game[] games) =>
            ActivityGame.Capture(games).ToDictionary(game => game.Id);

        private static Game Game(int id, bool hidden = false) =>
            new Game { Id = new Guid(id, 0, 0, new byte[8]), Name = "Game " + id, Hidden = hidden };

        private static TrophySet Set(Game game, params Trophy[] trophies) => new TrophySet(game.Id, game.Name, trophies);

        private static Trophy Earned(string name, DateTime? date, double rarity, int order = 0, string tier = "") =>
            new Trophy { Name = name, Unlocked = true, UnlockedAt = date, Rarity = rarity, Order = order, Tier = tier };
    }
}
