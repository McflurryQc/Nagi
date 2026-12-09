using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Nagi.Core
{
    internal static class PageGlass
    {
        private static readonly ConditionalWeakTable<FrameworkElement, VisualBrush> samples =
            new ConditionalWeakTable<FrameworkElement, VisualBrush>();

        internal static VisualBrush Brush(FrameworkElement backdrop) => samples.GetValue(backdrop, Create);

        private static VisualBrush Create(FrameworkElement backdrop)
        {
            // The source contains only the page's art, masks and wallpaper. All lists and chips share its small blur.
            var small = new Rectangle
            {
                Fill = new VisualBrush(backdrop) { Stretch = Stretch.Fill },
                Effect = new BlurEffect { Radius = 5, RenderingBias = RenderingBias.Performance },
                CacheMode = new BitmapCache()
            };
            var brush = new VisualBrush(small) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute };
            void Resize()
            {
                small.Width = backdrop.ActualWidth / 4;
                small.Height = backdrop.ActualHeight / 4;
                var bounds = new Rect(0, 0, small.Width, small.Height);
                small.Measure(bounds.Size);
                small.Arrange(bounds);
                brush.Viewbox = bounds;
            }
            Resize();
            backdrop.SizeChanged += (s, e) => Resize();
            return brush;
        }
    }
}
