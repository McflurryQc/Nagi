using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    internal sealed class DialogBackdrop
    {
        internal const string OverlayTag = "NagiDialogOverlay";
        internal const string ShadeResource = "NagiDialogShadeBrush";
        internal const string NativeDimmerName = "BorderDim";
        private const int MaxSampleEdge = 480;

        private readonly RectangleGeometry bounds = new RectangleGeometry();
        private readonly ImageBrush sample = new ImageBrush();
        private Brush ground;
        private Brush shade;
        private GlassTone tone;

        internal FrameworkElement Source { get; }
        internal FrameworkElement Overlay { get; }
        internal Drawing Surface { get; }

        internal DialogBackdrop(FrameworkElement source, FrameworkElement overlay)
        {
            Source = source;
            Overlay = overlay;
            Surface = new GeometryDrawing(sample, null, bounds);
        }

        internal static FrameworkElement FindOverlay(Border panel)
        {
            for (var node = VisualTreeHelper.GetParent(panel); node != null; node = VisualTreeHelper.GetParent(node))
                if (node is FrameworkElement element && Equals(element.Tag, OverlayTag)) return element;
            return null;
        }

        internal static Window PageWindow(Window window)
        {
            if (window == null) return null;
            var owner = window.Owner;
            if (owner == null) return Application.Current?.MainWindow;
            while (owner.Owner != null) owner = owner.Owner;
            return owner;
        }

        internal void UsePalette(FrameworkElement panel, GlassTone newTone)
        {
            var newGround = panel.TryFindResource("NagiBackgroundBrush") as Brush ?? Brushes.Black;
            var newShade = panel.TryFindResource(ShadeResource) as Brush;
            if (ReferenceEquals(ground, newGround) && ReferenceEquals(shade, newShade) && ReferenceEquals(tone, newTone)) return;
            ground = newGround;
            shade = newShade;
            tone = newTone;
            sample.ImageSource = null;
        }

        internal void CaptureIfNeeded()
        {
            var rect = new Rect(Source.RenderSize);
            if (rect.Width <= 0 || rect.Height <= 0 || (bounds.Rect == rect && sample.ImageSource != null)) return;

            // Keep one small image of the composed page for the lifetime of the dialog. Rendering the page from a
            // live brush here makes dialog scrolling redraw the underlying text, shadows and glass as well.
            var scale = Math.Min(0.25, MaxSampleEdge / Math.Max(rect.Width, rect.Height));
            var width = Math.Max(1, (int)Math.Ceiling(rect.Width * scale));
            var height = Math.Max(1, (int)Math.Ceiling(rect.Height * scale));
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
            {
                drawing.PushTransform(new ScaleTransform(width / rect.Width, height / rect.Height));
                drawing.DrawRectangle(ground, null, rect);
                if (ReferenceEquals(Overlay, Source)) drawing.DrawDrawing(VisualLayer(Source));
                else drawing.DrawDrawing(Below(Overlay, null));
                drawing.DrawRectangle(shade, null, rect);
                drawing.Pop();
            }
            var capture = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            capture.Render(visual);
            var image = GlassPicture.Blur(capture, width, tone: tone);
            bounds.Rect = rect;
            sample.ImageSource = image;
        }

        // Work from the overlay up to the page window, keeping the siblings painted below it at each level.
        // Referencing a parent as a whole here would put the dialog itself in its own VisualBrush.
        private DrawingGroup Below(Visual overlay, DrawingGroup details)
        {
            var parent = VisualTreeHelper.GetParent(overlay) as Visual;
            var level = new DrawingGroup();
            if (parent == null) return level;

            if (parent is FrameworkElement element && Background(element) is Brush fill && Placement(element) is Matrix position)
                level.Children.Add(Layer(fill, new Rect(element.RenderSize), position));
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                var child = VisualTreeHelper.GetChild(parent, index);
                if (ReferenceEquals(child, overlay)) break;
                if (child is FrameworkElement sibling && VisualLayer(sibling) is Drawing visual)
                    level.Children.Add(visual);
            }

            if (parent is FrameworkElement container)
            {
                level.Opacity = container.Opacity;
                if (VisualTreeHelper.GetClip(container) is Geometry clip && Placement(container) is Matrix transform)
                {
                    level.ClipGeometry = new GeometryGroup
                    {
                        Transform = new MatrixTransform(transform),
                        Children = { clip }
                    };
                }
            }

            if (details != null) level.Children.Add(details);
            return ReferenceEquals(parent, Source) ? level : Below(parent, level);
        }

        private static Brush Background(FrameworkElement element) =>
            (element as Panel)?.Background ?? (element as Border)?.Background ?? (element as Control)?.Background;

        private Matrix? Placement(FrameworkElement element) =>
            element.IsVisible ? GlassSurfaces.Placement(Source, element, true) : null;

        private Drawing VisualLayer(FrameworkElement element)
        {
            if (!(Placement(element) is Matrix placement)) return null;
            var rect = new Rect(element.RenderSize);
            rect.Union(VisualTreeHelper.GetDescendantBounds(element));
            var brush = new VisualBrush(element)
            {
                AutoLayoutContent = false,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = rect
            };
            return Layer(brush, rect, placement);
        }

        private static Drawing Layer(Brush brush, Rect rect, Matrix placement)
        {
            return new DrawingGroup
            {
                Transform = new MatrixTransform(placement),
                Children = { new GeometryDrawing(brush, null, new RectangleGeometry(rect)) }
            };
        }
    }
}
