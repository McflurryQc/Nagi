using System;
using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public class TrophiesScreenTests : IDisposable
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 4, 18, 0, 0, DateTimeKind.Local);

        public void Dispose() => Words.Use("en");

        private static Trophy Got(double rarity, int daysAgo, string name = "T") =>
            new Trophy { Name = name, Unlocked = true, Rarity = rarity, UnlockedAt = Now.AddDays(-daysAgo).ToUniversalTime() };

        private static Trophy Locked(double rarity) => new Trophy { Name = "L", Rarity = rarity };

        private static TrophySet Game(string name, params Trophy[] trophies) => new TrophySet(Guid.NewGuid(), name, trophies);

        private static TrophySet[] ThreeGames() => new[]
        {
            Game("Celeste", Got(2, 1, "Summit"), Got(30, 3)),
            Game("Hades", Got(12, 0, "Escape"), Locked(1), Locked(40), Locked(50)),
            Game("Atomicrops", Locked(3), Locked(20)),
        };

        [Fact]
        public void GradeTotalsCountEarnedTrophiesAndPlatinumsOncePerGame()
        {
            var grades = TrophyText.Grades(ThreeGames());

            Assert.Equal(new[] { TrophyGrade.Platinum, TrophyGrade.Gold, TrophyGrade.Silver, TrophyGrade.Bronze }, grades.Select(g => g.Grade));
            Assert.Equal(new[] { 1, 1, 1, 1 }, grades.Select(g => g.Count));
        }

        [Fact]
        public void GradeTotalsOmitUnearnedGrades()
        {
            var grade = Assert.Single(TrophyText.Grades(new[] { Game("Hades", Got(12, 0), Locked(1)) }));
            Assert.Equal(TrophyGrade.Silver, grade.Grade);
            Assert.Equal(1, grade.Count);
        }

        [Fact]
        public void LatestUnlocksAreNewestFirstAndCapped()
        {
            var latest = TrophyText.LatestOf(ThreeGames(), 2);

            Assert.Equal(new[] { "Escape", "Summit" }, latest.Select(t => t.Trophy.Name));
            Assert.Equal("Hades", latest[0].Game.Name);
        }

        [Fact]
        public void LatestLeavesOutLockedAndUndatedTrophies()
        {
            var undated = new Trophy { Name = "Old", Unlocked = true };
            var latest = TrophyText.LatestOf(new[] { Game("A", undated, Locked(5)) }, 12);

            Assert.Empty(latest);
        }

        [Fact]
        public void AgoSaysTodayYesterdayDaysThenTheDate()
        {
            Assert.Equal("Today", TrophyText.Ago(Now.AddHours(-2).ToUniversalTime(), Now));
            Assert.Equal("Yesterday", TrophyText.Ago(Now.AddDays(-1).ToUniversalTime(), Now));
            Assert.Equal("2 days ago", TrophyText.Ago(Now.AddDays(-2).ToUniversalTime(), Now));
            Assert.Equal("October 1, 2026", TrophyText.Ago(new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Local).ToUniversalTime(), Now));
        }

        [Fact]
        public void AgoSpeaksFrench()
        {
            Words.Use("fr");

            Assert.Equal("Aujourd'hui", TrophyText.Ago(Now.ToUniversalTime(), Now));
            Assert.Equal("il y a 2 jours", TrophyText.Ago(Now.AddDays(-2).ToUniversalTime(), Now));
        }

        [Theory]
        [InlineData(TrophyGameOrder.LastUnlocked, "Hades,Celeste,Atomicrops")]
        [InlineData(TrophyGameOrder.MostComplete, "Celeste,Hades,Atomicrops")]
        [InlineData(TrophyGameOrder.LeastComplete, "Atomicrops,Hades,Celeste")]
        [InlineData(TrophyGameOrder.NameAZ, "Atomicrops,Celeste,Hades")]
        [InlineData(TrophyGameOrder.NameZA, "Hades,Celeste,Atomicrops")]
        [InlineData(TrophyGameOrder.MostTrophies, "Hades,Atomicrops,Celeste")]
        public void EachOrderSortsTheGames(TrophyGameOrder order, string expected)
        {
            var names = TrophyOrders.Sort(ThreeGames(), order).Select(s => s.Name);

            Assert.Equal(expected, string.Join(",", names));
        }

        [Fact]
        public void LastUnlockedPutsGamesWithoutAnUnlockLast()
        {
            var sets = new[] { Game("Zeta", Got(50, 9)), Game("Alpha", Locked(50)), Game("Mid", Got(50, 2)) };

            Assert.Equal("Mid,Zeta,Alpha", string.Join(",", TrophyOrders.Sort(sets, TrophyGameOrder.LastUnlocked).Select(s => s.Name)));
        }

        [Fact]
        public void EveryOrderHasALabel()
        {
            Assert.Equal(Enum.GetValues(typeof(TrophyGameOrder)).Length, TrophyOrders.Labels.Length);
        }
    }
}
