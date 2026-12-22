using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class TrailerFocusTests
    {
        private static NagiInput Pad(PadButton button, InputKind kind, NagiAction action = NagiAction.None) =>
            new NagiInput(button, action, kind, InputSource.Controller);

        private static TrailerFocus Watching()
        {
            var focus = new TrailerFocus();
            focus.Update(enabled: true, playing: true);
            return focus;
        }

        private static TrailerFocus Hidden()
        {
            var focus = Watching();
            focus.Elapsed();
            return focus;
        }

        [Fact]
        public void StepsAsideOnlyWhileAFullScreenTrailerPlays()
        {
            var focus = Watching();
            Assert.True(focus.Waiting);

            focus.Elapsed();

            Assert.True(focus.Hidden);
            Assert.False(focus.Waiting);
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(false, false)]
        public void StaysInPlaceWhenOffOrNotPlaying(bool enabled, bool playing)
        {
            var focus = new TrailerFocus();
            focus.Update(enabled, playing);

            focus.Elapsed();

            Assert.False(focus.Waiting);
            Assert.False(focus.Hidden);
        }

        [Fact]
        public void ThePressThatRevealsDoesNothingElseThroughItsRelease()
        {
            var focus = Hidden();

            Assert.True(focus.Take(Pad(PadButton.A, InputKind.Press, NagiAction.Confirm)));
            Assert.False(focus.Hidden);
            Assert.True(focus.Waiting);
            Assert.True(focus.Take(Pad(PadButton.A, InputKind.Release, NagiAction.Confirm)));

            Assert.False(focus.Take(Pad(PadButton.A, InputKind.Press, NagiAction.Confirm)));
        }

        [Fact]
        public void AHeldDirectionKeepsRevealingWithoutMoving()
        {
            var focus = Hidden();

            Assert.True(focus.Take(Pad(PadButton.Right, InputKind.Press, NagiAction.MoveRight)));
            Assert.True(focus.Take(Pad(PadButton.Right, InputKind.Repeat, NagiAction.MoveRight)));
            Assert.True(focus.Take(Pad(PadButton.Right, InputKind.Release, NagiAction.MoveRight)));
            Assert.False(focus.Take(Pad(PadButton.Right, InputKind.Press, NagiAction.MoveRight)));
        }

        [Fact]
        public void R3ChangesSoundWithoutRevealing()
        {
            var focus = Hidden();

            Assert.False(focus.Take(Pad(PadButton.R3, InputKind.Press)));

            Assert.True(focus.Hidden);
        }

        [Fact]
        public void PressesPassThroughWhileTheInterfaceIsShown()
        {
            var focus = Watching();

            Assert.False(focus.Take(Pad(PadButton.B, InputKind.Press, NagiAction.Back)));
            Assert.False(focus.Hidden);
        }

        [Fact]
        public void MouseMovementReveals()
        {
            var focus = Hidden();

            focus.Activity();

            Assert.False(focus.Hidden);
            Assert.True(focus.Waiting);
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void ReturnsWhenPlaybackStopsOrFadingTurnsOff(bool enabled, bool playing)
        {
            var focus = Hidden();
            var changes = 0;
            focus.Changed += () => changes++;

            focus.Update(enabled, playing);

            Assert.False(focus.Hidden);
            Assert.Equal(1, changes);
        }

        [Fact]
        public void ReportsEachChangeOnce()
        {
            var focus = Watching();
            var changes = 0;
            focus.Changed += () => changes++;

            focus.Elapsed();
            focus.Elapsed();
            focus.Activity();
            focus.Activity();

            Assert.Equal(2, changes);
        }
    }
}
