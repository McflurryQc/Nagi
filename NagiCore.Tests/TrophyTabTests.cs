using System;
using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public class TrophyTabTests : IDisposable
    {
        public void Dispose() => Words.Use("en");

        private static Trophy[] Trophies() => new[]
        {
            new Trophy { Name = "First", Order = 0, Unlocked = true, Rarity = 60, UnlockedAt = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc) },
            new Trophy { Name = "Second", Order = 1, Rarity = 2.5 },
            new Trophy { Name = "Third", Order = 2, Unlocked = true, Rarity = 10, UnlockedAt = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc) },
            new Trophy { Name = "Fourth", Order = 3 },
            new Trophy { Name = "Fifth", Order = 4, Rarity = 0.4 },
        };

        private static string Names(TrophyShow show, TrophyListOrder order) =>
            string.Join(",", TrophyListing.Of(Trophies(), show, order).Select(t => t.Name));

        [Fact]
        public void ShowsAllUnlockedOrLocked()
        {
            Assert.Equal("First,Second,Third,Fourth,Fifth", Names(TrophyShow.All, TrophyListOrder.Default));
            Assert.Equal("First,Third", Names(TrophyShow.Unlocked, TrophyListOrder.Default));
            Assert.Equal("Second,Fourth,Fifth", Names(TrophyShow.Locked, TrophyListOrder.Default));
        }

        [Fact]
        public void NewestUnlockedComesFirstThenTheLockedInOrder()
        {
            Assert.Equal("Third,First,Second,Fourth,Fifth", Names(TrophyShow.All, TrophyListOrder.NewestUnlocked));
        }

        [Fact]
        public void RarestFirstPutsTrophiesWithoutRarityLast()
        {
            Assert.Equal("Fifth,Second,Third,First,Fourth", Names(TrophyShow.All, TrophyListOrder.RarestFirst));
            Assert.Equal("Fifth,Second,Fourth", Names(TrophyShow.Locked, TrophyListOrder.RarestFirst));
        }

        [Theory]
        [InlineData("en", "Locked · Default order")]
        [InlineData("fr", "Verrouillés · Ordre par défaut")]
        public void TheLabelNamesTheShowAndTheOrder(string language, string expected)
        {
            Words.Use(language);
            Assert.Equal(expected, TrophyListing.Label(TrophyShow.Locked, TrophyListOrder.Default));
        }

        [Theory]
        [InlineData("en", "Show", "Sort by")]
        [InlineData("fr", "Afficher", "Trier par")]
        public void TheChoiceGroupsHaveLocalizedHeadings(string language, string show, string sortBy)
        {
            Words.Use(language);
            var model = new TrophyTabModel();

            Assert.Equal(new[] { show, null, null, sortBy, null, null }, model.Choices.Select(choice => choice.Group));
        }

        [Theory]
        [InlineData("en", "All · Newest unlocked")]
        [InlineData("fr", "Tous · Derniers débloqués")]
        public void OpensInTheStartingOrderAndFocusesTheRequestedUnlock(string language, string label)
        {
            Words.Use(language);
            var trophies = Trophies();
            var tab = new TrophyTab();

            tab.Start(trophies[0], TrophyListOrder.NewestUnlocked);
            tab.Use(new TrophySet(Guid.NewGuid(), "Game", trophies));

            Assert.Equal(label, tab.Model.Label);
            Assert.Equal(new[] { "Third", "First", "Second", "Fourth", "Fifth" }, tab.Model.Rows.Select(row => row.Name));
            Assert.Equal("First", Assert.Single(tab.Model.Rows, row => row.IsFocused).Name);
        }

        [Fact]
        public void StandaloneFocusStopsAtBothEnds()
        {
            var tab = new TrophyTab(standalone: true);
            var left = false;
            tab.LeftList += () => left = true;
            tab.Start(null, TrophyListOrder.Default);
            tab.Use(new TrophySet(Guid.NewGuid(), "Game", Trophies()));
            void Press(NagiAction action) => tab.Handle(new NagiInput(PadButton.A, action, InputKind.Press, InputSource.Controller));

            Press(NagiAction.MoveUp);
            Assert.True(tab.Model.Rows.First().IsFocused);
            for (var i = 0; i < tab.Model.Rows.Count; i++) Press(NagiAction.MoveDown);
            Assert.True(tab.Model.Rows.Last().IsFocused);
            Assert.False(left);
        }

        [Fact]
        public void AShowsATrophyLargeAndYRevealsAHiddenOneThere()
        {
            var tab = new TrophyTab();
            tab.Use(new TrophySet(Guid.NewGuid(), "Game", new[] { new Trophy { Name = "Secret", Hidden = true, Order = 0 }, new Trophy { Name = "Open", Order = 1 } }));
            NagiInput Press(NagiAction action) => new NagiInput(PadButton.A, action, InputKind.Press, InputSource.Controller);

            tab.Handle(Press(NagiAction.MoveDown));
            Assert.True(tab.Handle(Press(NagiAction.Confirm)));
            Assert.Equal("Hidden achievement", tab.Model.Detail.Name);
            Assert.Equal(HintPlace.TrophyDetailHidden, tab.HintPlace);

            tab.Handle(Press(NagiAction.Search));
            Assert.Equal("Secret", tab.Model.Detail.Name);
            tab.Handle(Press(NagiAction.Back));
            Assert.Null(tab.Model.Detail);
            Assert.True(tab.InList);
        }

        [Fact]
        public void AHiddenLockedTrophyShowsOnlyOnceRevealed()
        {
            var row = new TrophyRow(new Trophy { Name = "Secret ending", Description = "See it all", Hidden = true, Rarity = 3.2 }, false);

            Assert.True(row.Concealed);
            Assert.Equal("Hidden achievement", row.Name);
            Assert.Null(row.Description);
            Assert.Equal("3.2%", row.RarityLine);

            row.Reveal();

            Assert.False(row.Concealed);
            Assert.Equal("Secret ending", row.Name);
            Assert.Equal("See it all", row.Description);
        }

        [Fact]
        public void AnUnlockedHiddenTrophyShowsLikeAnyOther()
        {
            var row = new TrophyRow(new Trophy { Name = "Secret ending", Hidden = true, Unlocked = true }, false);

            Assert.False(row.Concealed);
            Assert.Equal("Secret ending", row.Name);
        }

        [Fact]
        public void WhenSaysTheDateTheProgressOrLocked()
        {
            var unlocked = new TrophyRow(new Trophy { Unlocked = true, UnlockedAt = new DateTime(2025, 5, 12, 12, 0, 0, DateTimeKind.Utc) }, false);
            var counting = new TrophyRow(new Trophy { Progress = 12, ProgressOf = 50 }, false);
            var locked = new TrophyRow(new Trophy(), false);

            Assert.Equal("May 12, 2025", unlocked.When);
            Assert.Equal("12 / 50", counting.When);
            Assert.Null(locked.When);
            Assert.Equal("Still locked", locked.Status);
        }

        [Fact]
        public void GamePageGradesOnlyCountEarnedTrophiesAndKeepPlatinum()
        {
            var trophies = Trophies();
            var set = new TrophySet(Guid.NewGuid(), "Game", trophies);
            var tab = new TrophyTab();
            tab.Use(set);

            Assert.Equal("1 silver · 1 bronze", GameTrophyText.Grades(set));
            Assert.Equal(new[] { TrophyGrade.Silver, TrophyGrade.Bronze }, tab.Model.Grades.Select(g => g.Grade));
            Assert.False(tab.Model.Platinum);
            Assert.Equal("Last unlock May 1", TrophyText.LastUnlock(set.LastUnlock, new DateTime(2026, 12, 7)));

            var complete = new TrophySet(set.GameId, "Game", new[] { trophies[0] });
            tab.Use(complete);
            Assert.Equal("1 platinum · 1 bronze", GameTrophyText.Grades(complete));
            Assert.True(tab.Model.Platinum);
            Assert.Equal(TrophyGrade.Bronze, Assert.Single(tab.Model.Grades).Grade);

            var locked = new TrophySet(set.GameId, "Game", new[] { trophies[1] });
            tab.Use(locked);
            Assert.Null(GameTrophyText.Grades(locked));
            Assert.Null(TrophyText.LastUnlock(locked.LastUnlock, DateTime.Now));
            Assert.Empty(tab.Model.Grades);
        }

        [Fact]
        public void GradesHaveNames()
        {
            Assert.Equal("Gold", TrophyListing.GradeName(TrophyGrade.Gold));
            Assert.Equal(Enum.GetValues(typeof(TrophyGrade)).Length, TrophyListing.GradeNames.Length);
        }
    }
}
