using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Nagi.Core
{
    // Glass without live blur: the art behind the theme is rendered small once per change, blurred off the UI thread,
    // and every glass border paints its own slice of that copy under the glass tint.
    public sealed class GlassSurfaces
    {
        public const string GlassTag = "NagiGlass";

        private const string BackdropName = "NagiBackdrop";
        private const int Downscale = 8;
        private const int BlurRadius = 5;

        private readonly Dispatcher dispatcher;
        private readonly List<WeakReference<Border>> surfaces = new List<WeakReference<Border>>();
        private readonly Dictionary<Border, Point> paintedAt = new Dictionary<Border, Point>();
        private readonly DispatcherTimer settle;
        private FrameworkElement backdrop;
        private BitmapSource blurred;
        private Size blurredSize;
        private int captureVersion;
        private int capturesLeft;
        private bool enabled = true;
        private GlassTone tone = GlassTone.None;

        public GlassSurfaces(Dispatcher dispatcher)
        {
            this.dispatcher = dispatcher;
            // The art keeps changing for a moment after a new background is set (decoding, then the crossfade), so it is
            // captured once it settles and again a little later.
            settle = new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Background, (s, e) => CaptureTick(), dispatcher);
            settle.Stop();
            // Loaded only reaches elements that have their own handlers, but every border raises SizeChanged on its first layout.
            EventManager.RegisterClassHandler(typeof(Border), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(OnBorderSized));
        }

        public bool Enabled
        {
            get => enabled;
            set
            {
                if (enabled == value) return;
                enabled = value;
                if (enabled) ScheduleCapture();
                PaintAll();
            }
        }

        public GlassTone Tone
        {
            get => tone;
            set
            {
                if (tone.Equals(value)) return;
                tone = value;
                ScheduleCapture();
            }
        }

        public void Refresh() => PaintAll();

        // Borders laid out before Nagi Core started raised their first SizeChanged too early to be seen.
        public void AdoptExisting()
        {
            var found = 0;
            foreach (Window window in Application.Current.Windows)
            {
                foreach (var border in Descendants(window).OfType<Border>().Where(IsGlass))
                {
                    Track(border);
                    found++;
                }
            }

            NagiLog.Info($"Glass: {found} surfaces on screen at start");
        }

        private IEnumerable<Border> LiveSurfaces()
        {
            surfaces.RemoveAll(r => !r.TryGetTarget(out _));
            return surfaces.Select(r => r.TryGetTarget(out var b) ? b : null).Where(b => b != null && b.IsLoaded).ToList();
        }

        private static bool IsGlass(Border border) => border.Tag is string tag && tag == GlassTag;

        private void OnBorderSized(object sender, SizeChangedEventArgs e)
        {
            var border = (Border)sender;
            if (IsGlass(border)) Track(border);
        }

        private void Track(Border border)
        {
            if (!surfaces.Any(r => r.TryGetTarget(out var b) && ReferenceEquals(b, border)))
            {
                surfaces.Add(new WeakReference<Border>(border));
                border.Loaded += (s, a) => { AttachBackdrop(border); Paint(border); };
                border.Unloaded += (s, a) => paintedAt.Remove(border);
                AttachBackdrop(border);
            }

            Paint(border);
        }

        // LayoutUpdated fires after any layout pass in the window and has no sender, so one handler (on the backdrop)
        // checks every surface for a move; there are only a handful.
        private void OnLayoutUpdated(object sender, EventArgs e)
        {
            foreach (var border in LiveSurfaces())
            {
                if (paintedAt.TryGetValue(border, out var at) && OffsetOf(border) is Point now && now != at) Paint(border);
            }
        }

        private void AttachBackdrop(Border border)
        {
            var found = FindBackdrop(border);
            if (found == null || ReferenceEquals(found, backdrop)) return;

            if (backdrop != null)
            {
                backdrop.SizeChanged -= OnBackdropChanged;
                backdrop.LayoutUpdated -= OnLayoutUpdated;
            }

            backdrop = found;
            backdrop.SizeChanged += OnBackdropChanged;
            backdrop.LayoutUpdated += OnLayoutUpdated;
            var source = DependencyPropertyDescriptor.FromName("Source", backdrop.GetType(), backdrop.GetType());
            source?.AddValueChanged(backdrop, (s, e) => ScheduleCapture());
            NagiLog.Info($"Glass backdrop: {backdrop.Name} ({backdrop.GetType().Name})");
            ScheduleCapture();
        }

        private void OnBackdropChanged(object sender, SizeChangedEventArgs e) => ScheduleCapture();

        private void ScheduleCapture()
        {
            if (!enabled) return;
            capturesLeft = 2;
            settle.Stop();
            settle.Start();
        }

        private void CaptureTick()
        {
            Capture();
            capturesLeft--;
            if (capturesLeft <= 0)
            {
                settle.Stop();
                settle.Interval = TimeSpan.FromMilliseconds(700);
            }
            else
            {
                settle.Interval = TimeSpan.FromMilliseconds(1800);
            }
        }

        private void Capture()
        {
            if (!enabled || backdrop == null || backdrop.ActualWidth < 1 || backdrop.ActualHeight < 1) return;

            var size = new Size(backdrop.ActualWidth, backdrop.ActualHeight);
            var width = Math.Max(1, (int)(size.Width / Downscale));
            var height = Math.Max(1, (int)(size.Height / Downscale));
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                var brush = new VisualBrush(backdrop) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(size) };
                context.DrawRectangle(brush, null, new Rect(0, 0, width, height));
            }

            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixels = new byte[width * height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);

            var version = ++captureVersion;
            var toneNow = tone;
            Task.Run(() =>
            {
                BoxBlur.Apply(pixels, width, height, BlurRadius);
                toneNow.Apply(pixels);
                var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
                result.Freeze();
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (version != captureVersion) return;
                    blurred = result;
                    blurredSize = size;
                    PaintAll();
                }));
            }).ContinueWith(t => NagiLog.Error("Glass blur failed", t.Exception), TaskContinuationOptions.OnlyOnFaulted);
        }

        private void PaintAll()
        {
            foreach (var border in LiveSurfaces()) Paint(border);
        }

        private void Paint(Border border)
        {
            var offset = OffsetOf(border);
            if (!enabled || blurred == null || offset == null || border.ActualWidth < 1 || border.ActualHeight < 1
                || !ReferenceEquals(FindBackdrop(border), backdrop))
            {
                border.ClearValue(Border.BackgroundProperty);
                paintedAt.Remove(border);
                return;
            }

            var bounds = new Rect(0, 0, border.ActualWidth, border.ActualHeight);
            var tint = Application.Current?.TryFindResource(Palette.ResourceKey("Glass")) is Color glass ? glass : Colors.Transparent;
            var layers = new DrawingGroup { ClipGeometry = new RectangleGeometry(bounds) };
            layers.Children.Add(new ImageDrawing(blurred, new Rect(-offset.Value.X, -offset.Value.Y, blurredSize.Width, blurredSize.Height)));
            layers.Children.Add(new GeometryDrawing(new SolidColorBrush(tint), null, new RectangleGeometry(bounds)));

            var background = new DrawingBrush(layers)
            {
                Stretch = Stretch.Fill,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = bounds,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = bounds
            };
            background.Freeze();
            border.Background = background;
            paintedAt[border] = offset.Value;
        }

        private Point? OffsetOf(Border border)
        {
            if (backdrop == null || !border.IsLoaded || !backdrop.IsLoaded) return null;
            try
            {
                return border.TransformToVisual(backdrop).Transform(new Point(0, 0));
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        // The art behind a surface is the nearest element named NagiBackdrop, or Playnite's FadeImage (which renames
        // itself, so a theme's PART_ImageBackground name is lost), found among the siblings of the surface's ancestors.
        private static FrameworkElement FindBackdrop(DependencyObject surface)
        {
            var child = surface;
            for (var parent = VisualTreeHelper.GetParent(surface); parent != null; child = parent, parent = VisualTreeHelper.GetParent(parent))
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                {
                    if (VisualTreeHelper.GetChild(parent, i) is FrameworkElement sibling && !ReferenceEquals(sibling, child)
                        && (sibling.Name == BackdropName || sibling.GetType().Name == "FadeImage"))
                    {
                        return sibling;
                    }
                }
            }

            return null;
        }

        private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            var queue = new Queue<DependencyObject>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                yield return node;
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
            }
        }
    }
}
