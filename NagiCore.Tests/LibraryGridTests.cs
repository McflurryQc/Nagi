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
            Assert.Equal(columns, (int)Math.Floor((width + 2 * shape.Outset) / slotWidth));

            var coverWidth = slotWidth - shape.CoverMargin.Left - shape.CoverMargin.Right;
            var coverHeight = slotHeight - shape.CoverMargin.Top - shape.CoverMargin.Bottom;
            Assert.Equal(1.5, coverHeight / coverWidth, 2);
            Assert.True(shape.CoverMargin.Left >= LibraryGrid.Gap / 2 - 0.01);
            Assert.True(shape.CoverMargin.Top >= LibraryGrid.Gap / 2 - 0.01);
        }

        [Theory]
        [InlineData(1748, 790, 9)]
        [InlineData(1748, 790, 7)]
        [InlineData(1748, 790, 5)]
        [InlineData(1748, 500, 7)]
        public void TheFocusedCoverAndItsRingNeverPassTheSidePaddingOrTheTopFade(double width, double height, int columns)
        {
            var shape = LibraryGrid.Shape(width, height, columns);
            var grown = shape.CoverWidth * (LibraryGrid.LiftScale - 1) / 2 + LibraryGrid.RingGap * LibraryGrid.LiftScale;

            Assert.True(shape.SidePadding + shape.CoverMargin.Left >= grown);

            var slotHeight = height / (shape.Rows + 0.5);
            var liftedTop = slotHeight / 4 + shape.CoverMargin.Top - shape.CoverWidth * 1.5 * (LibraryGrid.LiftScale - 1) / 2
                - LibraryGrid.RingGap * LibraryGrid.LiftScale;
            Assert.True(shape.FadeEnd <= liftedTop);
        }

        [Theory]
        [InlineData(1746, 788, 9)]
        [InlineData(1746, 788, 7)]
        [InlineData(1830, 918, 5)]
        [InlineData(1746, 500, 7)]
        public void TheOuterCoversLineUpWithTheBandWhateverLimitsTheirSize(double width, double height, int columns)
        {
            var shape = LibraryGrid.Shape(width, height, columns);
            var slotWidth = (height / (shape.Rows + 0.5)) * shape.RatioWidth / shape.RatioHeight;

            var firstLeft = -shape.Outset + shape.CoverMargin.Left;
            var lastRight = -shape.Outset + columns * slotWidth - shape.CoverMargin.Right;
            Assert.Equal(LibraryGrid.Gap / 2, firstLeft, 2);
            Assert.Equal(width - LibraryGrid.Gap / 2, lastRight, 0);
            Assert.True(shape.Outset >= 0);
        }

        [Fact]
        public void TheRingSurroundsTheCoverAtItsGap()
        {
            var ring = LibraryGrid.RingRect(200);
            var half = LibraryGrid.RingThickness / 2;

            // The path is laid out RingGap outside the cover, so the cover's left edge is at RingGap.
            Assert.Equal(0, ring.Left - half, 3);
            Assert.Equal(200 + 2 * LibraryGrid.RingGap, ring.Width + 2 * half, 3);
            Assert.Equal(300 + 2 * LibraryGrid.RingGap, ring.Height + 2 * half, 3);
        }
    }
}
