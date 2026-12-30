using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Nagi.Core.Tests
{
    public class StoreGridTests
    {
        [Fact]
        public void PosterLoadStartsOnFirstReadAndCanPublishItsResultLater()
        {
            var tile = new StoreTile(new StoreGame { AppId = 1, Picture = "poster" }, false);
            var requests = 0;
            var pending = new TaskCompletionSource<System.Windows.Media.Imaging.BitmapSource>();
            tile.Posters = new BoundPictures(1, key => { requests++; return pending.Task; });
            Assert.Equal(0, requests);
            Assert.Null(tile.Picture);
            Assert.Null(tile.Picture);
            Assert.Equal(1, requests);

            var poster = new System.Windows.Media.DrawingImage();
            tile.Picture = poster;
            Assert.Same(poster, tile.Picture);
        }

        private static StoreRow Row(string key, int games)
        {
            var row = new StoreRow { Key = key };
            for (var i = 0; i < games; i++) row.Games.Add(new StoreGame { AppId = i + 1 });
            return row;
        }

        [Fact]
        public void APreloadedTabRevealsItsShelvesInOrderWithoutRepeatingRowsOnResume()
        {
            var ready = Enumerable.Range(1, 7).Select(i => new StoreRowView(Row(i.ToString(), 3))).ToList();
            var displayed = new List<StoreRowView>();
            foreach (var count in new[] { 2, 4, 6, 7 })
            {
                displayed.AddRange(StoreGrid.NextShelves(ready, displayed.Count));
                Assert.Equal(ready.Take(count), displayed);
            }
            Assert.Empty(StoreGrid.NextShelves(ready, displayed.Count));
        }

        [Fact]
        public void RowsJoinInTheTabsOrderOnly()
        {
            var a = Row("a", 3);
            var b = Row("b", 3);
            var c = Row("c", 3);
            var rows = new[] { a, b, c };

            Assert.Empty(StoreGrid.Joinable(rows, new HashSet<StoreRow> { b, c }, new HashSet<StoreRow>()));
            Assert.Equal(new[] { "a" }, StoreGrid.Joinable(rows, new HashSet<StoreRow> { a, c }, new HashSet<StoreRow>()).Select(r => r.Key));
            Assert.Equal(new[] { "b", "c" }, StoreGrid.Joinable(rows, new HashSet<StoreRow> { a, b, c }, new HashSet<StoreRow> { a }).Select(r => r.Key));
        }

        [Fact]
        public void EmptyRowsAreLeftOutWithoutHoldingBackTheRest()
        {
            var a = Row("a", 0);
            var b = Row("b", 2);
            var joined = StoreGrid.Joinable(new[] { a, b }, new HashSet<StoreRow> { a, b }, new HashSet<StoreRow>());

            Assert.Equal(new[] { "b" }, joined.Select(r => r.Key));
        }

        [Fact]
        public void TheFirstRowKeepsGamesSharedWithLaterRows()
        {
            var first = Row("first", 2);
            var second = Row("second", 3);
            var third = Row("third", 3);
            var rows = new[] { first, second, third };
            var shown = new HashSet<int>();
            var games = StoreGrid.Joinable(rows, new HashSet<StoreRow>(rows), new HashSet<StoreRow>())
                .Select(row => StoreGrid.TakeUnseen(row.Games, shown).Select(game => game.AppId).ToList())
                .ToList();

            Assert.Equal(new[] { 1, 2 }, games[0]);
            Assert.Equal(new[] { 3 }, games[1]);
            Assert.Empty(games[2]);
            Assert.Equal(3, second.Games.Count);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task APageOfOnlyRepeatsAsksForTheNextPageIfThereIsOne(bool morePages)
        {
            var shown = new HashSet<int> { 1, 2, 3 };
            var row = Row("paged", 1);
            row.More = true;
            var pages = new Queue<int[]>();
            pages.Enqueue(new[] { 2, 3 });
            if (morePages) pages.Enqueue(new[] { 4, 5 });

            var games = await StoreGrid.MoreUnseen(row, shown, () =>
            {
                var page = pages.Dequeue();
                row.Games.AddRange(page.Select(id => new StoreGame { AppId = id }));
                row.More = pages.Count > 0;
                return Task.FromResult(page.Length);
            }, () => true);

            Assert.Empty(pages);
            Assert.Equal(morePages ? new[] { 4, 5 } : new int[0], games.Select(game => game.AppId));
        }

        [Fact]
        public void MovingBetweenRowsKeepsThePlaceOnScreen()
        {
            Assert.Equal(4, StoreGrid.Nearest(6, 2 * StoreGrid.TileStride, 10, 0));
            Assert.Equal(9, StoreGrid.Nearest(12, 0, 10, 0));
            Assert.Equal(0, StoreGrid.Nearest(1, 3 * StoreGrid.TileStride, 10, 0));
            Assert.Equal(41, StoreGrid.Nearest(1, 0, 50, 40 * StoreGrid.TileStride));
            Assert.Equal(0, StoreGrid.Nearest(3, 0, 0, 0));
        }

        [Fact]
        public void MoreIsAskedNearTheEndOfARow()
        {
            Assert.False(StoreGrid.WantsMore(19, 25));
            Assert.True(StoreGrid.WantsMore(20, 25));
            Assert.True(StoreGrid.WantsMore(24, 25));
            Assert.False(StoreGrid.WantsMore(0, 0));
        }
    }
}
