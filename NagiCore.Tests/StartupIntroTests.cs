using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class StartupIntroTests
    {
        [Fact]
        public void StartUpLogoIsOnAndOpensStartupAndIdleInLook()
        {
            Assert.True(new NagiSettings().StartupLogo);
            var group = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Look");
            var startup = group.Sections.Single(s => s.Name == "Startup and idle").Rows;
            Assert.Equal(new[] { "Where to start", "Startup logo" }, startup.Take(2).Select(r => r.Label));
            var look = group.Rows.Select(r => r.Label).ToList();
            Assert.DoesNotContain("Clock", look);
            Assert.DoesNotContain("Controller battery", look);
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

        [Fact]
        public void TheVisibleSplashStillAnimatesItsLogoAndWordmark()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                var wordmark = new Grid { Name = "NagiIntroWordmark" };
                var lockup = new StackPanel { Name = StartupIntro.LockupName, Opacity = 0 };
                lockup.Children.Add(wordmark);
                var host = new Grid { Name = StartupIntro.HostName };
                host.Children.Add(lockup);
                var window = new Window
                {
                    Content = host, IsEnabled = false, ShowActivated = false, ShowInTaskbar = false, Opacity = 0
                };
                try
                {
                    window.Show();
                    var motion = new MotionPublisher(new ResourceDictionary());
                    var intro = new StartupIntro(new LiveState(), motion, true);
                    var soundStarted = false;
                    intro.Play(window, () =>
                    {
                        Assert.True(lockup.HasAnimatedProperties);
                        soundStarted = true;
                    });

                    Assert.True(soundStarted);
                    Assert.IsType<ScaleTransform>(lockup.RenderTransform);
                    var reveal = Assert.IsType<LinearGradientBrush>(wordmark.OpacityMask);
                    Assert.True(Assert.IsType<TranslateTransform>(reveal.RelativeTransform).HasAnimatedProperties);
                }
                catch (Exception error) { failure = error; }
                finally
                {
                    window.Close();
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(failure);
        }
    }
}
