using System;
using System.Collections.Specialized;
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
        public void CoverOrderStartsWithTheRememberedGameThenFinishesTheVisibleRow()
        {
            Assert.Equal(new[] { 4, 3, 5, 6, 7, 2, 1, 0, 8 }, HomeShelves.CoverOrder(9, 4, 5));
            Assert.Equal(new[] { 7, 6, 8, 5, 4, 3, 2, 1, 0 }, HomeShelves.CoverOrder(9, 7, 5));
            Assert.Equal(new[] { 0, 1, 2 }, HomeShelves.CoverOrder(3, 0, 5));
            Assert.Empty(HomeShelves.CoverOrder(0, -1, 5));
        }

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

        [Fact]
        public void TheShelfPublishesTheCompleteCategoryInOneCollectionChange()
        {
            var home = new HomeModel();
            home.Games.Add(new HomeGame(Game("Previous"), _ => null));
            var next = new[] { new HomeGame(Game("First"), _ => null), new HomeGame(Game("Second"), _ => null) };
            var notifications = 0;
            home.Games.CollectionChanged += (sender, change) =>
            {
                notifications++;
                Assert.Equal(NotifyCollectionChangedAction.Reset, change.Action);
                Assert.Equal(next, home.Games.ToArray());
            };

            home.Games.ReplaceAll(next);

            Assert.Equal(1, notifications);
        }

        [Theory]
        [InlineData(true, true, ArtKind.Background)]
        [InlineData(false, true, ArtKind.Cover)]
        [InlineData(false, false, ArtKind.None)]
        public void ArtFallsBackFromBackgroundToCoverToThePalette(bool background, bool cover, ArtKind kind)
        {
            Assert.Equal(kind, HomeShelves.ArtFor(background, cover));
        }

        [Fact]
        public void InstalledShowsPlayedGamesFirstThenByName()
        {
            var games = new[] { Game("Zeta"), Game("Alpha"), Game("Played", 3), Game("Absent", 1) };
            foreach (var game in games) game.IsInstalled = game.Name != "Absent";

            Assert.Equal(new[] { "Played", "Alpha", "Zeta" }, HomeShelves.Installed(games).Select(g => g.Name));
        }

        [Fact]
        public void FavoritesLeaveOutHiddenGames()
        {
            var games = new[] { Game("Loved"), Game("Other"), Game("Secret", hidden: true) };
            games[0].Favorite = games[2].Favorite = true;

            Assert.Equal(new[] { "Loved" }, HomeShelves.Favorites(games).Select(g => g.Name));
        }

        [Fact]
        public void NeverPlayedShowsTheNewestUnplayedGamesFirst()
        {
            var timed = Game("Timed");
            timed.Playtime = 60;
            var games = new[] { Game("Older", addedDaysAgo: 30), Game("Played", 2), timed, Game("Newer", addedDaysAgo: 1) };

            Assert.Equal(new[] { "Newer", "Older" }, HomeShelves.NeverPlayed(games).Select(g => g.Name));
        }

        [Fact]
        public void APresetKeepsItsOwnOrder()
        {
            var games = new[] { Game("A", addedDaysAgo: 5), Game("B", addedDaysAgo: 1), Game("C", addedDaysAgo: 9) };

            Assert.Equal(new[] { "B", "A", "C" },
                HomeShelves.Preset(games, false, SortOrder.Added, SortOrderDirection.Descending).Select(g => g.Name));
        }

        [Fact]
        public void APresetWithoutAnOrderGoesByNameAndHidesHiddenGamesUnlessItShowsThem()
        {
            var games = new[] { Game("Beta"), Game("alpha"), Game("Hidden", hidden: true) };

            Assert.Equal(new[] { "alpha", "Beta" }, HomeShelves.Preset(games, false, null, null).Select(g => g.Name));
            Assert.Equal(3, HomeShelves.Preset(games, true, null, null).Count);
        }
    }
}
