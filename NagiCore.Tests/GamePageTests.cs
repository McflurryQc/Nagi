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
