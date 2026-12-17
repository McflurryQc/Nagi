using System.Linq;
using System.Windows;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class SafeConfirmationTests
    {
        private static ConfirmationButton Ok(bool visible = true) => new ConfirmationButton(ConfirmationRole.Ok, visible);
        private static ConfirmationButton Yes(bool visible = true) => new ConfirmationButton(ConfirmationRole.Yes, visible);
        private static ConfirmationButton No(bool visible = true) => new ConfirmationButton(ConfirmationRole.No, visible);
        private static ConfirmationButton Cancel(bool visible = true) => new ConfirmationButton(ConfirmationRole.Cancel, visible);
        private static ConfirmationButton Custom(bool isCancel = false) => new ConfirmationButton(ConfirmationRole.Custom, true, isCancel);

        [Fact]
        public void YesNoOpensOnNo() => Assert.Equal(2, SafeConfirmation.SafeChoice(new[] { Ok(false), Yes(), No(), Cancel(false) }));

        [Fact]
        public void CancelWinsOverNo() => Assert.Equal(3, SafeConfirmation.SafeChoice(new[] { Ok(false), Yes(), No(), Cancel() }));

        [Fact]
        public void OkCancelOpensOnCancel() => Assert.Equal(3, SafeConfirmation.SafeChoice(new[] { Ok(), Yes(false), No(false), Cancel() }));

        [Fact]
        public void OkOnlyKeepsOk() => Assert.Equal(0, SafeConfirmation.SafeChoice(new[] { Ok(), Yes(false), No(false), Cancel(false) }));

        [Fact]
        public void CustomChoicesUseTheCancelOption() =>
            Assert.Equal(5, SafeConfirmation.SafeChoice(new[] { Ok(false), Yes(false), No(false), Cancel(false), Custom(), Custom(true) }));

        [Theory]
        [InlineData(0, -1, 0)]
        [InlineData(0, 1, 1)]
        [InlineData(1, 1, 2)]
        [InlineData(2, 1, 2)]
        [InlineData(2, -1, 1)]
        public void NotificationFocusMovesOneStopAndStopsAtTheEnds(int at, int step, int expected) =>
            Assert.Equal(expected, NativeFullscreenDialogs.FocusStep(at, 3, step));

        [Fact]
        public void CustomChoicesWithoutCancelHaveNoSafeChoice() =>
            Assert.Equal(-1, SafeConfirmation.SafeChoice(new[] { Ok(false), Yes(false), No(false), Cancel(false), Custom(), Custom() }));

        [Fact]
        public void TheFooterShowsTheBoxButtonsWhileItIsOpen()
        {
            var resources = new ResourceDictionary();
            var live = new LiveState();
            var bar = new HintBar(resources, live);
            bar.Show(HintPlace.HomeShelf, false, "NagiCoreTextPlay");
            var footer = Assert.IsType<HintList>(resources["NagiHints"]);
            var home = footer.OfType<Hint>().Select(hint => hint.LabelKey).ToArray();

            bar.ShowModal(HintPlace.Confirmation, true);
            Assert.Equal(new[] { "NagiCoreTextSelect", "NagiCoreTextCancel" }, footer.OfType<Hint>().Select(hint => hint.LabelKey));

            bar.ShowModal(HintPlace.Confirmation, false);
            Assert.Equal(home, footer.OfType<Hint>().Select(hint => hint.LabelKey));
        }

        [Fact]
        public void ABoxOpenedFromNagiSettingsShowsItsOwnButtons()
        {
            var resources = new ResourceDictionary();
            var bar = new HintBar(resources, new LiveState());
            bar.Show(HintPlace.HomeShelf, false, "NagiCoreTextPlay");
            bar.ShowSettings(HintPlace.SettingsOpen, false, "NagiCoreTextCheck");
            var footer = Assert.IsType<HintList>(resources["NagiHints"]);

            bar.ShowModal(HintPlace.Confirmation, true);
            Assert.Equal(new[] { "NagiCoreTextSelect", "NagiCoreTextCancel" }, footer.OfType<Hint>().Select(hint => hint.LabelKey));
            Assert.Equal(new[] { "NagiCoreTextSelect", "NagiCoreTextCancel" },
                Assert.IsType<HintList>(resources["NagiSettingsHints"]).OfType<Hint>().Select(hint => hint.LabelKey));

            bar.ShowModal(HintPlace.Confirmation, false);
            Assert.Equal(new[] { "NagiCoreTextCheck", "NagiCoreTextBack" },
                Assert.IsType<HintList>(resources["NagiSettingsHints"]).OfType<Hint>().Select(hint => hint.LabelKey));
        }

        [Fact]
        public void PlaynitesOwnPromptsStayHiddenUnderAConfirmation()
        {
            var live = new LiveState();
            var bar = new HintBar(new ResourceDictionary(), live);
            bar.Show(HintPlace.None);

            bar.ShowModal(HintPlace.Confirmation, true);
            Assert.Equal(Visibility.Collapsed, live.PlayniteHintsVisibility);

            bar.ShowModal(HintPlace.Confirmation, false);
            Assert.Equal(Visibility.Visible, live.PlayniteHintsVisibility);
        }
    }
}
