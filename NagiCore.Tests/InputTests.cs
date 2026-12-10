using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Playnite.SDK.Events;
using Xunit;

namespace Nagi.Core.Tests
{
    public class InputTests
    {
        [Theory]
        [InlineData(PadButton.A, NagiAction.Confirm)]
        [InlineData(PadButton.B, NagiAction.Back)]
        [InlineData(PadButton.X, NagiAction.GameMenu)]
        [InlineData(PadButton.Y, NagiAction.Search)]
        [InlineData(PadButton.LB, NagiAction.PreviousTab)]
        [InlineData(PadButton.RB, NagiAction.NextTab)]
        [InlineData(PadButton.LT, NagiAction.PreviousSection)]
        [InlineData(PadButton.RT, NagiAction.NextSection)]
        [InlineData(PadButton.Start, NagiAction.SortFilter)]
        [InlineData(PadButton.View, NagiAction.SwitchScreen)]
        [InlineData(PadButton.Guide, NagiAction.QuickMenu)]
        [InlineData(PadButton.L3, NagiAction.JumpToFirst)]
        [InlineData(PadButton.R3, NagiAction.LetterJump)]
        [InlineData(PadButton.Right, NagiAction.MoveRight)]
        public void EveryButtonMeansOneThing(PadButton button, NagiAction action)
        {
            Assert.Equal(action, ButtonGrammar.ActionFor(button));
        }

        [Theory]
        [InlineData(PadButton.Up, true)]
        [InlineData(PadButton.Right, true)]
        [InlineData(PadButton.LB, false)]
        [InlineData(PadButton.LT, false)]
        [InlineData(PadButton.RT, false)]
        public void OnlyDirectionsRepeat(PadButton button, bool repeats)
        {
            Assert.Equal(repeats, ButtonGrammar.Repeats(button));
        }

        [Fact]
        public void HoldingStartOpensTheQuickMenu()
        {
            Assert.Equal(NagiAction.QuickMenu, ButtonGrammar.HoldActionFor(PadButton.Start));
            Assert.Equal(NagiAction.None, ButtonGrammar.HoldActionFor(PadButton.A));
        }

        [Theory]
        [InlineData(ControllerInput.A, PadButton.A)]
        [InlineData(ControllerInput.Back, PadButton.View)]
        [InlineData(ControllerInput.Guide, PadButton.Guide)]
        [InlineData(ControllerInput.LeftStick, PadButton.L3)]
        [InlineData(ControllerInput.RightStick, PadButton.R3)]
        [InlineData(ControllerInput.LeftShoulder, PadButton.LB)]
        [InlineData(ControllerInput.TriggerRight, PadButton.RT)]
        [InlineData(ControllerInput.DPadLeft, PadButton.Left)]
        [InlineData(ControllerInput.LeftStickLeft, PadButton.Left)]
        [InlineData(ControllerInput.RightStickUp, PadButton.None)]
        public void ControllerInputsMapToButtons(ControllerInput input, PadButton button)
        {
            Assert.Equal(button, ButtonGrammar.FromController(input));
        }

        [Fact]
        public void EveryButtonHasAControllerInput()
        {
            var reached = Enum.GetValues(typeof(ControllerInput)).Cast<ControllerInput>().Select(ButtonGrammar.FromController);
            var buttons = Enum.GetValues(typeof(PadButton)).Cast<PadButton>().Where(b => b != PadButton.None);

            Assert.Empty(buttons.Except(reached));
        }

        [Fact]
        public void EveryButtonHasAKey()
        {
            var reached = Enum.GetValues(typeof(Key)).Cast<Key>().Select(k => ButtonGrammar.FromKey(k, ModifierKeys.None));
            var buttons = Enum.GetValues(typeof(PadButton)).Cast<PadButton>().Where(b => b != PadButton.None);

            Assert.Empty(buttons.Except(reached));
        }

        [Theory]
        [InlineData(Key.Enter, ModifierKeys.None, PadButton.A)]
        [InlineData(Key.Escape, ModifierKeys.None, PadButton.B)]
        [InlineData(Key.Back, ModifierKeys.None, PadButton.B)]
        [InlineData(Key.Tab, ModifierKeys.None, PadButton.Start)]
        [InlineData(Key.Tab, ModifierKeys.Shift, PadButton.None)]
        [InlineData(Key.F, ModifierKeys.Control, PadButton.None)]
        [InlineData(Key.F4, ModifierKeys.Alt, PadButton.None)]
        public void KeysFollowTheGrammarAndLeaveShortcutsAlone(Key key, ModifierKeys modifiers, PadButton button)
        {
            Assert.Equal(button, ButtonGrammar.FromKey(key, modifiers));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(399, 0)]
        [InlineData(400, 1)]
        [InlineData(599, 2)]
        [InlineData(600, 3)]
        [InlineData(1000, 11)]
        public void HeldDirectionsRepeatThenAccelerate(double heldMs, int repeats)
        {
            Assert.Equal(repeats, ButtonGrammar.RepeatsDue(heldMs));
        }

        private sealed class Screen
        {
            public readonly List<NagiInput> Seen = new List<NagiInput>();
            public bool Takes = true;
            public bool Listening = true;

            public ButtonTracker Tracker() => new ButtonTracker(i => { Seen.Add(i); return Takes; }, b => Listening);

            public string[] Log => Seen.Select(i => $"{i.Button} {i.Kind} {i.Action}").ToArray();
        }

        [Fact]
        public void APressIsDeliveredOnceAndItsReleaseFollows()
        {
            var screen = new Screen();
            var tracker = screen.Tracker();

            Assert.True(tracker.Down(PadButton.A, InputSource.Controller, 0));
            Assert.True(tracker.Down(PadButton.A, InputSource.Controller, 50));
            Assert.True(tracker.Up(PadButton.A, InputSource.Controller, 90));

            Assert.Equal(new[] { "A Press Confirm", "A Release Confirm" }, screen.Log);
        }

        [Fact]
        public void APressNoScreenTakesStaysPlaynites()
        {
            var screen = new Screen { Takes = false };
            var tracker = screen.Tracker();

            Assert.False(tracker.Down(PadButton.Right, InputSource.Controller, 0));
            tracker.Tick(1000);
            Assert.False(tracker.Up(PadButton.Right, InputSource.Controller, 1000));

            Assert.Equal(new[] { "Right Press MoveRight", "Right Release MoveRight" }, screen.Log);
        }

        [Fact]
        public void AHeldDirectionRepeatsOnTheSchedule()
        {
            var screen = new Screen();
            var tracker = screen.Tracker();

            tracker.Down(PadButton.Right, InputSource.Controller, 0);
            for (var t = 10; t <= 700; t += 10) tracker.Tick(t);
            tracker.Up(PadButton.Right, InputSource.Controller, 705);

            Assert.Equal(5, screen.Seen.Count(i => i.Kind == InputKind.Repeat));
        }

        [Fact]
        public void AFlickReleasedDuringASlowFrameMovesOnce()
        {
            var screen = new Screen();
            var tracker = screen.Tracker();

            tracker.Down(PadButton.Right, InputSource.Controller, 0);
            tracker.Up(PadButton.Right, InputSource.Controller, 900);

            Assert.Equal(new[] { "Right Press MoveRight", "Right Release MoveRight" }, screen.Log);
        }

        [Fact]
        public void ALateTickRepeatsOnceInsteadOfCatchingUp()
        {
            var screen = new Screen();
            var tracker = screen.Tracker();

            tracker.Down(PadButton.Right, InputSource.Controller, 0);
            tracker.Tick(900);
            tracker.Tick(910);
            tracker.Tick(950);

            Assert.Equal(2, screen.Seen.Count(i => i.Kind == InputKind.Repeat));
        }

        [Fact]
        public void TappingStartSortsAndHoldingItOpensTheQuickMenu()
        {
            var screen = new Screen();
            var tracker = screen.Tracker();

            Assert.True(tracker.Down(PadButton.Start, InputSource.Controller, 0));
            Assert.Empty(screen.Seen);
            tracker.Up(PadButton.Start, InputSource.Controller, 200);
            tracker.Down(PadButton.Start, InputSource.Controller, 1000);
            tracker.Tick(1600);
            tracker.Up(PadButton.Start, InputSource.Controller, 1700);

            Assert.Equal(new[] { "Start Press SortFilter", "Start Release SortFilter", "Start Hold QuickMenu", "Start Release SortFilter" }, screen.Log);
        }

        [Fact]
        public void StartStaysPlaynitesWithNoNagiScreen()
        {
            var screen = new Screen { Listening = false };

            Assert.False(screen.Tracker().Down(PadButton.Start, InputSource.Controller, 0));
        }

        [Fact]
        public void GuideFromTwoSourcesIsOnePress()
        {
            var screen = new Screen();
            var tracker = screen.Tracker();

            Assert.True(tracker.Down(PadButton.Guide, InputSource.Controller, 0));
            Assert.True(tracker.Down(PadButton.Guide, InputSource.Keyboard, 5));
            Assert.True(tracker.Up(PadButton.Guide, InputSource.Keyboard, 80));
            Assert.True(tracker.Up(PadButton.Guide, InputSource.Controller, 90));
            Assert.False(tracker.Up(PadButton.Guide, InputSource.Controller, 95));

            Assert.Equal(new[] { "Guide Press QuickMenu", "Guide Release QuickMenu" }, screen.Log);
        }

        [Fact]
        public void ForgettingDropsHeldButtonsWithoutActing()
        {
            var screen = new Screen();
            var tracker = screen.Tracker();

            tracker.Down(PadButton.Start, InputSource.Controller, 0);
            tracker.Forget();
            tracker.Tick(2000);

            Assert.False(tracker.AnyHeld);
            Assert.Empty(screen.Seen);
        }
    }
}
