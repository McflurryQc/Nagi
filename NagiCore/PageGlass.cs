using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Nagi.Core
{
    internal static class PageGlass
    {
        private static readonly ConditionalWeakTable<FrameworkElement, VisualBrush> samples =
            new ConditionalWeakTable<FrameworkElement, VisualBrush>();
        private static readonly ConditionalWeakTable<FrameworkElement, Drawing> surfaces =
            new ConditionalWeakTable<FrameworkElement, Drawing>();
        private static readonly ConditionalWeakTable<FrameworkElement, Border> filters =
            new ConditionalWeakTable<FrameworkElement, Border>();

        // A mutable WPF effect belongs to its UI thread. All pages on that thread share palette updates.
        [System.ThreadStatic]
        private static GlassToneEffect tone;

        internal static GlassToneEffect Tone => tone ?? (tone = new GlassToneEffect());

        internal static VisualBrush Brush(FrameworkElement backdrop) => samples.GetValue(backdrop, Create);

        internal static Drawing Surface(FrameworkElement backdrop) => surfaces.GetValue(backdrop, page => CreateSurface(page, Brush(page)));

        internal static void UseLocalTone(FrameworkElement backdrop, GlassTone localTone)
        {
            if (localTone != null) Brush(backdrop);
            if (!filters.TryGetValue(backdrop, out var filter)) return;
            if (localTone == null)
            {
                filter.Effect = Tone;
                return;
            }

            var effect = ReferenceEquals(filter.Effect, Tone) ? new GlassToneEffect() : (GlassToneEffect)filter.Effect;
            effect.Use(localTone);
            filter.Effect = effect;
        }

        private static Drawing CreateSurface(FrameworkElement backdrop, VisualBrush brush)
        {
            var bounds = new RectangleGeometry(new Rect(backdrop.RenderSize));
            var filtered = new GeometryDrawing(brush, null, bounds);
            if (RenderCapability.Tier >> 16 < 2)
            {
                backdrop.SizeChanged += (s, e) => bounds.Rect = new Rect(e.NewSize);
                return filtered;
            }

            // Composite the filtered artwork once before each glass control crops and tints it.
            var surface = new Image { Source = new DrawingImage(filtered), CacheMode = new BitmapCache(0.25) };
            var sample = new VisualBrush(surface) { ViewboxUnits = BrushMappingMode.Absolute };
            void Resize()
            {
                var size = backdrop.RenderSize;
                bounds.Rect = new Rect(size);
                surface.Width = size.Width;
                surface.Height = size.Height;
                surface.Measure(size);
                surface.Arrange(bounds.Rect);
                sample.Viewbox = bounds.Rect;
            }

            Resize();
            backdrop.SizeChanged += (s, e) => Resize();
            return new GeometryDrawing(sample, null, bounds);
        }

        // Every page frosts its own art and wallpaper with the box blur GlassPicture gives Home's art and the frosted
        // wallpaper, at the same resolution, so page glass reads like the Quick menu's.
        private static VisualBrush Create(FrameworkElement backdrop)
        {
            FrameworkElement layer = new Rectangle { Fill = new VisualBrush(backdrop) { Stretch = Stretch.Fill } };
            for (var pass = 0; pass < BoxBlur.DefaultPasses; pass++)
            {
                if (pass > 0) layer = new Border { Child = layer };
                layer.Effect = new BlurEffect { KernelType = KernelType.Box, Radius = GlassPicture.BlurRadius };
            }

            var toned = new Border { Child = layer, Effect = Tone, CacheMode = new BitmapCache() };
            filters.Add(backdrop, toned);
            var brush = new VisualBrush(toned) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute };
            void Resize()
            {
                var scale = backdrop.ActualWidth > 0 ? GlassPicture.DecodeWidth / backdrop.ActualWidth : 0;
                var bounds = new Rect(0, 0, backdrop.ActualWidth * scale, backdrop.ActualHeight * scale);
                toned.Width = bounds.Width;
                toned.Height = bounds.Height;
                toned.Measure(bounds.Size);
                toned.Arrange(bounds);
                brush.Viewbox = bounds;
            }
            Resize();
            backdrop.SizeChanged += (s, e) => Resize();
            return brush;
        }
    }
}
