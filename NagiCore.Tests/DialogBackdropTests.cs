using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class DialogBackdropTests
    {
        [Fact]
        public void OnlyVisibleLibraryCoversWithoutTheirOwnCacheAreCachedForGlass()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var covers = new Grid { Width = 160, Height = 90 };
                var window = NewWindow(new Viewbox { Child = covers }, 320, 180);
                try
                {
                    Assert.Null(GameMenuMotion.CacheCovers(covers, true));
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    Assert.Null(GameMenuMotion.CacheCovers(covers, false));
                    var original = new BitmapCache();
                    covers.CacheMode = original;
                    Assert.Null(GameMenuMotion.CacheCovers(covers, true));
                    Assert.Same(original, covers.CacheMode);
                    covers.ClearValue(UIElement.CacheModeProperty);
                    var cached = GameMenuMotion.CacheCovers(covers, true);
                    if (RenderCapability.Tier >> 16 < 2)
                    {
                        Assert.Null(cached);
                        return;
                    }
                    Assert.Same(covers, cached);
                    var cache = Assert.IsType<BitmapCache>(covers.CacheMode);
                    Assert.True(cache.SnapsToDevicePixels);
                    Assert.Equal(2, cache.RenderAtScale, 2);
                    cached.BeginAnimation(UIElement.CacheModeProperty, null);
                    Assert.Null(covers.CacheMode);
                }
                finally
                {
                    window.Close();
                }
            });
        }

        [Fact]
        public void GlassSamplesPageContentUnderThePanelAndPerformanceModeUsesTheStyle()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var background = new Border { Background = Brushes.Blue };
                var row = new Border { Width = 180, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Red };
                var fallback = new Style(typeof(Border));
                fallback.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.SlateGray));
                var offset = new TranslateTransform(40, 60);
                var scroll = new ScrollViewer
                {
                    Content = new Border { Height = 320 },
                    VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
                };
                var panel = new Border
                {
                    Style = fallback, Tag = GlassSurfaces.DialogTag, Width = 80, Height = 80,
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    RenderTransform = offset, Child = scroll
                };
                var overlay = new Grid { Tag = DialogBackdrop.OverlayTag, Background = Brushes.Lime, Children = { panel } };
                var root = new Grid { Children = { background, row, overlay } };
                var window = NewWindow(root, 360, 200);
                var motion = new MotionPublisher(window.Resources);
                var glass = new GlassSurfaces(window.Dispatcher, motion, null);
                window.Resources[DialogBackdrop.ShadeResource] = new SolidColorBrush(Color.FromArgb(77, 0, 0, 0));
                try
                {
                    window.Show();
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                    var underRow = Pixel(root, 80, 100);
                    Assert.True(underRow.R > 140 && underRow.B < 35 && underRow.G < 35, underRow.ToString());

                    var material = Assert.IsType<DrawingBrush>(panel.Background);
                    var view = View(material);
                    Assert.Equal(45, view.Viewbox.Width);
                    var cardTint = Color.FromArgb(160, 255, 255, 255);
                    window.Resources["NagiCardGlassColor"] = cardTint;
                    glass.Refresh();
                    material = Assert.IsType<DrawingBrush>(panel.Background);
                    var tint = Assert.IsType<SolidColorBrush>(((GeometryDrawing)((DrawingGroup)material.Drawing).Children[1]).Brush);
                    Assert.Equal(cardTint, tint.Color);
                    window.Resources.Remove("NagiCardGlassColor");
                    glass.Refresh();
                    material = Assert.IsType<DrawingBrush>(panel.Background);

                    row.Background = Brushes.Yellow;
                    scroll.ScrollToVerticalOffset(150);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.Equal(150, scroll.VerticalOffset);
                    // Scrolling inside the panel keeps the same view of the page, which follows the page as it changes.
                    Assert.Same(view, View(material));
                    underRow = Pixel(root, 80, 100);
                    Assert.True(underRow.R > 140 && underRow.G > 140 && underRow.B < 35, underRow.ToString());

                    offset.X = 230;
                    glass.Follow(TimeSpan.FromMilliseconds(100));
                    await UntilMoved(material, 230);
                    var underArt = Pixel(root, 270, 100);
                    Assert.True(underArt.B > 140 && underArt.R < 35 && underArt.G < 35, underArt.ToString());

                    glass.Enabled = false;
                    Assert.Same(Brushes.SlateGray, panel.Background);
                    glass.Enabled = true;
                    Assert.IsType<DrawingBrush>(panel.Background);
                    Assert.NotSame(view, View((DrawingBrush)panel.Background));
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void OwnedDialogSamplesTheOwnerAtTheScaledPanelsPosition()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var shade = new SolidColorBrush(Color.FromArgb(77, 0, 0, 0));
                var dimmer = new Border { Name = DialogBackdrop.NativeDimmerName, Background = Brushes.Lime, Opacity = 0.8 };
                var left = new Border { Width = 170, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Red };
                var owner = NewWindow(new Grid { Background = Brushes.Blue, Children = { left, dimmer } }, 400, 240);
                var panel = new Border { Width = 80, Height = 60, HorizontalAlignment = HorizontalAlignment.Left };
                var stage = new Grid { Width = 100, Height = 80, Children = { panel } };
                var viewbox = new Viewbox { Child = stage };
                var dialog = NewWindow(viewbox, 200, 160);
                dialog.Left = owner.Left + 180;
                dialog.Top = owner.Top + 40;
                var motion = new MotionPublisher(owner.Resources);
                var glass = new GlassSurfaces(owner.Dispatcher, motion, null);
                dialog.Resources[DialogBackdrop.ShadeResource] = shade;
                try
                {
                    owner.Show();
                    dialog.Owner = owner;
                    dialog.Show();
                    glass.TrackDialogSurface(panel);
                    GameMenuMotion.UseDimmerForFollowup(dialog, motion, useDialogShade: true);
                    await owner.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);

                    Assert.Equal(shade.Color, Assert.IsType<SolidColorBrush>(dimmer.Background).Color);
                    Assert.Equal(1, dimmer.Opacity);
                    Assert.IsType<DrawingBrush>(panel.Background);
                    var result = Pixel(viewbox, 80, 80);
                    Assert.True(result.B > 140 && result.R < 35 && result.G < 35, result.ToString());

                    dialog.Left = owner.Left + 20;
                    glass.Follow(TimeSpan.FromMilliseconds(100));
                    await UntilMoved((DrawingBrush)panel.Background, 10);
                    result = Pixel(viewbox, 65, 80);
                    Assert.True(result.R > 140 && result.B < 35 && result.G < 35, result.ToString());

                    dimmer.Visibility = Visibility.Collapsed;
                    Assert.Same(Brushes.Lime, dimmer.Background);
                    Assert.Equal(0.8, dimmer.Opacity);
                }
                finally
                {
                    dialog.Close();
                    owner.Close();
                }
            });
        }

        [Theory]
        [InlineData("GameMenuWindow", false, true)]
        [InlineData("SingleItemSelectionWindow", true, true)]
        [InlineData("SingleItemSelectionWindow", false, false)]
        [InlineData("MessageBoxWindow", true, true)]
        [InlineData("MessageBoxWindow", false, false)]
        [InlineData("TextInputWindow", true, false)]
        [InlineData("MainMenuWindow", true, false)]
        public void NativeGlassUsesTheGameFlowAndLeavesTheKeyboardAndOtherSelectorsSeparate(
            string window, bool fromGameMenu, bool expected) =>
            Assert.Equal(expected, NativeFullscreenDialogs.UsesDialogGlass(window, fromGameMenu));

        private static Window NewWindow(object content, double width, double height) => new Window
        {
            Content = content, Width = width, Height = height, ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize
        };

        private static Color Pixel(FrameworkElement view, int x, int y)
        {
            var image = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            image.Render(view);
            var pixel = new byte[4];
            image.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
        }

        private static VisualBrush View(DrawingBrush material)
        {
            var behind = Assert.IsType<DrawingGroup>(((DrawingGroup)material.Drawing).Children[0]);
            var sample = Assert.IsType<GeometryDrawing>(Assert.Single(behind.Children));
            return Assert.IsType<VisualBrush>(sample.Brush);
        }

        private static async Task UntilMoved(DrawingBrush material, double x)
        {
            var layers = (DrawingGroup)material.Drawing;
            var transform = ((DrawingGroup)layers.Children[0]).Transform;
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (Math.Abs(transform.Value.OffsetX + x) > 0.1 && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.Equal(-x, transform.Value.OffsetX, 1);
        }
    }
}
