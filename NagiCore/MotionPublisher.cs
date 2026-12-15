using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Nagi.Core
{
    // Runs the theme's motion for the current Motion setting: scales a control's NagiFocusLift part when it takes or
    // loses focus, gives Playnite's background crossfade (FadeImage, 500 ms linear) the scene duration and the move
    // curve, and publishes the values as Nagi* resources.
    public sealed class MotionPublisher
    {
        public const string LiftPartName = "NagiFocusLift";

        private static readonly string[] FadeStoryboards = { "Image1FadeIn", "Image1FadeOut", "Image2FadeIn", "Image2FadeOut", "BorderDarkenFadeOut" };

        private readonly ResourceDictionary resources;
        private readonly List<WeakReference<FrameworkElement>> fades = new List<WeakReference<FrameworkElement>>();
        private bool fadeWarned;
        private MotionProfile profile = MotionProfile.For(new NagiSettings());
        private WeakReference<Control> lastLifted;

        public MotionPublisher(ResourceDictionary resources)
        {
            this.resources = resources;
            MoveEase = Frozen(new CubicBezierEase(0.22, 1, 0.36, 1));
            FocusEase = Frozen(new CubicBezierEase(0.34, 1.56, 0.64, 1));
            EventManager.RegisterClassHandler(typeof(UserControl), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(OnUserControlSized));
            EventManager.RegisterClassHandler(typeof(Control), UIElement.GotFocusEvent, new RoutedEventHandler(OnFocusChanged));
            EventManager.RegisterClassHandler(typeof(Control), UIElement.LostFocusEvent, new RoutedEventHandler(OnFocusChanged));
        }

        public IEasingFunction MoveEase { get; }

        public IEasingFunction FocusEase { get; }

        private static readonly IEasingFunction SurfaceEase = Frozen(new CubicBezierEase(0.25, 0.65, 0.35, 1));
        internal IEasingFunction ExitEase { get; } = Frozen(new CubicBezierEase(0.4, 0, 0.8, 0.6));

        public MotionProfile Profile => profile;

        public int FrameRate { get; private set; } = DisplayRate.Fallback;

        public void UseDisplay(Window window)
        {
            var hz = DisplayRate.Of(window);
            FrameRate = DisplayRate.PacingFor(hz);
            foreach (var fade in LiveFades()) Tune(fade);
            NagiLog.Info($"Motion: screen at {hz} Hz, animating at {FrameRate} fps");
        }

        public T Paced<T>(T timeline) where T : Timeline
        {
            Timeline.SetDesiredFrameRate(timeline, FrameRate);
            return timeline;
        }

        internal DoubleAnimation Tween(double from, double to, Duration duration, bool leaving = false, IEasingFunction ease = null) =>
            Paced(new DoubleAnimation(from, to, duration)
            {
                EasingFunction = ease ?? (leaving ? ExitEase : MoveEase),
                FillBehavior = FillBehavior.Stop
            });

        internal static void Start(IAnimatable target, DependencyProperty property, AnimationTimeline animation)
        {
            var clock = (AnimationClock)animation.CreateClock(true);
            target.ApplyAnimationClock(property, clock);
            // Sample frame zero immediately so a visibility change or a second input can read the starting pose.
            clock.Controller.Begin();
            clock.Controller.SeekAlignedToLastTick(TimeSpan.Zero, TimeSeekOrigin.BeginTime);
        }

        internal static void Hold(IAnimatable target, DependencyProperty property, object value)
        {
            var animation = new ObjectAnimationUsingKeyFrames { Duration = TimeSpan.Zero };
            animation.KeyFrames.Add(new DiscreteObjectKeyFrame(value, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            Start(target, property, animation);
        }

        internal void Reveal(FrameworkElement element, double x = 0, double y = 0, double opacity = 0.65,
            Duration? duration = null)
        {
            if (element == null) return;
            var time = duration ?? profile.Focus;
            if (opacity != 1)
            {
                var target = (double)element.GetAnimationBaseValue(UIElement.OpacityProperty);
                Start(element, UIElement.OpacityProperty, Tween(target * opacity, target, time, ease: SurfaceEase));
            }
            if (x == 0 && y == 0) return;
            var shift = TranslationOf(element);
            if (shift == null) return;
            var baseX = (double)shift.GetAnimationBaseValue(TranslateTransform.XProperty);
            var baseY = (double)shift.GetAnimationBaseValue(TranslateTransform.YProperty);
            if (profile.Slide && x != 0) Start(shift, TranslateTransform.XProperty, Tween(baseX + x, baseX, time, ease: SurfaceEase));
            else shift.BeginAnimation(TranslateTransform.XProperty, null);
            if (profile.Slide && y != 0) Start(shift, TranslateTransform.YProperty, Tween(baseY + y, baseY, time, ease: SurfaceEase));
            else shift.BeginAnimation(TranslateTransform.YProperty, null);
        }

        internal void SelectChip(FrameworkElement root, object previous, object current)
        {
            if (root == null || current == null || ReferenceEquals(previous, current)) return;
            foreach (var button in VisualTree.Descendants(root).OfType<Button>())
            {
                var selected = ReferenceEquals(button.DataContext, current);
                if (!selected && !ReferenceEquals(button.DataContext, previous)) continue;
                if (!(button.Template?.FindName("NagiChipTint", button) is FrameworkElement tint) ||
                    !(button.Template.FindName("NagiChipFace", button) is FrameworkElement face) ||
                    !(face.RenderTransform is ScaleTransform scale)) continue;

                if (!selected)
                {
                    tint.BeginAnimation(UIElement.OpacityProperty, null);
                    if (!scale.IsFrozen)
                    {
                        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    }
                    continue;
                }

                Reveal(tint, opacity: 0, duration: profile.Chip);
                if (!profile.Lift) continue;
                if (scale.IsFrozen)
                {
                    scale = scale.Clone();
                    face.RenderTransform = scale;
                }
                var settle = Tween(0.91, 1, profile.Chip, ease: SurfaceEase);
                Start(scale, ScaleTransform.ScaleXProperty, settle);
                Start(scale, ScaleTransform.ScaleYProperty, settle);
            }
        }

        internal static TranslateTransform TranslationOf(FrameworkElement element)
        {
            if (element.RenderTransform is TranslateTransform existing && !existing.IsFrozen) return existing;
            if (element.RenderTransform is TranslateTransform frozen)
            {
                var copy = frozen.Clone();
                element.SetCurrentValue(UIElement.RenderTransformProperty, copy);
                return copy;
            }
            if (element.RenderTransform != null && !element.RenderTransform.Value.IsIdentity) return null;
            var shift = new TranslateTransform();
            element.SetCurrentValue(UIElement.RenderTransformProperty, shift);
            return shift;
        }

        public void Apply(NagiSettings settings)
        {
            profile = MotionProfile.For(settings);
            ResourceWriter.Set(resources, "NagiDurationFocus", profile.Focus);
            ResourceWriter.Set(resources, "NagiDurationMove", profile.Move);
            ResourceWriter.Set(resources, "NagiDurationScene", profile.Scene);
            ResourceWriter.Set(resources, "NagiEaseMove", MoveEase);
            ResourceWriter.Set(resources, "NagiEaseFocus", FocusEase);
            foreach (var fade in LiveFades()) Tune(fade);
            if (lastLifted != null && lastLifted.TryGetTarget(out var control)) Lift(control);
            NagiLog.Info("Motion: " + profile);
        }

        public void AdoptExisting()
        {
            var found = VisualTree.InAllWindows().OfType<FrameworkElement>().Where(IsFadeImage).ToList();
            foreach (var fade in found) Track(fade);
            NagiLog.Info($"Motion: {found.Count} background crossfades on screen at start");
        }

        private static CubicBezierEase Frozen(CubicBezierEase ease)
        {
            ease.Freeze();
            return ease;
        }

        // Focus events bubble, so each ancestor control sees them too; only the control that changed is lifted.
        private void OnFocusChanged(object sender, RoutedEventArgs e)
        {
            if (ReferenceEquals(sender, e.OriginalSource) && sender is Control control) Lift(control);
        }

        private void Lift(Control control)
        {
            if (!(control.Template?.FindName(LiftPartName, control) is UIElement lift) || !(lift.RenderTransform is ScaleTransform scale)) return;
            if (control.IsFocused) lastLifted = new WeakReference<Control>(control);
            if (scale.IsFrozen)
            {
                // A template shares and freezes its Freezables; each item gets its own transform to animate.
                scale = scale.Clone();
                lift.RenderTransform = scale;
            }

            var lifted = control.IsFocused && profile.Lift;
            var to = lifted ? (control.TryFindResource("NagiFocusScale") is double value ? value : 1.05) : 1.0;
            var animation = Paced(new DoubleAnimation(to, profile.Focus) { EasingFunction = lifted ? FocusEase : MoveEase });
            animation.Freeze();
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }

        private static bool IsFadeImage(FrameworkElement element) => element.GetType().FullName == "Playnite.Controls.FadeImage";

        private void OnUserControlSized(object sender, SizeChangedEventArgs e)
        {
            if (sender is FrameworkElement element && IsFadeImage(element)) Track(element);
        }

        private IEnumerable<FrameworkElement> LiveFades()
        {
            fades.RemoveAll(r => !r.TryGetTarget(out _));
            return fades.Select(r => r.TryGetTarget(out var f) ? f : null).Where(f => f != null).ToList();
        }

        private void Track(FrameworkElement fade)
        {
            if (fades.Any(r => r.TryGetTarget(out var f) && ReferenceEquals(f, fade))) return;
            fades.Add(new WeakReference<FrameworkElement>(fade));
            Tune(fade);
        }

        // FadeImage keeps its storyboards in private fields; if a Playnite update renames them, the crossfade simply
        // stays Playnite's own.
        private void Tune(FrameworkElement fade)
        {
            foreach (var name in FadeStoryboards)
            {
                var field = fade.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
                if (!(field?.GetValue(fade) is Storyboard storyboard) || storyboard.IsFrozen)
                {
                    if (!fadeWarned) NagiLog.Info($"Motion: FadeImage.{name} not found or frozen; the background crossfade stays Playnite's");
                    fadeWarned = true;
                    continue;
                }

                Paced(storyboard);
                foreach (var animation in storyboard.Children.OfType<DoubleAnimation>())
                {
                    animation.Duration = profile.Scene;
                    animation.EasingFunction = MoveEase;
                }
            }
        }
    }
}
