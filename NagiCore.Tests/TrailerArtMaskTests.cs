using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class TrailerArtMaskTests
    {
        private static readonly Duration Quick = new Duration(TimeSpan.FromMilliseconds(80));

        [Fact]
        public void FadesTheMaskAwayAndGivesTheThemesMaskBack()
        {
            Run(async (frame, theme, mask) =>
            {
                mask.Lift(frame, Quick);
                var copy = Assert.IsAssignableFrom<GradientBrush>(frame.OpacityMask);
                Assert.NotSame(theme, copy);
                await Task.Delay(Quick.TimeSpan + TimeSpan.FromMilliseconds(60));
                Assert.All(copy.GradientStops, stop => Assert.Equal(byte.MaxValue, stop.Color.A));

                mask.Drop();
                Assert.Null(frame.OpacityMask);

                mask.Lower(Quick);
                Assert.Same(copy, frame.OpacityMask);
                await WaitUntil(() => frame.OpacityMask == theme);
                Assert.Equal(DependencyProperty.UnsetValue, frame.ReadLocalValue(UIElement.OpacityMaskProperty));
            });
        }

        [Fact]
        public void ReturningMidFadeSettlesOnTheThemesMask()
        {
            Run(async (frame, theme, mask) =>
            {
                mask.Lift(frame, Quick);
                mask.Drop();
                mask.Lift(frame, Quick);
                mask.Lower(Quick);
                await WaitUntil(() => frame.OpacityMask == theme);
                Assert.Equal(theme.GradientStops.Select(s => s.Color), ((GradientBrush)frame.OpacityMask).GradientStops.Select(s => s.Color));
            });
        }

        [Fact]
        public void LeavingHomeRestoresAtOnce()
        {
            Run((frame, theme, mask) =>
            {
                mask.Lift(frame, Quick);
                mask.Drop();
                mask.Restore();
                Assert.Same(theme, frame.OpacityMask);
                mask.Lower(Quick);
                Assert.Same(theme, frame.OpacityMask);
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void LeavesColumnArtAlone()
        {
            Run((frame, theme, mask) =>
            {
                mask.Lift(frame, Quick);
                mask.Drop();
                Assert.Same(theme, frame.OpacityMask);
                return Task.CompletedTask;
            }, fullScreen: false);
        }

        private static void Run(Func<Grid, GradientBrush, TrailerArtMask, Task> test, bool fullScreen = true)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var theme = new RadialGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(0xFF, 0, 0, 0), 0.25),
                    new GradientStop(Color.FromArgb(0x66, 0, 0, 0), 0.76),
                    new GradientStop(Color.FromArgb(0x33, 0, 0, 0), 1)
                });
                theme.Freeze();
                var style = new Style(typeof(Grid));
                style.Setters.Add(new Setter(UIElement.OpacityMaskProperty, new DynamicResourceExtension(TrailerArtMask.MaskKey)));
                var frame = new Grid { Name = TrailerArtMask.FrameName, Style = style, Tag = fullScreen };
                var window = new Window
                {
                    Content = frame, Width = 320, Height = 240, ShowActivated = false, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                window.Resources[TrailerArtMask.MaskKey] = theme;
                var motion = new MotionPublisher(window.Resources);
                motion.Apply(new NagiSettings());
                try
                {
                    window.Show();
                    Assert.Same(theme, frame.OpacityMask);
                    await test(frame, theme, new TrailerArtMask(motion));
                }
                finally { window.Close(); }
            });
        }

        private static async Task WaitUntil(Func<bool> ready)
        {
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (!ready() && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.True(ready());
        }
    }
}
