using System;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class GuideSessionTests
    {
        private static readonly IntPtr GameWindow = new IntPtr(103);
        private static GuideTarget Target() => new GuideTarget
        {
            Game = new Guid("7ea4df32-0681-405e-a2f2-c10269835ff4"),
            Profile = "a", Window = GameWindow, ProcessId = 42, Elapsed = TimeSpan.FromSeconds(12),
            Borderless = true, InputIsolated = true
        };

        [Fact]
        public void OnlyAnOptedInGuidePressOverTheGameCanOpen()
        {
            var target = Target();
            Assert.Equal(GuideRoute.Ignore, target.Route(false, true, true, GameWindow));
            Assert.Equal(GuideRoute.Ignore, target.Route(true, true, false, GameWindow));
            Assert.Equal(GuideRoute.Home, target.Route(true, false, true, GameWindow));
            Assert.Equal(GuideRoute.Home, target.Route(true, true, true, new IntPtr(104)));
            Assert.Equal(GuideRoute.Overlay, target.Route(true, true, true, GameWindow));
            target.Launching = true;
            Assert.Equal(GuideRoute.Ignore, target.Route(true, true, true, GameWindow));
        }

        [Theory]
        [InlineData(false, false, 0, true)]
        [InlineData(false, false, 42, false)]
        [InlineData(true, false, 42, true)]
        [InlineData(true, false, 43, true)]
        [InlineData(true, false, 0, true)]
        [InlineData(true, true, 0, false)]
        [InlineData(true, true, 42, false)]
        [InlineData(true, false, null, false)]
        [InlineData(false, false, null, false)]
        public void OnlyLiveModeAdmitsConnectedGamesAndProtectionStillWins(bool live, bool protectedGame, int? owner, bool expected)
        {
            var target = Target();
            target.Live = live;
            Assert.Equal(expected, target.AllowsSession(protectedGame, owner));
        }

        [Fact]
        public void ARunningSessionStillRequiresTheSameGameModeWindowAndController()
        {
            var target = Target();
            target.Live = true;
            target.InputIsolated = false;
            var session = new GuideSession(target, 1);
            Assert.True(session.CanStay(target, 1));
            Assert.False(session.CanStay(target, 0));
            target.Live = false;
            Assert.False(session.CanStay(target, 1));
            target.Live = true;
            target.Window = new IntPtr(42);
            Assert.False(session.CanStay(target, 1));
        }

        [Fact]
        public void IncompleteOrUnsafeTargetsKeepHome()
        {
            foreach (var change in new Action<GuideTarget>[] {
                t => t.Game = Guid.Empty, t => t.Profile = "", t => t.ProcessId = 0, t => t.Window = IntPtr.Zero,
                t => t.Ambiguous = true, t => t.Borderless = false, t => t.InputIsolated = false,
                t => t.Elapsed = null, t => t.Elapsed = TimeSpan.FromSeconds(4) })
            {
                var target = Target();
                change(target);
                Assert.Equal(GuideRoute.Home, target.Route(true, true, true, GameWindow));
                Assert.False(new GuideSession(Target()).CanStay(target));
            }
        }

        [Theory]
        [InlineData(PadButton.Guide)]
        [InlineData(PadButton.A)]
        [InlineData(PadButton.B)]
        public void OpeningEchoAndHeldButtonsDoNotReturnControlEarly(PadButton dismiss)
        {
            var session = new GuideSession(Target());
            session.Input(PadButton.Guide, InputKind.Press);
            session.Input(PadButton.Guide, InputKind.Release);
            session.Input(PadButton.Guide, InputKind.Release);
            session.Input(dismiss, InputKind.Repeat);
            Assert.False(session.ReadyToReturn(false));
            session.Input(dismiss, InputKind.Press);
            Assert.False(session.ReadyToReturn(true));
            Assert.True(session.ReadyToReturn(false));
            Assert.True(session.Close());
            Assert.False(session.Close());
            Assert.False(session.ReadyToReturn(false));
        }

        [Fact]
        public void ControllerMustBeNeutralAndStillInItsOriginalSlot()
        {
            var visit = new GuideSession(Target(), 2 | XInputWatch.Held);
            visit.Input(PadButton.Guide, InputKind.Release);
            visit.Input(PadButton.B, InputKind.Press);
            Assert.True(visit.CanStay(Target(), 2 | XInputWatch.Held));
            Assert.False(visit.ReadyToReturn(false, 2 | XInputWatch.Held));
            Assert.False(visit.CanStay(Target(), 0));
            Assert.False(visit.CanStay(Target(), 1));
            Assert.False(visit.ReadyToReturn(false, 0));
            Assert.True(visit.ReadyToReturn(false, 2));
        }

        [Fact]
        public void SticksTriggersAndButtonsCountAsHeldOutsideTheirDeadZones()
        {
            Assert.False(XInputWatch.HasInput(0, 30, 30, -7849, 0, 0, 8689));
            Assert.True(XInputWatch.HasInput(1, 0, 0, 0, 0, 0, 0));
            Assert.True(XInputWatch.HasInput(0, 31, 0, 0, 0, 0, 0));
            Assert.True(XInputWatch.HasInput(0, 0, 31, 0, 0, 0, 0));
            Assert.True(XInputWatch.HasInput(0, 0, 0, 6000, 6000, 0, 0));
            Assert.True(XInputWatch.HasInput(0, 0, 0, 0, 0, short.MinValue, short.MinValue));
        }

        [Fact]
        public void AChangedOwnerInvalidatesTheVisit()
        {
            var original = Target();
            var session = new GuideSession(original);
            original.Profile = "changed";
            Assert.False(session.CanStay(original));
            Assert.True(session.CanStay(Target()));
            Assert.False(session.CanStay(null));
            foreach (var change in new Action<GuideTarget>[] {
                t => t.Game = Guid.NewGuid(), t => t.Profile = "b", t => t.ProcessId++, t => t.Window = new IntPtr(999) })
            {
                var current = Target();
                change(current);
                Assert.False(session.CanStay(current));
            }
        }
    }
}
