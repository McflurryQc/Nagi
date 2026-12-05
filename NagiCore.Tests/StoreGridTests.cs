using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public class StoreGridTests
    {
        private static StoreRow Row(string key, int games)
        {
            var row = new StoreRow { Key = key };
            for (var i = 0; i < games; i++) row.Games.Add(new StoreGame { AppId = i + 1 });
            return row;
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
        public void MovingBetweenRowsKeepsThePlaceOnScreen()
        {
            Assert.Equal(4, StoreGrid.Nearest(6, 2, 10, 0));
            Assert.Equal(9, StoreGrid.Nearest(12, 0, 10, 0));
            Assert.Equal(0, StoreGrid.Nearest(1, 3, 10, 0));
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
