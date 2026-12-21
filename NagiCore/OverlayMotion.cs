using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Nagi.Core
{
    // The host stays visible through its exit, while its caller releases input and restores focus immediately.
    internal sealed class OverlayMotion
    {
        private readonly MotionPublisher motion;
        private readonly FrameworkElement host;
        private readonly Action collapse;
        private readonly IEasingFunction scrimEase = new SineEase { EasingMode = EasingMode.EaseInOut };
        private FrameworkElement fadeSurface;
        private FrameworkElement scrim;
        private bool closing;
        private int version;
        private TranslateTransform shift;
        private Vector travel;

        public OverlayMotion(MotionPublisher motion, FrameworkElement host, Action collapse)
        {
            this.motion = motion;
            this.host = host;
            this.collapse = collapse;
            fadeSurface = host;
        }

        public void Show(FrameworkElement panel = null, double x = 0, double y = 0, bool instant = false,
            FrameworkElement shade = null, Duration? duration = null, double shadeOpacity = 0, Action shown = null)
        {
            var entrance = ++version;
            var resume = closing;
            if (resume) host.BeginAnimation(UIElement.IsHitTestVisibleProperty, null);
            closing = false;
            var profile = motion.Profile;
            var nextShift = panel == null ? null : MotionPublisher.TranslationOf(panel);
            if (nextShift != shift) ResetShift();
            shift = nextShift;
            travel = profile.Slide ? new Vector(x, y) : new Vector();
            if (panel == null) shade = null;
            var nextSurface = panel != null && shade != null ? panel : host;
            if (fadeSurface != nextSurface || scrim != shade) ClearFades();
            fadeSurface = nextSurface;
            scrim = shade;
            if (instant)
            {
                ClearFades();
                ResetShift();
                shown?.Invoke();
                return;
            }

            var time = duration ?? profile.Move;
            var opacity = (double)fadeSurface.GetAnimationBaseValue(UIElement.OpacityProperty);
            var start = resume ? fadeSurface.Opacity : scrim != null && profile.Slide ? opacity * 0.52 : 0;
            var fade = motion.Tween(start, opacity, time);
            if (shown != null) fade.Completed += (s, e) => { if (entrance == version) shown(); };
            MotionPublisher.Start(fadeSurface, UIElement.OpacityProperty, fade);
            if (scrim != null)
            {
                var target = (double)scrim.GetAnimationBaseValue(UIElement.OpacityProperty);
                MotionPublisher.Start(scrim, UIElement.OpacityProperty,
                    motion.Tween(resume ? scrim.Opacity : target * shadeOpacity, target, time, ease: scrimEase));
            }
            if (shift != null) Move(resume ? new Vector(shift.X, shift.Y) : travel, new Vector(), time);
        }

        public void Hide(Duration? duration = null, bool keepShade = false)
        {
            var exit = ++version;
            closing = true;
            MotionPublisher.Hold(host, UIElement.IsHitTestVisibleProperty, false);
            var time = duration ?? motion.Profile.Focus;
            var fade = motion.Tween(fadeSurface.Opacity, 0, time, leaving: true, ease: scrim == null ? null : scrimEase);
            fade.FillBehavior = FillBehavior.HoldEnd;
            fade.Completed += (s, e) =>
            {
                if (exit != version) return;
                closing = false;
                collapse();
                ClearFades();
                host.BeginAnimation(UIElement.IsHitTestVisibleProperty, null);
                ResetShift();
            };
            if (scrim != null && !keepShade)
            {
                var shade = motion.Tween(scrim.Opacity, 0, time, ease: scrimEase);
                shade.FillBehavior = FillBehavior.HoldEnd;
                MotionPublisher.Start(scrim, UIElement.OpacityProperty, shade);
            }
            MotionPublisher.Start(fadeSurface, UIElement.OpacityProperty, fade);
            if (shift != null) Move(new Vector(shift.X, shift.Y), motion.Profile.Slide ? travel : new Vector(), time, leaving: true);
        }

        private void Move(Vector from, Vector to, Duration duration, bool leaving = false)
        {
            var x = motion.Tween(from.X, to.X, duration, leaving);
            var y = motion.Tween(from.Y, to.Y, duration, leaving);
            if (leaving) x.FillBehavior = y.FillBehavior = FillBehavior.HoldEnd;
            MotionPublisher.Start(shift, TranslateTransform.XProperty, x);
            MotionPublisher.Start(shift, TranslateTransform.YProperty, y);
        }

        private void ResetShift()
        {
            shift?.BeginAnimation(TranslateTransform.XProperty, null);
            shift?.BeginAnimation(TranslateTransform.YProperty, null);
        }

        private void ClearFades()
        {
            fadeSurface.BeginAnimation(UIElement.OpacityProperty, null);
            scrim?.BeginAnimation(UIElement.OpacityProperty, null);
        }
    }
}
