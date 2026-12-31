using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Xunit;

namespace Nagi.Core.Tests
{
    public class NavigationMotionTests
    {
        [Theory]
        [InlineData(MotionStyle.Fluid, 7, 0.64)]
        [InlineData(MotionStyle.Reduced, 0, 0.72)]
        public void SettingsCategoryCommitsTheLatestSelectionWithoutRestartingTheEntrance(MotionStyle style, double travel, double opacity)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var host = new ContentControl
                {
                    Name = SettingsScreen.HostName,
                    Template = (ControlTemplate)XamlReader.Parse(
                        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ContentControl'>" +
                        "<Grid><TextBlock Name='" + SettingsScreen.CategoryTitleName + "'/><ScrollViewer Name='" +
                        SettingsScreen.CategoryRowsName + "'/></Grid></ControlTemplate>")
                };
                var window = TestWindow(host);
                var motion = new MotionPublisher(window.Resources);
                motion.Apply(new NagiSettings { Motion = style });
                var screen = new SettingsScreen(new LiveState(), new SettingsStore(null), motion, Array.Empty<Palette>(), "");
                var next = new NagiInput(PadButton.Down, NagiAction.MoveDown, InputKind.Press, InputSource.Controller);
                try
                {
                    window.Show();
                    Assert.True(screen.Attach(window));
                    screen.Open();
                    var model = Assert.IsType<SettingsModel>(host.Content);
                    var title = VisualTree.Named<TextBlock>(host, SettingsScreen.CategoryTitleName);
                    var rows = VisualTree.Named<ScrollViewer>(host, SettingsScreen.CategoryRowsName);

                    screen.Handle(next);
                    Assert.Same(model.Groups[1], model.Group);
                    Assert.Equal(opacity, rows.Opacity, 3);
                    Assert.Equal(travel, rows.RenderTransform.Value.OffsetY);

                    screen.Handle(next);
                    Assert.Same(model.Groups[2], model.Group);
                    Assert.Equal(opacity, title.Opacity, 3);
                    Assert.Equal(opacity, rows.Opacity, 3);
                    Assert.Equal(travel, rows.RenderTransform.Value.OffsetY);
                    await WaitUntil(() => rows.Opacity == 1 && title.Opacity == 1 && rows.RenderTransform.Value.OffsetY == 0);
                }
                finally { window.Close(); }
            });
        }

        [Theory]
        [InlineData(MotionStyle.Fluid)]
        [InlineData(MotionStyle.Reduced)]
        public void WallpaperSectionsKeepTheGlassFadeThroughRapidSwitches(MotionStyle style)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var art = new Grid();
                var section = new Border();
                var window = TestWindow(new Grid { Children = { art, section } });
                var motion = new MotionPublisher(window.Resources);
                motion.Apply(new NagiSettings { Motion = style });
                var transition = new SectionMotion(motion, null);
                var glass = new DrawingGroup();
                GlassSurfaces.FollowSectionArt(glass, art);
                try
                {
                    window.Show();
                    var parts = new FrameworkElement[] { section };
                    transition.Switch(parts, 1, () => art.Visibility = Visibility.Hidden, previousArt: art);
                    transition.Switch(parts, 1, () => { });
                    Assert.True(art.IsVisible);
                    await WaitUntil(() => glass.Opacity < 1);
                    Assert.True(art.IsVisible);
                    Assert.Equal(art.Opacity, glass.Opacity);
                    var midway = glass.Opacity;
                    transition.Switch(parts, 1, () => { });
                    Assert.True(art.IsVisible);
                    Assert.Equal(midway, glass.Opacity);
                    transition.Switch(parts, -1, () => art.Visibility = Visibility.Visible, nextArt: art);
                    Assert.Equal(midway, glass.Opacity);
                    await WaitUntil(() => glass.Opacity == 1);
                    Assert.True(art.IsVisible);
                    transition.Switch(parts, 1, () => art.Visibility = Visibility.Hidden, previousArt: art);
                    await WaitUntil(() => !art.IsVisible);
                }
                finally
                {
                    transition.Stop();
                    window.Close();
                }
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void HomeAndLibrarySlideLikeOtherSectionsWhileArtworkBlends(bool performance)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var home = new Border();
                var library = new Border { Visibility = Visibility.Collapsed };
                var homeArt = new Border();
                var libraryArt = new Border { Visibility = Visibility.Collapsed };
                var window = TestWindow(new Grid { Children = { homeArt, libraryArt, home, library } });
                var motion = new MotionPublisher(window.Resources);
                motion.Apply(new NagiSettings { PerformanceMode = performance });
                var cacheArt = performance && RenderCapability.Tier >> 16 >= 2;
                var transition = new SectionMotion(motion, null);
                try
                {
                    window.Show();
                    transition.Switch(new FrameworkElement[] { library }, 1, () =>
                    {
                        home.Visibility = homeArt.Visibility = Visibility.Collapsed;
                        library.Visibility = libraryArt.Visibility = Visibility.Visible;
                    }, previousArt: homeArt, nextArt: libraryArt);
                    Assert.False(home.IsVisible);
                    Assert.True(homeArt.IsVisible);
                    Assert.True(library.IsVisible);
                    Assert.Equal(14, library.RenderTransform.Value.OffsetX);
                    Assert.Equal(0, libraryArt.Opacity);
                    Assert.Equal(cacheArt, homeArt.CacheMode is BitmapCache);
                    await WaitUntil(() => libraryArt.Opacity > 0);
                    var beforeReversal = libraryArt.Opacity;
                    transition.Switch(new FrameworkElement[] { home }, -1, () =>
                    {
                        library.Visibility = libraryArt.Visibility = Visibility.Collapsed;
                        home.Visibility = homeArt.Visibility = Visibility.Visible;
                    }, previousArt: libraryArt, nextArt: homeArt);
                    Assert.False(library.IsVisible);
                    Assert.True(libraryArt.IsVisible);
                    Assert.Null(homeArt.CacheMode);
                    Assert.Equal(cacheArt, libraryArt.CacheMode is BitmapCache);
                    Assert.Equal(beforeReversal, libraryArt.Opacity);
                    Assert.Equal(1, homeArt.Opacity);
                    Assert.Equal(-14, home.RenderTransform.Value.OffsetX);
                    await WaitUntil(() => !libraryArt.IsVisible);
                    Assert.Null(libraryArt.CacheMode);
                    Assert.True(homeArt.IsVisible);
                    Assert.Equal(1, homeArt.Opacity);
                }
                finally
                {
                    transition.Stop();
                    window.Close();
                }
            });
        }

        [Theory]
        [InlineData(MotionStyle.Fluid, 150, 1)]
        [InlineData(MotionStyle.Calm, 240, -1)]
        [InlineData(MotionStyle.Snappy, 82, 1)]
        [InlineData(MotionStyle.Reduced, 100, -1)]
        public void CategoryResultsMoveTogetherAfterTheSwapAndKeepMissingTitles(MotionStyle style, int entrance, int direction)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var pills = new Border();
                var title = new TextBlock { Text = "Game" };
                title.SetResourceReference(UIElement.OpacityProperty, "NagiCoverPlaceholderOpacity");
                var results = new Border { Child = title };
                var window = TestWindow(new Grid { Children = { pills, results } });
                window.Resources["NagiCoverPlaceholderOpacity"] = 1d;
                var motion = new MotionPublisher(window.Resources);
                motion.Apply(new NagiSettings { Motion = style });
                var transition = new GameResultsMotion(motion);
                try
                {
                    window.Show();
                    var swapped = false;
                    transition.Switch(direction, () =>
                    {
                        Assert.Equal(1, results.Opacity);
                        Assert.Equal(0, title.Opacity);
                        swapped = true;
                    }, results);
                    Assert.False(swapped);
                    Assert.Equal(1, results.Opacity);
                    Assert.Equal(1, pills.Opacity);
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    Assert.True(swapped);
                    Assert.InRange(results.Opacity, GameResultsMotion.StartOpacity, 1);
                    Assert.Equal(style == MotionStyle.Reduced ? 0 : direction * 12, results.RenderTransform.Value.OffsetX, 3);
                    Assert.Equal(0, title.Opacity);
                    Assert.Equal(entrance, motion.Profile.Results.TimeSpan.TotalMilliseconds);
                    await WaitUntil(() => results.Opacity == 1 && title.Opacity == 1);
                    Assert.Equal(0, results.RenderTransform.Value.OffsetX);
                    Assert.Equal(0, results.RenderTransform.Value.OffsetY);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void RapidCategoryChangesSwapOnlyToTheLatestRequest()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var results = new Border();
                var window = TestWindow(results);
                var motion = new MotionPublisher(window.Resources);
                motion.Apply(new NagiSettings { Motion = MotionStyle.Calm });
                var transition = new GameResultsMotion(motion);
                try
                {
                    window.Show();
                    var applied = new System.Collections.Generic.List<int>();
                    transition.Switch(1, () => applied.Add(1), results);
                    transition.Switch(1, () => applied.Add(2), results);
                    transition.Switch(-1, () => applied.Add(3), results);
                    Assert.Empty(applied);
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    Assert.True(results.RenderTransform.Value.OffsetX < 0);
                    var opacity = results.Opacity;
                    transition.Switch(-1, () => applied.Add(4), results);
                    Assert.Equal(opacity, results.Opacity);
                    transition.Switch(1, () => applied.Add(5), results);
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    Assert.True(results.Opacity >= opacity);
                    await WaitUntil(() => applied.Count == 2 && results.Opacity == 1);
                    Assert.Equal(new[] { 3, 5 }, applied);
                }
                finally { window.Close(); }
            });
        }

        [Theory]
        [InlineData(MotionStyle.Fluid, 230, 14)]
        [InlineData(MotionStyle.Calm, 368, 14)]
        [InlineData(MotionStyle.Snappy, 127, 14)]
        [InlineData(MotionStyle.Reduced, 145, 0)]
        public void OnlyTheIncomingSectionIsVisibleDuringRapidSwitches(MotionStyle style, double duration, double travel)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var live = new LiveState { HomeVisibility = Visibility.Visible, LibraryVisibility = Visibility.Collapsed };
                var home = new Border();
                var library = new Border();
                home.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(live.HomeVisibility)) { Source = live });
                library.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(live.LibraryVisibility)) { Source = live });
                var window = TestWindow(new Grid { Children = { home, library } });
                var motion = new MotionPublisher(window.Resources);
                motion.Apply(new NagiSettings { Motion = style });
                var transition = new SectionMotion(motion, null);
                try
                {
                    window.Show();
                    Assert.True(home.IsVisible);
                    var time = transition.Switch(new FrameworkElement[] { library }, 1, () =>
                    {
                        live.HomeVisibility = Visibility.Collapsed;
                        live.LibraryVisibility = Visibility.Visible;
                    });
                    Assert.Equal(duration, time.TotalMilliseconds);
                    Assert.Equal(Visibility.Collapsed, home.Visibility);
                    Assert.True(library.IsVisible);
                    Assert.Equal(travel > 0 ? 0.72 : 0.62, library.Opacity, 3);
                    Assert.Equal(travel, library.RenderTransform.Value.OffsetX);

                    transition.Switch(new FrameworkElement[] { home }, -1, () =>
                    {
                        live.LibraryVisibility = Visibility.Collapsed;
                        live.HomeVisibility = Visibility.Visible;
                    });
                    Assert.True(home.IsVisible);
                    Assert.Equal(Visibility.Collapsed, library.Visibility);
                    Assert.Equal(1, library.Opacity);
                    Assert.Equal(0, library.RenderTransform.Value.OffsetX);
                    await WaitUntil(() => home.Opacity == 1);
                    Assert.True(BindingOperations.IsDataBound(home, UIElement.VisibilityProperty));
                    Assert.True(BindingOperations.IsDataBound(library, UIElement.VisibilityProperty));
                    Assert.Equal(Visibility.Visible, home.Visibility);
                }
                finally
                {
                    transition.Stop();
                    window.Close();
                }
            });
        }

        [Theory]
        [InlineData(MotionStyle.Fluid, true, false)]
        [InlineData(MotionStyle.Reduced, false, false)]
        [InlineData(MotionStyle.Fluid, true, true)]
        [InlineData(MotionStyle.Reduced, false, true)]
        public void AReopenedOverlaySurvivesTheInterruptedExit(MotionStyle style, bool moves, bool separateScrim)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var panel = new Border();
                var host = new Grid { Children = { panel } };
                var scrim = separateScrim ? new Border() : null;
                if (scrim != null) host.Children.Insert(0, scrim);
                var window = TestWindow(host);
                var motion = new MotionPublisher(window.Resources);
                motion.Apply(new NagiSettings { Motion = style });
                var transition = new OverlayMotion(motion, host, () => host.Visibility = Visibility.Collapsed);
                try
                {
                    window.Show();
                    transition.Show(panel, x: 64, shade: scrim);
                    var shift = Assert.IsType<TranslateTransform>(panel.RenderTransform);
                    Assert.Equal(moves ? 64 : 0, shift.X);
                    if (scrim != null)
                    {
                        Assert.Equal(1, host.Opacity);
                        Assert.Equal(0, scrim.Opacity);
                        Assert.Equal(moves ? 0.52 : 0, panel.Opacity, 3);
                    }
                    transition.Hide();
                    Assert.False(host.IsHitTestVisible);
                    transition.Show(panel, x: 64, shade: scrim);
                    Assert.True(host.IsHitTestVisible);
                    await Task.Delay(motion.Profile.Move.TimeSpan + TimeSpan.FromMilliseconds(60));
                    Assert.Equal(Visibility.Visible, host.Visibility);
                    Assert.Equal(1, host.Opacity);
                    Assert.Equal(1, panel.Opacity);
                    if (scrim != null) Assert.Equal(1, scrim.Opacity);
                    Assert.Equal(0, shift.X);

                    transition.Hide();
                    await WaitUntil(() => host.Visibility == Visibility.Collapsed);
                    Assert.True(host.IsHitTestVisible);
                }
                finally { window.Close(); }
            });
        }

        [Theory]
        [InlineData("NagiLibraryArtZoom", true, false)]
        [InlineData("NagiLibraryArtZoom", false, false)]
        [InlineData("NagiLibraryArtZoom", true, true)]
        [InlineData("OtherArt", true, false)]
        public void LibraryFadeReleasesOnlyTheOutgoingPicture(string host, bool hidden, bool frozen)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fade = new BackgroundFade();
                var window = TestWindow(new Grid { Name = host, Children = { fade } });
                try
                {
                    window.Show();
                    fade.Picture.Opacity = hidden ? 0.00002 : 1;
                    if (frozen) fade.FreezeTimeline();
                    MotionPublisher.UseLibraryCleanup(fade);
                    fade.Play();
                    await WaitUntil(() => fade.Completed);
                    var native = frozen || host != "NagiLibraryArtZoom";
                    Assert.Equal(native, fade.NativeCleanup);
                    Assert.Equal(!native && hidden, fade.Picture.Source == null);
                }
                finally { window.Close(); }
            });
        }

        private sealed class BackgroundFade : Grid
        {
            private readonly Storyboard Image1FadeOut = new Storyboard { Duration = TimeSpan.FromMilliseconds(30) };

            public Image Picture { get; } = new Image { Source = new DrawingImage() };
            public bool NativeCleanup { get; private set; }
            public bool Completed { get; private set; }

            public BackgroundFade()
            {
                NameScope.SetNameScope(this, new NameScope());
                RegisterName("Image1", Picture);
                Children.Add(Picture);
                Image1FadeOut.Completed += Image1FadeOut_Completed;
                Image1FadeOut.Completed += (s, e) => Completed = true;
            }

            private void Image1FadeOut_Completed(object sender, EventArgs e) => NativeCleanup = true;
            public void FreezeTimeline() => Image1FadeOut.Freeze();
            public void Play() => Image1FadeOut.Begin(this);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OnlyTheUpperArtFadesBetweenHomeAndLibrary(bool performance)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var home = new Border();
                var library = new Border { Visibility = Visibility.Collapsed };
                var libraryArt = new Border { Visibility = Visibility.Collapsed };
                var homeArt = new Border();
                var window = TestWindow(new Grid { Children = { libraryArt, homeArt, home, library } });
                var motion = new MotionPublisher(window.Resources);
                motion.Apply(new NagiSettings { PerformanceMode = performance });
                var transition = new SectionMotion(motion, null);
                try
                {
                    window.Show();
                    transition.Switch(new FrameworkElement[] { library }, 1, () =>
                    {
                        home.Visibility = homeArt.Visibility = Visibility.Collapsed;
                        library.Visibility = libraryArt.Visibility = Visibility.Visible;
                    }, previousArt: homeArt, nextArt: libraryArt);
                    Assert.Equal(1, libraryArt.Opacity);
                    Assert.Equal(0, library.Opacity);
                    await WaitUntil(() => homeArt.Opacity < 1);
                    Assert.Equal(1, libraryArt.Opacity);
                    Assert.Equal(1 - homeArt.Opacity, library.Opacity, 3);
                    await WaitUntil(() => !homeArt.IsVisible);
                    Assert.Equal(1, libraryArt.Opacity);

                    transition.Switch(new FrameworkElement[] { home }, -1, () =>
                    {
                        library.Visibility = libraryArt.Visibility = Visibility.Collapsed;
                        home.Visibility = homeArt.Visibility = Visibility.Visible;
                    }, previousArt: libraryArt, nextArt: homeArt);
                    Assert.Equal(0, homeArt.Opacity);
                    Assert.Equal(homeArt.Opacity, home.Opacity);
                    await WaitUntil(() => homeArt.Opacity > 0);
                    Assert.Equal(homeArt.Opacity, home.Opacity, 3);
                    Assert.True(libraryArt.IsVisible);
                    Assert.Equal(1, libraryArt.Opacity);
                    await WaitUntil(() => !libraryArt.IsVisible);
                    Assert.Equal(1, homeArt.Opacity);
                }
                finally
                {
                    transition.Stop();
                    window.Close();
                }
            });
        }

        [Fact]
        public void LibraryArtKeepsPlaynitesBlurAndDarkeningOff()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var libraryFade = new FadeStub();
                var otherFade = new FadeStub();
                _ = new Grid { Name = PlayniteArtEffects.LibraryArtHolder, Children = { libraryFade } };
                _ = new Grid { Name = "NagiArtZoom", Children = { otherFade } };

                PlayniteArtEffects.Clear(libraryFade);
                PlayniteArtEffects.Clear(otherFade);
                Assert.False((bool)libraryFade.GetValue(FadeStub.IsBlurEnabledProperty));
                Assert.Null(libraryFade.GetValue(FadeStub.ImageDarkeningBrushProperty));
                Assert.True((bool)otherFade.GetValue(FadeStub.IsBlurEnabledProperty));
                Assert.NotNull(otherFade.GetValue(FadeStub.ImageDarkeningBrushProperty));

                libraryFade.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                // Playnite applies its Visuals settings again when they change.
                libraryFade.SetValue(FadeStub.IsBlurEnabledProperty, true);
                libraryFade.SetValue(FadeStub.ImageDarkeningBrushProperty, Brushes.Black);
                Assert.False((bool)libraryFade.GetValue(FadeStub.IsBlurEnabledProperty));
                Assert.Null(libraryFade.GetValue(FadeStub.ImageDarkeningBrushProperty));
                libraryFade.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
                return Task.CompletedTask;
            });
        }

        private sealed class FadeStub : FrameworkElement
        {
            public static readonly DependencyProperty IsBlurEnabledProperty =
                DependencyProperty.Register("IsBlurEnabled", typeof(bool), typeof(FadeStub), new PropertyMetadata(true));
            public static readonly DependencyProperty ImageDarkeningBrushProperty =
                DependencyProperty.Register("ImageDarkeningBrush", typeof(Brush), typeof(FadeStub), new PropertyMetadata(Brushes.Black));

            // Like Playnite's FadeImage, which a property descriptor needs to watch them.
            public bool IsBlurEnabled
            {
                get => (bool)GetValue(IsBlurEnabledProperty);
                set => SetValue(IsBlurEnabledProperty, value);
            }

            public Brush ImageDarkeningBrush
            {
                get => (Brush)GetValue(ImageDarkeningBrushProperty);
                set => SetValue(ImageDarkeningBrushProperty, value);
            }
        }

        private static Window TestWindow(FrameworkElement content) => new Window
        {
            Content = content, Width = 320, Height = 240, ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
        };

        private static async Task WaitUntil(Func<bool> ready)
        {
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (!ready() && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.True(ready());
        }
    }
}
