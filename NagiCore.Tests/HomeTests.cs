using System;
using System.Linq;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class HomeTests
    {
        private static Game Game(string name, int? playedDaysAgo = null, int addedDaysAgo = 100, bool hidden = false) => new Game(name)
        {
            LastActivity = playedDaysAgo == null ? (DateTime?)null : DateTime.Now.AddDays(-playedDaysAgo.Value),
            Added = DateTime.Now.AddDays(-addedDaysAgo),
            Hidden = hidden
        };

        [Fact]
        public void JumpBackInShowsPlayedGamesMostRecentFirst()
        {
            var shelf = HomeShelves.JumpBackIn(new[] { Game("Old", 30), Game("Never"), Game("Yesterday", 1), Game("Hidden", 0, hidden: true) });

            Assert.Equal(new[] { "Yesterday", "Old" }, shelf.Select(g => g.Name));
        }

        [Fact]
        public void ANewLibraryShowsWhatWasAddedLast()
        {
            var shelf = HomeShelves.JumpBackIn(new[] { Game("First", addedDaysAgo: 9), Game("Latest", addedDaysAgo: 1) });

            Assert.Equal(new[] { "Latest", "First" }, shelf.Select(g => g.Name));
        }

        [Fact]
        public void TheShelfHoldsThirtyGames()
        {
            var shelf = HomeShelves.JumpBackIn(Enumerable.Range(0, 50).Select(i => Game("G" + i, i)));

            Assert.Equal(HomeShelves.ShelfSize, shelf.Count);
        }

        [Theory]
        [InlineData(true, true, ArtKind.Background)]
        [InlineData(false, true, ArtKind.Cover)]
        [InlineData(false, false, ArtKind.None)]
        public void ArtFallsBackFromBackgroundToCoverToThePalette(bool background, bool cover, ArtKind kind)
        {
            Assert.Equal(kind, HomeShelves.ArtFor(background, cover));
        }
    }
}
