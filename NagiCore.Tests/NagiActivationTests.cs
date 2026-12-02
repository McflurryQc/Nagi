using Playnite.SDK;
using Xunit;

namespace Nagi.Core.Tests
{
    public class NagiActivationTests
    {
        [Fact]
        public void ActiveInFullscreenWithNagi()
        {
            Assert.True(NagiActivation.IsActive(ApplicationMode.Fullscreen, NagiActivation.ThemeId));
        }

        [Fact]
        public void InactiveInDesktopMode()
        {
            Assert.False(NagiActivation.IsActive(ApplicationMode.Desktop, NagiActivation.ThemeId));
        }

        [Theory]
        [InlineData("Selene_a98e0027-fa6a-4f5e-a087-bad8d69f2443")]
        [InlineData("Default")]
        [InlineData("")]
        [InlineData(null)]
        public void InactiveWithAnotherTheme(string theme)
        {
            Assert.False(NagiActivation.IsActive(ApplicationMode.Fullscreen, theme));
        }
    }
}
