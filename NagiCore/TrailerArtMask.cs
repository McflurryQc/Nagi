using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Nagi.Core
{
    // Full-screen art fades into the backdrop through a mask, and a trailer plays under the same mask. While Home's
    // interface steps aside, the mask fades out so a light palette's backdrop no longer washes over the video's edges.
    // The frame borrows a copy of the theme's mask for the fade, drops it once fully opaque (the same picture with one
    // fewer layer), and gives the theme's mask back after returning.
    internal sealed class TrailerArtMask
    {
        internal const string FrameName = "NagiArtFrame";
        internal const string MaskKey = "NagiFullScreenArtMask";

        private readonly MotionPublisher motion;
        private FrameworkElement frame;
        private GradientBrush copy;
        private GradientBrush theme;
        private int generation;

        internal TrailerArtMask(MotionPublisher motion) => this.motion = motion;

        internal void Lift(FrameworkElement artFrame, Duration duration)
        {
            if (artFrame != frame) Restore();
            if (copy == null)
            {
                if (!FullScreen(artFrame) || !(artFrame.TryFindResource(MaskKey) is GradientBrush mask)
                    || artFrame.OpacityMask != mask) return;
                frame = artFrame;
                theme = mask;
                copy = mask.Clone();
            }
            generation++;
            frame.OpacityMask = copy;
            foreach (var stop in copy.GradientStops)
            {
                var opaque = stop.Color;
                opaque.A = byte.MaxValue;
                MotionPublisher.Start(stop, GradientStop.ColorProperty, Fade(stop.Color, opaque, duration, leaving: true));
            }
        }

        // Called when the interface has finished stepping aside.
        internal void Drop()
        {
            if (copy != null && frame.OpacityMask == copy) frame.OpacityMask = null;
        }

        internal void Lower(Duration duration)
        {
            if (copy == null) return;
            // Performance mode or column art may have taken over while the trailer played.
            if (!FullScreen(frame) || frame.TryFindResource(MaskKey) != theme)
            {
                Restore();
                return;
            }
            var lowering = ++generation;
            frame.OpacityMask = copy;
            for (var i = 0; i < copy.GradientStops.Count; i++)
            {
                var stop = copy.GradientStops[i];
                var fade = Fade(stop.Color, theme.GradientStops[i].Color, duration, leaving: false);
                if (i == 0) fade.Completed += (s, e) => { if (generation == lowering) Restore(); };
                MotionPublisher.Start(stop, GradientStop.ColorProperty, fade);
            }
        }

        internal void Restore()
        {
            generation++;
            if (copy != null)
            {
                foreach (var stop in copy.GradientStops) stop.BeginAnimation(GradientStop.ColorProperty, null);
                if (frame.ReadLocalValue(UIElement.OpacityMaskProperty) != DependencyProperty.UnsetValue)
                    frame.ClearValue(UIElement.OpacityMaskProperty);
            }
            frame = null;
            copy = null;
            theme = null;
        }

        private ColorAnimation Fade(Color from, Color to, Duration duration, bool leaving)
        {
            // Leaving holds its end; returning stops on the copy's base colours, which are the theme's.
            return motion.Paced(new ColorAnimation(from, to, duration)
            {
                EasingFunction = leaving ? motion.ExitEase : motion.MoveEase,
                FillBehavior = leaving ? FillBehavior.HoldEnd : FillBehavior.Stop
            });
        }

        private static bool FullScreen(FrameworkElement artFrame) => artFrame?.Tag is bool fullScreen && fullScreen;
    }
}
