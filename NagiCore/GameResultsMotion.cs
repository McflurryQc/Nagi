using System;
using System.Linq;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed class GameResultsMotion
    {
        internal const double SwapOpacity = 0.12;
        private static readonly SineEase FadeEase = new SineEase { EasingMode = EasingMode.EaseInOut };
        private readonly MotionPublisher motion;
        private Action pending;
        private bool switching;

        static GameResultsMotion() => FadeEase.Freeze();

        public GameResultsMotion(MotionPublisher motion) => this.motion = motion;

        public void Switch(Action change, params FrameworkElement[] results)
        {
            pending = change;
            if (switching) return;
            var surfaces = results.Where(result => result != null).ToArray();
            if (!surfaces.Any(result => result.IsVisible))
            {
                pending = null;
                change();
                return;
            }

            switching = true;
            var profile = motion.Profile;
            var opacity = surfaces[0].Opacity;
            var baseOpacity = (double)surfaces[0].GetAnimationBaseValue(UIElement.OpacityProperty);
            var floor = baseOpacity * SwapOpacity;
            var proportion = baseOpacity > floor ? Math.Max(0, (opacity - floor) / (baseOpacity - floor)) : 0;
            var duration = new Duration(TimeSpan.FromTicks((long)(profile.ResultsExit.TimeSpan.Ticks * proportion)));
            if (duration.TimeSpan == TimeSpan.Zero)
            {
                Swap(surfaces);
                return;
            }

            for (var i = 0; i < surfaces.Length; i++)
            {
                var surface = surfaces[i];
                var target = (double)surface.GetAnimationBaseValue(UIElement.OpacityProperty) * SwapOpacity;
                var fade = motion.Tween(surface.Opacity, target, duration, ease: FadeEase);
                fade.FillBehavior = FillBehavior.HoldEnd;
                if (i == 0) fade.Completed += (s, e) => Swap(surfaces);
                MotionPublisher.Start(surface, UIElement.OpacityProperty, fade);
            }
        }

        private void Swap(FrameworkElement[] surfaces)
        {
            foreach (var surface in surfaces)
            {
                var opacity = (double)surface.GetAnimationBaseValue(UIElement.OpacityProperty);
                MotionPublisher.Hold(surface, UIElement.OpacityProperty, opacity * SwapOpacity);
            }
            var change = pending;
            pending = null;
            change();

            // Hold the low point of the fade until the incoming tiles have been laid out.
            surfaces[0].Dispatcher.BeginInvoke(new Action(() =>
            {
                if (pending != null)
                {
                    Swap(surfaces);
                    return;
                }
                switching = false;
                foreach (var surface in surfaces)
                {
                    if (surface.IsVisible)
                    {
                        var opacity = (double)surface.GetAnimationBaseValue(UIElement.OpacityProperty);
                        MotionPublisher.Start(surface, UIElement.OpacityProperty,
                            motion.Tween(opacity * SwapOpacity, opacity, motion.Profile.Results, ease: FadeEase));
                    }
                    else surface.BeginAnimation(UIElement.OpacityProperty, null);
                }
            }), DispatcherPriority.Loaded);
        }
    }
}
