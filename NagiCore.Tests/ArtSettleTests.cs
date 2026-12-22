using System;
using System.Windows;
using Xunit;

namespace Nagi.Core.Tests
{
    public class ArtSettleTests
    {
        private static readonly Size FullScreen = new Size(1920, 1080);

        [Fact]
        public void ANewPictureStartsZoomedInAndShiftedTheWayTheSelectionMoved()
        {
            var pose = ArtSettle.StartPose(FullScreen, new Vector(1, 0), null);

            Assert.Equal(ArtSettle.StartScale, pose.Scale);
            Assert.Equal(ArtSettle.Push, pose.Offset.X, 6);
            Assert.Equal(0, pose.Offset.Y, 6);
        }

        [Fact]
        public void APictureWithNoRecentMoveOnlyZooms()
        {
            var pose = ArtSettle.StartPose(FullScreen, null, null);

            Assert.Equal(ArtSettle.StartScale, pose.Scale);
            Assert.Equal(new Vector(), pose.Offset);
        }

        [Fact]
        public void TheShiftNeverReachesPastTheZoomsOverhang()
        {
            // Library's band is short, so moving down shifts the art no further than the zoom hides.
            var band = new Size(1248, 420);
            var pose = ArtSettle.StartPose(band, new Vector(0, 1), null);
            var reach = (ArtSettle.StartScale - 1) / 2 * band.Height;

            Assert.Equal(reach, pose.Offset.Y, 6);
            Assert.True(pose.Offset.Y < ArtSettle.Push);
        }

        [Fact]
        public void ADiagonalStepIsNormalisedBeforeItShifts()
        {
            var pose = ArtSettle.StartPose(FullScreen, new Vector(3, 4), null);

            Assert.Equal(ArtSettle.Push * 0.6, pose.Offset.X, 6);
            Assert.Equal(ArtSettle.Push * 0.8, pose.Offset.Y, 6);
        }

        [Fact]
        public void APictureArrivingDuringASettleStartsWhereThatOneIs()
        {
            var settling = new ArtPose(1.012, new Vector(-5, 2));
            var pose = ArtSettle.StartPose(FullScreen, new Vector(1, 0), settling);

            Assert.Equal(1.012, pose.Scale);
            Assert.Equal(new Vector(-5, 2), pose.Offset);
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(349, true)]
        [InlineData(350, false)]
        [InlineData(600, false)]
        [InlineData(1200, false)]
        public void OnlyAPictureFromWithinHalfASceneCarriesItsPoseOver(int arrivedMsAgo, bool continues)
        {
            var scene = new Duration(TimeSpan.FromMilliseconds(MotionProfile.BaseSceneMs));

            Assert.Equal(continues, ArtSettle.Continues(TimeSpan.FromMilliseconds(arrivedMsAgo), scene));
        }

        [Fact]
        public void AStoppedPictureNeverCarriesItsPoseOver()
        {
            var scene = new Duration(TimeSpan.FromMilliseconds(MotionProfile.BaseSceneMs));

            Assert.False(ArtSettle.Continues(null, scene));
        }
    }
}
