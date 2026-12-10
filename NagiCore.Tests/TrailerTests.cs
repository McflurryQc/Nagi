using System;
using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public class TrailerTests
    {
        private static readonly TimeSpan Total = TimeSpan.FromSeconds(130);

        [Fact]
        public void RightSkipsTenSecondsForward()
        {
            Assert.Equal(TimeSpan.FromSeconds(30), TrailerClock.Skip(TimeSpan.FromSeconds(20), 1, Total));
        }

        [Fact]
        public void LeftNeverGoesBeforeTheStart()
        {
            Assert.Equal(TimeSpan.Zero, TrailerClock.Skip(TimeSpan.FromSeconds(4), -1, Total));
        }

        [Fact]
        public void SkippingPastTheEndCloses()
        {
            Assert.Null(TrailerClock.Skip(TimeSpan.FromSeconds(125), 1, Total));
        }

        [Fact]
        public void BeforeTheLengthIsKnownASkipStillMoves()
        {
            Assert.Equal(TimeSpan.FromSeconds(15), TrailerClock.Skip(TimeSpan.FromSeconds(5), 1, null));
        }

        [Fact]
        public void TheTimeReadsElapsedOverTotal()
        {
            Assert.Equal("1:24 / 2:10", TrailerClock.Text(TimeSpan.FromSeconds(84), Total));
            Assert.Equal("0:05", TrailerClock.Text(TimeSpan.FromSeconds(5), null));
            Assert.Equal("1:02:03 / 1:10:00", TrailerClock.Text(new TimeSpan(1, 2, 3), new TimeSpan(1, 10, 0)));
            Assert.Equal(0.5, TrailerClock.Progress(TimeSpan.FromSeconds(65), Total), 3);
            Assert.Equal(0, TrailerClock.Progress(TimeSpan.FromSeconds(65), null));
        }

        [Fact]
        public void HintsFollowPause()
        {
            Assert.Equal(new[] { "Pause", "10 s", "Back" }, HintSets.For(HintPlace.Trailer, ButtonStyle.Xbox).Select(h => h.English));
            Assert.Equal(new[] { "Resume", "10 s", "Back" }, HintSets.For(HintPlace.TrailerPaused, ButtonStyle.Xbox).Select(h => h.English));
            Assert.Equal(new[] { "Back" }, HintSets.For(HintPlace.TrailerFailed, ButtonStyle.Xbox).Select(h => h.English));
        }

        [Fact]
        public void TheGamePageShowsTrailerBetweenPlayAndGameSettings()
        {
            Assert.Equal(new[] { "NagiGamePageMain", "NagiGamePageTrailer", "NagiGamePageGameMenu" }, GamePage.ActionsFor(true));
            Assert.Equal(new[] { "NagiGamePageMain", "NagiGamePageGameMenu" }, GamePage.ActionsFor(false));
        }

        private sealed class Settings
        {
            public bool VideoIsPlaying { get; set; }
        }

        private sealed class Inner
        {
            private readonly Settings settings = new Settings();
        }

        private sealed class Plugin
        {
            private readonly string name = "UniPlaySong";
            private readonly Inner inner = new Inner();
        }

        [Fact]
        public void TheMusicFlagIsFoundInsideTheAddOn()
        {
            Assert.IsType<Settings>(MusicHold.WithFlag(new Plugin(), 3));
            Assert.Null(MusicHold.WithFlag(new Plugin(), 1));
            Assert.Null(MusicHold.WithFlag(new object(), 3));
        }
    }
}
