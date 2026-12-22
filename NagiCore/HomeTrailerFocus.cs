using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Nagi.Core
{
    // Moves Home's interface aside while a full-screen trailer plays and brings it back on input. Only opacity and
    // translation change (and full-screen art's mask, through TrailerArtMask), so focus stays on the cover or action that keeps the preview playing.
    internal sealed class HomeTrailerFocus
    {
        internal const string LayoutName = "NagiHomeLayout";
        internal const string ArtVeilName = "NagiHomeArtVeil";
        internal const string ArtFadeName = "NagiHomeArtFade";
        private const double TopBarTravel = -24;
        private const double LayoutTravel = 48;
        private const double MouseSlop = 4;

        private readonly TrailerFocus state = new TrailerFocus();
        private readonly Window window;
        private readonly FrameworkElement host;
        private readonly FrameworkElement artHost;
        private readonly MotionPublisher motion;
        private readonly GlassSurfaces glass;
        private readonly DispatcherTimer idle;
        private readonly DispatcherTimer glassOff;
        private readonly TrailerArtMask artMask;
        private bool enabled;
        private bool playing;
        private Point? pointer;

        internal HomeTrailerFocus(Window window, FrameworkElement host, FrameworkElement artHost, MotionPublisher motion,
            GlassSurfaces glass, bool enabled)
        {
            this.window = window;
            this.host = host;
            this.artHost = artHost;
            this.motion = motion;
            this.glass = glass;
            this.enabled = enabled;
            artMask = new TrailerArtMask(motion);
            idle =new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = TrailerFocus.IdleDelay };
            idle.Tick += (s, e) =>
            {
                idle.Stop();
                state.Elapsed();
            };
            glassOff = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher);
            glassOff.Tick += (s, e) =>
            {
                glassOff.Stop();
                if (!state.Hidden) return;
                glass.ShowHomeTrailerGlass(false);
                artMask.Drop();
            };
            state.Changed += () => Apply(immediate: !host.IsVisible);
            window.PreviewMouseMove += OnMouseMove;
        }

        internal void PreviewVisible(bool visible)
        {
            playing = visible;
            glass.ShowHomeTrailerGlass(visible);
            state.Update(enabled, playing);
            Restart();
        }

        internal void UseSettings(bool enabled)
        {
            this.enabled = enabled;
            state.Update(enabled, playing);
            Restart();
        }

        // Every Home input counts as activity; true when the press only brought the interface back.
        internal bool Take(NagiInput input)
        {
            var taken = state.Take(input);
            Restart();
            return taken;
        }

        // Leaving Home or ending the visit puts everything back at once, so Home never returns empty.
        internal void RestoreNow()
        {
            playing = false;
            state.Update(enabled, playing);
            idle.Stop();
            glassOff.Stop();
            foreach (var part in Parts()) Clear(part.Element);
            artMask.Restore();
        }

        // Moving content under a still pointer also raises MouseMove, so only real movement counts.
        private void OnMouseMove(object sender, MouseEventArgs args)
        {
            var at = args.GetPosition(window);
            if (pointer is Point last && Math.Abs(at.X - last.X) < MouseSlop && Math.Abs(at.Y - last.Y) < MouseSlop) return;
            pointer = at;
            if (!host.IsVisible) return;
            state.Activity();
            Restart();
        }

        private void Restart()
        {
            idle.Stop();
            if (state.Waiting) idle.Start();
        }

        private void Apply(bool immediate)
        {
            glassOff.Stop();
            var hidden = state.Hidden;
            if (immediate)
            {
                foreach (var part in Parts()) Clear(part.Element);
                artMask.Restore();
                glass.ShowHomeTrailerGlass(playing && !hidden);
                Restart();
                return;
            }

            var profile = motion.Profile;
            var duration = hidden ? profile.Scene : profile.Focus;
            if (!hidden) glass.ShowHomeTrailerGlass(playing);
            if (hidden) artMask.Lift(VisualTree.Named<FrameworkElement>(artHost, TrailerArtMask.FrameName), duration);
            else artMask.Lower(duration);
            foreach (var part in Parts())
            {
                var element = part.Element;
                var target = hidden ? 0 : (double)element.GetAnimationBaseValue(UIElement.OpacityProperty);
                MotionPublisher.Start(element, UIElement.OpacityProperty, Hold(motion.Tween(element.Opacity, target, duration, hidden), hidden));
                if (part.Travel == 0 || !(MotionPublisher.TranslationOf(element) is TranslateTransform shift)) continue;
                if (!profile.Slide)
                {
                    shift.BeginAnimation(TranslateTransform.YProperty, null);
                    continue;
                }
                MotionPublisher.Start(shift, TranslateTransform.YProperty,
                    Hold(motion.Tween(shift.Y, hidden ? part.Travel : 0, duration, hidden), hidden));
            }
            if (profile.Slide) glass.Follow(duration.TimeSpan);
            if (hidden)
            {
                glassOff.Interval = duration.TimeSpan;
                glassOff.Start();
            }
            Restart();
        }

        // Hiding holds its end; returning stops on the base values it reaches.
        private static DoubleAnimation Hold(DoubleAnimation tween, bool hidden)
        {
            if (hidden) tween.FillBehavior = FillBehavior.HoldEnd;
            return tween;
        }

        private static void Clear(FrameworkElement element)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            if (element.RenderTransform is TranslateTransform shift && !shift.IsFrozen)
                shift.BeginAnimation(TranslateTransform.YProperty, null);
        }

        private Part[] Parts()
        {
            return new[]
            {
                new Part(VisualTree.Named<FrameworkElement>(window, TopBar.ElementName), TopBarTravel),
                new Part(VisualTree.Named<FrameworkElement>(host, LayoutName), LayoutTravel),
                new Part(VisualTree.Named<FrameworkElement>(artHost, ArtVeilName), 0),
                new Part(VisualTree.Named<FrameworkElement>(artHost, ArtFadeName), 0)
            }.Where(part => part.Element != null).ToArray();
        }

        private struct Part
        {
            internal Part(FrameworkElement element, double travel)
            {
                Element = element;
                Travel = travel;
            }

            internal FrameworkElement Element { get; }
            internal double Travel { get; }
        }
    }
}
