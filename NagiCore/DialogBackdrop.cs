using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Nagi.Core
{
    // The page behind a dialog's glass, blurred and toned by the graphics card from live brushes of the page's own
    // layers. A picture rendered in software took about a tenth of a second on a busy page, and the screen stood still
    // while it did.
    internal sealed class DialogBackdrop
    {
        internal const string OverlayTag = "NagiDialogOverlay";
        internal const string ShadeResource = "NagiDialogShadeBrush";
        internal const string NativeDimmerName = "BorderDim";
        private const double SampleScale = 0.125;
        private const int MaxSampleEdge = 240;
        // At an eighth of the page's size, as wide on screen as the software blur's three box passes of radius 5 at a quarter.
        private const double BlurRadius = 8;

        // A dim Nagi Core holds over the page while Game settings comes back. The dialog's own shade replaces it, so
        // the view of the page behind the glass leaves it out.
        internal static UIElement HeldDim { get; set; }

        private readonly RectangleGeometry bounds = new RectangleGeometry();
        private readonly DrawingGroup page = new DrawingGroup();
        private readonly Rectangle blurred;
        private readonly Border toned;
        private readonly GlassToneEffect toneEffect = new GlassToneEffect();
        private readonly VisualBrush view;
        private Brush ground;
        private Brush shade;
        private GlassTone tone;
        private bool composed;

        internal FrameworkElement Source { get; }
        internal FrameworkElement Overlay { get; }
        internal Drawing Surface { get; }

        internal DialogBackdrop(FrameworkElement source, FrameworkElement overlay)
        {
            Source = source;
            Overlay = overlay;
            // The ground under the blur keeps its edges from fading to nothing. The cache keeps scrolling inside the
            // dialog from drawing the page again; only the page changing does.
            blurred = new Rectangle { Effect = new BlurEffect { Radius = BlurRadius, RenderingBias = RenderingBias.Quality } };
            toned = new Border { Child = blurred, Effect = toneEffect, ClipToBounds = true, CacheMode = new BitmapCache() };
            view = new VisualBrush(toned) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute };
            Surface = new GeometryDrawing(view, null, bounds);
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
            toneEffect.Use(tone ?? GlassTone.None);
            composed = false;
        }

        // Lays out the page's layers once, and again when the page's size or the palette changes. The layers are live:
        // what they show keeps up with the page by itself.
        internal void ComposeIfNeeded()
        {
            var rect = new Rect(Source.RenderSize);
            if (rect.Width <= 0 || rect.Height <= 0 || (composed && bounds.Rect == rect)) return;

            page.Children.Clear();
            page.Children.Add(new GeometryDrawing(ground, null, new RectangleGeometry(rect)));
            var layers = HeldDim is Visual held && ReferenceEquals(Overlay, Source) && VisualTree.IsInside(Source, held)
                ? Below(held, null)
                : ReferenceEquals(Overlay, Source) ? VisualLayer(Source) : Below(Overlay, null);
            if (layers != null) page.Children.Add(layers);
            if (shade != null) page.Children.Add(new GeometryDrawing(shade, null, new RectangleGeometry(rect)));

            var scale = Math.Min(SampleScale, MaxSampleEdge / Math.Max(rect.Width, rect.Height));
            var size = new Size(Math.Max(1, Math.Ceiling(rect.Width * scale)), Math.Max(1, Math.Ceiling(rect.Height * scale)));
            blurred.Fill = new DrawingBrush(page) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = rect };
            toned.Background = ground;
            toned.Width = size.Width;
            toned.Height = size.Height;
            toned.Measure(size);
            toned.Arrange(new Rect(size));
            view.Viewbox = new Rect(size);
            bounds.Rect = rect;
            composed = true;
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
