using System.Linq;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class StartupIntroTests
    {
        [Fact]
        public void StartUpLogoIsOnAndFollowsControllerBatteryInLook()
        {
            Assert.True(new NagiSettings().StartupLogo);
            var look = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Look").Rows.Select(r => r.Label).ToList();
            Assert.Equal(look.IndexOf("Controller battery") + 1, look.IndexOf("Start-up logo"));
        }

        [Fact]
        public void SwitchedOffTheLogoNeverCoversOrTakesInput()
        {
            var steps = new IntroSteps(false);
            Assert.False(steps.Play());
            Assert.False(steps.Take(InputKind.Press, out var leave));
            Assert.False(leave);
        }

        [Fact]
        public void APressSkipsTheLogoAndIsTakenSoItDoesNothingElse()
        {
            var steps = new IntroSteps(true);
            Assert.True(steps.Play());
            Assert.True(steps.Take(InputKind.Release, out var leave));
            Assert.False(leave);
            Assert.True(steps.Take(InputKind.Press, out leave));
            Assert.True(leave);
            Assert.Equal(IntroPhase.Leaving, steps.Phase);
        }

        [Fact]
        public void WhileFadingAwayPressesReachTheScreenBelow()
        {
            var steps = new IntroSteps(true);
            steps.Play();
            Assert.True(steps.Leave());
            Assert.False(steps.Leave());
            Assert.False(steps.Take(InputKind.Press, out _));
            steps.Done();
            Assert.Equal(IntroPhase.Off, steps.Phase);
        }

        [Fact]
        public void APressWhilePlayniteLoadsSkipsTheLogoBeforeItPlays()
        {
            var steps = new IntroSteps(true);
            Assert.True(steps.Take(InputKind.Press, out var leave));
            Assert.True(leave);
            Assert.False(steps.Play());
        }
    }
}
