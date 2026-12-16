using System;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class TrophyCountTests
    {
        private static readonly double Around = Math.PI * (TrophyCount.RingSize - TrophyCount.RingThickness) / TrophyCount.RingThickness;

        [Fact]
        public void PartlyUnlockedFillsThatMuchOfTheRing()
        {
            var count = new TrophyCount(38, 49);

            Assert.Equal("38 / 49", count.Text);
            Assert.Equal(0.78, count.Fraction, 2);
            Assert.False(count.IsComplete);
            Assert.Equal(38.0 / 49 * Around, count.RingDash[0], 6);
            Assert.Equal(Around, count.RingDash[1], 6);
        }

        [Fact]
        public void EverythingUnlockedIsAFullRing()
        {
            var count = new TrophyCount(30, 30);

            Assert.True(count.IsComplete);
            Assert.Equal(count.RingDash[1], count.RingDash[0], 6);
        }

        [Theory]
        [InlineData(0, 0, false)]
        [InlineData(38, 49, false)]
        [InlineData(42, 42, true)]
        public void PlatinumRequiresACompletedSet(int unlocked, int total, bool complete)
        {
            Assert.Equal(complete, new TrophyCount(unlocked, total).IsComplete);
        }

        [Fact]
        public void NoneUnlockedIsAnEmptyRing()
        {
            Assert.Equal(0, new TrophyCount(0, 12).RingDash[0]);
        }

        [Theory]
        [InlineData(5, 63, 7)]
        [InlineData(199, 200, 99)]
        [InlineData(63, 63, 100)]
        [InlineData(0, 0, 0)]
        public void CompletionPercentShowsOnlyWholePercentEarned(int unlocked, int total, int expected)
        {
            Assert.Equal(expected, new TrophyCount(unlocked, total).Percent);
        }
    }
}
