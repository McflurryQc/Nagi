using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed class GameResultsMotion
    {
        internal const double StartOpacity = 0.58;
        private const double Travel = 12;
        private const string PlaceholderOpacity = "NagiCoverPlaceholderOpacity";
        private readonly MotionPublisher motion;
        private readonly DispatcherTimer grace;
        private FrameworkElement covers;
        private Action pending;

        public GameResultsMotion(MotionPublisher motion)
        {
            this.motion = motion;
            grace = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            grace.Tick += (s, e) =>
            {
                grace.Stop();
                covers.Resources.Remove(PlaceholderOpacity);
                covers = null;
            };
        }

        public void Switch(int direction, Action change, params FrameworkElement[] results)
        {
            var visible = results.FirstOrDefault(result => result?.IsVisible == true);
            if (visible == null)
            {
                pending = null;
                change();
                return;
            }

            // Combine inputs waiting for the same render without waiting for an outgoing animation.
            if (pending == null)
                visible.Dispatcher.BeginInvoke(new Action(ApplyLatest), DispatcherPriority.Render);
            pending = () => Swap(visible, results, direction, change);
        }

        private void ApplyLatest()
        {
            var apply = pending;
            pending = null;
            apply?.Invoke();
        }

        private void Swap(FrameworkElement visible, FrameworkElement[] results, int direction, Action change)
        {
            if (direction == 0 || !visible.IsVisible)
            {
                change();
                return;
            }

            // A burst of taps gets one entrance. Only the cover titles wait for the last tap.
            var continuing = grace.IsEnabled;
            grace.Stop();
            if (covers != visible)
            {
                covers?.Resources.Remove(PlaceholderOpacity);
                covers = visible;
                covers.Resources[PlaceholderOpacity] = 0d;
            }
            grace.Start();
            change();
            if (continuing) return;

            var x = motion.Profile.Slide ? Travel * direction : 0;
            foreach (var part in results)
            {
                if (part == null) continue;
                var opacity = (double)part.GetAnimationBaseValue(UIElement.OpacityProperty);
                MotionPublisher.Hold(part, UIElement.OpacityProperty, opacity * StartOpacity);
                if (x != 0 && MotionPublisher.TranslationOf(part) is TranslateTransform shift)
                {
                    var start = (double)shift.GetAnimationBaseValue(TranslateTransform.XProperty) + x;
                    MotionPublisher.Hold(shift, TranslateTransform.XProperty, start);
                }
            }

            // Let the new containers lay out and pick up cached artwork before starting the clocks.
            visible.Dispatcher.BeginInvoke(new Action(() =>
            {
                foreach (var part in results)
                    motion.Reveal(part, x: x, opacity: StartOpacity, duration: motion.Profile.Results);
            }), DispatcherPriority.Loaded);
        }
    }
}
