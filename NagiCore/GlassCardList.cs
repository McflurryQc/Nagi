using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed class GlassCardList
    {
        private readonly ScrollViewer list;
        private readonly Func<bool> enabled;
        private readonly Dictionary<Border, DrawingBrush> painted = new Dictionary<Border, DrawingBrush>();
        private readonly HashSet<Border> visible = new HashSet<Border>();
        private FrameworkElement source;
        private Size sourceSize;
        private DrawingGroup scene;
        private bool queued;

        internal GlassCardList(ScrollViewer list, Func<bool> enabled)
        {
            this.list = list;
            this.enabled = enabled;
            list.IsVisibleChanged += (s, e) => Refresh();
            list.ScrollChanged += (s, e) => Queue();
            list.Unloaded += (s, e) => Clear();
            Refresh();
        }

        // Painted cards keep their brushes until the next paint swaps in the new scene, so a refresh never shows a solid frame.
        internal void Refresh()
        {
            if (!enabled() || !list.IsVisible)
            {
                Clear();
                return;
            }
            source = null;
            scene = null;
            list.LayoutUpdated -= OnLayout;
            list.LayoutUpdated += OnLayout;
            Queue();
        }

        private void Clear()
        {
            list.LayoutUpdated -= OnLayout;
            foreach (var border in painted.Keys) border.ClearValue(Border.BackgroundProperty);
            painted.Clear();
            visible.Clear();
            source = null;
            scene = null;
        }

        private void OnLayout(object sender, EventArgs e) => Queue();

        private void Queue()
        {
            if (queued || !list.IsVisible || !enabled()) return;
            queued = true;
            list.Dispatcher.BeginInvoke(new Action(Paint), DispatcherPriority.Render);
        }

        // Hit-testing the viewport lets WPF prune offscreen branches, including unrealized rows.
        private void Paint()
        {
            queued = false;
            if (!enabled() || !list.IsVisible || !list.IsLoaded || list.RenderSize.IsEmpty) return;
            source = source ?? FindSource();
            if (source == null || source.ActualWidth <= 0 || source.ActualHeight <= 0) return;
            if (scene == null || sourceSize != source.RenderSize)
            {
                sourceSize = source.RenderSize;
                scene = Scene(source);
            }

            visible.Clear();
            VisualTreeHelper.HitTest(list, null, hit =>
            {
                if (hit.VisualHit is Border b && Equals(b.Tag, "NagiGlassCard")) visible.Add(b);
                return HitTestResultBehavior.Continue;
            }, new GeometryHitTestParameters(new RectangleGeometry(new Rect(list.RenderSize))));
            foreach (var old in new List<Border>(painted.Keys))
            {
                if (visible.Contains(old)) continue;
                old.ClearValue(Border.BackgroundProperty);
                painted.Remove(old);
            }
            Position();
        }

        internal void Position()
        {
            if (scene == null || source == null || !list.IsVisible) return;
            foreach (var card in visible)
            {
                if (!card.IsLoaded || !card.IsVisible) continue;
                var box = card.TransformToVisual(source).TransformBounds(new Rect(card.RenderSize));
                if (!painted.TryGetValue(card, out var brush))
                {
                    brush = new DrawingBrush { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
                    painted.Add(card, brush);
                    card.Background = brush;
                }
                if (brush.Drawing != scene) brush.Drawing = scene;
                if (brush.Viewbox != box) brush.Viewbox = box;
            }
        }

        private FrameworkElement FindSource()
        {
            for (DependencyObject at = list; at != null; at = VisualTreeHelper.GetParent(at))
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
                {
                    var child = VisualTreeHelper.GetChild(at, i) as FrameworkElement;
                    if (child?.Name == "NagiCardBackdrop") return child;
                    if (child?.Name == "NagiBackdrop") return VisualTree.Named<FrameworkElement>(child, "NagiGlassBase");
                }
            }
            return null;
        }

        private DrawingGroup Scene(FrameworkElement background)
        {
            var bounds = new Rect(background.RenderSize);
            var fill = background.Name == "NagiCardBackdrop" ? PageGlass.Brush(background) : new VisualBrush(background) { Stretch = Stretch.Fill };
            var result = new DrawingGroup();
            result.Children.Add(new GeometryDrawing(fill, null, new RectangleGeometry(bounds)));
            result.Children.Add(new GeometryDrawing(WallpaperBackdrop.Card(list), null, new RectangleGeometry(bounds)));
            return result;
        }
    }
}
