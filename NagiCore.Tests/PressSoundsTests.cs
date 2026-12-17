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

        [Fact]
        public void HomeDetailsPlaysSelectOnlyWhenTheShortcutOpensThePage()
        {
            var press = new NagiInput(PadButton.X, NagiAction.GameMenu, InputKind.Press, InputSource.Controller);
            var repeat = new NagiInput(PadButton.X, NagiAction.GameMenu, InputKind.Repeat, InputSource.Controller);

            Assert.Equal(InterfaceSound.Select, PressSounds.For(press, quickMenuOpen: false, openedHomeDetails: true));
            Assert.Equal(InterfaceSound.None, PressSounds.For(press, quickMenuOpen: false, openedHomeDetails: false));
            Assert.Equal(InterfaceSound.None, PressSounds.For(repeat, quickMenuOpen: false, openedHomeDetails: true));
            Assert.Equal(InterfaceSound.None, PressSounds.For(press, quickMenuOpen: false, enabled: false, openedHomeDetails: true));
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
