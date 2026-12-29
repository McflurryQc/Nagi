using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed class SectionMotion
    {
        private const double Travel = 14;
        private const double SlideOpacity = 0.72;
        private const double ReducedOpacity = 0.62;
        private readonly IEasingFunction slideEase = new CubicBezierEase(0.25, 0.48, 0.41, 1);
        private readonly IEasingFunction fadeEase = new CubicBezierEase(0.2, 0.68, 0.35, 1);
        private readonly MotionPublisher motion;
        private readonly Action<TimeSpan> follow;
        private FrameworkElement[] animated = Array.Empty<FrameworkElement>();
        private FrameworkElement cached;
        private FrameworkElement outgoingArt;
        private FrameworkElement cachedArt;
        private FrameworkElement incomingArt;
        private DispatcherOperation entrance;
        private int artworkVersion;

        public SectionMotion(MotionPublisher motion, Action<TimeSpan> follow)
        {
            this.motion = motion;
            this.follow = follow;
        }

        public TimeSpan Switch(FrameworkElement[] next, int direction, Action publish, bool animate = true,
            FrameworkElement previousArt = null, FrameworkElement nextArt = null, bool cacheEntrance = false)
        {
            var blendArt = animate && next.Length != 0 && !ReferenceEquals(previousArt, nextArt);
            var previousOpacity = previousArt?.Opacity ?? outgoingArt?.Opacity ?? 1;
            var nextOpacity = ReferenceEquals(nextArt, outgoingArt) ? outgoingArt?.Opacity : null;
            // Passing through another wallpaper section should let the original fade finish.
            var continueExit = animate && next.Length != 0 && previousArt == null && nextArt == null && outgoingArt != null;
            var pendingExit = continueExit && entrance != null;
            Stop(continueExit);
            if (blendArt && previousArt?.IsVisible == true)
            {
                outgoingArt = previousArt;
                MotionPublisher.Hold(outgoingArt, UIElement.VisibilityProperty, Visibility.Visible);
                // Performance mode stops the art drift. Reuse that frame while both full backdrops overlap.
                if (nextArt != null && motion.Profile.Slide && !motion.Profile.Zoom &&
                    outgoingArt.CacheMode == null && RenderCapability.Tier >> 16 >= 2)
                {
                    cachedArt = outgoingArt;
                    MotionPublisher.Hold(cachedArt, UIElement.CacheModeProperty, new BitmapCache());
                }
            }
            if (!animate || next.Length == 0)
            {
                publish();
                return TimeSpan.Zero;
            }

            // When both sections have art, reveal the page at the same pace as its backdrop.
            var crossfade = outgoingArt != null && nextArt != null;
            var profile = motion.Profile;
            animated = next;
            var x = profile.Slide ? direction * Travel : 0;
            var opacityFactor = crossfade ? 0 : profile.Slide ? SlideOpacity : ReducedOpacity;
            if (cacheEntrance && x != 0 && next.Length == 1 && next[0].CacheMode == null && RenderCapability.Tier >> 16 >= 2)
            {
                cached = next[0];
                MotionPublisher.Hold(cached, UIElement.CacheModeProperty, new BitmapCache());
            }
            foreach (var part in animated)
            {
                var opacity = (double)part.GetAnimationBaseValue(UIElement.OpacityProperty);
                MotionPublisher.Hold(part, UIElement.OpacityProperty, opacity * opacityFactor);
                if (x != 0 && MotionPublisher.TranslationOf(part) is TranslateTransform shift)
                    MotionPublisher.Hold(shift, TranslateTransform.XProperty, shift.X + x);
            }
            if (!continueExit && outgoingArt != null) MotionPublisher.Hold(outgoingArt, UIElement.OpacityProperty, previousOpacity);
            if (blendArt && nextArt != null)
            {
                incomingArt = nextArt;
                var shownAtOnce = outgoingArt != null && !IsAbove(nextArt, outgoingArt);
                MotionPublisher.Hold(incomingArt, UIElement.OpacityProperty,
                    shownAtOnce ? (double)nextArt.GetAnimationBaseValue(UIElement.OpacityProperty) : nextOpacity ?? 0);
            }

            publish();

            // Start the clocks after the new section has been laid out.
            entrance = next[0].Dispatcher.BeginInvoke(new Action(() =>
            {
                entrance = null;
                if (cached != null)
                {
                    var cacheForEntrance = new ObjectAnimationUsingKeyFrames { Duration = profile.Section, FillBehavior = FillBehavior.Stop };
                    cacheForEntrance.KeyFrames.Add(new DiscreteObjectKeyFrame(cached.CacheMode, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                    MotionPublisher.Start(cached, UIElement.CacheModeProperty, cacheForEntrance);
                }
                foreach (var part in next)
                    StartEntrance(part, x, profile.Section, crossfade ? motion.MoveEase : fadeEase);
                if (blendArt || pendingExit) BlendArtwork(nextArt, previousOpacity, nextOpacity, profile.Section);
                if (x != 0) follow?.Invoke(profile.Section.TimeSpan);
            }), DispatcherPriority.Loaded);
            return profile.Section.TimeSpan;
        }

        private void StartEntrance(FrameworkElement part, double x, Duration duration, IEasingFunction ease)
        {
            var opacity = (double)part.GetAnimationBaseValue(UIElement.OpacityProperty);
            MotionPublisher.Start(part, UIElement.OpacityProperty, motion.Tween(part.Opacity, opacity, duration, ease: ease));
            if (x == 0 || !(part.RenderTransform is TranslateTransform shift) || shift.IsFrozen) return;
            var atRest = (double)shift.GetAnimationBaseValue(TranslateTransform.XProperty);
            MotionPublisher.Start(shift, TranslateTransform.XProperty, motion.Tween(shift.X, atRest, duration, ease: slideEase));
        }

        // Only the upper of two pictures fades. Fading both at once lets the palette ground show through midway.
        private void BlendArtwork(FrameworkElement next, double previousOpacity, double? nextOpacity, Duration duration)
        {
            var version = artworkVersion;
            var nextOnTop = next != null && outgoingArt != null && IsAbove(next, outgoingArt);
            if (next != null && (outgoingArt == null || nextOnTop))
            {
                var target = (double)next.GetAnimationBaseValue(UIElement.OpacityProperty);
                var fadeIn = motion.Tween(nextOpacity ?? 0, target, duration);
                if (nextOnTop)
                {
                    fadeIn.Completed += (s, e) =>
                    {
                        if (version == artworkVersion) ClearOutgoingArtwork();
                    };
                }
                MotionPublisher.Start(next, UIElement.OpacityProperty, fadeIn);
            }
            else next?.BeginAnimation(UIElement.OpacityProperty, null);
            if (outgoingArt == null || nextOnTop) return;
            var fade = motion.Tween(previousOpacity, 0, duration, leaving: next == null);
            fade.FillBehavior = FillBehavior.HoldEnd;
            fade.Completed += (s, e) =>
            {
                if (version != artworkVersion) return;
                ClearOutgoingArtwork();
            };
            MotionPublisher.Start(outgoingArt, UIElement.OpacityProperty, fade);
        }

        private static bool IsAbove(FrameworkElement art, FrameworkElement other) =>
            VisualTreeHelper.GetParent(art) is Panel panel && ReferenceEquals(panel, VisualTreeHelper.GetParent(other))
            && panel.Children.IndexOf(art) > panel.Children.IndexOf(other);

        public void Stop() => Stop(false);

        private void Stop(bool continueExit)
        {
            entrance?.Abort();
            entrance = null;
            cached?.BeginAnimation(UIElement.CacheModeProperty, null);
            cached = null;
            if (!continueExit)
            {
                artworkVersion++;
                ClearOutgoingArtwork();
            }
            incomingArt?.BeginAnimation(UIElement.OpacityProperty, null);
            incomingArt = null;
            foreach (var part in animated)
            {
                part.BeginAnimation(UIElement.OpacityProperty, null);
                if (part.RenderTransform is TranslateTransform shift && !shift.IsFrozen)
                    shift.BeginAnimation(TranslateTransform.XProperty, null);
            }
            animated = Array.Empty<FrameworkElement>();
        }

        private void ClearOutgoingArtwork()
        {
            if (outgoingArt == null) return;
            cachedArt?.BeginAnimation(UIElement.CacheModeProperty, null);
            cachedArt = null;
            outgoingArt.BeginAnimation(UIElement.VisibilityProperty, null);
            outgoingArt.BeginAnimation(UIElement.OpacityProperty, null);
            outgoingArt = null;
        }
    }
}
