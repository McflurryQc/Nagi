using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal static class GuideView
    {
        public static void RevealRow(ContentControl host, MotionPublisher motion)
        {
            var content = host.Content;
            host.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (host.Content != content || !host.IsVisible) return;
                foreach (var ring in VisualTree.Descendants(host).OfType<Border>()
                    .Where(b => b.IsVisible && (b.Name == "NagiGuideRing" || b.Name == "Ring" && b.DataContext is GuideRow)))
                {
                    if (ring.DataContext is GuideRow row && (row.Id == "resume" || row.Id == "home"))
                    {
                        // Returning from a long layout should reveal the game card above both actions.
                        for (DependencyObject parent = ring; parent != null; parent = System.Windows.Media.VisualTreeHelper.GetParent(parent))
                        {
                            if (!(parent is ScrollViewer viewer)) continue;
                            viewer.ScrollToTop();
                            break;
                        }
                    }
                    else ring.BringIntoView();
                    if (motion != null)
                        MotionPublisher.Start(ring, UIElement.OpacityProperty,
                            motion.Tween(0.35, 1, motion.Profile.Focus, ease: motion.FocusEase));
                }
            }));
        }
    }
}
