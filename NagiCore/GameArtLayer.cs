using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Nagi.Core
{
    // FadeImage owns its two Image sources and animation clocks. A sibling draws the
    // softened copy so neither Playnite nor the glass and motion observers see a source change.
    internal sealed class GameArtLayer : FrameworkElement
    {
        private static readonly DependencyProperty Strength = DependencyProperty.RegisterAttached(
            "Strength", typeof(int), typeof(GameArtLayer),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.Inherits, Changed));
        private static readonly DependencyPropertyDescriptor SourceProperty =
            DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));
        private static readonly ConditionalWeakTable<Image, GameArtLayer> Layers = new ConditionalWeakTable<Image, GameArtLayer>();

        private readonly Image image;
        private ImageSource picture;
        private CancellationTokenSource pending;
        private bool watching;
        private bool hidden;
        private bool cover;

        internal static Style CreateStyle()
        {
            var style = new Style(typeof(FrameworkElement));
            style.Setters.Add(new Setter(Strength, new DynamicResourceExtension("NagiGameArtBlur")));
            return style;
        }

        private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        {
            if (!(sender is Image image)) return;
            if ((int)args.NewValue > 0)
            {
                var layer = Layers.GetValue(image, source => new GameArtLayer(source));
                if (image.IsLoaded) layer.Start();
            }
            else if (Layers.TryGetValue(image, out var old))
            {
                image.Loaded -= old.LoadedImage;
                image.Unloaded -= old.UnloadedImage;
                old.Stop();
                Layers.Remove(image);
            }
        }

        private GameArtLayer(Image image)
        {
            this.image = image;
            IsHitTestVisible = false;
            ClipToBounds = true;
            image.Loaded += LoadedImage;
            image.Unloaded += UnloadedImage;
        }

        private void LoadedImage(object sender, RoutedEventArgs args) => Start();
        private void UnloadedImage(object sender, RoutedEventArgs args) => Stop();

        private void Start()
        {
            if (!watching)
            {
                watching = true;
                SourceProperty.AddValueChanged(image, SourceChanged);
                SourceChanged(null, EventArgs.Empty);
            }
            else Refresh();
        }

        private void Stop()
        {
            if (!watching) return;
            watching = false;
            SourceProperty.RemoveValueChanged(image, SourceChanged);
            Cancel();
            Restore();
        }

        private void SourceChanged(object sender, EventArgs args)
        {
            // FadeImage reuses the outgoing layer two selections later. Its previous
            // bitmap must not reappear at the start of the new fade.
            if (picture != null && image.Opacity == 0)
            {
                picture = null;
                InvalidateVisual();
            }
            cover = (image.DataContext as HomeModel)?.ArtIsCover == true ||
                (image.DataContext as ThemePreview)?.ArtIsCover == true;
            Refresh();
        }

        private void Cancel()
        {
            pending?.Cancel();
            pending?.Dispose();
            pending = null;
        }

        private async void Refresh()
        {
            Cancel();
            if (cover || !(image.Source is BitmapSource source) || source.IsDownloading)
            {
                Restore();
                return;
            }

            if (!(VisualTreeHelper.GetParent(image) is Grid parent)) return;
            if (!hidden)
            {
                if (image.Clip != null) return;
                image.SetCurrentValue(ClipProperty, Geometry.Empty);
                hidden = true;
            }
            pending = new CancellationTokenSource();
            var cancel = pending.Token;
            // Inherited property changes can run while WPF is walking the child collection.
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            if (cancel.IsCancellationRequested) return;
            var next = await BackdropBlur.Prepare(source, (int)image.GetValue(Strength), cancel);
            if (cancel.IsCancellationRequested || image.Source != source) return;
            if (next == null || next == source || VisualTreeHelper.GetParent(image) != parent)
            {
                Restore();
                return;
            }

            picture = next;
            if (Parent == null)
            {
                Bind(OpacityProperty);
                Bind(OpacityMaskProperty);
                Bind(VisibilityProperty);
                Bind(LayoutTransformProperty);
                Bind(RenderTransformOriginProperty);
                Bind(RenderTransformProperty);
                Bind(Panel.ZIndexProperty);
                parent.Children.Insert(parent.Children.IndexOf(image) + 1, this);
            }
            InvalidateVisual();
        }

        private void Bind(DependencyProperty property) =>
            SetBinding(property, new Binding { Source = image, Path = new PropertyPath(property), Mode = BindingMode.OneWay });

        private void Restore()
        {
            picture = null;
            if (hidden && image.Clip == Geometry.Empty) image.ClearValue(ClipProperty);
            hidden = false;
            if (!(Parent is Grid parent)) return;
            InvalidateVisual();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (picture != null || Parent != parent) return;
                parent.Children.Remove(this);
                BindingOperations.ClearAllBindings(this);
            }), DispatcherPriority.Loaded);
        }

        protected override void OnRender(DrawingContext context)
        {
            if (picture == null) return;
            var area = GlassPicture.Place(new Size(picture.Width, picture.Height), new Rect(RenderSize),
                image.Stretch, image.HorizontalAlignment, image.VerticalAlignment);
            context.DrawImage(picture, area);
        }
    }
}
