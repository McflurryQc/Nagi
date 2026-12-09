using System.Linq;
using Nagi.Core;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class GamePageTests
    {
        private const ulong Mb = 1024UL * 1024;
        private const ulong Gb = Mb * 1024;

        [Fact]
        public void InstallChipReadsLikeTheSpec()
        {
            Assert.Equal("Installed · 850 MB", InstallText.For(true, 850 * Mb));
            Assert.Equal("Installed · 4.3 GB", InstallText.For(true, (ulong)(4.25 * Gb)));
            Assert.Equal("Installed · 18 GB", InstallText.For(true, (ulong)(18.4 * Gb)));
            Assert.Equal("Installed", InstallText.For(true, null));
            Assert.Equal("Installed", InstallText.For(true, 0));
            Assert.Equal("Not installed", InstallText.For(false, 18 * Gb));
        }

        [Fact]
        public void CardFactsLeaveOutWhatIsMissing()
        {
            var source = new GameFactSource
            {
                Developers = new[] { "Supergiant Games" },
                Released = new ReleaseDate(2025, 9, 25),
                Genres = new[] { "Action", "Roguelike", "RPG", "Indie" }
            };

            var facts = GameFacts.Card(source);

            Assert.Equal(new[] { "Developer", "Released", "Genres" }, facts.Select(f => f.Label));
            Assert.Equal("September 25, 2025", facts[1].Value);
            Assert.Equal("Action · Roguelike · RPG", facts[2].Value);
        }

        [Fact]
        public void NoFactsMeansNoCard()
        {
            Assert.Empty(GameFacts.Card(new GameFactSource()));
        }

        [Fact]
        public void AboutListsEverything()
        {
            var source = new GameFactSource
            {
                Developers = new[] { "A", "B", "C" },
                Genres = new[] { "Action", "Roguelike", "RPG", "Indie" },
                Platforms = new[] { "PC (Windows)" },
                Library = "Steam"
            };

            var facts = GameFacts.About(source);

            Assert.Equal(new[] { "Developers", "Genres", "Platforms", "Library" }, facts.Select(f => f.Label));
            Assert.Equal("A, B, C", facts[0].Value);
            Assert.Equal("Action · Roguelike · RPG · Indie", facts[1].Value);
        }

        [Fact]
        public void PartialDatesShowWhatIsKnown()
        {
            Assert.Equal("May 2024", GameFacts.Date(new ReleaseDate(2024, 5)));
            Assert.Equal("2024", GameFacts.Date(new ReleaseDate(2024)));
            Assert.Null(GameFacts.Date(null));
        }
    }
}

namespace Nagi.Core.Tests
{
    public class BeatCardTests
    {
        private const long Hour = 3600;
        private static readonly BeatTimes Hades = new BeatTimes(30 * Hour, 45 * Hour, 70 * Hour);

        [Fact]
        public void BetweenMainAndExtrasReadsLikeTheSpec()
        {
            var card = BeatCard.For(Hades, HltbTimes.MainStory, 41 * Hour);

            Assert.Equal(new[] { "30 h", "45 h", "70 h" }, card.Times.Select(t => t.Value));
            Assert.Equal(new[] { "Main story", "+ Extras", "Completionist" }, card.Times.Select(t => t.Label));
            Assert.Equal(0.586, card.Fill, 3);
            Assert.Equal(new[] { 0.429, 0.643 }, card.Marks.Select(m => System.Math.Round(m, 3)));
            Assert.Equal("You: 41 h · past main", card.You);
            Assert.Equal("≈ 4 h to finish Extras", card.Next);
        }

        [Fact]
        public void BeforeTheFirstTimeOnlyTheHoursShow()
        {
            var card = BeatCard.For(Hades, HltbTimes.MainStory, 12 * Hour);

            Assert.Equal("You: 12 h", card.You);
            Assert.Equal("≈ 18 h to finish the main story", card.Next);
        }

        [Fact]
        public void PastEveryTime()
        {
            var card = BeatCard.For(Hades, HltbTimes.MainStory, 80 * Hour);

            Assert.Equal(1.0, card.Fill);
            Assert.Equal("You: 80 h · past completionist", card.You);
            Assert.Equal("Past every time", card.Next);
        }

        [Fact]
        public void NeverPlayedShowsTheTimesAlone()
        {
            var card = BeatCard.For(Hades, HltbTimes.MainStory, 0);

            Assert.Equal(3, card.Times.Count);
            Assert.Equal(0, card.Fill);
            Assert.Null(card.You);
            Assert.Null(card.Next);
        }

        [Fact]
        public void MissingTimesAreLeftOut()
        {
            var card = BeatCard.For(new BeatTimes(10 * Hour, 0, 25 * Hour), HltbTimes.MainStory, 0);

            Assert.Equal(new[] { "Main story", "Completionist" }, card.Times.Select(t => t.Label));
            Assert.Equal(new[] { 0.4 }, card.Marks);
        }

        [Fact]
        public void OffOrNoTimesMeansNoCard()
        {
            Assert.Null(BeatCard.For(Hades, HltbTimes.Off, 0));
            Assert.Null(BeatCard.For(null, HltbTimes.MainStory, 0));
            Assert.Null(BeatCard.For(new BeatTimes(0, 0, 0), HltbTimes.MainStory, 0));
        }
    }
}

namespace Nagi.Core.Tests
{
    public class GamePageTabTests
    {
        [Fact]
        public void TheTrophiesTabIsLabelledAchievements()
        {
            Assert.Equal("Achievements", new PageTabItem(GamePageTab.Trophies, _ => { }).Label);
        }

        [Fact]
        public void TheTrophiesSectionIsNamedAchievements()
        {
            Assert.Equal("Achievements", TopBar.Name(NagiScreen.Trophies));
            Assert.Equal("Store", TopBar.Name(NagiScreen.Store));
        }

        [Fact]
        public void TabsStepWithoutWrapping()
        {
            var tabs = PageTabs.For(false);
            Assert.Equal(new[] { GamePageTab.Overview, GamePageTab.About, GamePageTab.Trophies }, tabs);
            Assert.Equal(GamePageTab.About, PageTabs.Step(tabs, GamePageTab.Overview, 1));
            Assert.Equal(GamePageTab.Trophies, PageTabs.Step(tabs, GamePageTab.About, 1));
            Assert.Equal(GamePageTab.Trophies, PageTabs.Step(tabs, GamePageTab.Trophies, 1));
            Assert.Equal(GamePageTab.Overview, PageTabs.Step(tabs, GamePageTab.Overview, -1));
            Assert.Equal(GamePageTab.Overview, PageTabs.Step(tabs, GamePageTab.About, -1));
        }

        [Fact]
        public void TimelineComesAfterTrophiesWhileItsSwitchIsOn()
        {
            var tabs = PageTabs.For(true);
            Assert.Equal(GamePageTab.Timeline, PageTabs.Step(tabs, GamePageTab.Trophies, 1));
            Assert.Equal(GamePageTab.Timeline, PageTabs.Step(tabs, GamePageTab.Timeline, 1));
            Assert.Equal(GamePageTab.Trophies, PageTabs.Step(tabs, GamePageTab.Timeline, -1));
            Assert.True(new NagiSettings().Timeline);
        }

        [Fact]
        public void TimelineHintsFollowTheFocusedDay()
        {
            Assert.Equal(new[] { "A Details", "←→ Achievements", "↑↓ Days", "LB RB Tabs", "B Back" }, Read(HintPlace.GamePageTimelineTrophies, ButtonStyle.Xbox, null));
            Assert.Equal(new[] { "A Details", "↑↓ Days", "LB RB Tabs", "B Back" }, Read(HintPlace.GamePageTimelineTrophy, ButtonStyle.Xbox, null));
            Assert.Equal(new[] { "↑↓ Days", "LB RB Tabs", "B Back" }, Read(HintPlace.GamePageTimeline, ButtonStyle.Xbox, null));
        }

        private static string[] Read(HintPlace place, ButtonStyle style, string action) =>
            HintSets.For(place, style, false, action).Select(h => (h.Key + " " + h.SecondKey).Trim() + " " + h.Label).ToArray();

        [Fact]
        public void PageHintsNameTheFocusedAction()
        {
            Assert.Equal(new[] { "A Resume", "X Game settings", "LB RB Tabs", "B Back" }, Read(HintPlace.GamePage, ButtonStyle.Xbox, "Resume"));
        }

        [Fact]
        public void AboutAddsScrolling()
        {
            Assert.Equal(new[] { "✕ Play", "▢ Game settings", "↑↓ Scroll", "L1 R1 Tabs", "◯ Back" }, Read(HintPlace.GamePageAbout, ButtonStyle.PlayStation, "Play"));
        }
    }
}

namespace Nagi.Core.Tests
{
    public class GamePageHintTests
    {
        [Fact]
        public void GameSettingsFocusedIsNotNamedTwice()
        {
            var hints = HintSets.For(HintPlace.GamePageAbout, ButtonStyle.Xbox, false, HintSets.GameSettings)
                .Select(h => (h.Key + " " + h.SecondKey).Trim() + " " + h.Label);

            Assert.Equal(new[] { "A Game settings", "↑↓ Scroll", "LB RB Tabs", "B Back" }, hints);
        }
    }
}
