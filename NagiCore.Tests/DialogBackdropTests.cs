using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class DialogBackdropTests
    {
        [Fact]
        public void ReplacingGameSettingsRowsKeepsTheHomeCoverFocused()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var cover = new Button();
                var menu = new Border();
                var home = new Grid { Children = { new Button(), cover, menu } };
                FocusManager.SetIsFocusScope(home, true);
                FocusManager.SetIsFocusScope(menu, true);
                FocusManager.SetFocusedElement(home, cover);

                var opener = new Button();
                foreach (var row in new[] { opener, new Button(), opener })
                {
                    menu.Child = row;
                    GameSettingsLayout.FocusRow(row);
                    Assert.Same(row, FocusManager.GetFocusedElement(menu));
                    Assert.Same(cover, FocusManager.GetFocusedElement(home));
                    Assert.True(cover.IsFocused);
                }
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void GameSettingsSharesQuickMenuGlassAndDismissalKeepsTheShadeHiddenUntilDetach()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var scrim = new SolidColorBrush(Color.FromArgb(90, 10, 20, 30));
                var quick = new Border { Tag = GlassSurfaces.GlassTag, Width = 80, Height = 60 };
                var quickHost = new Grid { Name = QuickMenu.HostName, Children =
                {
                    new Border { Name = QuickMenu.ScrimName, Background = scrim }, quick
                }};
                var fallback = new Style(typeof(Border));
                fallback.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.SlateGray));
                var panel = new Border { Style = fallback, Width = 80, Height = 60 };
                var host = new Grid { Children = { panel } };
                var page = new Grid { Children = { new Grid { Name = "NagiBackdrop" }, quickHost, host } };
                var window = NewWindow(page, 360, 200);
                window.Resources["NagiScrimSoftBrush"] = scrim;
                window.Resources["NagiLightGlassColor"] = Colors.Aqua;
                window.Resources["NagiCardGlassColor"] = Colors.Red;
                var motion = new MotionPublisher(window.Resources);
                var glass = new GlassSurfaces(window.Dispatcher, motion, null);
                try
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    var menu = new GameMenuMotion(window, host, panel, glass, motion, overlay: true);
                    var shade = Assert.IsType<Border>(host.Children[0]);
                    Assert.Same(scrim, shade.Background);
                    var gameLayers = (DrawingGroup)Assert.IsType<DrawingBrush>(panel.Background).Drawing;
                    var quickLayers = (DrawingGroup)Assert.IsType<DrawingBrush>(quick.Background).Drawing;
                    var gameScene = (DrawingGroup)gameLayers.Children[0];
                    var quickScene = (DrawingGroup)quickLayers.Children[0];
                    Assert.Same(quickScene.Children[0], gameScene.Children[0]);
                    Assert.Same(scrim, ((GeometryDrawing)gameScene.Children[1]).Brush);
                    Assert.Equal(Colors.Aqua, ((SolidColorBrush)((GeometryDrawing)gameLayers.Children[1]).Brush).Color);

                    glass.Enabled = false;
                    Assert.Same(Brushes.SlateGray, panel.Background);
                    glass.Enabled = true;
                    menu.Enter();
                    menu.Dismiss.Execute(null);
                    Assert.Null(await menu.Selection);
                    Assert.False(shade.IsVisible);
                    Assert.False(panel.IsVisible);
                    menu.DetachOverlay();
                    Assert.Empty(host.Children);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void ScrollingADialogKeepsTheArtworkAndIgnoresPageContent()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var background = new Grid { Name = "NagiBackdrop" };
                var pill = new Border { Tag = GlassSurfaces.GlassTag };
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
                    Style = fallback, Tag = GlassSurfaces.ModalTag, Width = 80, Height = 80,
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    RenderTransform = offset, Child = scroll
                };
                var overlay = new Grid { Background = Brushes.Lime, Children = { panel } };
                var root = new Grid { Children = { background, pill, row, overlay } };
                var window = NewWindow(root, 360, 200);
                var motion = new MotionPublisher(window.Resources);
                var glass = new GlassSurfaces(window.Dispatcher, motion, null);
                window.Resources[DialogBackdrop.ShadeResource] = new SolidColorBrush(Color.FromArgb(77, 0, 0, 0));
                try
                {
                    window.Show();
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                    var material = Assert.IsType<DrawingBrush>(panel.Background);
                    var scene = Scene(material);
                    Assert.Same(Scene((DrawingBrush)pill.Background), scene);
                    row.Background = Brushes.Yellow;
                    scroll.ScrollToVerticalOffset(150);
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    Assert.Equal(150, scroll.VerticalOffset);
                    Assert.Same(scene, Scene((DrawingBrush)panel.Background));

                    offset.X = 230;
                    glass.Follow(TimeSpan.FromMilliseconds(100));
                    await UntilMoved((DrawingBrush)panel.Background, 230);
                    glass.Enabled = false;
                    Assert.Same(Brushes.SlateGray, panel.Background);
                    glass.Enabled = true;
                    Assert.IsType<DrawingBrush>(panel.Background);
                    Assert.Same(scene, Scene((DrawingBrush)panel.Background));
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
                var pill = new Border { Tag = GlassSurfaces.GlassTag };
                var owner = NewWindow(new Grid { Background = Brushes.Blue, Children = { new Grid { Name = "NagiBackdrop" }, pill, dimmer } }, 400, 240);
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
                    glass.TrackModalSurface(panel);
                    GameMenuMotion.UseDimmerForFollowup(dialog, motion, useDialogShade: true);
                    await owner.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);

                    Assert.Equal(shade.Color, Assert.IsType<SolidColorBrush>(dimmer.Background).Color);
                    Assert.Equal(1, dimmer.Opacity);
                    Assert.IsType<DrawingBrush>(panel.Background);
                    Assert.Same(Scene((DrawingBrush)pill.Background), Scene((DrawingBrush)panel.Background));
                    await UntilMoved((DrawingBrush)panel.Background, 90);
                    dialog.Left = owner.Left + 20;
                    glass.Follow(TimeSpan.FromMilliseconds(100));
                    await UntilMoved((DrawingBrush)panel.Background, 10);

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
        [InlineData("SingleItemSelectionWindow", false, true)]
        [InlineData("MessageBoxWindow", false, true)]
        [InlineData("MessageBoxWindow", true, true)]
        [InlineData("TextInputWindow", true, true)]
        [InlineData("MainMenuWindow", false, true)]
        [InlineData("NotificationsWindow", false, true)]
        [InlineData("AddonsUpdateWindow", false, true)]
        [InlineData("ExtensionsWindow", true, true)]
        [InlineData("OtherWindow", false, false)]
        public void NativeDialogsShareTheSoftShade(string name, bool fromGameMenu, bool expected) =>
            Assert.Equal(expected, NativeFullscreenDialogs.UsesSoftShade(name, fromGameMenu));

        private static Window NewWindow(object content, double width, double height) => new Window
        {
            Content = content, Width = width, Height = height, ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize
        };

        private static Drawing Scene(DrawingBrush material)
        {
            var behind = Assert.IsType<DrawingGroup>(((DrawingGroup)material.Drawing).Children[0]);
            return behind.Children[0];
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
