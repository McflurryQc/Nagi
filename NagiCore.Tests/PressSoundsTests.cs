using System.Windows.Input;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class PressSoundsTests
    {
        private static InterfaceSound Sound(PadButton button, InputKind kind = InputKind.Press, bool quickMenuOpen = false) =>
            PressSounds.For(new NagiInput(button, ButtonGrammar.ActionFor(button), kind, InputSource.Controller), quickMenuOpen);

        [Theory]
        [InlineData(PadButton.Up)]
        [InlineData(PadButton.Down)]
        [InlineData(PadButton.Left)]
        [InlineData(PadButton.Right)]
        [InlineData(PadButton.LB)]
        [InlineData(PadButton.RB)]
        [InlineData(PadButton.LT)]
        [InlineData(PadButton.RT)]
        public void MovesTabsAndSectionsTick(PadButton button)
        {
            Assert.Equal(InterfaceSound.Move, Sound(button));
        }

        [Fact]
        public void AHeldDirectionTicksOnEveryRepeat()
        {
            Assert.Equal(InterfaceSound.Move, Sound(PadButton.Down, InputKind.Repeat));
        }

        [Fact]
        public void ASelectsAndBGoesBack()
        {
            Assert.Equal(InterfaceSound.Select, Sound(PadButton.A));
            Assert.Equal(InterfaceSound.Back, Sound(PadButton.B));
        }

        [Fact]
        public void StartOpeningTheQuickMenuPlaysThePanelAndClosingItGoesBack()
        {
            Assert.Equal(InterfaceSound.Panel, Sound(PadButton.Start, quickMenuOpen: true));
            Assert.Equal(InterfaceSound.Back, Sound(PadButton.Start, quickMenuOpen: false));
        }

        [Theory]
        [InlineData(PadButton.X)]
        [InlineData(PadButton.Y)]
        [InlineData(PadButton.Guide)]
        [InlineData(PadButton.View)]
        public void OtherButtonsAreSilent(PadButton button)
        {
            Assert.Equal(InterfaceSound.None, Sound(button));
        }

        private static NagiInput Press(PadButton button, InputKind kind = InputKind.Press) =>
            new NagiInput(button, ButtonGrammar.ActionFor(button), kind, InputSource.Controller);

        [Fact]
        public void AShortcutPlaysSelectOnlyWhenItOpensGameDetails()
        {
            var press = new NagiInput(PadButton.X, NagiAction.GameMenu, InputKind.Press, InputSource.Controller);
            var repeat = new NagiInput(PadButton.X, NagiAction.GameMenu, InputKind.Repeat, InputSource.Controller);

            Assert.Equal(InterfaceSound.Select, PressSounds.For(press, false, facts: PressFacts.OpenedDetails));
            Assert.Equal(InterfaceSound.None, PressSounds.For(press, false));
            Assert.Equal(InterfaceSound.None, PressSounds.For(repeat, false, facts: PressFacts.OpenedDetails));
            Assert.Equal(InterfaceSound.None, PressSounds.For(press, false, enabled: false, facts: PressFacts.OpenedDetails));
        }

        [Theory]
        [InlineData(PadButton.X)]
        [InlineData(PadButton.Y)]
        public void AShortcutThatOpensGameSettingsSoundsLikeItsButton(PadButton button)
        {
            Assert.Equal(PressSounds.For(Press(PadButton.A), false),
                PressSounds.For(Press(button), false, facts: PressFacts.OpenedGameMenu));
            Assert.Equal(InterfaceSound.None, PressSounds.For(Press(button), false));
            Assert.Equal(InterfaceSound.None, PressSounds.For(Press(button, InputKind.Repeat), false, facts: PressFacts.OpenedGameMenu));
            Assert.Equal(InterfaceSound.None, PressSounds.For(Press(button), false, enabled: false, facts: PressFacts.OpenedGameMenu));
        }

        [Fact]
        public void BReopeningGameDetailsStillGoesBack()
        {
            Assert.Equal(InterfaceSound.Back, PressSounds.For(Press(PadButton.B), false, facts: PressFacts.OpenedDetails));
        }

        [Theory]
        [InlineData(PadButton.B)]
        [InlineData(PadButton.Start)]
        public void ClosingTheQuickMenuPlaysThePanelSound(PadButton button)
        {
            Assert.Equal(InterfaceSound.Panel, PressSounds.For(Press(button), false, facts: PressFacts.ClosedQuickMenu));
        }

        [Fact]
        public void BLeavingAQuickMenuConfirmationGoesBack()
        {
            Assert.Equal(InterfaceSound.Back, PressSounds.For(Press(PadButton.B), quickMenuOpen: true));
        }

        [Fact]
        public void ConfirmClosingTheQuickMenuStillSelects()
        {
            Assert.Equal(InterfaceSound.Select, PressSounds.For(Press(PadButton.A), false, facts: PressFacts.ClosedQuickMenu));
        }

        [Fact]
        public void BWithNowhereToGoIsSilent()
        {
            Assert.Equal(InterfaceSound.None, PressSounds.For(Press(PadButton.B), false, facts: PressFacts.BackGoesNowhere));
            Assert.Equal(InterfaceSound.Select, PressSounds.For(Press(PadButton.A), false, facts: PressFacts.BackGoesNowhere));
            Assert.Equal(InterfaceSound.None, PressSounds.ForPlaynite(PadButton.B, backGoesNowhere: true));
        }

        [Theory]
        [InlineData(PadButton.A)]
        [InlineData(PadButton.B)]
        public void SteppingBetweenAListAndItsRowsIsAMove(PadButton button)
        {
            Assert.Equal(InterfaceSound.Move, PressSounds.For(Press(button), false, facts: PressFacts.SteppedWithin));
        }

        [Fact]
        public void TypingAKeyOnAnOnScreenKeyboardTicks()
        {
            Assert.Equal(InterfaceSound.Move, PressSounds.For(Press(PadButton.A), false, facts: PressFacts.Typed));
            Assert.Equal(InterfaceSound.Select, PressSounds.For(Press(PadButton.A), false));
            Assert.Equal(InterfaceSound.Back, PressSounds.For(Press(PadButton.B), false, facts: PressFacts.Typed));
            Assert.Equal(InterfaceSound.Move, PressSounds.ForPlaynite(PadButton.A, typesOnKeyboard: true));
            Assert.Equal(InterfaceSound.Select, PressSounds.ForPlaynite(PadButton.A, typesOnKeyboard: false));
        }

        [Theory]
        [InlineData("ConfirmCommand", true)]
        [InlineData("CancelCommand", true)]
        [InlineData("CloseCommand", true)]
        [InlineData("BackSpaceCommand", false)]
        [InlineData("AddSpaceCommand", false)]
        [InlineData(null, false)]
        public void PlaynitesKeyboardDoneAndCancelKeysWriteNothing(string command, bool writesNothing)
        {
            Assert.Equal(writesNothing, NativeFullscreenDialogs.WritesNothing(command));
        }

        [Theory]
        [InlineData(HintPlace.HomeShelf, true)]
        [InlineData(HintPlace.Library, true)]
        [InlineData(HintPlace.Friends, true)]
        [InlineData(HintPlace.Trophies, true)]
        [InlineData(HintPlace.Activity, true)]
        [InlineData(HintPlace.Store, true)]
        [InlineData(HintPlace.HomeActions, false)]
        [InlineData(HintPlace.TopBar, false)]
        [InlineData(HintPlace.GamePage, false)]
        [InlineData(HintPlace.WhoIsPlaying, false)]
        public void BGoesNowhereOnlyAtTheFirstLevel(HintPlace place, bool nowhere)
        {
            Assert.Equal(nowhere, HintSets.BackGoesNowhere(place));
        }

        [Theory]
        [InlineData(HintPlace.HomeShelf)]
        [InlineData(HintPlace.Library)]
        [InlineData(HintPlace.Store)]
        public void PlacesWhereBGoesNowhereOfferNoB(HintPlace place)
        {
            var b = ButtonLabels.For(PadButton.B, ButtonStyle.Xbox);
            Assert.DoesNotContain(HintSets.For(place, ButtonStyle.Xbox, action: "NagiCoreTextPlay"), hint => hint.Key == b);
        }

        [Fact]
        public void AHeldDirectionTicksNoFasterThanTheLimit()
        {
            Assert.True(PressSounds.Ticks(Press(PadButton.Down), 10));
            Assert.False(PressSounds.Ticks(Press(PadButton.Down, InputKind.Repeat), PressSounds.RepeatTickMs - 1));
            Assert.True(PressSounds.Ticks(Press(PadButton.Down, InputKind.Repeat), PressSounds.RepeatTickMs));
        }

        [Fact]
        public void APressLeftToPlayniteSelectsAndBGoesBack()
        {
            Assert.Equal(InterfaceSound.Select, PressSounds.ForPlaynite(PadButton.A));
            Assert.Equal(InterfaceSound.Back, PressSounds.ForPlaynite(PadButton.B));
        }

        [Theory]
        [InlineData(PadButton.None)]
        [InlineData(PadButton.Down)]
        [InlineData(PadButton.RB)]
        [InlineData(PadButton.X)]
        [InlineData(PadButton.Start)]
        public void PlayniteKeepsItsOwnCueForOtherPresses(PadButton button)
        {
            Assert.Null(PressSounds.ForPlaynite(button));
        }

        [Theory]
        [InlineData(Key.Enter, PadButton.A)]
        [InlineData(Key.Escape, PadButton.B)]
        [InlineData(Key.Down, PadButton.Down)]
        [InlineData(Key.Space, PadButton.A)]
        [InlineData(Key.M, PadButton.X)]
        public void KeysOutsideTextStandForTheirButton(Key key, PadButton button)
        {
            Assert.Equal(button, InputRouter.PassedKey(key, ModifierKeys.None, textual: false));
        }

        [Theory]
        [InlineData(Key.Space, PadButton.None)]
        [InlineData(Key.Back, PadButton.None)]
        [InlineData(Key.M, PadButton.None)]
        [InlineData(Key.S, PadButton.None)]
        [InlineData(Key.Enter, PadButton.A)]
        [InlineData(Key.Escape, PadButton.B)]
        [InlineData(Key.Down, PadButton.Down)]
        public void KeysThatTypeAreTextInTextAndPlaynitesWindows(Key key, PadButton button)
        {
            Assert.Equal(button, InputRouter.PassedKey(key, ModifierKeys.None, textual: true));
        }
        [Fact]
        public void ReleasesAreSilent()
        {
            Assert.Equal(InterfaceSound.None, Sound(PadButton.A, InputKind.Release));
        }

        [Theory]
        [InlineData(PadButton.Down)]
        [InlineData(PadButton.A)]
        [InlineData(PadButton.B)]
        [InlineData(PadButton.Start)]
        public void DisablingInterfaceSoundsSuppressesPressCuesForAnyPack(PadButton button)
        {
            var input = new NagiInput(button, ButtonGrammar.ActionFor(button), InputKind.Press, InputSource.Controller);
            Assert.Equal(InterfaceSound.None, PressSounds.For(input, quickMenuOpen: true, enabled: false));
        }

        [Theory]
        [InlineData(0.5, true, true, true)]
        [InlineData(0.0, true, true, false)]
        [InlineData(0.5, true, false, false)]
        [InlineData(0.5, false, false, true)]
        public void SoundsFollowTheVolumeAndMuteInBackground(double volume, bool muteInBackground, bool inFront, bool audible)
        {
            Assert.Equal(audible, PressSounds.Audible(volume, muteInBackground, inFront));
        }
    }
}
