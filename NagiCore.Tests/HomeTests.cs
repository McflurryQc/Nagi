using System;
using System.Collections.Specialized;
using System.Linq;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class HomeTests
    {
        [Fact]
        public void PinningAfterPresetSortingLeavesThePresetAndHiddenGamesAlone()
        {
            var first = Game("A");
            var last = Game("Z");
            var hidden = Game("B", hidden: true);
            var sorted = HomeShelves.Preset(new[] { last, hidden, first }, false, null, null);
            var personal = new PersonalGames();
            personal.Toggle(hidden.Id);
            personal.Toggle(last.Id);
            Assert.Equal(new[] { last, first }, personal.Promote(sorted));
            Assert.Equal(new[] { first, last }, sorted);
            personal.Toggle(last.Id);
            Assert.Equal(sorted, personal.Promote(sorted));
        }

        private static Game Game(string name, int? playedDaysAgo = null, int addedDaysAgo = 100, bool hidden = false) => new Game(name)
        {
            LastActivity = playedDaysAgo == null ? (DateTime?)null : DateTime.Now.AddDays(-playedDaysAgo.Value),
            Added = DateTime.Now.AddDays(-addedDaysAgo),
            Hidden = hidden
        };

        [Fact]
        public void SpotlightStatusUsesAvailablePlaytime()
        {
            var game = new Game("Test") { IsInstalled = true, Playtime = 7200 };
            Assert.Equal("Installed · 2 h played", new HomeGame(game, _ => null).SpotlightStatus);
            Assert.Equal("Not installed", new HomeGame(new Game("Other"), _ => null).SpotlightStatus);
        }

        [Fact]
        public void CoverOrderStartsWithTheRememberedGameThenFinishesTheVisibleRow()
        {
            Assert.Equal(new[] { 4, 3, 5, 6, 7, 2, 1, 0, 8 }, HomeShelves.CoverOrder(9, 4, 5));
            Assert.Equal(new[] { 7, 6, 8, 5, 4, 3, 2, 1, 0 }, HomeShelves.CoverOrder(9, 7, 5));
            Assert.Equal(new[] { 0, 1, 2 }, HomeShelves.CoverOrder(3, 0, 5));
            Assert.Empty(HomeShelves.CoverOrder(0, -1, 5));
        }

        [Fact]
        public void GridScrollsOnlyWhenLeavingTheVisibleRows()
        {
            var grid = new HomeShelfLayout(HomeLayout.VerticalGrid, false);
            Assert.Equal(4, grid.Columns);
            Assert.Equal(12, grid.Capacity);
            Assert.Equal(0, grid.FirstVisible(0, 0, 0));
            Assert.Equal(0, grid.Move(0, 0, NagiAction.MoveDown));
            Assert.False(grid.EnterActions(0, 0, NagiAction.MoveRight, InputKind.Press));
            Assert.True(grid.EnterActions(0, 1, NagiAction.MoveRight, InputKind.Press));
            Assert.Equal(9, grid.Move(7, 10, NagiAction.MoveDown));
            Assert.Equal(9, grid.Move(9, 10, NagiAction.MoveDown));
            Assert.Equal(0, grid.FirstVisible(11, 30, 0));
            Assert.Equal(4, grid.FirstVisible(12, 30, 0));
            Assert.Equal(4, grid.FirstVisible(6, 30, 4));
            Assert.Equal(0, grid.FirstVisible(1, 30, 4));
            Assert.Equal(20, grid.FirstVisible(29, 30, 0));
            var order = HomeShelves.CoverOrder(30, 25, grid.Capacity, 20).Take(10).ToList();
            Assert.Equal(25, order.First());
            Assert.Equal(Enumerable.Range(20, 10), order.OrderBy(i => i));

            var square = new HomeShelfLayout(HomeLayout.VerticalGrid, true);
            Assert.Equal(3, square.Columns);
            Assert.Equal(9, square.Capacity);
            Assert.Equal(21, square.FirstVisible(29, 30, 0));
            Assert.Equal(26, square.Move(29, 30, NagiAction.MoveUp));
            Assert.Equal(3, new HomeShelfLayout(HomeLayout.VerticalGrid, false, 1500).Columns);
        }

        [Fact]
        public void GridEdgesNeedAFreshPressToLeaveTheRow()
        {
            var grid = new HomeShelfLayout(HomeLayout.VerticalGrid, false);
            Assert.Equal(3, grid.Move(3, 8, NagiAction.MoveRight));
            Assert.Equal(4, grid.Move(4, 8, NagiAction.MoveLeft));
            Assert.False(grid.EnterActions(3, 8, NagiAction.MoveRight, InputKind.Repeat));
            Assert.False(grid.EnterActions(4, 8, NagiAction.MoveRight, InputKind.Press));
            Assert.True(grid.EnterActions(3, 8, NagiAction.MoveRight, InputKind.Press));
            Assert.True(grid.EnterActions(7, 8, NagiAction.MoveRight, InputKind.Press));
            Assert.True(grid.ReturnToCover(HomeAction.Main, NagiAction.MoveLeft, InputKind.Press));
            Assert.False(grid.ReturnToCover(HomeAction.Main, NagiAction.MoveLeft, InputKind.Repeat));
            Assert.False(grid.ReturnToCover(HomeAction.Details, NagiAction.MoveLeft, InputKind.Press));
            Assert.True(grid.AtTop(2, 8, false));
            Assert.False(grid.AtTop(4, 8, false));
            Assert.True(grid.AtTop(7, 8, true));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SpotlightCentersSelectionAndReturnsFromActions(bool square)
        {
            var shelf = new HomeShelfLayout(HomeLayout.LeftShelf, square);
            Assert.Equal(1, shelf.Columns);
            Assert.Equal(6, shelf.Capacity);
            Assert.Equal(696, shelf.CoversHeight);
            Assert.Equal(104, shelf.RowStride);
            Assert.Equal(0, shelf.FirstVisible(1, 2, 0));
            Assert.Equal(0, shelf.FirstVisible(0, 30, 5));
            Assert.Equal(10, shelf.FirstVisible(12, 30, 0));
            Assert.Equal(24, shelf.FirstVisible(29, 30, 0));
            Assert.True(shelf.AtTop(0, 30, false));
            Assert.False(shelf.AtTop(1, 30, false));
            Assert.Equal(13, shelf.Move(12, 30, NagiAction.MoveDown));
            Assert.Equal(11, shelf.Move(12, 30, NagiAction.MoveUp));
            Assert.Equal(12, shelf.Move(12, 30, NagiAction.MoveRight));
            Assert.True(shelf.EnterActions(12, 30, NagiAction.MoveRight, InputKind.Press));
            Assert.True(shelf.ReturnToCover(HomeAction.Main, NagiAction.MoveLeft, InputKind.Press));
            Assert.True(shelf.ReturnToCover(HomeAction.Details, NagiAction.Back, InputKind.Press));
        }

        [Theory]
        [InlineData(HomeLayout.BottomShelf, NagiAction.MoveUp, NagiAction.MoveDown)]
        [InlineData(HomeLayout.TopShelf, NagiAction.MoveDown, NagiAction.MoveUp)]
        public void HorizontalShelvesKeepTheirAnchorAndFollowTheActionRow(HomeLayout mode, NagiAction enter, NagiAction leave)
        {
            var layout = new HomeShelfLayout(mode, false);
            Assert.Equal(10, layout.FirstVisible(11, 30, 0));
            Assert.Equal(12, layout.Move(11, 30, NagiAction.MoveRight));
            Assert.True(layout.EnterActions(11, 30, enter, InputKind.Press));
            Assert.False(layout.EnterActions(11, 30, enter, InputKind.Repeat));
            Assert.True(layout.ReturnToCover(HomeAction.Details, leave, InputKind.Press));
            Assert.True(layout.ReturnToCover(HomeAction.Details, NagiAction.Back, InputKind.Press));
            Assert.Equal(layout.IsTop, layout.AtTop(11, 30, false));
            Assert.Equal(!layout.IsTop, layout.AtTop(11, 30, true));
            Assert.True(layout.AtTop(0, 0, false));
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
