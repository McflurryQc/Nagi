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

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void PageKeepsItsRowAndReturnsToItsEntry(bool latest)
        {
            var service = new AllGamesService();
            var id = Guid.NewGuid();
            var game = new FakeGameData { PlayniteGameId = id, GameName = "Celeste" };
            game.Achievements.Add(new FakeItem { DisplayName = "Secret", Hidden = true, DefaultOrderIndex = 1 });
            game.Achievements.Add(new FakeItem { DisplayName = "Summit", Unlocked = true, UnlockTimeUtc = Now, DefaultOrderIndex = 2 });
            service.Games.Add(game);
            var other = new FakeGameData { PlayniteGameId = Guid.NewGuid(), GameName = "Hades" };
            other.Achievements.Add(new FakeItem { DisplayName = "Escape", Unlocked = true, UnlockTimeUtc = Now.AddHours(1) });
            service.Games.Add(other);

            var posts = new System.Collections.Concurrent.BlockingCollection<Action>();
            var store = new TrophyStore(() => new TrophySource(service, null, exists: path => false), posts.Add);
            var live = new LiveState();
            var screen = new TrophiesScreen(null, live, store);
            void Press(NagiAction action) => screen.Handle(new NagiInput(PadButton.A, action, InputKind.Press, InputSource.Controller));
            string Focused() => screen.Page.Tab.Rows.Single(r => r.IsFocused).Name;
            screen.Show(true);
            screen.RefreshAfterSwitch();
            for (var i = 0; i < 2; i++)
            {
                Assert.True(posts.TryTake(out var update, 5000));
                update();
            }

            Guid? requested = null;
            screen.GameRequested += (gameId, trophy) => { requested = gameId; Assert.Null(trophy); };
            if (latest) Press(NagiAction.MoveRight);
            else
            {
                Press(NagiAction.MoveDown);
                Press(NagiAction.MoveDown);
            }
            Press(NagiAction.Confirm);
            Assert.Null(requested);
            Assert.Equal(id, screen.Page.GameId);
            Assert.Equal("All · Default order", screen.Page.Tab.Label);
            Assert.Equal(latest ? "Summit" : "Hidden achievement", Focused());
            Assert.Equal(System.Windows.Visibility.Collapsed, live.SectionsVisibility);
            Assert.Equal("Achievements", live.BackLabel);

            if (latest) Press(NagiAction.MoveUp);
            Assert.Equal(HintPlace.AchievementsPageHidden, screen.HintPlace);
            Press(NagiAction.Confirm);
            Assert.Equal(HintPlace.TrophyDetailHidden, screen.HintPlace);
            Press(NagiAction.Search);
            Assert.Equal("Secret", screen.Page.Tab.Detail.Name);
            Press(NagiAction.Back);
            Assert.Equal(HintPlace.AchievementsPage, screen.HintPlace);

            game.Achievements.Add(new FakeItem { DisplayName = "Earlier", DefaultOrderIndex = 0 });
            store.Read(id);
            posts.Take()();
            Assert.Equal("Secret", Focused());
            foreach (var action in new[] { NagiAction.PreviousSection, NagiAction.NextSection, NagiAction.PreviousTab,
                NagiAction.NextTab, NagiAction.SwitchScreen }) Press(action);
            Assert.Equal("Secret", Focused());
            Press(NagiAction.GameMenu);
            Assert.Equal(id, requested);
            Assert.Equal("Secret", Focused());

            Press(NagiAction.SortFilter);
            Assert.Equal(HintPlace.TrophiesOrder, screen.HintPlace);
            Press(NagiAction.Back);
            Assert.Equal("Secret", Focused());
            Press(NagiAction.SortFilter);
            Press(NagiAction.MoveDown);
            Press(NagiAction.Confirm);
            Assert.Equal("Unlocked · Default order", screen.Page.Tab.Label);
            Press(NagiAction.Back);
            Assert.Null(screen.Page);
            Assert.Equal(System.Windows.Visibility.Visible, live.SectionsVisibility);
            Assert.Null(live.BackLabel);
            Press(NagiAction.Confirm);
            Assert.Equal(id, screen.Page.GameId);
            Assert.Equal(latest ? "Summit" : "Earlier", Focused());
            Assert.Equal("All · Default order", screen.Page.Tab.Label);
            Assert.True(screen.Page.Tab.Rows.Single(r => r.Trophy.Name == "Secret").Concealed);

            service.Games.Remove(game);
            store.Read(id);
            posts.Take()();
            Assert.Equal("No achievements for this game", screen.Page.Tab.Note);
            Assert.Empty(screen.Page.Tab.Rows);
            Press(NagiAction.Back);
            Assert.Null(screen.Page);
        }

        [Fact]
        public void PageUsesTheCurrentProfileOrderEachTimeItOpens()
        {
            var game = new FakeGameData { PlayniteGameId = Guid.NewGuid(), GameName = "Celeste" };
            game.Achievements.Add(new FakeItem { DisplayName = "Locked", DefaultOrderIndex = 1 });
            game.Achievements.Add(new FakeItem { DisplayName = "Summit", Unlocked = true, UnlockTimeUtc = Now, DefaultOrderIndex = 2 });
            var service = new AllGamesService();
            service.Games.Add(game);
            using (var posts = new System.Collections.Concurrent.BlockingCollection<Action>())
            {
                var settings = new NagiSettings { AchievementsOrder = TrophyListOrder.NewestUnlocked };
                var store = new TrophyStore(() => new TrophySource(service, null, exists: path => false), posts.Add);
                var screen = new TrophiesScreen(null, new LiveState(), store, () => settings);
                void Press(NagiAction action) => screen.Handle(new NagiInput(PadButton.A, action, InputKind.Press, InputSource.Controller));

                screen.Show(true);
                screen.RefreshAfterSwitch();
                for (var i = 0; i < 2; i++)
                {
                    Assert.True(posts.TryTake(out var update, 5000));
                    update();
                }

                Press(NagiAction.MoveDown);
                Press(NagiAction.MoveDown);
                Press(NagiAction.Confirm);
                Assert.Equal("All · Newest unlocked", screen.Page.Tab.Label);
                Assert.Equal("Summit", screen.Page.Tab.Rows.First().Name);
                Assert.True(screen.Page.Tab.Rows.First().IsFocused);

                settings.AchievementsOrder = TrophyListOrder.Default;
                Assert.Equal("All · Newest unlocked", screen.Page.Tab.Label);
                Press(NagiAction.Back);
                Press(NagiAction.Confirm);
                Assert.Equal("All · Default order", screen.Page.Tab.Label);
                Assert.Equal("Locked", screen.Page.Tab.Rows.First().Name);
            }
        }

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
            Assert.Equal("October 1", TrophyText.Ago(new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Local).ToUniversalTime(), Now));
        }

        [Fact]
        public void AgoSpeaksFrench()
        {
            Words.Use("fr");

            Assert.Equal("Aujourd’hui", TrophyText.Ago(Now.ToUniversalTime(), Now));
            Assert.Equal("il y a 2 jours", TrophyText.Ago(Now.AddDays(-2).ToUniversalTime(), Now));
        }

        [Theory]
        [InlineData("en", "Today", "Yesterday", "19 days ago", "October 26", "October 26, 2025")]
        [InlineData("fr", "Aujourd’hui", "Hier", "il y a 19 jours", "26 octobre", "26 octobre 2025")]
        public void SinceUsesRelativeDaysThenShortDates(string language, string today, string yesterday, string recent,
            string thisYear, string lastYear)
        {
            Words.Use(language);
            var october = new DateTime(Now.Year, 10, 26, 12, 0, 0, DateTimeKind.Local);

            Assert.Equal(today, TrophyText.Since(Now.ToUniversalTime(), Now));
            Assert.Equal(yesterday, TrophyText.Since(Now.AddDays(-1).ToUniversalTime(), Now));
            Assert.Equal(recent, TrophyText.Since(Now.AddDays(-19).ToUniversalTime(), Now));
            Assert.Equal(thisYear, TrophyText.Since(october.ToUniversalTime(), Now));
            Assert.Equal(lastYear, TrophyText.Since(october.AddYears(-1).ToUniversalTime(), Now));
        }

        [Fact]
        public void HeaderShowsCollectionTotalsAndAnOptionalCheckingSuffix()
        {
            var model = new TrophiesModel();
            model.UpdateTotals(1006, 16831, 224);

            Assert.Equal("1,006 / 16,831 · 224 games", model.SummaryText);
            Assert.Equal("· checking 2 of 10", TrophyText.Checking(new TrophyChecking(2, 10, 0.2)));
            Assert.Equal("· checking…", TrophyText.Checking(new TrophyChecking(0, 0, 0)));
            Assert.Null(TrophyText.Checking(null));

            Words.Use("fr");
            Assert.Equal("· recherche 2 sur 10", TrophyText.Checking(new TrophyChecking(2, 10, 0.2)));
            Assert.Equal("· recherche…", TrophyText.Checking(new TrophyChecking(0, 0, 0)));
        }

        [Fact]
        public void GameRowShowsOnlyEarnedGradesInOrder()
        {
            var game = Game("Celeste", Got(12, 19), Got(30, 22), Got(32, 35));
            var row = new TrophyGameRow(game, null, Now);

            Assert.Equal(new[] { TrophyGrade.Platinum, TrophyGrade.Silver, TrophyGrade.Bronze }, row.Grades.Select(g => g.Grade));
            Assert.Equal(new[] { 1, 1, 2 }, row.Grades.Select(g => g.Count));
            Assert.Equal("19 days ago", row.LastText);
            Assert.Equal("Celeste · 19 days ago", TrophyText.Detail(new TrophyTile(game, game.Trophies[0]), Now));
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
