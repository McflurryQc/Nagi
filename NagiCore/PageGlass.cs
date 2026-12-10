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

        private static GlassToneEffect tone;

        // One effect serves every page, so a palette change retones them all at once.
        internal static GlassToneEffect Tone => tone ?? (tone = new GlassToneEffect());

        internal static VisualBrush Brush(FrameworkElement backdrop) => samples.GetValue(backdrop, Create);

        private static VisualBrush Create(FrameworkElement backdrop)
        {
            // The source contains only the page's art, masks and wallpaper. All lists and chips share its small blur.
            var small = new Rectangle
            {
                Fill = new VisualBrush(backdrop) { Stretch = Stretch.Fill },
                Effect = new BlurEffect { Radius = 5, RenderingBias = RenderingBias.Performance }
            };
            var toned = new Border { Child = small, Effect = Tone, CacheMode = new BitmapCache() };
            var brush = new VisualBrush(toned) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute };
            void Resize()
            {
                var bounds = new Rect(0, 0, backdrop.ActualWidth / 4, backdrop.ActualHeight / 4);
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
