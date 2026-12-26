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
        [InlineData(PadButton.Start, NagiAction.QuickMenu)]
        [InlineData(PadButton.View, NagiAction.SwitchScreen)]
        [InlineData(PadButton.Guide, NagiAction.Guide)]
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
        public void StartOpensTheQuickMenuAndGuideIsItsOwn()
        {
            Assert.Equal(NagiAction.QuickMenu, ButtonGrammar.ActionFor(PadButton.Start));
            Assert.Equal(NagiAction.Guide, ButtonGrammar.ActionFor(PadButton.Guide));
            Assert.Equal(NagiAction.SwitchScreen, ButtonGrammar.ActionFor(PadButton.View));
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

        [Theory]
        [InlineData(InputSource.Controller, false)]
        [InlineData(InputSource.Controller, true)]
        [InlineData(InputSource.Keyboard, false)]
        [InlineData(InputSource.Keyboard, true)]
        public void GameSettingsTapsAndShelfHoldsStaySeparate(InputSource source, bool onActions)
        {
            var button = source == InputSource.Controller
                ? ButtonGrammar.FromController(ControllerInput.Y)
                : ButtonGrammar.FromKey(Key.F, ModifierKeys.None);
            var menus = 0;
            var switches = 0;
            var tracker = new ButtonTracker(input =>
            {
                if (input.Action == NagiAction.SwitchShelves) switches++;
                else
                {
                    Assert.Equal(HomeAction.GameMenu, HomeActions.ForShelfInput(input, onActions));
                    menus++;
                }
                return true;
            }) { CanSwitchShelves = () => true };

            tracker.Down(button, source, 0);
            tracker.Up(button, source, 50);
            Assert.Equal(1, menus);
            Assert.Equal(0, switches);

            tracker.Down(button, source, 100);
            tracker.Tick(699);
            Assert.Equal(0, switches);
            tracker.Tick(700);
            tracker.Tick(900);
            tracker.Up(button, source, 950);
            Assert.Equal(1, switches);
            Assert.Equal(1, menus);

            tracker.Down(button, source, 1000);
            tracker.Up(button, source, 1090);
            Assert.Equal(2, menus);
            Assert.Equal(1, switches);
            Assert.False(tracker.AnyHeld);
        }

        [Fact]
        public void ControllerReleaseCanFinishOnlyItsOwnShelfGesture()
        {
            var seen = new List<NagiAction>();
            var tracker = new ButtonTracker(input => { seen.Add(input.Action); return true; }) { CanSwitchShelves = () => true };

            tracker.Down(PadButton.Y, InputSource.Controller, 0);
            tracker.ReleaseShelfButton(80);
            tracker.Tick(650);
            tracker.Up(PadButton.Y, InputSource.Controller, 680);
            Assert.Equal(new[] { NagiAction.Search }, seen);

            tracker.Down(PadButton.Y, InputSource.Controller, 700);
            tracker.ReleaseShelfButton(80);
            tracker.Tick(1300);
            tracker.ReleaseShelfButton(1400);
            Assert.False(tracker.AnyHeld);

            tracker.Down(PadButton.Y, InputSource.Keyboard, 1500);
            tracker.ReleaseShelfButton(1600);
            tracker.Up(PadButton.Y, InputSource.Keyboard, 2100);
            Assert.Equal(new[] { NagiAction.Search, NagiAction.SwitchShelves, NagiAction.SwitchShelves }, seen);
        }

        [Fact]
        public void EveryButtonHasAControllerInput()
        {
            var reached = Enum.GetValues(typeof(ControllerInput)).Cast<ControllerInput>().Select(ButtonGrammar.FromController);
            var buttons = Enum.GetValues(typeof(PadButton)).Cast<PadButton>().Where(b => b != PadButton.None && b != PadButton.FilterPresetsKey);

            Assert.Empty(buttons.Except(reached));
        }

        [Theory]
        [InlineData(120, NagiAction.LibraryFilters)]
        [InlineData(650, NagiAction.LibraryFilterPresets)]
        public void LibraryStickTapAndHoldEachDeliverOneAction(double releasedAt, NagiAction wanted)
        {
            var actions = new List<NagiAction>();
            var tracker = new ButtonTracker(input => { actions.Add(input.Action); return true; }, canHoldLibraryFilters: () => true);

            tracker.Down(PadButton.L3, InputSource.Controller, 0);
            tracker.Tick(620 < releasedAt ? 620 : releasedAt / 2);
            tracker.Up(PadButton.L3, InputSource.Controller, releasedAt);

            Assert.Equal(new[] { wanted }, actions);
            Assert.Equal(PadButton.FilterPresetsKey, ButtonGrammar.FromKey(Key.P, ModifierKeys.None));
            Assert.Equal(PadButton.None, ButtonGrammar.FromKeyWhileTyping(Key.P, ModifierKeys.None));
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

            public ButtonTracker Tracker(Func<bool> canHoldView = null) =>
                new ButtonTracker(i => { Seen.Add(i); return Listening && Takes; }, canHoldView);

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
        public void StartActsOnPress()
        {
            var screen = new Screen();
            var tracker = screen.Tracker();

            Assert.True(tracker.Down(PadButton.Start, InputSource.Controller, 0));
            tracker.Tick(1600);
            tracker.Up(PadButton.Start, InputSource.Controller, 1700);

            Assert.Equal(new[] { "Start Press QuickMenu", "Start Release QuickMenu" }, screen.Log);
        }

        [Fact]
        public void StartStaysPlaynitesWithNoNagiScreen()
        {
            var screen = new Screen { Listening = false };

            Assert.False(screen.Tracker().Down(PadButton.Start, InputSource.Controller, 0));
        }

        [Theory]
        [InlineData(InputSource.Controller)]
        [InlineData(InputSource.Keyboard)]
        public void LibraryViewTapSwitchesOnRelease(InputSource source)
        {
            var screen = new Screen();
            var tracker = screen.Tracker(() => true);
            var progress = new List<double>();
            tracker.HoldProgressChanged += (button, fraction) => progress.Add(fraction);

            Assert.True(tracker.Down(PadButton.View, source, 0));
            tracker.Tick(150);
            Assert.Empty(screen.Seen);
            Assert.True(tracker.Up(PadButton.View, source, 180));

            Assert.Equal(new[] { "View Press SwitchScreen" }, screen.Log);
            Assert.Equal(new[] { 0.25, 0.0 }, progress);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void LibraryViewHoldOpensSortOnceEvenWhenTheTimerIsLate(bool tickBeforeRelease)
        {
            var screen = new Screen();
            var tracker = screen.Tracker(() => true);
            var progress = new List<double>();
            tracker.HoldProgressChanged += (button, fraction) =>
            {
                Assert.Equal(PadButton.View, button);
                progress.Add(fraction);
            };

            Assert.True(tracker.Down(PadButton.View, InputSource.Controller, 0));
            Assert.True(tracker.Down(PadButton.View, InputSource.Keyboard, 100));
            Assert.True(tracker.Up(PadButton.View, InputSource.Keyboard, 200));
            tracker.Tick(300);
            tracker.Tick(599);
            Assert.Empty(screen.Seen);

            if (tickBeforeRelease)
            {
                tracker.Tick(600);
                tracker.Tick(740);
                Assert.Equal(new[] { "View Press SortFilter" }, screen.Log);
            }

            Assert.True(tracker.Up(PadButton.View, InputSource.Controller, 800));
            Assert.Equal(new[] { "View Press SortFilter" }, screen.Log);
            Assert.Equal(new[] { 0.5, 599.0 / 600, 0.0 }, progress);
        }

        [Fact]
        public void LeavingTheGridCancelsItsViewGesture()
        {
            var screen = new Screen();
            var inGrid = true;
            var tracker = screen.Tracker(() => inGrid);
            var progress = new List<double>();
            tracker.HoldProgressChanged += (button, fraction) => progress.Add(fraction);

            tracker.Down(PadButton.View, InputSource.Controller, 0);
            tracker.Tick(30);
            inGrid = false;
            tracker.Tick(50);
            inGrid = true;
            tracker.Tick(800);
            Assert.True(tracker.Up(PadButton.View, InputSource.Controller, 900));
            Assert.Empty(screen.Seen);
            Assert.Equal(new[] { 0.05, 0.0 }, progress);
        }

        [Fact]
        public void ForgetClearsPendingHoldProgress()
        {
            var screen = new Screen();
            var tracker = screen.Tracker(() => true);
            var progress = new List<double>();
            tracker.HoldProgressChanged += (button, fraction) => progress.Add(fraction);

            tracker.Down(PadButton.View, InputSource.Controller, 0);
            tracker.Tick(300);
            tracker.Forget();

            Assert.Empty(screen.Seen);
            Assert.Equal(new[] { 0.5, 0.0 }, progress);
        }

        [Fact]
        public void ViewFromHomeDoesNotBecomeAHoldWhenLibraryOpens()
        {
            var screen = new Screen();
            var inGrid = false;
            var tracker = screen.Tracker(() => inGrid);

            tracker.Down(PadButton.View, InputSource.Controller, 0);
            inGrid = true;
            tracker.Tick(800);
            tracker.Up(PadButton.View, InputSource.Controller, 900);

            Assert.Equal(new[] { "View Press SwitchScreen", "View Release SwitchScreen" }, screen.Log);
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

            Assert.Equal(new[] { "Guide Press Guide", "Guide Release Guide" }, screen.Log);
        }

        [Fact]
        public void HandledPickerBackSuppressesLateNavigationCopiesButNotTheNextPress()
        {
            var copies = new InputRouter.NavigationCopies();
            var key = InputPrompts.PlayniteKeyCopy(PadButton.B);
            copies.Record(key, 0);
            copies.Consumed(PadButton.B);
            foreach (var posted in new[] { Key.Enter, Key.Escape, Key.Back })
            {
                Assert.True(copies.IsRecent(posted, 90, out var consumed));
                Assert.True(consumed);
                Assert.False(copies.IsRecent(posted, 301, out _));
            }
            copies.Record(Key.Enter, 100);
            Assert.True(copies.IsRecent(Key.Enter, 110, out var handled));
            Assert.False(handled);
            copies.Clear();
            Assert.False(copies.IsRecent(Key.Escape, 120, out _));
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
            Assert.Equal(new[] { "Start Press QuickMenu" }, screen.Log);
        }
    }
}
