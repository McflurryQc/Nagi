using System;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class LibraryGridTests
    {
        [Theory]
        [InlineData(CoverSize.Small, 9)]
        [InlineData(CoverSize.Medium, 7)]
        [InlineData(CoverSize.Large, 5)]
        public void CoverSizeSetsTheColumns(CoverSize size, int columns)
        {
            Assert.Equal(columns, LibraryGrid.Columns(size));
        }

        [Theory]
        [InlineData(1120, 790, 7)]
        [InlineData(1120, 790, 9)]
        [InlineData(1120, 790, 5)]
        [InlineData(2240, 1580, 7)]
        [InlineData(1000, 400, 4)]
        public void ThePanelFitsExactlyTheWantedColumnsOfTrueTwoByThreeCovers(double width, double height, int columns)
        {
            var shape = LibraryGrid.Shape(width, height, columns);

            var slotHeight = height / (shape.Rows + 0.5);
            var slotWidth = slotHeight * shape.RatioWidth / shape.RatioHeight;
            Assert.Equal(columns, (int)Math.Floor(width / slotWidth));

            var coverWidth = slotWidth - shape.CoverMargin.Left - shape.CoverMargin.Right;
            var coverHeight = slotHeight - shape.CoverMargin.Top - shape.CoverMargin.Bottom;
            Assert.Equal(1.5, coverHeight / coverWidth, 2);
            Assert.True(shape.CoverMargin.Left >= LibraryGrid.Gap / 2 - 0.01);
            Assert.True(shape.CoverMargin.Top >= LibraryGrid.Gap / 2 - 0.01);
        }
    }
}
