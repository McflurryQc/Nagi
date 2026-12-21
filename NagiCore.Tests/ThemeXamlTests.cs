using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using Playnite.SDK;
using Xunit;

namespace Nagi.Core.Tests
{
    public class ThemeXamlTests
    {
        private static string ThemeFolder()
        {
            for (var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var theme = Path.Combine(dir.FullName, "theme");
                if (File.Exists(Path.Combine(theme, "theme.yaml"))) return theme;
            }

            throw new DirectoryNotFoundException("No theme folder above the test output.");
        }

        private static string[] Keys(string xaml) =>
            Regex.Matches(xaml, @"x:Key=""([^""]+)""").Cast<Match>().Select(m => m.Groups[1].Value).ToArray();

        [Fact]
        public void TrailerPreviewUsesTheGameArtFrameAndStartsHidden()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var details = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "GameDetails.xaml")).Root;
            var host = details.Descendants().Single(e => (string)e.Attribute(x + "Name") == GamePageTrailerPreview.HostName);

            Assert.Equal(details.Name.Namespace + "Grid", host.Name);
            Assert.Equal("{DynamicResource NagiFixedGameArtFrameStyle}", (string)host.Parent.Attribute("Style"));
            Assert.Equal("0", (string)host.Attribute("Opacity"));
            Assert.Equal("False", (string)host.Attribute("IsHitTestVisible"));
            Assert.Equal("False", (string)host.Attribute("Focusable"));
        }

        [Fact]
        public void ShadowsOverArtComeFromTheResourcesNagiCoreSwitches()
        {
            var constants = Keys(File.ReadAllText(Path.Combine(ThemeFolder(), "Constants.xaml")));
            foreach (var key in PerformanceEffects.Shadows) Assert.Contains(key + PerformanceEffects.ShadowSuffix, constants);

            foreach (var file in Directory.GetFiles(ThemeFolder(), "*.xaml", SearchOption.AllDirectories))
            {
                var xaml = File.ReadAllText(file);
                Assert.DoesNotMatch(@"<DropShadowEffect(?![^>]*x:Key)[^>]*Nagi(Background|GameLogoShadow)Color", xaml);
                foreach (Match use in Regex.Matches(xaml, @"\{DynamicResource (Nagi\w*Shadow\w*)\}"))
                    if (use.Groups[1].Value.EndsWith("Shadow")) Assert.Contains(use.Groups[1].Value, PerformanceEffects.Shadows);
            }
        }

        [Fact]
        public void ArtMasksComeFromTheResourcesNagiCoreSwitchesAndEveryFrameHasItsPerformanceFade()
        {
            var constants = Keys(File.ReadAllText(Path.Combine(ThemeFolder(), "Constants.xaml")));
            foreach (var key in PerformanceEffects.Masks)
            {
                Assert.Contains(key + PerformanceEffects.MaskSuffix, constants);
                Assert.DoesNotContain(key, constants);
            }

            var frames = 0;
            var fades = 0;
            foreach (var file in Directory.GetFiles(ThemeFolder(), "*.xaml", SearchOption.AllDirectories))
            {
                var xaml = File.ReadAllText(file);
                foreach (var key in PerformanceEffects.Masks) Assert.DoesNotContain("{StaticResource " + key + "}", xaml);
                frames += Regex.Matches(xaml, @"Style=""\{DynamicResource Nagi\w*GameArtFrameStyle\}""").Count;
                fades += Regex.Matches(xaml, @"Style=""\{DynamicResource NagiArtFadeStyle\}""").Count;
            }
            Assert.True(frames > 0);
            Assert.Equal(frames, fades);
        }

        [Fact]
        public void EveryPaletteFadeHasItsShapeAndOnlyPublishedFadesAreUsed()
        {
            var constants = Keys(File.ReadAllText(Path.Combine(ThemeFolder(), "Constants.xaml")));
            foreach (var key in PaletteFades.Keys) Assert.Contains(key + PaletteFades.ShapeSuffix, constants);

            foreach (var file in Directory.GetFiles(ThemeFolder(), "*.xaml", SearchOption.AllDirectories))
                foreach (Match use in Regex.Matches(File.ReadAllText(file), @"\{DynamicResource (Nagi\w*Fade)\}"))
                    Assert.Contains(use.Groups[1].Value, PaletteFades.Keys);
        }

        [Fact]
        public void ActivityCoverOnlyShowsTheTitleAfterAMissingResult()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
                var shelf = main.Elements().Single(e => (string)e.Attribute(x + "Key") == "NagiActivityShelfStyle");
                var tile = shelf.Descendants(main.Name.Namespace + "DataTemplate").Single();
                var template = (DataTemplate)XamlReader.Parse(new XElement(tile.Name,
                    new XAttribute(XNamespace.Xmlns + "x", x), tile.Elements()).ToString());
                var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 0, 255 }, 4);
                bitmap.Freeze();
                using (var ready = new ManualResetEventSlim())
                {
                    var loading = new ActivityCoverBinding(ready, new ActivityArtwork(bitmap));
                    var presenter = new ContentPresenter { Content = loading, ContentTemplate = template };
                    var window = new Window
                    {
                        Content = presenter, Width = 240, Height = 300, ShowActivated = false, ShowInTaskbar = false,
                        WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                    };
                    try
                    {
                        window.Show();
                        var title = Assert.IsType<TextBlock>(template.FindName("Placeholder", presenter));
                        var card = Assert.IsType<StackPanel>(template.FindName("ActivityTile", presenter));
                        Assert.Null(card.Tag);
                        Assert.Equal(Visibility.Collapsed, title.Visibility);
                        ready.Set();
                        var deadline = DateTime.UtcNow.AddSeconds(3);
                        while (card.Tag == null && DateTime.UtcNow < deadline) await Task.Delay(10);
                        Assert.Same(bitmap, Assert.IsType<ActivityArtwork>(card.Tag).Image);
                        Assert.Equal(Visibility.Collapsed, title.Visibility);

                        presenter.Content = new ActivityCoverBinding(ready, new ActivityArtwork(null)) { PreparedArtwork = new ActivityArtwork(null) };
                        presenter.UpdateLayout();
                        title = Assert.IsType<TextBlock>(template.FindName("Placeholder", presenter));
                        Assert.Equal(Visibility.Visible, title.Visibility);

                        presenter.Content = new ActivityCoverBinding(ready, new ActivityArtwork(bitmap)) { PreparedArtwork = new ActivityArtwork(bitmap) };
                        presenter.UpdateLayout();
                        card = Assert.IsType<StackPanel>(template.FindName("ActivityTile", presenter));
                        title = Assert.IsType<TextBlock>(template.FindName("Placeholder", presenter));
                        Assert.Same(bitmap, Assert.IsType<ActivityArtwork>(card.Tag).Image);
                        Assert.Equal(Visibility.Collapsed, title.Visibility);
                    }
                    finally
                    {
                        ready.Set();
                        window.Close();
                    }
                }
            });
        }

        public sealed class ActivityCoverBinding
        {
            private readonly ManualResetEventSlim ready;
            private readonly ActivityArtwork artwork;

            public ActivityCoverBinding(ManualResetEventSlim ready, ActivityArtwork artwork)
            {
                this.ready = ready;
                this.artwork = artwork;
            }

            public string Name => "Game";
            public string Caption => "1 hour";
            public object PreparedArtwork { get; set; } = DependencyProperty.UnsetValue;
            public ActivityArtwork Artwork => ready.Wait(TimeSpan.FromSeconds(3)) ? artwork : null;
        }

        [Theory]
        [InlineData("NagiSettingsContent", "NagiSettingsHints", HintPlace.SettingsSwitch)]
        [InlineData("NagiStoreSearch", "NagiHints", HintPlace.StoreSearchKeys)]
        public void HidingFooterHintsReleasesLayoutSpaceAndKeepsActionGlyphs(string gridName, string hintsKey, HintPlace place)
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var wpf = main.Name.Namespace;
                var source = main.Descendants(wpf + "Grid").Single(e => (string)e.Attribute(x + "Name") == gridName);
                var footer = new XElement(source.Elements(wpf + "ItemsControl")
                    .Single(e => (string)e.Attribute("ItemsSource") == "{DynamicResource " + hintsKey + "}"));
                footer.Attribute("Grid.ColumnSpan")?.Remove();
                footer.Attribute("ItemsPanel").Remove();
                footer.Attribute("ItemTemplate").Remove();
                var layout = (Grid)XamlReader.Parse(new XElement(wpf + "Grid",
                    source.Element(wpf + "Grid.RowDefinitions"), footer).ToString());
                var actionResources = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    new XAttribute(XNamespace.Xmlns + "sys", main.GetNamespaceOfPrefix("sys").NamespaceName),
                    main.Elements().Where(e => (string)e.Attribute(x + "Key") == "NagiMainActionStyle"
                        || (string)e.Attribute(x + "Key") == "NagiCompactActionHeight"));
                layout.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(actionResources.ToString()));
                layout.Resources["NagiHintsMargin"] = new Thickness(0, 0, 96, 32);
                var button = new Button { Content = "Play", Style = (Style)layout.Resources["NagiMainActionStyle"] };
                var footerBar = Assert.IsType<ItemsControl>(layout.Children[0]);
                Grid.SetRow(button, Grid.GetRow(footerBar) - 1);
                layout.Children.Add(button);
                var hints = new HintBar(layout.Resources, new LiveState());
                if (place == HintPlace.SettingsSwitch) hints.ShowSettings(place, false, null);
                else hints.Show(place);
                var size = new Size(960, 540);

                void Arrange()
                {
                    layout.Measure(size);
                    layout.Arrange(new Rect(size));
                }

                hints.Apply(new NagiSettings());
                Arrange();
                var footerRow = layout.RowDefinitions[Grid.GetRow(footerBar)];
                var heightWithHints = footerRow.ActualHeight;
                Assert.True(heightWithHints > 32);

                hints.Apply(new NagiSettings { ShowButtonHints = false, ButtonStyle = ButtonStyle.PlayStation });
                Arrange();
                Assert.Equal(Visibility.Collapsed, footerBar.Visibility);
                Assert.Equal(0, footerRow.ActualHeight);
                Assert.Equal(size.Height, layout.RowDefinitions[Grid.GetRow(button)].ActualHeight);
                var badge = Assert.IsType<Border>(button.Template.FindName("ActionBadge", button));
                Assert.Equal(Visibility.Visible, badge.Visibility);
                Assert.Equal(ButtonLabels.For(PadButton.A, ButtonStyle.PlayStation), Assert.IsType<TextBlock>(badge.Child).Text);

                hints.Apply(new NagiSettings());
                Arrange();
                Assert.Equal(Visibility.Visible, footerBar.Visibility);
                Assert.Equal(heightWithHints, footerRow.ActualHeight);
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void ScreenshotViewerFitsTheImageToTheWholeScreen()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                const string templateKey = "NagiScreenshotViewerTemplate";
                var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml"));
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var wpf = main.Root.Name.Namespace;
                var keys = new[] { "NagiMediaFooterShade", "NagiMediaFooterMargin", "NagiPictureViewerHintsStyle", templateKey };
                var resources = new XElement(wpf + "ResourceDictionary",
                    main.Root.Elements().Where(element => keys.Contains((string)element.Attribute(x + "Key"))));
                var dictionary = (ResourceDictionary)XamlReader.Parse(resources.ToString());
                var template = (DataTemplate)dictionary[templateKey];
                var viewer = (Grid)template.LoadContent();
                viewer.DataContext = new GamePageShots
                {
                    Viewed = new DrawingImage(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 160, 90))))
                };
                await Dispatcher.Yield(DispatcherPriority.Loaded);

                var screen = new Size(1920, 1080);
                viewer.Measure(screen);
                viewer.Arrange(new Rect(screen));
                var image = Assert.IsType<Image>(viewer.Children[0]);
                Assert.Equal(Colors.Black, Assert.IsType<SolidColorBrush>(viewer.Background).Color);
                Assert.Equal(Stretch.Uniform, image.Stretch);
                Assert.Equal(screen, image.RenderSize);

                var storeViewer = main.Descendants(wpf + "ContentPresenter")
                    .Single(element => (string)element.Attribute(x + "Name") == "NagiStoreScreenshotViewer");
                var mainView = main.Descendants(wpf + "Grid")
                    .Single(element => (string)element.Attribute(x + "Name") == "PART_ViewHost");
                Assert.Contains(storeViewer, mainView.ElementsAfterSelf());
                Assert.Equal("{StaticResource " + templateKey + "}", (string)storeViewer.Attribute("ContentTemplate"));
            });
        }

        [Theory]
        [InlineData("GameMenuPlayButtonTemplate", "Jouer", true)]
        [InlineData("GameMenuInstallButtonTemplate", "Installer", true)]
        [InlineData("GameMenuPlayButtonTemplate", "Play", false)]
        public void AchievementsUsesTheTrophyTemplateAndFollowsTheMainAction(string mainKey, string mainLabel, bool supported)
        {
            WallpaperTests.OnDispatcher(() =>
            {
                const string achievementsKey = "NagiGameMenuAchievementsTemplate";
                var xaml = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "GameMenu.xaml"));
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var trophyTemplate = xaml.Root.Elements().Single(element => (string)element.Attribute(x + "Key") == achievementsKey);
                Assert.Contains(trophyTemplate.Descendants(), element => (string)element.Attribute("Data") == "{DynamicResource NagiIconTrophy}");

                var host = new Border();
                var main = new DataTemplate();
                var achievements = new DataTemplate();
                var fields = new DataTemplate();
                var edit = new DataTemplate();
                host.Resources[mainKey] = main;
                host.Resources[achievementsKey] = achievements;
                host.Resources["GameMenuSetFieldsTemplate"] = fields;
                host.Resources["NagiEditImagesMenuTemplate"] = edit;
                var rows = new List<MenuRow>
                {
                    new MenuRow(null, mainLabel) { Template = main },
                    new MenuRow(null, "Edit fields") { Template = fields }
                };
                var opened = false;
                var closed = false;
                var model = new { CloseCommand = new RelayCommand(() => closed = true) };
                Action request = supported ? (Action)(() => opened = true) : null;

                Assert.True(PlayniteMain.AddGameMenuRows(model, rows, host, () => { }, request));
                Assert.Equal(supported ? new[] { main, achievements, fields, edit } : new[] { main, fields, edit },
                    rows.Select(row => row.Template));
                if (supported)
                {
                    Assert.Equal(Words.Say("Achievements"), rows[1].Label);
                    rows[1].Command.Execute(null);
                    Assert.True(opened);
                    Assert.True(closed);
                }

                return Task.CompletedTask;
            });
        }

        [Fact]
        public void ScreenshotSourceFollowsEditImagesAndKeepsTheParentMenuOpen()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var edit = new DataTemplate();
                var source = new DataTemplate();
                var fields = new DataTemplate();
                var host = new Border();
                host.Resources["GameMenuSetFieldsTemplate"] = fields;
                host.Resources["NagiEditImagesMenuTemplate"] = edit;
                host.Resources["NagiScreenshotSourceMenuTemplate"] = source;
                var rows = new List<MenuRow> { new MenuRow(null, "Edit fields") { Template = fields } };
                var opened = false;
                var closed = false;
                var model = new { CloseCommand = new RelayCommand(() => closed = true) };

                Assert.True(PlayniteMain.AddGameMenuRows(model, rows, host, () => { }, null, () => opened = true));
                Assert.Equal(new[] { fields, edit, source }, rows.Select(row => row.Template));
                rows[2].Command.Execute(null);
                Assert.True(opened);
                Assert.False(closed);
                return Task.CompletedTask;
            });
        }

        public sealed class MenuRow
        {
            public MenuRow(ICommand command, string label)
            {
                Command = command;
                Label = label;
            }

            public ICommand Command { get; }
            public string Label { get; }
            public DataTemplate Template { get; set; }
        }

        [Theory]
        [InlineData(MotionStyle.Fluid, 220, 0.91)]
        [InlineData(MotionStyle.Calm, 352, 0.91)]
        [InlineData(MotionStyle.Snappy, 121, 0.91)]
        [InlineData(MotionStyle.Reduced, 140, 1)]
        public void TheFilterChipRespondsToSelectionChanges(MotionStyle style, double duration, double startingScale)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                const string styleKey = "NagiFilterChipStyle";
                var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var dictionary = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    main.Elements().Single(e => (string)e.Attribute(x + "Key") == styleKey));
                var resources = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
                var model = new PageTabItem(GamePageTab.Overview, _ => { });
                var button = new Button { DataContext = model, Style = (Style)resources[styleKey] };
                var window = new Window
                {
                    Content = button, Width = 200, Height = 100, ShowActivated = false, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                var motion = new MotionPublisher(window.Resources);
                motion.Apply(new NagiSettings { Motion = style });
                try
                {
                    window.Show();
                    var tint = Assert.IsType<Border>(button.Template.FindName("NagiChipTint", button));
                    var face = Assert.IsType<Grid>(button.Template.FindName("NagiChipFace", button));
                    Assert.Equal(0, tint.Opacity);
                    model.IsCurrent = true;
                    motion.SelectChip(button, null, model);
                    Assert.Equal(duration, motion.Profile.Chip.TimeSpan.TotalMilliseconds);
                    Assert.Equal(0, tint.Opacity);
                    Assert.Equal(startingScale, face.RenderTransform.Value.M11, 3);
                    await Task.Delay(motion.Profile.Chip.TimeSpan + TimeSpan.FromMilliseconds(150));
                    Assert.Equal(0.34, tint.Opacity, 3);
                    Assert.Equal(1, face.RenderTransform.Value.M11);
                    model.IsCurrent = false;
                    motion.SelectChip(button, model, new object());
                    Assert.Equal(0, tint.Opacity, 3);
                }
                finally { window.Close(); }
            });
        }

        [Theory]
        [InlineData("en_US", "en-US")]
        [InlineData("fr_FR", "fr-CA")]
        public void QuickMenuLabelsFitOnOneLineWithAllSixPowerButtons(string language, string cultureName)
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var theme = ThemeFolder();
            var path = Path.Combine(Path.GetDirectoryName(theme), "NagiCore", "Localization", language + ".xaml");
            var labels = XDocument.Load(path).Root.Elements().ToDictionary(element => (string)element.Attribute(x + "Key"), element => element.Value);
            var culture = System.Globalization.CultureInfo.GetCultureInfo(cultureName);
            var font = new FontFamily(new Uri(theme + Path.DirectorySeparatorChar), "./Fonts/#Manrope");

            void Fits(double available, double size, FontWeight weight, params string[] keys)
            {
                var typeface = new Typeface(font, FontStyles.Normal, weight, FontStretches.Normal);
                foreach (var key in keys)
                {
                    var label = labels["NagiCoreText" + key];
                    var text = new FormattedText(label, culture, FlowDirection.LeftToRight, typeface, size, Brushes.White, 1.0);
                    Assert.True(text.Width <= available, label + " is wider than its Quick menu slot.");
                }
            }

            Fits(201, 20, FontWeights.ExtraBold, "Themes", "UpdateLibrary", "NagiSettings", "PlayniteSettings");
            Fits(201, 13, FontWeights.Regular, "PaletteAccentCorners", "FindNewAndRemovedGames", "LookScreensControls", "LanguageDisplayAudio", "Updating");
            Fits(85, 13, FontWeights.SemiBold, "QuickEndStream", "Sleep", "Restart", "ShutDown", "Desktop", "QuickExit");
        }

        [Fact]
        public void WizardPreferencesShowsTheCurrentWallpaperAndUsesItForGlass()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var theme = ThemeFolder();
                var main = XDocument.Load(Path.Combine(theme, "Views", "Main.xaml")).Root;
                var constants = XDocument.Load(Path.Combine(theme, "Constants.xaml")).Root;
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var keys = new[]
                {
                    "NagiWallpaperLayersTemplate", "NagiBackdropTemplate", "NagiGlassStyle", "NagiHintsPanel",
                    "NagiHintTemplate", "NagiSessionButtonStyle", "NagiDialogButtonStyle", "NagiWizardStepsPanel", "NagiWizardStepTemplate", "NagiMainActionStyle", "NagiCompactActionHeight",
                    "NagiWizardPreferencesTemplate"
                };
                var dictionary = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    new XAttribute(XNamespace.Xmlns + "sys", main.GetNamespaceOfPrefix("sys").NamespaceName),
                    main.Elements().Concat(constants.Elements()).Where(e => keys.Contains((string)e.Attribute(x + "Key"))));
                var resources = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
                var host = new ContentControl { Content = new object(), ContentTemplate = (DataTemplate)resources["NagiWizardPreferencesTemplate"] };
                var window = new Window
                {
                    Content = host, Width = 1920, Height = 1080, WindowStyle = WindowStyle.None, ShowActivated = false,
                    ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                window.Resources.MergedDictionaries.Add(resources);
                var wallpaper = new ImageBrush();
                window.Resources["NagiWallpaperLayerA"] = wallpaper;
                window.Resources["NagiBackgroundBrush"] = Brushes.MistyRose;
                try
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var backdrop = VisualTree.Named<Grid>(host, "NagiGlassBackdrop");
                    var surface = Assert.Single(VisualTree.Descendants(host).OfType<Border>(),
                        border => ReferenceEquals(border.Tag, backdrop));
                    Assert.True(surface.IsVisible);
                    var layers = VisualTree.Named<Control>(backdrop, "WallpaperLayers");
                    Assert.True(layers.IsVisible);
                    Assert.Same(wallpaper, VisualTree.Named<System.Windows.Shapes.Rectangle>(layers, "LayerA").Fill);
                    Assert.Same(Brushes.MistyRose, Assert.IsType<Grid>(VisualTreeHelper.GetParent(layers)).Background);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void ThemesTemplatesLinkGlassToThePickerAndItsPreviews()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var theme = ThemeFolder();
                var main = XDocument.Load(Path.Combine(theme, "Views", "Main.xaml")).Root;
                var constants = XDocument.Load(Path.Combine(theme, "Constants.xaml")).Root;
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var keys = new[]
                {
                    "NagiOverviewSummaryStyle", "NagiHintsPanel", "NagiHintTemplate", "NagiSettingChevronStyle",
                    "NagiSectionKeyStyle", "NagiCoverStyle", "NagiHomeArtVeilMask", "NagiThemeGridPanel",
                    "NagiThemeFocusRingStyle", "NagiThemeAppliedTemplate", "NagiThemePaletteStyle", "NagiThemeTileStyle",
                    "NagiWallpaperItemStyle", "NagiWallpaperGroupTemplate", "NagiThemeSectionPreviewTemplate",
                    "NagiThemeHomePreviewTemplate", "NagiWizardStepsPanel", "NagiWizardStepTemplate", "NagiThemesTemplate", "NagiGlassStyle", "NagiCardGlassStyle",
                    "NagiFocusRingBorder", "NagiThemeFocusRingRadius", "NagiFooterRowHeight", "NagiCompactActionHeight", "NagiMainActionStyle",
                    "NagiThemeTileTemplate"
                };
                var dictionary = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    new XAttribute(XNamespace.Xmlns + "sys", main.GetNamespaceOfPrefix("sys").NamespaceName),
                    main.Elements().Concat(constants.Elements()).Where(e => keys.Contains((string)e.Attribute(x + "Key"))));
                var resources = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
                var palette = Palette.Parse("nagi", "{}", null);
                var applied = new PaletteItem(palette) { IsApplied = true };
                var focused = new PaletteItem(Palette.Parse("night", "{}", null)) { IsFocused = true };
                var settings = ThemesScreen.TileRows.Concat(new[] { "NagiCoreTextVeil", "NagiCoreTextShuffleMyWallpapers" })
                    .Select(key => new ThemeTile(SettingRow.Info(key, "", () => ""))).ToList();
                var finished = false;
                var done = new ThemeTile(SettingRow.ActionRow(() => "Terminer", () => "", () => { }))
                {
                    Pick = new ActionCommand(() => finished = true)
                };
                settings.Add(done);
                var model = new ThemesModel(new[] { applied, focused }, settings) { FocusedPalette = focused };
                var host = new ContentControl { Content = model, ContentTemplate = (DataTemplate)resources["NagiThemesTemplate"] };
                var window = new Window
                {
                    Content = host, Width = 1920, Height = 1080, WindowStyle = WindowStyle.None, ShowActivated = false,
                    ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                window.Resources.MergedDictionaries.Add(resources);
                window.Resources["NagiSurfaceBrush"] = Brushes.SlateGray;
                window.Resources["NagiInkBrush"] = Brushes.White;
                window.Resources["NagiBackgroundBrush"] = Brushes.Black;
                window.Resources["NagiFooterHintsVisibility"] = Visibility.Visible;

                Button ButtonFor(object item) => VisualTree.Descendants(host).OfType<Button>()
                    .Single(button => button.IsVisible && ReferenceEquals(button.DataContext, item));

                Border[] GlassFor(Grid backdrop) => VisualTree.Descendants(host).OfType<Border>()
                    .Where(border => border.IsVisible && ReferenceEquals(border.Tag, backdrop)).ToArray();

                try
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var pickerBackdrop = VisualTree.Named<Grid>(host, "NagiGlassBackdrop");
                    Assert.Equal(2, GlassFor(pickerBackdrop).Length);
                    Assert.All(GlassFor(pickerBackdrop), border => Assert.Same(Brushes.SlateGray, border.Background));

                    var homePreview = VisualTree.Named<StackPanel>(host, "ThemePreview");
                    var homeBackdrop = VisualTree.Named<Grid>(homePreview, "NagiGlassBackdrop");
                    Assert.Same(Brushes.SlateGray, Assert.Single(GlassFor(homeBackdrop)).Background);

                    var paletteButton = ButtonFor(applied);
                    Assert.True(((Control)paletteButton.Template.FindName("Applied", paletteButton)).IsVisible);
                    Assert.False(((Border)paletteButton.Template.FindName("Ring", paletteButton)).IsVisible);
                    var focusedButton = ButtonFor(focused);
                    var ring = Assert.IsType<Border>(focusedButton.Template.FindName("Ring", focusedButton));
                    Assert.True(ring.IsVisible);
                    Assert.Equal(new Thickness(4), ring.BorderThickness);
                    Assert.Equal(new Thickness(-6), ring.Margin);
                    Assert.Equal(new CornerRadius(24), ring.CornerRadius);

                    model.Picker = new WallpaperPicker(new[] { palette }, palette.Id, "", new List<WallpaperSource>(),
                        new List<WallpaperSource>(), null, _ => { }, _ => { });
                    model.Preview.ShowsSection = true;
                    model.IsCustomizeStep = true;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                    var wallpaperButton = ButtonFor(model.Picker.Focused);
                    Assert.True(((Control)wallpaperButton.Template.FindName("Applied", wallpaperButton)).IsVisible);
                    var settingButton = ButtonFor(settings[0]);
                    var card = Assert.Single(VisualTree.Descendants(settingButton).OfType<Border>(),
                        border => Equals(border.Tag, GlassSurfaces.CardTag));
                    Assert.Same(Brushes.SlateGray, card.Background);
                    Assert.Same(pickerBackdrop, VisualTree.Named<ItemsControl>(host, "FirstThemeTileRow").Tag);
                    var settingFill = Assert.IsType<Border>(settingButton.Template.FindName("Fill", settingButton));
                    Assert.Equal(Colors.Transparent, ((SolidColorBrush)settingFill.Background).Color);
                    settings[0].IsFocused = true;
                    Assert.False(card.IsVisible);
                    Assert.Same(Brushes.White, settingFill.Background);
                    Assert.Same(Brushes.Black, ((TextBlock)settingButton.Template.FindName("Label", settingButton)).Foreground);
                    Assert.Same(Brushes.Black, ((TextBlock)settingButton.Template.FindName("Value", settingButton)).Foreground);
                    Assert.True(((Border)settingButton.Template.FindName("Ring", settingButton)).IsVisible);
                    settings[0].IsFocused = false;
                    Assert.True(card.IsVisible);
                    Assert.Equal(Colors.Transparent, ((SolidColorBrush)settingFill.Background).Color);

                    var doneButton = ButtonFor(done);
                    Assert.Same(resources["NagiMainActionStyle"], doneButton.Style);
                    Assert.Equal("Terminer", doneButton.Content);
                    var customize = VisualTree.Named<StackPanel>(host, "CustomizePreview");
                    var secondRow = VisualTree.Named<ItemsControl>(host, "SecondThemeTileRow");
                    var doneOrigin = doneButton.TranslatePoint(new Point(), customize);
                    Assert.Equal(customize.ActualWidth / 2, doneOrigin.X + doneButton.ActualWidth / 2, 3);
                    Assert.True(doneOrigin.Y > secondRow.TranslatePoint(new Point(0, secondRow.ActualHeight), customize).Y);
                    Assert.False(doneButton.Focusable);
                    var doneRing = Assert.IsType<Border>(doneButton.Template.FindName("Ring", doneButton));
                    var doneBadge = Assert.IsType<Border>(doneButton.Template.FindName("ActionBadge", doneButton));
                    Assert.False(doneRing.IsVisible);
                    Assert.Equal(Visibility.Collapsed, doneBadge.Visibility);
                    done.IsFocused = true;
                    Assert.True(doneRing.IsVisible);
                    Assert.Equal(Visibility.Collapsed, doneBadge.Visibility);
                    doneButton.Command.Execute(null);
                    Assert.True(finished);

                    var preview = VisualTree.Named<ContentControl>(host, "SectionPreview");
                    var previewBackdrop = VisualTree.Named<Grid>(preview, "NagiGlassBackdrop");
                    Assert.Equal(3, GlassFor(previewBackdrop).Length);
                    Assert.All(GlassFor(previewBackdrop), border => Assert.Same(Brushes.SlateGray, border.Background));

                    model.FirstSetup = true;
                    Assert.False(doneButton.IsVisible);
                }
                finally { window.Close(); }
            });
        }

        // Playnite parses each theme file on its own, after its default theme. A StaticResource therefore finds keys of
        // the same file or of the default theme, never a Nagi key from another file: that makes Playnite drop the theme.
        [Fact]
        public void NagiStaticResourcesStayInsideTheirFile()
        {
            var theme = ThemeFolder();
            var files = Directory.GetFiles(theme, "*.xaml", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                            && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar));

            foreach (var file in files)
            {
                var xaml = File.ReadAllText(file);
                var own = Keys(xaml);
                var missing = Regex.Matches(xaml, @"\{StaticResource\s+(Nagi[^\s}]*)\s*\}").Cast<Match>()
                    .Select(m => m.Groups[1].Value)
                    .Where(key => !own.Contains(key))
                    .Distinct()
                    .ToList();
                Assert.True(missing.Count == 0, $"{file.Substring(theme.Length + 1)} uses StaticResource {string.Join(", ", missing)} from another file");
            }
        }

        // Playnite only requires .NET Framework 4.6.2, and loose theme XAML is not compiled against it. These members came
        // with 4.7.1 or 4.8; on an older runtime the template fails to parse and fullscreen crashes on open.
        [Fact]
        public void ThemeXamlAvoidsMembersNewerThanNet462()
        {
            var newer = new[] { "HeadingLevel", "IsDialog", "LiveSetting", "PositionInSet", "SizeOfSet" };
            var theme = ThemeFolder();
            var files = Directory.GetFiles(theme, "*.xaml", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                            && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar));

            foreach (var file in files)
            {
                var used = Regex.Matches(File.ReadAllText(file), @"AutomationProperties\.(\w+)").Cast<Match>()
                    .Select(m => m.Groups[1].Value)
                    .Where(newer.Contains)
                    .Distinct()
                    .ToList();
                Assert.True(used.Count == 0, $"{file.Substring(theme.Length + 1)} uses AutomationProperties.{string.Join(", ", used)}, which needs .NET 4.7.1+");
            }
        }
    }
}
