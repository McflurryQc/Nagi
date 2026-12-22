using System;
using Xunit;

namespace Nagi.Core.Tests
{
    public class TrailerPreviewTests
    {
        [Fact]
        public void OverviewMustBeUnobstructedForTwoContinuousSeconds()
        {
            var visit = new TrailerPreviewVisit();
            Assert.Null(visit.Update(true, At(0)));
            Assert.Null(visit.Update(true, At(1999)));

            // A menu, launch or loss of the foreground interrupts the original wait.
            Assert.Null(visit.Update(false, At(2000)));
            Assert.Null(visit.Update(true, At(2500)));
            Assert.Null(visit.Update(true, At(4499)));
            Assert.NotNull(visit.Update(true, At(4500)));
        }

        [Fact]
        public void EndingAnAttemptRejectsLateMediaEventsAndPreventsAReplayOnTheSameVisit()
        {
            var visit = new TrailerPreviewVisit();
            visit.Update(true, At(0));
            var attempt = visit.Update(true, At(2000));
            Assert.True(visit.IsCurrent(attempt));

            visit.Interrupt();
            Assert.False(visit.IsCurrent(attempt));
            Assert.Null(visit.Update(true, At(3000)));
            Assert.Null(visit.Update(true, At(5000)));

            var nextVisit = new TrailerPreviewVisit();
            nextVisit.Update(true, At(6000));
            var nextAttempt = nextVisit.Update(true, At(8000));
            Assert.False(nextVisit.IsCurrent(attempt));
            Assert.True(nextVisit.IsCurrent(nextAttempt));
        }

        [Fact]
        public void OpeningTheManualTrailerConsumesThePendingPreview()
        {
            var visit = new TrailerPreviewVisit();
            visit.Update(true, At(0));
            visit.Interrupt(manual: true);
            Assert.Null(visit.Update(true, At(3000)));
            Assert.Null(visit.Update(true, At(5000)));
        }

        [Theory]
        [InlineData(false, false, MotionStyle.Fluid, false, false)]
        [InlineData(true, true, MotionStyle.Fluid, true, false)]
        [InlineData(true, false, MotionStyle.Reduced, true, false)]
        [InlineData(true, false, MotionStyle.Fluid, false, true)]
        [InlineData(true, false, MotionStyle.Fluid, true, true)]
        public void PreviewRespectsMotionAndPerformanceIndependentlyOfGameMusic(
            bool optedIn, bool performance, MotionStyle motion, bool music, bool expected)
        {
            var settings = new NagiSettings
            {
                TrailerPreviewLocation = optedIn ? TrailerAutoplay.GameInfo : TrailerAutoplay.Never,
                PerformanceMode = performance,
                Motion = motion,
                GameMusic = music,
                GameMusicInGameInformation = music
            };
            Assert.Equal(expected, TrailerPreviewVisit.Enabled(settings, TrailerAutoplay.GameInfo));
        }

        [Theory]
        [InlineData(TrailerAutoplay.Never, false, false)]
        [InlineData(TrailerAutoplay.Home, true, false)]
        [InlineData(TrailerAutoplay.GameInfo, false, true)]
        [InlineData(TrailerAutoplay.Both, true, true)]
        public void EachChoiceEnablesOnlyItsLocations(TrailerAutoplay choice, bool home, bool info)
        {
            var settings = new NagiSettings { TrailerPreviewLocation = choice };
            Assert.Equal(home, TrailerPreviewVisit.Enabled(settings, TrailerAutoplay.Home));
            Assert.Equal(info, TrailerPreviewVisit.Enabled(settings, TrailerAutoplay.GameInfo));
        }

        private static TimeSpan At(int ms) => TimeSpan.FromMilliseconds(ms);
    }
}
