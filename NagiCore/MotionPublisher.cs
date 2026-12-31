using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Nagi.Core
{
    // Runs the theme's motion for the current Motion setting: lifts a control's NagiFocusLift part when it takes or
    // loses focus, gives Playnite's background crossfade (FadeImage, 500 ms linear) the scene duration and the move
    // curve, and publishes the values as Nagi* resources.
    public sealed class MotionPublisher
    {
        public const string LiftPartName = "NagiFocusLift";
        public const string RingPartName = "NagiFocusRing";
        public const string ShadowPartName = "NagiFocusShadow";
        public const string SheenPartName = "NagiFocusSheen";

        // How long the selection must rest on a cover before its light sweeps: longer than a held direction's repeat.
        private static readonly TimeSpan SheenRest = TimeSpan.FromMilliseconds(150);

        // A cover taking focus this soon after another lost it is the same move; its direction steers the arriving art.
        private static readonly TimeSpan HandoverWindow = TimeSpan.FromMilliseconds(150);

        private static readonly string[] FadeStoryboards = { "Image1FadeIn", "Image1FadeOut", "Image2FadeIn", "Image2FadeOut", "BorderDarkenFadeOut" };

        private readonly ResourceDictionary resources;
        private readonly List<WeakReference<FrameworkElement>> fades = new List<WeakReference<FrameworkElement>>();
        private bool fadeWarned;
        private MotionProfile profile = MotionProfile.For(new NagiSettings());
        private WeakReference<Control> lastLifted;
        private WeakReference<Control> resting;
        private DispatcherTimer sheenTimer;
        private WeakReference<Control> left;
        private readonly Stopwatch sinceLeft = new Stopwatch();
        private readonly Stopwatch sinceStep = new Stopwatch();
        private Vector step;

        public MotionPublisher(ResourceDictionary resources)
        {
            this.resources = resources;
            MoveEase = Frozen(new CubicBezierEase(0.22, 1, 0.36, 1));
            FocusEase = Frozen(new CubicBezierEase(0.34, 1.56, 0.64, 1));
            EventManager.RegisterClassHandler(typeof(UserControl), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(OnUserControlSized));
            EventManager.RegisterClassHandler(typeof(Control), UIElement.GotFocusEvent, new RoutedEventHandler(OnFocusChanged));
            EventManager.RegisterClassHandler(typeof(Control), UIElement.LostFocusEvent, new RoutedEventHandler(OnFocusChanged));
            EventManager.RegisterClassHandler(typeof(Path), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnPathLoaded));
        }

        // The direction of the last move between two covers, as a unit vector on screen, if it happened within the
        // given time; null otherwise.
        internal Vector? RecentStep(TimeSpan within) =>
            sinceStep.IsRunning && sinceStep.Elapsed <= within ? step : (Vector?)null;

        public IEasingFunction MoveEase { get; }

        public IEasingFunction FocusEase { get; }

        private static readonly IEasingFunction SurfaceEase = Frozen(new CubicBezierEase(0.25, 0.65, 0.35, 1));
        internal IEasingFunction ExitEase { get; } = Frozen(new CubicBezierEase(0.4, 0, 0.8, 0.6));

        // Equal weight at both ends, for a dissolve that should not read as a cut.
        internal IEasingFunction EvenEase { get; } = Frozen(new CubicBezierEase(0.45, 0, 0.55, 1));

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

        // Holds at from until the delay, then eases to to; it stops at the end, so the element keeps its own value.
        internal DoubleAnimationUsingKeyFrames Staged(double from, double to, TimeSpan delay, Duration duration)
        {
            var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            if (delay > TimeSpan.Zero) animation.KeyFrames.Add(new LinearDoubleKeyFrame(from, KeyTime.FromTimeSpan(delay)));
            animation.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(delay + duration.TimeSpan), MoveEase));
            return Paced(animation);
        }

        // An element fades up after the delay, travelling x and y back to its place when Slide is on.
        internal void Enter(FrameworkElement element, TimeSpan delay, double x = 0, double y = 0)
        {
            var time = profile.Move;
            Start(element, UIElement.OpacityProperty, Staged(0, element.Opacity, delay, time));
            if (!profile.Slide || x == 0 && y == 0) return;
            var shift = TranslationOf(element);
            if (shift == null) return;
            if (x != 0) Start(shift, TranslateTransform.XProperty, Staged(x, 0, delay, time));
            if (y != 0) Start(shift, TranslateTransform.YProperty, Staged(y, 0, delay, time));
        }

        internal DoubleAnimation Tween(double from, double to, Duration duration, bool leaving = false, IEasingFunction ease = null) =>
            Paced(new DoubleAnimation(from, to, duration)
            {
                EasingFunction = ease ?? (leaving ? ExitEase : MoveEase),
                FillBehavior = FillBehavior.Stop
            });

        internal static AnimationClock Start(IAnimatable target, DependencyProperty property, AnimationTimeline animation)
        {
            var clock = (AnimationClock)animation.CreateClock(true);
            target.ApplyAnimationClock(property, clock);
            // Sample frame zero immediately so a visibility change or a second input can read the starting pose.
            clock.Controller.Begin();
            clock.Controller.SeekAlignedToLastTick(TimeSpan.Zero, TimeSeekOrigin.BeginTime);
            return clock;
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

        // A tab's new content slides in from the side its pill moved toward (direction -1 or 1) while it fades up, in
        // step with the pill; glass inside is told to follow. With Motion Reduced it only fades.
        internal void SlideTab(FrameworkElement body, int direction, Action<TimeSpan> followGlass)
        {
            if (body == null) return;
            Reveal(body, x: direction * TabTravel, opacity: TabStartOpacity, duration: profile.Chip);
            if (direction != 0 && profile.Slide) followGlass?.Invoke(profile.Chip.TimeSpan);
        }

        private const double TabTravel = 40;
        private const double TabStartOpacity = 0.2;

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
            if (lastLifted != null && lastLifted.TryGetTarget(out var control))
            {
                Lift(control);
                Raise(control, control.IsFocused, animate: false);
            }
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
            if (!ReferenceEquals(sender, e.OriginalSource) || !(sender is Control control)) return;
            if (!Lift(control)) return;
            Raise(control, control.IsFocused, animate: true);
            if (!control.IsFocused)
            {
                left = new WeakReference<Control>(control);
                sinceLeft.Restart();
            }
            else if (left != null && left.TryGetTarget(out var previous) && !ReferenceEquals(previous, control) &&
                     sinceLeft.Elapsed <= HandoverWindow && Centre(previous) is Point from && Centre(control) is Point to &&
                     Step(from, to) is Vector moved)
            {
                step = moved;
                sinceStep.Restart();
            }
        }

        private void OnPathLoaded(object sender, RoutedEventArgs e) => SlidingPill.Of(sender as Path, this);

        // A cover grows from its centre and settles back on the same ease-out curve, so the cover leaving and the one
        // arriving read as one exchange.
        private bool Lift(Control control)
        {
            if (!(control.Template?.FindName(LiftPartName, control) is UIElement lift) || !(lift.RenderTransform is ScaleTransform scale)) return false;
            if (control.IsFocused) lastLifted = new WeakReference<Control>(control);
            if (scale.IsFrozen)
            {
                // A template shares and freezes its Freezables; each item gets its own transform to animate.
                scale = scale.Clone();
                lift.RenderTransform = scale;
            }

            var lifted = control.IsFocused && profile.Lift;
            var to = lifted ? (control.TryFindResource("NagiFocusScale") is double value ? value : 1.05) : 1.0;
            var animation = Paced(new DoubleAnimation(to, profile.Move) { EasingFunction = MoveEase });
            animation.Freeze();
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
            return true;
        }

        // The direction of a move from one cover's centre to another's, as a unit vector; null when they coincide.
        internal static Vector? Step(Point from, Point to)
        {
            var moved = to - from;
            if (moved.Length < 1) return null;
            moved.Normalize();
            return moved;
        }

        private static Point? Centre(Control control)
        {
            if (!control.IsVisible || !(PresentationSource.FromVisual(control)?.RootVisual is Visual root)) return null;
            try
            {
                return control.TransformToAncestor(root).Transform(new Point(control.ActualWidth / 2, control.ActualHeight / 2));
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        // The ring fades with the lift; with Depth, a shadow fades in under the cover and its light sweeps once the
        // selection rests. Each part is optional, and nothing here holds up focus.
        private void Raise(Control control, bool focused, bool animate)
        {
            var template = control.Template;
            if (template == null || !(template.FindName(LiftPartName, control) is UIElement)) return;
            var ring = template.FindName(RingPartName, control) as UIElement;
            var shadow = template.FindName(ShadowPartName, control) as UIElement;
            var sheen = template.FindName(SheenPartName, control) as FrameworkElement;
            var time = profile.Move;

            if (sheen != null) StopSweep(sheen);
            if (!animate)
            {
                ring?.BeginAnimation(UIElement.OpacityProperty, null);
                ring?.BeginAnimation(UIElement.VisibilityProperty, null);
                if (shadow == null) return;
                shadow.BeginAnimation(UIElement.OpacityProperty, null);
                if (focused && profile.Depth) Hold(shadow, UIElement.VisibilityProperty, Visibility.Visible);
                else shadow.BeginAnimation(UIElement.VisibilityProperty, null);
                return;
            }

            if (ring != null)
            {
                if (focused)
                {
                    ring.BeginAnimation(UIElement.VisibilityProperty, null);
                    Start(ring, UIElement.OpacityProperty, Tween(0, BaseOpacity(ring), time));
                }
                else
                {
                    Linger(ring, time);
                    Start(ring, UIElement.OpacityProperty, Tween(ring.Opacity, 0, time));
                }
            }

            if (shadow != null)
            {
                if (focused && profile.Depth)
                {
                    Hold(shadow, UIElement.VisibilityProperty, Visibility.Visible);
                    Start(shadow, UIElement.OpacityProperty, Tween(0, BaseOpacity(shadow), time));
                }
                else if (!focused && shadow.Visibility == Visibility.Visible)
                {
                    Linger(shadow, time);
                    Start(shadow, UIElement.OpacityProperty, Tween(shadow.Opacity, 0, time));
                }
                else
                {
                    shadow.BeginAnimation(UIElement.VisibilityProperty, null);
                }
            }

            if (sheen != null && focused && profile.Depth) AwaitRest(control);
        }

        // Keeps a part visible for one fade after its trigger hides it. Both clocks start on the same tick, so the part
        // hides on the frame its opacity returns to rest.
        private void Linger(UIElement element, Duration duration)
        {
            var keep = new ObjectAnimationUsingKeyFrames { Duration = duration, FillBehavior = FillBehavior.Stop };
            keep.KeyFrames.Add(new DiscreteObjectKeyFrame(Visibility.Visible, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            Start(element, UIElement.VisibilityProperty, Paced(keep));
        }

        private static double BaseOpacity(UIElement element) => (double)element.GetAnimationBaseValue(UIElement.OpacityProperty);

        private void AwaitRest(Control control)
        {
            resting = new WeakReference<Control>(control);
            if (sheenTimer == null)
            {
                // Background priority: a busy frame delays the light rather than the next move.
                sheenTimer = new DispatcherTimer(DispatcherPriority.Background, control.Dispatcher) { Interval = SheenRest };
                sheenTimer.Tick += (s, e) =>
                {
                    sheenTimer.Stop();
                    if (resting != null && resting.TryGetTarget(out var rested) && rested.IsFocused && profile.Depth) Sweep(rested);
                };
            }

            sheenTimer.Stop();
            sheenTimer.Start();
        }

        private void Sweep(Control control)
        {
            if (!(control.Template?.FindName(SheenPartName, control) is FrameworkElement sheen) || !(SheenShift(sheen) is TranslateTransform shift)) return;
            var time = profile.Scene;
            Linger(sheen, time);
            Start(shift, TranslateTransform.XProperty, Tween(-1, 1, time));
        }

        private static void StopSweep(FrameworkElement sheen)
        {
            sheen.BeginAnimation(UIElement.VisibilityProperty, null);
            if (SheenBrush(sheen)?.RelativeTransform is TranslateTransform shift && !shift.IsFrozen) shift.BeginAnimation(TranslateTransform.XProperty, null);
        }

        // The band's brush comes from a shared resource; each cover moves its own copy, kept under the resource
        // reference so a palette change still replaces it.
        private static TranslateTransform SheenShift(FrameworkElement sheen)
        {
            var brush = SheenBrush(sheen);
            if (brush == null) return null;
            if (!brush.IsFrozen && brush.RelativeTransform is TranslateTransform own && !own.IsFrozen) return own;
            var copy = brush.Clone();
            var shift = new TranslateTransform();
            copy.RelativeTransform = shift;
            if (sheen is Border border) border.SetCurrentValue(Border.BackgroundProperty, copy);
            else if (sheen is Shape shape) shape.SetCurrentValue(Shape.FillProperty, copy);
            else return null;
            return shift;
        }

        private static Brush SheenBrush(FrameworkElement sheen) =>
            sheen is Border border ? border.Background : sheen is Shape shape ? shape.Fill : null;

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
            UseLibraryCleanup(fade);
            PlayniteArtEffects.Clear(fade);
        }

        // Playnite 10 forces a synchronous layout and full GC when the first background fades out.
        // Clear the same image on completion and let WPF batch layout with the next frame.
        internal static void UseLibraryCleanup(FrameworkElement fade)
        {
            if (!(VisualTreeHelper.GetParent(fade) is FrameworkElement parent) || parent.Name != PlayniteArtEffects.LibraryArtHolder) return;
            var field = fade.GetType().GetField("Image1FadeOut", BindingFlags.Instance | BindingFlags.NonPublic);
            if (!(field?.GetValue(fade) is Storyboard storyboard) || storyboard.IsFrozen ||
                !(fade.FindName("Image1") is Image image)) return;
            var cleanup = Delegate.CreateDelegate(typeof(EventHandler), fade, "Image1FadeOut_Completed", false, false) as EventHandler;
            if (cleanup == null) return;
            storyboard.Completed -= cleanup;
            storyboard.Completed += (s, e) =>
            {
                // A new selection can already be fading this layer back in.
                if (image.Opacity < 0.001) image.Source = null;
            };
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
