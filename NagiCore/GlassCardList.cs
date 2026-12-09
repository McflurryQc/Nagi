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
        private readonly Func<GlassTone> cardTone;
        private readonly Dictionary<Border, PaintedCard> painted = new Dictionary<Border, PaintedCard>();
        private readonly HashSet<Border> visible = new HashSet<Border>();
        private FrameworkElement source;
        private Size sourceSize;
        private DrawingGroup scene;
        private bool queued;

        internal GlassCardList(ScrollViewer list, Func<bool> enabled, Func<GlassTone> cardTone)
        {
            this.list = list;
            this.enabled = enabled;
            this.cardTone = cardTone;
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
                if (hit.VisualHit is Border b && Equals(b.Tag, GlassSurfaces.CardTag)) visible.Add(b);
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
                if (box.Width <= 0 || box.Height <= 0) continue;
                if (!painted.TryGetValue(card, out var state) || state.Scene != scene || state.Size != card.RenderSize)
                {
                    state = new PaintedCard { Scene = scene, Size = card.RenderSize };
                    var behind = new DrawingGroup { Transform = state.Transform };
                    behind.Children.Add(scene);
                    card.Background = GlassSurfaces.MaterialBrush(card, behind, cardTone());
                    painted[card] = state;
                }
                var scaleX = state.Size.Width / box.Width;
                var scaleY = state.Size.Height / box.Height;
                var mapping = new Matrix(scaleX, 0, 0, scaleY, -box.X * scaleX, -box.Y * scaleY);
                if (state.Transform.Matrix != mapping) state.Transform.Matrix = mapping;
            }
        }

        private sealed class PaintedCard
        {
            public DrawingGroup Scene;
            public Size Size;
            public readonly MatrixTransform Transform = new MatrixTransform();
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

        private static DrawingGroup Scene(FrameworkElement background)
        {
            var bounds = new Rect(background.RenderSize);
            var fill = background.Name == "NagiCardBackdrop" ? PageGlass.Brush(background) : new VisualBrush(background) { Stretch = Stretch.Fill };
            var result = new DrawingGroup();
            result.Children.Add(new GeometryDrawing(fill, null, new RectangleGeometry(bounds)));
            return result;
        }
    }
}
