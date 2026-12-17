using System;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class RunningViewTests
    {
        private static RunningViewModel Model(ImageSource logo = null) => new RunningViewModel(Guid.NewGuid(), "Plex", logo);

        [Fact]
        public void StartingIsTheLaunchScreen()
        {
            var model = Model();
            model.Update(false, false);

            Assert.True(model.IsStarting);
            Assert.Equal("Starting…", model.Status);
            Assert.False(model.CanReturn);
            Assert.Equal("Cancel", model.MainLabel);
        }

        [Fact]
        public void StartingNamesWhatItGoesThrough()
        {
            var model = new RunningViewModel(Guid.NewGuid(), "Hades II", null, "Steam");
            model.Update(false, false);

            Assert.Equal("Starting through Steam…", model.Status);
            model.Update(true, true);
            Assert.False(model.IsStarting);
            Assert.Equal("Running", model.Status);
        }

        [Theory]
        [InlineData(ButtonStyle.Xbox, "B")]
        [InlineData(ButtonStyle.PlayStation, "◯")]
        public void HintsWhileStartingOnlyCancel(ButtonStyle style, string b)
        {
            var hints = HintSets.For(HintPlace.RunningGame, style, false, RunningViewModel.CancelLabel);

            Assert.Equal(new[] { b + " Cancel" }, hints.Select(h => h.Key + " " + h.Label));
        }

        [Theory]
        [InlineData(false, true, true, false)]
        [InlineData(true, true, false, true)]
        [InlineData(true, false, false, true)]
        [InlineData(false, true, false, true)]
        [InlineData(false, false, false, false)]
        public void TheLaunchScreenLastsUntilTheHandOff(bool handedOver, bool isRunning, bool launchWaiting, bool inGame)
        {
            Assert.Equal(inGame, RunningViewModel.InGameNow(handedOver, isRunning, launchWaiting));
        }

        [Fact]
        public void RunningWithAWindowOffersReturnToGame()
        {
            var model = Model();
            model.Update(true, true);

            Assert.Equal("Running", model.Status);
            Assert.True(model.CanReturn);
            Assert.Equal("Return to game", model.MainLabel);
        }

        [Fact]
        public void LauncherHandOffStaysOnBack()
        {
            var model = Model();
            model.Update(true, false);

            Assert.Equal("Running", model.Status);
            Assert.False(model.CanReturn);
            Assert.Equal("Back", model.MainLabel);
        }

        [Fact]
        public void AStoppedGameDoesNotGoBackToStarting()
        {
            var model = Model();
            model.Update(true, true);
            model.Update(false, false);

            Assert.False(model.IsStarting);
            Assert.Equal("Running", model.Status);
            Assert.Equal("Back", model.MainLabel);
        }

        [Fact]
        public void AWindowWhileStillStartingIsNotEnough()
        {
            var model = Model();
            model.Update(false, true);

            Assert.False(model.CanReturn);
        }

        [Fact]
        public void UpdateNotifiesOnlyWhenSomethingChanged()
        {
            var model = Model();
            model.Update(false, false);
            var changed = new System.Collections.Generic.List<string>();
            model.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

            Assert.False(model.Update(false, false));
            Assert.Empty(changed);
            Assert.True(model.Update(true, true));
            Assert.Contains(nameof(RunningViewModel.MainLabel), changed);
            Assert.Contains(nameof(RunningViewModel.Status), changed);
        }

        [Fact]
        public void TitleIsTheNameWithoutALogo()
        {
            Assert.False(Model().HasLogo);
            Assert.Equal("Plex", Model().Name);
            Assert.True(Model(BitmapSource.Create(1, 1, 96, 96, PixelFormats.Gray8, null, new byte[1], 1)).HasLogo);
        }

        [Theory]
        [InlineData(ButtonStyle.Xbox, "A", "B")]
        [InlineData(ButtonStyle.PlayStation, "✕", "◯")]
        public void HintsShowReturnToGameAndBack(ButtonStyle style, string a, string b)
        {
            var hints = HintSets.For(HintPlace.RunningGame, style, false, RunningViewModel.ReturnLabel);

            Assert.Equal(new[] { a + " Return to game", b + " Back" }, hints.Select(h => h.Key + " " + h.Label));
        }

        [Theory]
        [InlineData(ButtonStyle.Xbox, "A")]
        [InlineData(ButtonStyle.PlayStation, "✕")]
        public void HintsShowASingleBackWhenAIsBack(ButtonStyle style, string a)
        {
            var hints = HintSets.For(HintPlace.RunningGame, style, false, RunningViewModel.BackLabel);

            Assert.Equal(new[] { a + " Back" }, hints.Select(h => h.Key + " " + h.Label));
        }
    }
}
