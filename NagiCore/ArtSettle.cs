using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Nagi.Core
{
    // Playnite's FadeImage crossfades between two Images. Each picture it shows starts slightly zoomed in and shifted
    // the way the selection last moved, and eases into place while the crossfade runs; the picture leaving keeps its
    // own motion as it fades. With a zoom part, the art also drifts slowly, turning around at each new picture.
    internal sealed class ArtSettle
    {
        internal const double StartScale = 1.04;
        internal const double Push = 24;
        private const double DriftScale = 1.06;
        private static readonly Duration DriftDuration = new Duration(TimeSpan.FromSeconds(9));

        // A focus move older than this did not bring the picture, so it arrives without a shift.
        private static readonly TimeSpan StepFresh = TimeSpan.FromSeconds(1);

        private static readonly DependencyPropertyDescriptor SourceChanged =
            DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));

        private readonly MotionPublisher motion;
        private readonly FrameworkElement root;
        private readonly FrameworkElement zoom;
        private readonly Dictionary<Image, Settle> images = new Dictionary<Image, Settle>();

        private ArtSettle(MotionPublisher motion, FrameworkElement root, FrameworkElement zoom)
        {
            this.motion = motion;
            this.root = root;
            this.zoom = zoom;
        }

        public static ArtSettle Attach(MotionPublisher motion, FrameworkElement root, FrameworkElement zoom = null)
        {
            if (root == null) return null;
            var settle = new ArtSettle(motion, root, zoom);
            root.Loaded += (s, e) => settle.Watch();
            root.IsVisibleChanged += (s, e) => settle.Watch();
            settle.Watch();
            return settle;
        }

        // Picks up FadeImage's Images under the root; cheap to call again when its template may have been rebuilt.
        public void Watch()
        {
            foreach (var image in VisualTree.Descendants(root).OfType<Image>())
            {
                if (images.ContainsKey(image)) continue;
                images[image] = null;
                SourceChanged.AddValueChanged(image, OnSource);
            }
        }

        // Where a new picture starts: from a picture that just arrived, so fast changes converge instead of zooming again;
        // otherwise zoomed in and shifted along the last move, no further than the zoom's overhang so no edge shows.
        internal static ArtPose StartPose(Size frame, Vector? step, ArtPose? settling)
        {
            if (settling is ArtPose current) return current;
            if (!(step is Vector toward) || toward.Length == 0) return new ArtPose(StartScale, new Vector());
            toward.Normalize();
            var reachX = (StartScale - 1) / 2 * Math.Max(0, frame.Width);
            var reachY = (StartScale - 1) / 2 * Math.Max(0, frame.Height);
            return new ArtPose(StartScale, new Vector(Clamp(toward.X * Push, reachX), Clamp(toward.Y * Push, reachY)));
        }

        // Only a picture that arrived within half a scene carries its pose over. The settle eases out, so a later one is
        // already near rest and would leave the next game with no visible zoom at an ordinary browsing pace.
        internal static bool Continues(TimeSpan? sinceArrival, Duration scene) =>
            sinceArrival is TimeSpan age && age.Ticks < scene.TimeSpan.Ticks / 2;

        private void OnSource(object sender, EventArgs e)
        {
            if (!(sender is Image image) || image.Source == null) return;
            Arrive(image);
            Drift();
        }

        private void Arrive(Image image)
        {
            var settle = Prepare(image);
            if (!motion.Profile.Zoom)
            {
                foreach (var each in images.Values.Where(s => s != null)) each.Stop();
                return;
            }

            var scene = motion.Profile.Scene;
            var settling = images.Values.FirstOrDefault(s => s != null && s != settle && Continues(s.Age, scene))?.Pose;
            var frame = VisualTreeHelper.GetParent(image) as FrameworkElement ?? image;
            var pose = StartPose(new Size(frame.ActualWidth, frame.ActualHeight), motion.RecentStep(StepFresh), settling);
            settle.Play(motion, pose, new Duration(TimeSpan.FromTicks(scene.TimeSpan.Ticks * 2)));
        }

        private Settle Prepare(Image image)
        {
            if (images.TryGetValue(image, out var settle) && settle != null) return settle;
            settle = new Settle();
            var pair = new TransformGroup();
            pair.Children.Add(settle.Scale);
            pair.Children.Add(settle.Shift);
            image.SetCurrentValue(UIElement.RenderTransformOriginProperty, new Point(0.5, 0.5));
            image.SetCurrentValue(UIElement.RenderTransformProperty, pair);
            images[image] = settle;
            return settle;
        }

        // The slow zoom is linear and turns around at each new picture instead of jumping back, as on Home.
        private void Drift()
        {
            if (zoom == null || !(zoom.RenderTransform is ScaleTransform scale)) return;
            if (scale.IsFrozen)
            {
                scale = scale.Clone();
                zoom.RenderTransform = scale;
            }

            if (!motion.Profile.Zoom)
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                scale.ScaleX = scale.ScaleY = 1;
                return;
            }

            var target = scale.ScaleX < (1 + DriftScale) / 2 ? DriftScale : 1.0;
            var animation = motion.Paced(new DoubleAnimation(target, DriftDuration));
            animation.Freeze();
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }

        private static double Clamp(double value, double reach) => Math.Max(-reach, Math.Min(reach, value));

        private sealed class Settle
        {
            private readonly Stopwatch since = new Stopwatch();

            public ScaleTransform Scale { get; } = new ScaleTransform();
            public TranslateTransform Shift { get; } = new TranslateTransform();

            public TimeSpan? Age => since.IsRunning ? since.Elapsed : (TimeSpan?)null;

            public ArtPose Pose => new ArtPose(Scale.ScaleX, new Vector(Shift.X, Shift.Y));

            public void Play(MotionPublisher motion, ArtPose from, Duration duration)
            {
                since.Restart();
                var grow = motion.Tween(from.Scale, 1, duration);
                MotionPublisher.Start(Scale, ScaleTransform.ScaleXProperty, grow);
                MotionPublisher.Start(Scale, ScaleTransform.ScaleYProperty, grow);
                MotionPublisher.Start(Shift, TranslateTransform.XProperty, motion.Tween(from.Offset.X, 0, duration));
                MotionPublisher.Start(Shift, TranslateTransform.YProperty, motion.Tween(from.Offset.Y, 0, duration));
            }

            public void Stop()
            {
                since.Reset();
                Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                Shift.BeginAnimation(TranslateTransform.XProperty, null);
                Shift.BeginAnimation(TranslateTransform.YProperty, null);
            }
        }
    }

    internal struct ArtPose
    {
        public ArtPose(double scale, Vector offset)
        {
            Scale = scale;
            Offset = offset;
        }

        public double Scale { get; }

        public Vector Offset { get; }
    }
}
