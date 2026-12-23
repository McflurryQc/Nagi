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

        private static readonly ConditionalWeakTable<FrameworkElement, Drawing> gameDialogs =
            new ConditionalWeakTable<FrameworkElement, Drawing>();
        private static readonly ConditionalWeakTable<FrameworkElement, Border> filters =
            new ConditionalWeakTable<FrameworkElement, Border>();

        // A mutable WPF effect belongs to its UI thread. All pages on that thread share palette updates.
        [System.ThreadStatic]
        private static GlassToneEffect tone;

        internal static GlassToneEffect Tone => tone ?? (tone = new GlassToneEffect());

        internal static VisualBrush Brush(FrameworkElement backdrop) => samples.GetValue(backdrop, Create);

        internal static Drawing Surface(FrameworkElement backdrop) => surfaces.GetValue(backdrop, page => CreateSurface(page, Brush(page)));

        internal static Drawing GameDialogSurface(FrameworkElement backdrop) =>
            gameDialogs.GetValue(backdrop, page => CreateSurface(page, CreateGameDialogBrush(page)));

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

        // Game Information can show a different game from Home. Apply Home's box blur to the
        // page artwork at the same resolution, independently of the lighter blur used by cards.
        private static VisualBrush CreateGameDialogBrush(FrameworkElement backdrop)
        {
            FrameworkElement layer = new Rectangle { Fill = new VisualBrush(backdrop) { Stretch = Stretch.Fill } };
            for (var pass = 0; pass < BoxBlur.DefaultPasses; pass++)
            {
                if (pass > 0) layer = new Border { Child = layer };
                layer.Effect = new BlurEffect { KernelType = KernelType.Box, Radius = GlassPicture.BlurRadius };
            }
            return Filter(backdrop, layer, true);
        }

        private static VisualBrush Create(FrameworkElement backdrop)
        {
            // The source contains only the page's art, masks and wallpaper. All lists and chips share its small blur.
            var small = new Rectangle
            {
                Fill = new VisualBrush(backdrop) { Stretch = Stretch.Fill },
                Effect = new BlurEffect { Radius = 5, RenderingBias = RenderingBias.Performance }
            };
            return Filter(backdrop, small, false);
        }

        private static VisualBrush Filter(FrameworkElement backdrop, FrameworkElement small, bool gameDialog)
        {
            var toned = new Border { Child = small, Effect = Tone, CacheMode = new BitmapCache() };
            if (!gameDialog) filters.Add(backdrop, toned);
            var brush = new VisualBrush(toned) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute };
            void Resize()
            {
                var scale = gameDialog && backdrop.ActualWidth > 0 ? GlassPicture.DecodeWidth / backdrop.ActualWidth : 0.25;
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
