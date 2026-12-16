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
        [InlineData(1120, 790, 7, false)]
        [InlineData(1120, 790, 9, false)]
        [InlineData(1120, 790, 5, false)]
        [InlineData(2240, 1580, 7, false)]
        [InlineData(1000, 400, 4, false)]
        [InlineData(1120, 790, 9, true)]
        [InlineData(1120, 790, 7, true)]
        [InlineData(1120, 790, 5, true)]
        [InlineData(1000, 400, 5, true)]
        public void ThePanelFitsExactlyTheWantedColumns(double width, double height, int columns, bool square)
        {
            var shape = LibraryGrid.Shape(width, height, columns, square);

            var slotHeight = (height - shape.TopInset - shape.BottomInset) / (shape.Rows + 0.5);
            var slotWidth = slotHeight * shape.RatioWidth / shape.RatioHeight;
            Assert.Equal(columns, (int)Math.Floor((width + 2 * shape.Outset) / slotWidth));

            var coverWidth = slotWidth - shape.CoverMargin.Left - shape.CoverMargin.Right;
            var coverHeight = slotHeight - shape.CoverMargin.Top - shape.CoverMargin.Bottom;
            Assert.Equal(square ? 1 : 1.5, coverHeight / coverWidth, 2);
            Assert.Equal(square ? 1 : 1.5, shape.CoverHeight / shape.CoverWidth, 5);
            Assert.True(shape.CoverMargin.Left >= LibraryGrid.Gap / 2 - 0.01);
            Assert.Equal(LibraryGrid.Gap / 2, shape.CoverMargin.Top, 2);
        }

        [Theory]
        [InlineData(1748, 790, 9, false)]
        [InlineData(1748, 790, 7, false)]
        [InlineData(1748, 790, 5, false)]
        [InlineData(1748, 500, 7, false)]
        [InlineData(1748, 790, 9, true)]
        [InlineData(1748, 790, 7, true)]
        [InlineData(1748, 500, 5, true)]
        public void TheFocusedCoverAndItsRingNeverPassTheSidePaddingOrTheTopFade(double width, double height, int columns, bool square)
        {
            var shape = LibraryGrid.Shape(width, height, columns, square);
            var grown = shape.CoverWidth * (LibraryGrid.LiftScale - 1) / 2 + LibraryGrid.RingGap * LibraryGrid.LiftScale;

            Assert.True(shape.SidePadding + shape.CoverMargin.Left >= grown);

            var slotHeight = (height - shape.TopInset - shape.BottomInset) / (shape.Rows + 0.5);
            var liftedTop = slotHeight / 4 + shape.CoverMargin.Top - shape.CoverHeight * (LibraryGrid.LiftScale - 1)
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
            var slotHeight = (height - shape.TopInset - shape.BottomInset) / (shape.Rows + 0.5);
            var slotWidth = slotHeight * shape.RatioWidth / shape.RatioHeight;

            var firstLeft = -shape.Outset + shape.CoverMargin.Left;
            var lastRight = -shape.Outset + columns * slotWidth - shape.CoverMargin.Right;
            Assert.Equal(12, firstLeft, 2);
            Assert.Equal(width - 12, lastRight, 0);
            Assert.True(shape.Outset >= 0);
        }

        [Theory]
        [InlineData(1750, 674, 9, false)]
        [InlineData(1750, 674, 7, false)]
        [InlineData(1750, 674, 5, false)]
        [InlineData(1750, 674, 9, true)]
        [InlineData(1750, 674, 7, true)]
        [InlineData(1750, 674, 5, true)]
        [InlineData(1750, 890, 9, false)]
        [InlineData(1750, 890, 7, false)]
        [InlineData(1750, 890, 5, false)]
        [InlineData(1750, 890, 9, true)]
        [InlineData(1750, 890, 7, true)]
        [InlineData(1750, 890, 5, true)]
        [InlineData(2388, 674, 7, false)]
        [InlineData(2388, 674, 7, true)]
        public void TheFirstRowStartsAtTheSameHeightAndTheViewportStaysAboveTheFooter(double width, double height, int columns, bool square)
        {
            var shape = LibraryGrid.Shape(width, height, columns, square);
            var slotHeight = (height - shape.TopInset - shape.BottomInset) / (shape.Rows + 0.5);

            Assert.InRange(shape.TopInset + slotHeight / 4 + shape.CoverMargin.Top, 79, 81);
            Assert.True(shape.BottomInset >= 0);
            Assert.Equal(LibraryGrid.Gap, slotHeight - shape.CoverHeight, 2);
            Assert.True(shape.CoverMargin.Bottom >= LibraryGrid.RingGap);
        }

        [Theory]
        [InlineData(1750, 674, 0.01)]
        [InlineData(1750, 890, 22)]
        [InlineData(2388, 674, 45)]
        public void MediumPortraitCoversUseTheViewportAboveTheFooter(double width, double height, double maxBottomInset)
        {
            var shape = LibraryGrid.Shape(width, height, LibraryGrid.Columns(CoverSize.Medium));

            Assert.InRange(shape.BottomInset, 0, maxBottomInset);
        }

        [Theory]
        [InlineData(674, 2)]
        [InlineData(890, 3)]
        public void MediumSquareCoversKeepTheirSizeWhenTheRemainingSpaceIsSmall(double height, int rows)
        {
            var shape = LibraryGrid.Shape(1750, height, LibraryGrid.Columns(CoverSize.Medium), square: true);

            Assert.Equal(rows, shape.Rows);
            Assert.Equal(226, shape.CoverWidth, 0);
        }

        [Theory]
        [InlineData(200)]
        [InlineData(300)]
        public void TheRingSurroundsTheCoverAtItsGap(double height)
        {
            var ring = LibraryGrid.RingRect(200, height);
            var half = LibraryGrid.RingThickness / 2;

            // The path is laid out RingGap outside the cover, so the cover's left edge is at RingGap.
            Assert.Equal(0, ring.Left - half, 3);
            Assert.Equal(200 + 2 * LibraryGrid.RingGap, ring.Width + 2 * half, 3);
            Assert.Equal(height + 2 * LibraryGrid.RingGap, ring.Height + 2 * half, 3);
        }
    }
}
