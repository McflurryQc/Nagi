using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class MouseFeedbackTests
    {
        [Fact]
        public void ControllerDismissesOpenTipAndIgnoresLayoutMovesUntilRealTravel()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var owner = new Button();
                owner.SetResourceReference(ToolTipService.IsEnabledProperty, MouseFeedback.Key);
                var window = new Window { Content = owner, Width = 120, Height = 60, ShowActivated = false, ShowInTaskbar = false };
                var feedback = new MouseFeedback(owner.Resources, new Point());
                var tip = new ToolTip { Content = "Friend", PlacementTarget = owner };
                try
                {
                    window.Show();
                    tip.IsOpen = true;
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    Assert.True(tip.IsOpen);
                    Assert.NotNull(PresentationSource.FromVisual(tip));
                    feedback.Navigate(new Point(20, 40), true);
                    Assert.False(tip.IsOpen);
                    Assert.False(ToolTipService.GetIsEnabled(owner));
                    Assert.Same(Cursors.None, Mouse.OverrideCursor);
                    Assert.False(feedback.Observe(new Point(20, 40), false));
                    Assert.False(feedback.Observe(new Point(23, 38), false));
                    Assert.False(ToolTipService.GetIsEnabled(owner));
                    Assert.True(feedback.Observe(new Point(24, 40), false));
                    Assert.True(ToolTipService.GetIsEnabled(owner));
                    Assert.Null(Mouse.OverrideCursor);
                }
                finally
                {
                    tip.IsOpen = false;
                    feedback.Restore();
                    window.Close();
                }
            });
        }

        [Fact]
        public void ClickOrWheelRestoresFeedbackAtTheSamePosition()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var resources = new ResourceDictionary();
                var feedback = new MouseFeedback(resources, new Point());
                feedback.Navigate(new Point(), false);
                Assert.Null(Mouse.OverrideCursor);
                Assert.Equal(false, resources[MouseFeedback.Key]);
                feedback.Navigate(new Point(), true);
                Assert.Same(Cursors.None, Mouse.OverrideCursor);
                Assert.True(feedback.Observe(new Point(), true));
                Assert.Null(Mouse.OverrideCursor);
                Assert.False(resources.Contains(MouseFeedback.Key));
                return Task.CompletedTask;
            });
        }
    }
}
