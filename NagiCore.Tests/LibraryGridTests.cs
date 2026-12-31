using System;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class LibraryGridTests
    {
        [Fact]
        public void EmptyCollectionsAreReachableEvenWithoutMatches()
        {
            var chips = new[] { "Favorites", "Empty", "Games" };
            var visible = new System.Collections.ObjectModel.ObservableCollection<string>();
            LibraryFilters.UpdateVisible(chips, visible, chips[0], item => null);
            Assert.Equal(chips, visible);
            Assert.Equal(1, LibraryFilters.Step(0, visible.Count, 1));
            Assert.Equal(2, LibraryFilters.Step(2, visible.Count, 1));
        }

        [Theory]
        [InlineData(0, 13, 0, true, -1)]
        [InlineData(-1, 13, 100, true, -1)]
        [InlineData(12, 0, 100, false, -1)]
        [InlineData(22, 13, 22, false, -1)]
        [InlineData(6, 13, 100, false, 6)]
        [InlineData(6, 13, 100, true, 19)]
        [InlineData(19, 13, 100, false, 6)]
        [InlineData(24, 13, 30, true, 29)]
        [InlineData(26, 13, 30, true, 26)]
        [InlineData(0, 1, 1, true, 0)]
        public void VerticalMovesStayInTheColumnAndStopAtTheGridEdges(int index, int columns, int count, bool down, int expected)
        {
            Assert.Equal(expected, LibraryGrid.RowTarget(index, columns, count, down));
        }

        [Fact]
        public void RapidReversalsCountEachStepFromTheLatestSelection()
        {
            var index = 0;
            for (var i = 0; i < 26; i++) index = LibraryGrid.RowTarget(index, 13, 1100, true);
            for (var i = 0; i < 8; i++) index = LibraryGrid.RowTarget(index, 13, 1100, false);
            for (var i = 0; i < 3; i++) index = LibraryGrid.RowTarget(index, 13, 1100, true);
            Assert.Equal(273, index);
        }

        [Theory]
        [InlineData(CoverSize.Small, 3)]
        [InlineData(CoverSize.Medium, 2)]
        [InlineData(CoverSize.Large, 1)]
        public void CoverSizeSetsTheRows(CoverSize size, int rows)
        {
            Assert.Equal(rows, LibraryGrid.Rows(size));
            Assert.Equal(rows, LibraryGrid.Fit(1750, 674, size).Rows);
        }

        [Theory]
        [InlineData(1120, 790, 7, 2, false)]
        [InlineData(1120, 790, 9, 3, false)]
        [InlineData(1120, 790, 5, 1, false)]
        [InlineData(2240, 1580, 7, 2, false)]
        [InlineData(1000, 400, 4, 1, false)]
        [InlineData(1120, 790, 9, 3, true)]
        [InlineData(1120, 790, 7, 2, true)]
        [InlineData(1120, 790, 5, 1, true)]
        [InlineData(1000, 400, 5, 1, true)]
        public void ThePanelFitsExactlyTheWantedColumns(double width, double height, int columns, int rows, bool square)
        {
            var shape = LibraryGrid.Shape(width, height, columns, rows, square);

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
        [InlineData(1748, 790, CoverSize.Small, false)]
        [InlineData(1748, 790, CoverSize.Medium, false)]
        [InlineData(1748, 790, CoverSize.Large, false)]
        [InlineData(1748, 500, CoverSize.Medium, false)]
        [InlineData(1748, 790, CoverSize.Small, true)]
        [InlineData(1748, 790, CoverSize.Medium, true)]
        [InlineData(1748, 500, CoverSize.Large, true)]
        public void TheFocusedCoverAndItsRingNeverPassTheSidePaddingOrTheTopFade(double width, double height, CoverSize size, bool square)
        {
            var shape = LibraryGrid.Fit(width, height, size, square);
            var grown = shape.CoverWidth * (LibraryGrid.LiftScale - 1) / 2 + LibraryGrid.RingGap * LibraryGrid.LiftScale;

            Assert.True(shape.SidePadding + shape.CoverMargin.Left >= grown);

            var slotHeight = (height - shape.TopInset - shape.BottomInset) / (shape.Rows + 0.5);
            var liftedTop = slotHeight / 4 + shape.CoverMargin.Top - shape.CoverHeight * (LibraryGrid.LiftScale - 1)
                - LibraryGrid.RingGap * LibraryGrid.LiftScale;
            Assert.True(shape.FadeEnd <= liftedTop);
        }

        [Theory]
        [InlineData(1746, 788, CoverSize.Small)]
        [InlineData(1746, 788, CoverSize.Medium)]
        [InlineData(1830, 918, CoverSize.Large)]
        [InlineData(1746, 500, CoverSize.Medium)]
        public void TheOuterCoversLineUpWithTheBandWhateverLimitsTheirSize(double width, double height, CoverSize size)
        {
            var shape = LibraryGrid.Fit(width, height, size);
            var slotHeight = (height - shape.TopInset - shape.BottomInset) / (shape.Rows + 0.5);
            var slotWidth = slotHeight * shape.RatioWidth / shape.RatioHeight;

            var firstLeft = -shape.Outset + shape.CoverMargin.Left;
            var lastRight = -shape.Outset + shape.Columns * slotWidth - shape.CoverMargin.Right;
            Assert.Equal(12, firstLeft, 2);
            Assert.Equal(width - 12, lastRight, 0);
            Assert.True(shape.Outset >= 0);
        }

        [Theory]
        [InlineData(1750, 674, false)]
        [InlineData(1750, 674, true)]
        [InlineData(1750, 890, false)]
        [InlineData(1750, 890, true)]
        [InlineData(2388, 674, false)]
        [InlineData(2388, 674, true)]
        [InlineData(1120, 790, false)]
        public void TheFirstRowStartsAtTheSameHeightAndTheViewportStaysAboveTheFooter(double width, double height, bool square)
        {
            foreach (CoverSize size in Enum.GetValues(typeof(CoverSize)))
            {
                var shape = LibraryGrid.Fit(width, height, size, square);
                var slotHeight = (height - shape.TopInset - shape.BottomInset) / (shape.Rows + 0.5);

                Assert.InRange(shape.TopInset + slotHeight / 4 + shape.CoverMargin.Top, 79, 81);
                Assert.True(shape.BottomInset >= 0);
                Assert.Equal(LibraryGrid.Gap, slotHeight - shape.CoverHeight, 2);
                Assert.True(shape.CoverMargin.Bottom >= LibraryGrid.RingGap);
            }
        }

        [Theory]
        [InlineData(1750, 674, false)]
        [InlineData(1750, 674, true)]
        [InlineData(1750, 890, false)]
        [InlineData(1750, 890, true)]
        [InlineData(2388, 674, false)]
        [InlineData(1120, 790, true)]
        public void ColumnsSitAboutAsFarApartAsRows(double width, double height, bool square)
        {
            foreach (CoverSize size in Enum.GetValues(typeof(CoverSize)))
            {
                var shape = LibraryGrid.Fit(width, height, size, square);
                var gap = shape.CoverMargin.Left + shape.CoverMargin.Right;

                var oneMore = LibraryGrid.Shape(width, height, shape.Columns + 1, shape.Rows, square);

                Assert.True(gap >= LibraryGrid.Gap - 0.01, $"{size}: gap {gap}");
                Assert.True(gap <= LibraryGrid.MostGap + 0.01 || oneMore.BottomInset > LibraryGrid.MostBand, $"{size}: gap {gap}, band with one more column {oneMore.BottomInset}");
            }
        }

        // On a 1920 x 1080 screen the Library grid is 1750 x 754. Five Large covers sit 33 px apart; a sixth column would
        // close the gaps to 24 px but leave about 150 px empty under the row.
        [Theory]
        [InlineData(CoverSize.Large, 5)]
        [InlineData(CoverSize.Medium, 9)]
        public void AGapJustPastTheLimitBeatsALargeEmptyStrip(CoverSize size, int columns)
        {
            var shape = LibraryGrid.Fit(1750, 754, size);

            Assert.Equal(columns, shape.Columns);
            Assert.InRange(shape.CoverMargin.Left + shape.CoverMargin.Right, LibraryGrid.Gap - 0.01, LibraryGrid.MostGap + 2);
            Assert.InRange(shape.BottomInset, 0, LibraryGrid.MostBand);
        }

        [Theory]
        [InlineData(674, 13, 9, 6)]
        [InlineData(890, 10, 7, 4)]
        public void BiggerCoverSizesShowFewerBiggerCovers(double height, int small, int medium, int large)
        {
            var sizes = new[] { CoverSize.Small, CoverSize.Medium, CoverSize.Large };
            var shapes = Array.ConvertAll(sizes, size => LibraryGrid.Fit(1750, height, size));

            Assert.Equal(new[] { small, medium, large }, Array.ConvertAll(shapes, shape => shape.Columns));
            Assert.True(shapes[0].CoverWidth < shapes[1].CoverWidth && shapes[1].CoverWidth < shapes[2].CoverWidth);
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

        [Fact]
        public void TheGapFillRunsFromTheCoverToUnderTheRing()
        {
            var gap = LibraryGrid.GapRect(200, 300);
            var ring = LibraryGrid.RingRect(200, 300);
            var stroke = 2 * (LibraryGrid.RingGap - LibraryGrid.RingThickness);

            // Its stroke's inner edge meets the cover at RingGap; its outer edge passes the ring's inner edge.
            Assert.Equal(LibraryGrid.RingGap, gap.Left + stroke / 2, 3);
            Assert.Equal(200, gap.Width - stroke, 3);
            Assert.True(gap.Left - stroke / 2 < ring.Left + LibraryGrid.RingThickness / 2);
        }
    }
}
