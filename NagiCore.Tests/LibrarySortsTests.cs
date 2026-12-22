using System;
using System.Collections.Generic;
using System.Linq;
using Nagi.Core;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class LibrarySortsTests
    {
        [Theory]
        [InlineData(LibrarySort.HowLongToBeat, false, LibrarySort.LastPlayed)]
        [InlineData(LibrarySort.HowLongToBeat, true, LibrarySort.HowLongToBeat)]
        [InlineData(LibrarySort.MostPlayed, false, LibrarySort.MostPlayed)]
        public void ASavedHowLongToBeatOrderOpensAsLastPlayedWithoutTheAddon(LibrarySort saved, bool ready, LibrarySort expected)
        {
            Assert.Equal(expected, LibrarySorts.Opening(saved, ready));
        }

        [Theory]
        [InlineData(LibrarySort.LastPlayed, SortOrder.LastActivity, SortOrderDirection.Descending)]
        [InlineData(LibrarySort.NameAscending, SortOrder.Name, SortOrderDirection.Ascending)]
        [InlineData(LibrarySort.NameDescending, SortOrder.Name, SortOrderDirection.Descending)]
        [InlineData(LibrarySort.RecentlyAdded, SortOrder.Added, SortOrderDirection.Descending)]
        [InlineData(LibrarySort.MostPlayed, SortOrder.Playtime, SortOrderDirection.Descending)]
        public void PlayniteOrdersRoundTrip(LibrarySort sort, SortOrder order, SortOrderDirection direction)
        {
            Assert.True(LibrarySorts.ToPlaynite(sort, out var o, out var d));
            Assert.Equal(order, o);
            Assert.Equal(direction, d);
            Assert.Equal(sort, LibrarySorts.FromPlaynite(order, direction));
        }

        [Fact]
        public void HowLongToBeatIsNotPlaynites() => Assert.False(LibrarySorts.ToPlaynite(LibrarySort.HowLongToBeat, out _, out _));

        [Theory]
        [InlineData(SortOrder.LastActivity, SortOrderDirection.Descending, "Last played")]
        [InlineData(SortOrder.Name, SortOrderDirection.Ascending, "Name A–Z")]
        [InlineData(SortOrder.ReleaseDate, SortOrderDirection.Descending, "Release date")]
        [InlineData(SortOrder.Name, SortOrderDirection.Descending, "Name Z–A")]
        [InlineData(SortOrder.LastActivity, SortOrderDirection.Ascending, "Last activity")]
        public void LabelsNameTheOrder(SortOrder order, SortOrderDirection direction, string expected) =>
            Assert.Equal(expected, LibrarySorts.LabelFor(order, direction));

        [Fact]
        public void SortTimeTakesMainStoryThenTheNextFigure()
        {
            Assert.Equal(100, LibrarySorts.SortTime(new BeatTimes(100, 200, 300)));
            Assert.Equal(200, LibrarySorts.SortTime(new BeatTimes(0, 200, 300)));
            Assert.Equal(300, LibrarySorts.SortTime(new BeatTimes(0, 0, 300)));
            Assert.Null(LibrarySorts.SortTime(new BeatTimes(0, 0, 0)));
            Assert.Null(LibrarySorts.SortTime(null));
        }

        [Fact]
        public void HltbOrderPutsShortestFirstAndUntimedLast()
        {
            var games = new[] { "Zelda", "Celeste", "Plex", "Balatro", "Inside", "Abzu" }.Select(n => new Entry(n)).ToList();
            var times = new Dictionary<Guid, long?>
            {
                [games[0].Id] = 50, [games[1].Id] = 8, [games[2].Id] = null, [games[4].Id] = 3, [games[5].Id] = 3
            };
            var order = new HltbOrder(times, e => ((Entry)e).Id, e => ((Entry)e).Name);

            games.Sort((a, b) => order.Compare(a, b));

            Assert.Equal(new[] { "Abzu", "Inside", "Celeste", "Zelda", "Balatro", "Plex" }, games.Select(g => g.Name));
        }

        private sealed class Entry
        {
            public Entry(string name) => Name = name;

            public Guid Id { get; } = Guid.NewGuid();

            public string Name { get; }
        }
    }
}
