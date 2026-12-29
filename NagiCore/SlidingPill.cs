using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Nagi.Core
{
    // An item a sliding pill can sit on: a section in the top bar, a Home shelf tab or a Library filter chip.
    public interface ICurrentItem
    {
        bool IsCurrent { get; }
    }

    // Slides a row's pill to its current item and crossfades the item names: the top bar's filled pill
    // (NagiSectionPill) and the chip rows' accent highlight (NagiChipPill). The pill is a geometry, so a frame redraws
    // one shape and never re-runs layout, except in Compact sections, where the names open and close with the slide.
    internal sealed class SlidingPill
    {
        public const string SectionPillName = "NagiSectionPill";
        public const string ServicePillName = "NagiServicePill";
        public const string SectionLabelName = "NagiSectionLabel";
        public const string SectionLabelOnName = "NagiSectionLabelOn";
        public const string SectionTextName = "NagiSectionText";
        public const string SectionTextOnName = "NagiSectionTextOn";
        public const string ChipPillName = "NagiChipPill";
        public const string ChipLabelName = "NagiChipLabel";
        public const string ChipLabelOnName = "NagiChipLabelOn";

        // The leading edge arrives at three quarters of the slide and the trailing edge leaves after a fifth, so the
        // pill stretches toward the new item and settles.
        private const double LeadEnd = 0.75;
        private const double TrailStart = 0.2;

        private sealed class Kind
        {
            public Kind(string label, string labelOn, Func<MotionProfile, Duration> duration)
            {
                Label = label;
                LabelOn = labelOn;
                Duration = duration;
            }

            public string Label { get; }
            public string LabelOn { get; }
            public Func<MotionProfile, Duration> Duration { get; }
        }

        private static readonly Kind Section = new Kind(SectionLabelName, SectionLabelOnName, profile => profile.Section);
        private static readonly Dictionary<string, Kind> Kinds = new Dictionary<string, Kind>
        {
            [SectionPillName] = Section,
            [ServicePillName] = Section,
            [ChipPillName] = new Kind(ChipLabelName, ChipLabelOnName, profile => profile.Chip)
        };

        private static readonly DependencyProperty ProgressProperty = DependencyProperty.RegisterAttached(
            "Progress", typeof(double), typeof(SlidingPill), new PropertyMetadata(0.0, OnProgress));

        private static readonly DependencyProperty DriverProperty = DependencyProperty.RegisterAttached(
            "Driver", typeof(SlidingPill), typeof(SlidingPill));

        private static readonly DependencyProperty WidthClockProperty = DependencyProperty.RegisterAttached(
            "WidthClock", typeof(AnimationClock), typeof(SlidingPill));

        private readonly MotionPublisher motion;
        private readonly Path pill;
        private readonly Kind kind;
        private readonly Visual space;
        private readonly FrameworkElement host;
        private RectangleGeometry shape;
        private ICurrentItem shown;
        private Rect at = Rect.Empty;
        private double radiusX;
        private double radiusY;
        private Rect from;
        private Rect to;
        // The current button while its Compact name opens: the pill aims at its bounds as they grow each frame.
        private Button growing;
        private AnimationTimeline slide;

        private SlidingPill(MotionPublisher motion, Path pill, Kind kind)
        {
            this.motion = motion;
            this.pill = pill;
            this.kind = kind;
            // The pill sits at the origin of its canvas, which fills the row with the item buttons.
            space = VisualTreeHelper.GetParent(pill) as Visual ?? pill;
            host = VisualTreeHelper.GetParent(space) as FrameworkElement ?? pill;
            pill.SetValue(DriverProperty, this);
            host.SizeChanged += (s, e) =>
            {
                if (growing == null) Place();
            };
            pill.IsVisibleChanged += (s, e) => Place();
            Place();
        }

        // The driver of a named pill, created the first time it is asked for; null for any other path.
        public static SlidingPill Of(Path pill, MotionPublisher motion)
        {
            if (pill == null) return null;
            if (pill.GetValue(DriverProperty) is SlidingPill driver) return driver;
            if (!Kinds.TryGetValue(pill.Name, out var kind) || VisualTreeHelper.GetParent(pill) == null) return null;
            return new SlidingPill(motion, pill, kind);
        }

        public static SlidingPill In(DependencyObject root, string name, MotionPublisher motion) =>
            root == null ? null : Of(VisualTree.Named<Path>(root, name), motion);

        // Called after the current item may have changed; places the pill at once when it cannot slide.
        public void Follow()
        {
            var current = CurrentButton(out var item);
            if (current == null || ReferenceEquals(item, shown)) return;
            var previous = ButtonFor(shown);
            shown = item;
            var target = BoundsOf(current);
            if (previous == null || !pill.IsVisible || !motion.Profile.Slide || at.IsEmpty || target.IsEmpty)
            {
                Place();
                return;
            }

            var moving = pill.HasAnimatedProperties && (double)pill.GetValue(ProgressProperty) < 1;
            from = at;
            to = target;
            var duration = kind.Duration(motion.Profile);
            var animation = motion.Paced(new DoubleAnimation(0, 1, duration) { FillBehavior = FillBehavior.HoldEnd });
            slide = animation;
            Crossfade(previous, current, duration, moving);
            if (Resize(previous, current, duration, moving)) Grow(current, animation);
            else StopGrowing();
            pill.BeginAnimation(ProgressProperty, animation);
        }

        private void Grow(Button current, AnimationTimeline animation)
        {
            if (growing == null) host.LayoutUpdated += Track;
            growing = current;
            animation.Completed += (s, e) =>
            {
                if (!ReferenceEquals(slide, animation)) return;
                StopGrowing();
                Place();
            };
        }

        private void StopGrowing()
        {
            if (growing != null) host.LayoutUpdated -= Track;
            growing = null;
        }

        // The names' MaxWidth changes the layout every frame of a Compact slide; the pill redraws after each pass so it
        // lands on the grown button rather than where it was a frame ago.
        private void Track(object sender, EventArgs e)
        {
            if (growing != null && pill.HasAnimatedProperties) Draw((double)pill.GetValue(ProgressProperty));
        }

        // In Compact the leaving name closes and the arriving one opens. Each starts from what is on screen, so a second
        // press mid-slide turns them around; the template's trigger holds the rest once the tweens stop.
        private bool Resize(Button previous, Button current, Duration duration, bool moving)
        {
            if (!(current.DataContext is SectionTab tab) || tab.Labels != SectionLabels.Compact) return false;
            foreach (var name in Names(previous)) Resize(name, opening: false, duration, moving);
            foreach (var name in Names(current)) Resize(name, opening: true, duration, moving);
            return true;
        }

        // A TextBlock held to MaxWidth 0 still reports its full text as ActualWidth (WPF clips it instead), and the
        // template has already switched the rest values, so a name starts from its running tween or else from the
        // other state's rest.
        private void Resize(TextBlock name, bool opening, Duration duration, bool moving)
        {
            var full = NameWidth(name);
            var running = moving && name.GetValue(WidthClockProperty) is AnimationClock clock && clock.CurrentState == ClockState.Active;
            var fromWidth = running ? Math.Min(name.MaxWidth, full) : opening ? 0 : full;
            var fromOpacity = running ? name.Opacity : opening ? 0 : 1;
            name.SetValue(WidthClockProperty,
                MotionPublisher.Start(name, FrameworkElement.MaxWidthProperty, motion.Tween(fromWidth, opening ? full : 0, duration)));
            MotionPublisher.Start(name, UIElement.OpacityProperty, motion.Tween(fromOpacity, opening ? 1 : 0, duration));
        }

        private IEnumerable<TextBlock> Names(Button button) =>
            new[] { Label(button, SectionTextName), Label(button, SectionTextOnName) }.OfType<TextBlock>();

        // A name's full width with its padding, whatever MaxWidth holds it to now.
        private static double NameWidth(TextBlock name)
        {
            if (string.IsNullOrEmpty(name.Text)) return 0;
            var text = new FormattedText(name.Text, CultureInfo.CurrentUICulture, name.FlowDirection,
                new Typeface(name.FontFamily, name.FontStyle, name.FontWeight, name.FontStretch), name.FontSize, Brushes.Black,
                VisualTreeHelper.GetDpi(name).PixelsPerDip);
            return Math.Ceiling(text.WidthIncludingTrailingWhitespace + name.Padding.Left + name.Padding.Right);
        }

        // The rect between two item bounds at progress p (0 to 1): each edge eases on its own, the edge in the direction
        // of travel first.
        internal static Rect Between(Rect from, Rect to, double p, IEasingFunction ease)
        {
            if (from.IsEmpty) return to;
            var lead = ease.Ease(Clamp(p / LeadEnd));
            var trail = ease.Ease(Clamp((p - TrailStart) / (1 - TrailStart)));
            var rightward = to.Left + to.Width / 2 >= from.Left + from.Width / 2;
            var left = Lerp(from.Left, to.Left, rightward ? trail : lead);
            var right = Lerp(from.Right, to.Right, rightward ? lead : trail);
            var top = Lerp(from.Top, to.Top, lead);
            var bottom = Lerp(from.Bottom, to.Bottom, lead);
            return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }

        private static void OnProgress(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d.GetValue(DriverProperty) is SlidingPill driver) driver.Draw((double)e.NewValue);
        }

        private void Draw(double p)
        {
            if (growing != null)
            {
                var live = BoundsOf(growing);
                if (!live.IsEmpty) to = live;
            }

            Cover(Between(from, to, p, motion.MoveEase));
        }

        // Puts the pill on the current item at once, without a slide.
        public void Place()
        {
            StopGrowing();
            slide = null;
            pill.BeginAnimation(ProgressProperty, null);
            var current = CurrentButton(out var item);
            if (current == null || !pill.IsVisible) return;
            var bounds = BoundsOf(current);
            if (bounds.IsEmpty) return;
            shown = item;
            Cover(bounds);
            foreach (var button in Buttons())
            {
                Label(button, kind.Label)?.BeginAnimation(UIElement.OpacityProperty, null);
                Label(button, kind.LabelOn)?.BeginAnimation(UIElement.OpacityProperty, null);
                foreach (var name in Names(button))
                {
                    name.BeginAnimation(FrameworkElement.MaxWidthProperty, null);
                    name.ClearValue(WidthClockProperty);
                    name.BeginAnimation(UIElement.OpacityProperty, null);
                }
            }
        }

        // Draws the pill over an item's bounds. An outline is drawn inside them, its stroke over the item's own edge and its
        // corners rounded to match, so it traces the item's shape instead of ringing it.
        private void Cover(Rect bounds)
        {
            at = bounds;
            var geometry = Shape();
            var inset = pill.Stroke == null ? 0 : pill.StrokeThickness / 2;
            geometry.RadiusX = Math.Max(0, radiusX - inset);
            geometry.RadiusY = Math.Max(0, radiusY - inset);
            geometry.Rect = inset <= 0 || bounds.IsEmpty || bounds.Width < 2 * inset || bounds.Height < 2 * inset
                ? bounds
                : new Rect(bounds.X + inset, bounds.Y + inset, bounds.Width - 2 * inset, bounds.Height - 2 * inset);
        }

        private RectangleGeometry Shape()
        {
            if (shape != null && ReferenceEquals(pill.Data, shape)) return shape;
            shape = pill.Data as RectangleGeometry ?? new RectangleGeometry();
            radiusX = shape.RadiusX;
            radiusY = shape.RadiusY;
            // XAML freezes the geometry it parses; the pill needs its own to change.
            if (shape.IsFrozen) shape = shape.Clone();
            if (!ReferenceEquals(pill.Data, shape)) pill.Data = shape;
            return shape;
        }

        private Rect BoundsOf(Button button)
        {
            if (button.ActualWidth <= 0 || button.ActualHeight <= 0 || !button.IsDescendantOf(host)) return Rect.Empty;
            return button.TransformToVisual(space).TransformBounds(new Rect(button.RenderSize));
        }

        private Button[] Buttons() =>
            VisualTree.Descendants(host).OfType<Button>().Where(b => b.DataContext is ICurrentItem).ToArray();

        private Button ButtonFor(ICurrentItem item) => item == null ? null : Buttons().FirstOrDefault(b => ReferenceEquals(b.DataContext, item));

        private Button CurrentButton(out ICurrentItem item)
        {
            var button = Buttons().FirstOrDefault(b => ((ICurrentItem)b.DataContext).IsCurrent);
            item = button?.DataContext as ICurrentItem;
            return button;
        }

        private static UIElement Label(Button button, string name) => button.Template?.FindName(name, button) as UIElement;

        // The template's IsCurrent trigger has already set each label's resting opacity; the fill-stop tweens run toward
        // it from what is on screen during a slide, or else from the other state's rest.
        private void Crossfade(Button previous, Button current, Duration duration, bool moving)
        {
            var oldMuted = Label(previous, kind.Label);
            var oldFilled = Label(previous, kind.LabelOn);
            var newMuted = Label(current, kind.Label);
            var newFilled = Label(current, kind.LabelOn);
            if (oldMuted == null || oldFilled == null || newMuted == null || newFilled == null) return;

            Fade(oldMuted, Rest(newMuted), duration, moving);
            Fade(oldFilled, Rest(newFilled), duration, moving);
            Fade(newMuted, Rest(oldMuted), duration, moving);
            Fade(newFilled, Rest(oldFilled), duration, moving);
        }

        private void Fade(UIElement label, double restFrom, Duration duration, bool moving)
        {
            var start = moving ? label.Opacity : restFrom;
            MotionPublisher.Start(label, UIElement.OpacityProperty, motion.Tween(start, Rest(label), duration));
        }

        private static double Rest(UIElement label) => (double)label.GetAnimationBaseValue(UIElement.OpacityProperty);

        private static double Clamp(double value) => Math.Max(0, Math.Min(1, value));

        private static double Lerp(double a, double b, double t) => a * (1 - t) + b * t;
    }
}
