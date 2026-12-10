using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class FrameTests
    {
        [Theory]
        [InlineData(60, 60)]
        [InlineData(120, 120)]
        [InlineData(144, 144)]
        [InlineData(165, 82)]
        [InlineData(240, 120)]
        [InlineData(360, 120)]
        [InlineData(0, 60)]
        [InlineData(1, 60)]
        public void PacesAtTheScreenRateOrAnEvenFractionOfItUpTo144(int displayHz, int paced)
        {
            Assert.Equal(paced, DisplayRate.PacingFor(displayHz));
        }

        [Fact]
        public void SmoothFramesAreNotLate()
        {
            var stats = FrameStats.From(new[] { 8.3, 8.4, 8.3, 8.4 }, 120);

            Assert.Equal(4, stats.Frames);
            Assert.Equal(0, stats.Late);
            Assert.Equal(120, stats.Fps, 0);
        }

        [Fact]
        public void AFrameLongerThanOneAndAHalfIsLate()
        {
            var stats = FrameStats.From(new[] { 16.7, 16.6, 33.4, 16.7 }, 60);

            Assert.Equal(1, stats.Late);
            Assert.Equal(33.4, stats.LongestMs);
        }

        [Fact]
        public void NoFramesGiveEmptyStats()
        {
            var stats = FrameStats.From(new double[0], 60);

            Assert.Equal(0, stats.Frames);
            Assert.Equal(0, stats.Fps);
        }
    }
}
