using System.Windows;
using Xunit;

namespace Nagi.Core.Tests
{
    public class SlidingPillTests
    {
        private static readonly CubicBezierEase Move = new CubicBezierEase(0.22, 1, 0.36, 1);
        private static readonly Rect Home = new Rect(40, 4, 100, 48);
        private static readonly Rect Library = new Rect(156, 4, 120, 48);

        private static void Near(Rect expected, Rect actual)
        {
            Assert.Equal(expected.Left, actual.Left, 6);
            Assert.Equal(expected.Top, actual.Top, 6);
            Assert.Equal(expected.Right, actual.Right, 6);
            Assert.Equal(expected.Bottom, actual.Bottom, 6);
        }

        [Fact]
        public void StartsOnTheOldSectionAndEndsOnTheNewOne()
        {
            Assert.Equal(Home, SlidingPill.Between(Home, Library, 0, Move));
            Assert.Equal(Library, SlidingPill.Between(Home, Library, 1, Move));
        }

        [Fact]
        public void MovingRightTheRightEdgeLeadsSoThePillStretches()
        {
            var early = SlidingPill.Between(Home, Library, 0.15, Move);

            Assert.Equal(Home.Left, early.Left, 6);
            Assert.True(early.Right > Home.Right + 30, $"the right edge is only at {early.Right}");
            Assert.True(early.Width > Home.Width && early.Width > Library.Width);
        }

        [Fact]
        public void MovingLeftTheLeftEdgeLeads()
        {
            var early = SlidingPill.Between(Library, Home, 0.15, Move);

            Assert.Equal(Library.Right, early.Right, 6);
            Assert.True(early.Left < Library.Left - 30, $"the left edge is only at {early.Left}");
        }

        [Fact]
        public void TheLeadingEdgeArrivesBeforeTheEnd()
        {
            var late = SlidingPill.Between(Home, Library, 0.8, Move);

            Assert.Equal(Library.Right, late.Right, 6);
            Assert.True(late.Left < Library.Left);
        }

        [Fact]
        public void EdgesNeverPassTheirTargets()
        {
            for (var p = 0.0; p <= 1; p += 0.05)
            {
                var rect = SlidingPill.Between(Home, Library, p, Move);
                Assert.InRange(rect.Left, Home.Left - 1e-9, Library.Left + 1e-9);
                Assert.InRange(rect.Right, Home.Right - 1e-9, Library.Right + 1e-9);
            }
        }

        [Fact]
        public void RetargetingStartsFromTheRectOnScreen()
        {
            var midway = SlidingPill.Between(Home, Library, 0.5, Move);
            var friends = new Rect(292, 4, 110, 48);

            Near(midway, SlidingPill.Between(midway, friends, 0, Move));
            Near(friends, SlidingPill.Between(midway, friends, 1, Move));
        }

        [Fact]
        public void WithNothingShownYetThePillAppearsOnTheTarget()
        {
            Assert.Equal(Library, SlidingPill.Between(Rect.Empty, Library, 0.3, Move));
        }
    }
}
