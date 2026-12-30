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
        internal static string ThemeFolder()
        {
            for (var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var theme = Path.Combine(dir.FullName, "theme");
                if (File.Exists(Path.Combine(theme, "theme.yaml"))) return theme;
            }

            throw new DirectoryNotFoundException("No theme folder above the test output.");
        }

        [Fact]
        public void RecapUsesSharedControlsAndCollapsesWithoutCore()
        {
            var view = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "GameDetails.xaml"));
            XName name = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name";
            XElement Find(string key) => view.Descendants().Single(e => (string)e.Attribute(name) == key);
            foreach (var key in new[] { "NagiRecapCard", "NagiRecapDialog", GamePageModel.RecapNews })
                Assert.Contains("FallbackValue=Collapsed", (string)Find(key).Attribute("Visibility"));
            // The card is the way in: the action row keeps only Play and Game settings.
            Assert.DoesNotContain(view.Descendants(), e => (string)e.Attribute(name) == "NagiGamePageRecap");
            Assert.Equal(new[] { "NagiGamePageMain", "NagiGamePageGameMenu" },
                Find("Actions").Elements().Select(e => (string)e.Attribute(name)).ToArray());
            Assert.Equal("Button", Find("NagiRecapCard").Name.LocalName);
            Assert.Equal("{DynamicResource NagiGlassCardButtonStyle}", (string)Find("NagiRecapCard").Attribute("Style"));
            Assert.Contains("NagiDialogGlassStyle", Find("NagiRecapDialog").ToString());
            Assert.Equal("{DynamicResource NagiCompactMainActionStyle}", (string)Find(GamePageModel.RecapMain).Attribute("Style"));
            foreach (var key in new[] { GamePageModel.RecapTimeline, GamePageModel.RecapCaptures, GamePageModel.RecapNews,
                GamePageModel.RecapDismiss, GamePageModel.RecapBack })
                Assert.Equal("{DynamicResource NagiCompactGlassButtonStyle}", (string)Find(key).Attribute("Style"));
            foreach (var key in new[] { "NagiRecapPanel", "NagiRecapGroups", "NagiRecapDays" }) Find(key);
        }

        [Fact]
        public void SimilarGamesFollowDlcAndCollapseWithoutCore()
        {
            var view = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "GameDetails.xaml"));
            XName name = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name";
            var row = view.Descendants().Single(e => (string)e.Attribute(name) == "SimilarRow");
            Assert.Equal("DlcRow", (string)row.ElementsBeforeSelf().Last().Attribute(name));
            Assert.Contains("FallbackValue=Collapsed", (string)row.Attribute("Visibility"));
            var names = row.Descendants().Select(e => (string)e.Attribute(name)).ToList();
            Assert.Contains("NagiFocusLift", names);
            var ring = row.Descendants().Single(e => (string)e.Attribute(name) == "NagiFocusRing");
            Assert.Equal("{DynamicResource NagiFriendsRingStyle}", (string)ring.Attribute("Style"));
            Assert.Contains("NagiGamePageSimilar", names);
            Assert.Contains("Binding Picture", row.ToString());
            Assert.Contains("Binding Reason", row.ToString());
        }

        [Fact]
        public void FiveSimilarGamesLeaveRoomForTheFocusedArtworkAndRing()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var view = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "GameDetails.xaml"));
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var row = view.Descendants().Single(e => (string)e.Attribute(x + "Name") == "NagiGamePageSimilar");
                row.SetAttributeValue(XNamespace.Xmlns + "x", x.NamespaceName);
                var list = (ItemsControl)XamlReader.Parse(row.ToString());
                list.ItemsSource = Enumerable.Range(1, 5).Select(i => new { Name = "Game " + i }).ToArray();
                var host = new StackPanel { Children = { list } };
                var size = new Size(1920 - 2 * 96, 360);
                host.Measure(size);
                host.Arrange(new Rect(size));
                host.UpdateLayout();

                foreach (int index in new[] { 0, 2, 4 })
                {
                    var tile = (FrameworkElement)list.ItemContainerGenerator.ContainerFromIndex(index);
                    var button = VisualTree.Descendants(tile).OfType<Button>().Single();
                    var lift = (FrameworkElement)button.Template.FindName("NagiFocusLift", button);
                    lift.RenderTransform = new ScaleTransform(1.05, 1.05);
                    host.UpdateLayout();
                    var ring = new Rect(lift.RenderSize);
                    ring.Inflate(6, 6);
                    for (var parent = tile as Visual; parent != host; parent = VisualTreeHelper.GetParent(parent) as Visual)
                    {
                        var clip = VisualTreeHelper.GetClip(parent);
                        if (clip != null)
                            Assert.True(clip.Bounds.Contains(lift.TransformToAncestor(parent).TransformBounds(ring)),
                                $"{parent.GetType().Name} clips the focus ring on tile {index + 1}");
                    }
                }
                return Task.CompletedTask;
            });
        }

        [Theory]
        [InlineData("Main.xaml")]
        [InlineData("GameDetails.xaml")]
        public void SortPillArrowsUseTheSharedIconColor(string file)
        {
            var view = XDocument.Load(Path.Combine(ThemeFolder(), "Views", file));
            var arrows = view.Descendants().Where(e => (string)e.Attribute("Data") == "{DynamicResource NagiIconArrowUpDown}"
                && e.Ancestors().Any(a => (string)a.Attribute("Style") == "{DynamicResource NagiSortPillStyle}")).ToList();
            Assert.NotEmpty(arrows);
            foreach (var arrow in arrows)
            {
                Assert.Equal("{DynamicResource NagiIconStyle}", (string)arrow.Attribute("Style"));
                Assert.Null(arrow.Attribute("Stroke"));
            }
        }

        [Fact]
        public void SectionPillsAreSolidAccentUnderOnAccentLabels()
        {
            // NagiSectionStyle's current label is drawn in NagiOnAccentBrush, so every pill behind it is the solid accent.
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var view = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml"));
            foreach (var name in new[] { "NagiSectionPill", "NagiServicePill" })
            {
                var pill = view.Descendants().Single(e => (string)e.Attribute(x + "Name") == name);
                Assert.Equal("{DynamicResource NagiAccentBrush}", (string)pill.Attribute("Fill"));
                Assert.Null(pill.Attribute("Opacity"));
            }
            var style = view.Descendants().Single(e => (string)e.Attribute(x + "Key") == "NagiSectionStyle");
            foreach (var name in new[] { "SectionIconOn", "NagiSectionTextOn" })
            {
                var label = style.Descendants().Single(e => (string)e.Attribute(x + "Name") == name);
                Assert.Equal("{DynamicResource NagiOnAccentBrush}", (string)(label.Attribute("Foreground") ?? label.Attribute("Stroke")));
            }
        }

        [Fact]
        public void EveryChipRowMarksItsCurrentFilterWithTheSameSoftOutline()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var pills = new[] { "Main.xaml", "GameDetails.xaml" }
                .SelectMany(file => XDocument.Load(Path.Combine(ThemeFolder(), "Views", file)).Descendants())
                .Where(e => (string)e.Attribute(x + "Name") == "NagiChipPill").ToList();
            // Home, Library, Gallery, Store and the game page.
            Assert.Equal(5, pills.Count);
            foreach (var pill in pills)
            {
                Assert.Equal("{DynamicResource NagiChipOutlineStyle}", (string)pill.Attribute("Style"));
                Assert.Null(pill.Attribute("Fill"));
                Assert.Null(pill.Attribute("Opacity"));
            }
            var constants = XDocument.Load(Path.Combine(ThemeFolder(), "Constants.xaml")).Root;
            string Value(string key) => constants.Elements().Single(e => (string)e.Attribute(x + "Key") == key).Value;
            var outline = constants.Elements().Single(e => (string)e.Attribute(x + "Key") == "NagiChipOutlineStyle");
            string Setter(string property) => (string)outline.Elements().Single(e => (string)e.Attribute("Property") == property).Attribute("Value");
            Assert.Equal("Transparent", Setter("Fill"));
            Assert.Equal("{DynamicResource NagiAccentInkBrush}", Setter("Stroke"));
            Assert.Equal("{DynamicResource NagiSelectedOutlineThickness}", Setter("StrokeThickness"));
            Assert.Equal("{DynamicResource NagiSelectedOutlineOpacity}", Setter("Opacity"));
            Assert.True(double.Parse(Value("NagiSelectedOutlineThickness"), System.Globalization.CultureInfo.InvariantCulture) < 2);
            Assert.Equal(Value("NagiSelectedOutlineThickness"), Value("NagiSelectedOutlineBorder"));
            Assert.True(double.Parse(Value("NagiSelectedOutlineOpacity"), System.Globalization.CultureInfo.InvariantCulture) < 1);
        }

        [Fact]
        public void NoSelectionUsesTheOldAccentTint()
        {
            // Section pills are the solid accent; every other current tab or filter is the soft outline.
            foreach (var file in Directory.EnumerateFiles(ThemeFolder(), "*.xaml", SearchOption.AllDirectories))
                Assert.DoesNotContain("NagiSelectedTintOpacity", File.ReadAllText(file));
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var view = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml"));
            var guide = view.Descendants().Single(e => (string)e.Attribute(x + "Key") == "NagiGuideEditorTemplate");
            foreach (var tab in new[] { "Sections", "Layout" })
            {
                var setters = guide.Descendants().Where(e => e.Name.LocalName == "Setter" && (string)e.Attribute("TargetName") == tab).ToList();
                Assert.Contains(setters, s => (string)s.Attribute("Property") == "BorderBrush");
                Assert.Contains(setters, s => (string)s.Attribute("Property") == "Foreground" && (string)s.Attribute("Value") == "{DynamicResource NagiAccentInkBrush}");
                Assert.DoesNotContain(setters, s => (string)s.Attribute("Property") == "Background");
            }
            var preview = view.Descendants().Single(e => (string)e.Attribute(x + "Key") == "NagiThemeHomePreviewTemplate");
            Assert.Contains(preview.Descendants(), e => (string)e.Attribute("Background") == "{DynamicResource NagiAccentBrush}");
            Assert.Contains(preview.Descendants(), e => (string)e.Attribute("Foreground") == "{DynamicResource NagiOnAccentBrush}");
        }

        [Fact]
        public void SharedDialogTintsAreResolvedWhenThePaletteChanges()
        {
            foreach (var file in Directory.EnumerateFiles(ThemeFolder(), "*.xaml", SearchOption.AllDirectories))
            {
                var xaml = File.ReadAllText(file);
                Assert.DoesNotContain("{StaticResource NagiQuickSurfaceBrush}", xaml);
                Assert.DoesNotContain("{StaticResource NagiQuickEdgeBrush}", xaml);
            }
        }

        [Fact]
        public void HubPillUsesSharedCompactDimensionsAndAnOutsideFocusRing()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var resources = CollectionResources();
                resources["NagiFocusBrush"] = Brushes.White;
                resources["NagiAccentColor"] = Colors.Red;
                resources["NagiAccentInkColor"] = Colors.Red;
                resources["NagiOnFocusBrush"] = Brushes.Black;
                resources["NagiKeyA"] = "A";
                var actions = new Canvas { Resources = resources };
                var action = new Button { Content = "Add widget", Focusable = false };
                actions.Children.Add(action);
                action.Style = (Style)resources["NagiCompactGlassButtonStyle"];
                action.ApplyTemplate();
                var ring = (Border)action.Template.FindName("Ring", action);
                var glass = (Border)action.Template.FindName("Fill", action);
                var selection = (Border)action.Template.FindName("Selection", action);
                var label = (ContentPresenter)action.Template.FindName("GlassLabel", action);
                Assert.Equal(56d, action.Height);
                Assert.Equal(Visibility.Collapsed, ring.Visibility);
                action.Tag = "HubSelected";
                // GlassSurfaces applies a local background after the template has been selected.
                glass.Background = Brushes.DarkSlateGray;
                Assert.Equal(Visibility.Collapsed, ring.Visibility);
                Assert.True(ring.Margin.Left < 0);
                Assert.Same(Brushes.White, selection.Background);
                Assert.Equal(new CornerRadius(28), selection.CornerRadius);
                Assert.Same(Brushes.Black, label.GetValue(System.Windows.Documents.TextElement.ForegroundProperty));
                action.Tag = "HubTab";
                // The current tab: the chip rows' soft accent outline on the glass edge, its name in the accent.
                Assert.Null(selection.Background);
                var outline = Assert.IsType<SolidColorBrush>(glass.BorderBrush);
                Assert.Equal(Colors.Red, outline.Color);
                Assert.Equal(0.7, outline.Opacity, 2);
                Assert.Equal(new Thickness(1.5), glass.BorderThickness);
                Assert.Same(resources["NagiAccentInkBrush"], label.GetValue(System.Windows.Documents.TextElement.ForegroundProperty));
                Assert.Equal(Visibility.Collapsed, ring.Visibility);
                action.Tag = null;
                Assert.Null(selection.Background);
                Assert.Same(Brushes.DarkSlateGray, glass.Background);

                var play = HubScreen.PlayButton(actions, "Play", 310, () => { });
                play.ApplyTemplate();
                Assert.Same(resources["NagiMainActionStyle"], play.Style);
                var badge = (Border)play.Template.FindName("ActionBadge", play);
                Assert.Equal("A", ((TextBlock)badge.Child).Text);
                Assert.Equal(Visibility.Visible, badge.Visibility);
                // The card around the pill shows focus; the pill never adds a second ring.
                var playRing = (Border)play.Template.FindName("Ring", play);
                Assert.Equal(Visibility.Collapsed, playRing.Visibility);
                return Task.CompletedTask;
            });
        }

        internal static ResourceDictionary CollectionResources()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            XElement Load(string path) => XDocument.Load(Path.Combine(ThemeFolder(), path)).Root;
            var main = Load("Views/Main.xaml");
            var keys = new[] { "NagiIconStyle", "NagiShelfSelector", "NagiIconFilter", "NagiIconCollections", "NagiHoldRingTemplate",
                "NagiHintTemplate", "NagiKeyCapStyle", "NagiGlassStyle", "NagiCardGlassStyle", "NagiPillHeight",
                "NagiPillRadius", "NagiWallpaperLayersTemplate", "NagiBackdropTemplate", "NagiEmptyCollectionTemplate",
                "NagiCompactActionHeight", "NagiMainActionStyle", "NagiBodyText", "NagiLabelText", "NagiSectionHeadingText",
                "NagiTextBody", "NagiTextLabel", "NagiActionBadgeVisibility", "NagiCornerRadius",
                "NagiSectionBackButtonStyle", "NagiTitleText", "NagiTextTitle", "NagiHeadingText", "NagiTextHeading",
                "NagiFilterChipStyle", "NagiBadgePillStyle", "NagiCompactBadgePillStyle", "NagiSortPillStyle",
                "NagiGlassButtonStyle", "NagiCompactGlassButtonStyle", "NagiIconImage", "NagiGalleryPill", "NagiGalleryMediaTemplate",
                "NagiGalleryToolbarButton", "NagiThemeFocusRingStyle", "NagiGalleryTile", "NagiFocusScale",
                "NagiDialogButtonTemplate", "NagiDialogButtonStyle", "NagiDialogActionText", "NagiDialogGlassStyle",
                "NagiCaptionText", "NagiTextCaption", "NagiDisplayText", "NagiTextDisplay", "NagiHintsPanel",
                "NagiChipOutlineStyle", "NagiSelectedOutlineThickness", "NagiSelectedOutlineOpacity", "NagiSelectedOutlineBorder" };
            var root = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                new XAttribute(XNamespace.Xmlns + "sys", "clr-namespace:System;assembly=mscorlib"),
                Load("Constants.xaml").Elements().Concat(Load("Media.xaml").Elements()).Concat(Load("Views/GameMenu.xaml").Elements()).Concat(main.Elements())
                    .Where(e => keys.Contains((string)e.Attribute(x + "Key"))));
            var heading = main.Descendants().Single(e => (string)e.Attribute(x + "Name") == "NagiLibraryHeading");
            root.Add(new XElement(main.Name.Namespace + "DataTemplate", new XAttribute(x + "Key", "LibraryRow"), heading));
            var resources = (ResourceDictionary)XamlReader.Parse(root.ToString());
            resources["NagiKeyY"] = "F";
            resources["NagiInkBrush"] = Brushes.White;
            resources["NagiAccentBrush"] = Brushes.CornflowerBlue;
            resources["NagiAccentInkBrush"] = Brushes.RoyalBlue;
            resources["NagiIconSize"] = 24d;
            resources["NagiFooterHintsVisibility"] = Visibility.Visible;
            return resources;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void LibraryKeepsTheSelectorCapturesAndSortFixedWhileTheChipsScroll(bool personal)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var resources = CollectionResources();
                var shortcut = GalleryScreen.CreateShortcut();
                var chips = Enumerable.Range(0, 16).Select(i =>
                {
                    var chip = new FilterChip(i.ToString(), new string('W', 40), null, null, null) { Count = i };
                    if (personal) chip.UseCollectionIcon(i - 1);
                    return chip;
                }).ToList();
                var row = new ContentControl
                {
                    Resources = resources, ContentTemplate = (DataTemplate)resources["LibraryRow"],
                    Content = new { CapturesButton = shortcut, Chips = chips, SortOrder = "Last played",
                        Selector = new { Visible = Visibility.Visible, Personal = personal, HoldDash = (DoubleCollection)null } }
                };
                var size = new Size(1280, 480);
                void Layout()
                {
                    row.Measure(size);
                    row.Arrange(new Rect(size));
                    row.UpdateLayout();
                }
                Layout();
                var viewport = VisualTree.Named<ScrollViewer>(row, "NagiPresetViewport");
                var counter = VisualTree.Named<Border>(row, "NagiPresetPosition");
                var sort = VisualTree.Named<Button>(row, "NagiLibrarySortLabel");
                var mode = VisualTree.Named<System.Windows.Shapes.Path>(row, "ModeIcon");
                var suffix = VisualTree.Named<TextBlock>(row, "ChipCount");
                Assert.Equal(" · 0", suffix.Text);
                Assert.Equal(Visibility.Visible, suffix.Visibility);
                Assert.Same(resources[personal ? "NagiIconCollections" : "NagiIconFilter"], mode.Data);
                VisualTree.Named<TextBlock>(row, "NagiPresetNumber").Text = LibraryScreen.PresetPosition(7, 16, viewport.ExtentWidth, viewport.ViewportWidth);
                counter.Visibility = Visibility.Visible;
                Layout();
                double X(FrameworkElement element) => element.TranslatePoint(new Point(), row).X;
                Assert.Equal(Visibility.Collapsed, shortcut.Visibility);
                var available = viewport.ViewportWidth;
                shortcut.Visibility = Visibility.Visible;
                Layout();
                Assert.True(shortcut.Focusable);
                Assert.Same(resources["NagiGalleryToolbarButton"], shortcut.Style);
                var pill = VisualTree.Named<Border>(shortcut, "Pill");
                Assert.Same(VisualTree.Named<Border>(sort, "Pill").Style, pill.Style);
                Assert.Equal(new Thickness(16, 0, 16, 0), pill.Padding);
                Assert.Equal(new Thickness(-6), VisualTree.Named<Border>(shortcut, "Ring").Margin);
                var label = VisualTree.Descendants(shortcut).OfType<TextBlock>().Single();
                Assert.Equal("Captures", label.Text);
                Assert.Equal(16, label.FontSize);
                var image = VisualTree.Descendants(shortcut).OfType<System.Windows.Shapes.Path>().Single();
                Assert.Same(resources["NagiIconImage"], image.Data);
                Assert.Null(shortcut.ToolTip);
                Assert.Equal("Captures", System.Windows.Automation.AutomationProperties.GetName(shortcut));
                var arrow = VisualTree.Descendants(sort).OfType<System.Windows.Shapes.Path>().Single();
                foreach (var ink in new[] { Brushes.White, Brushes.Black })
                {
                    resources["NagiInkBrush"] = ink;
                    Layout();
                    Assert.Same(ink, label.Foreground);
                    Assert.Same(ink, image.Stroke);
                    Assert.Same(ink, arrow.Stroke);
                    Assert.Same(ink, mode.Stroke);
                    Assert.Same(ink, VisualTree.Named<TextBlock>(row, "ChipText").Foreground);
                    Assert.Same(resources["NagiAccentInkBrush"], VisualTree.Named<TextBlock>(row, "ChipTextOn").Foreground);
                }
                Assert.Equal(36, shortcut.ActualHeight);
                Assert.Equal(8, X(label) - X(image) - image.ActualWidth, 3);
                Assert.True(X(label) + label.ActualWidth <= X(shortcut) + shortcut.ActualWidth - pill.Padding.Right);
                Assert.Equal(sort.ActualHeight, shortcut.ActualHeight);
                Assert.Equal(12, X(sort) - X(shortcut) - shortcut.ActualWidth, 3);
                Assert.Equal(shortcut.ActualWidth + 12, available - viewport.ViewportWidth, 3);
                var fixedParts = new FrameworkElement[] { shortcut, mode, counter, sort };
                var before = fixedParts.Select(X).ToArray();
                Assert.True(X(shortcut) + shortcut.ActualWidth < X(sort));
                Assert.True(X(mode) + mode.ActualWidth < X(viewport));
                Assert.True(viewport.ViewportWidth >= 320);
                Assert.True(X(viewport) + viewport.ActualWidth <= X(counter));
                Assert.True(X(counter) + counter.ActualWidth < X(shortcut));
                viewport.ScrollToRightEnd();
                await Dispatcher.Yield(DispatcherPriority.Loaded);
                Layout();
                Assert.True(viewport.HorizontalOffset > 0);
                Assert.Equal(before, fixedParts.Select(X).ToArray());
            });
        }

        [Fact]
        public void CapturesUsesTheSectionHeaderAndReturnsToItsOriginWithOrWithoutTheShortcut()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var canvas = new Grid { Name = "NagiGalleryCanvas", Width = 1920, Height = 1080 };
                var host = new Grid { Name = "NagiGalleryHost", Children = { canvas }, Visibility = Visibility.Collapsed };
                var root = new Grid { Children = { host, new ContentControl { Name = "NagiGalleryViewer" } } };
                var window = new Window { Content = root, Resources = CollectionResources(), ShowActivated = false,
                    ShowInTaskbar = false, Left = -10000, Top = -10000 };
                var motion = new MotionPublisher(window.Resources);
                motion.Apply(new NagiSettings());
                var files = new List<GalleryFile>();
                var gallery = new GalleryScreen(motion, token => Task.FromResult(files));
                int games = 0, top = 0, home = 0;
                gallery.Changed = () => { };
                gallery.RestoreGames = () => games++;
                gallery.FocusTopBar = () => top++;
                void Press(PadButton button) => gallery.Handle(new NagiInput(button, ButtonGrammar.ActionFor(button),
                    InputKind.Press, InputSource.Controller));
                try
                {
                    window.Show();
                    var shortcut = gallery.Attach(window, null);
                    Assert.NotNull(shortcut);
                    root.Children.Add(shortcut);
                    gallery.FocusShortcut();
                    Assert.False(gallery.Active);
                    gallery.Enter(NagiScreen.Home, () => home++);
                    canvas.UpdateLayout();
                    var back = VisualTree.Descendants(canvas).OfType<Button>()
                        .Single(b => b.Style == window.Resources["NagiSectionBackButtonStyle"]);
                    Assert.False(back.Focusable);
                    Assert.Equal("Home", back.Content);
                    Assert.Equal(new Point(96, 28), back.TranslatePoint(new Point(), canvas));
                    var title = VisualTree.Descendants(canvas).OfType<TextBlock>().Single(t => t.Text == "Captures");
                    Assert.Equal(64, title.FontSize);
                    Assert.Equal(new Point(96, 100), title.TranslatePoint(new Point(), canvas));
                    back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(1, home);
                    Assert.False(gallery.Active);

                    Assert.True(gallery.ShowShortcut(true));
                    gallery.FocusShortcut();
                    Press(PadButton.Up);
                    Assert.Equal(1, top);
                    gallery.FocusShortcut();
                    Press(PadButton.Down);
                    Assert.Equal(1, games);
                    var owner = new CaptureGame { Id = Guid.NewGuid(), Name = "Sample" };
                    for (int i = 0; i < 12; i++)
                        files.Add(new GalleryFile(owner, new Capture("missing-" + i, CaptureKind.Screenshot,
                            DateTime.Today.AddDays(-(i / 4)).AddMinutes(4 - i % 4)), true));
                    gallery.FocusShortcut();
                    Press(PadButton.A);
                    Assert.True(gallery.Open);
                    Assert.Equal("Library", back.Content);
                    Press(PadButton.Up);
                    Assert.Equal(1, top);
                    canvas.UpdateLayout();
                    var backdrop = VisualTree.Named<Grid>(host, "NagiCardBackdrop");
                    Assert.Same(window.Resources["NagiBackdropTemplate"], Assert.IsType<Control>(backdrop.Children[0]).Template);
                    var controls = VisualTree.Descendants(canvas).OfType<Button>()
                        .Where(b => b.Style == window.Resources["NagiGalleryToolbarButton"]).ToList();
                    Assert.Equal(2, controls.Count);
                    foreach (var control in controls)
                    {
                        Assert.Equal(36, control.ActualHeight);
                        Assert.Same(window.Resources["NagiSortPillStyle"], VisualTree.Named<Border>(control, "Pill").Style);
                        Assert.Equal(16, VisualTree.Descendants(control).OfType<TextBlock>().Single().FontSize);
                        Assert.Same(window.Resources["NagiInkBrush"], VisualTree.Descendants(control).OfType<System.Windows.Shapes.Path>().Single().Stroke);
                    }
                    CheckGalleryRows(canvas, 0);
                    Press(PadButton.Down);
                    Press(PadButton.Down);
                    canvas.UpdateLayout();
                    CheckGalleryRows(canvas, 4);
                    Press(PadButton.Y);
                    Press(PadButton.B);
                    Assert.True(gallery.Open);
                    Press(PadButton.B);
                    Assert.False(gallery.Active);
                    Assert.Equal(2, games);
                    gallery.FocusShortcut();
                    Assert.True(gallery.ShowShortcut(false));
                    Assert.False(gallery.Active);
                    Assert.Equal(Visibility.Collapsed, shortcut.Visibility);
                }
                finally { window.Close(); }
                return Task.CompletedTask;
            });
        }

        private static void CheckGalleryRows(Grid canvas, int first)
        {
            var card = VisualTree.Descendants(canvas).OfType<Border>().Single(b => Equals(b.Tag, GlassSurfaces.CardTag));
            var grid = Assert.IsType<Grid>(card.Child);
            Assert.Null(grid.OpacityMask);
            Assert.Equal(2, grid.Children.OfType<TextBlock>().Count());
            var tiles = grid.Children.OfType<Button>().Where(b => b.IsVisible).ToList();
            Assert.Equal(Enumerable.Range(first, 8).Select(i => "missing-" + i), tiles.Select(b => (string)b.Tag));
            foreach (var button in tiles)
            {
                var lift = VisualTree.Named<Grid>(button, "NagiFocusLift");
                double scale = (double)button.FindResource("NagiFocusScale");
                lift.RenderTransform = new ScaleTransform(scale, scale);
                var ring = new Rect(lift.RenderSize);
                ring.Inflate(6, 6);
                var bounds = lift.TransformToAncestor(card).TransformBounds(ring);
                Assert.True(new Rect(card.RenderSize).Contains(bounds), $"Focus ring outside glass on {button.Tag}");
                for (Visual parent = button; parent != card; parent = (Visual)VisualTreeHelper.GetParent(parent))
                {
                    var clip = VisualTreeHelper.GetClip(parent);
                    if (clip != null) Assert.True(clip.Bounds.Contains(lift.TransformToAncestor(parent).TransformBounds(ring)));
                }
            }
        }

        [Fact]
        public void ShelfSelectorShowsTheModeAndSharesTheLibraryHoldRingWithoutMovingTheChips()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var resources = CollectionResources();
                var selector = new ShelfSelector();
                var toggle = new ContentControl { ContentTemplate = (DataTemplate)resources["NagiShelfSelector"], Content = selector };
                var hint = new ContentControl { ContentTemplate = (DataTemplate)resources["NagiHintTemplate"],
                    Content = new Hint("F", "NagiCoreTextFilterView") };
                var row = new StackPanel { Resources = resources, Children = { toggle, hint } };
                void Layout()
                {
                    row.Measure(new Size(640, 160));
                    row.Arrange(new Rect(0, 0, 640, 160));
                    row.UpdateLayout();
                }
                Layout();
                var width = toggle.DesiredSize.Width;
                Assert.InRange(width, 80, 125);
                Assert.Same(resources["NagiIconFilter"], VisualTree.Named<System.Windows.Shapes.Path>(toggle, "ModeIcon").Data);
                Assert.Contains(VisualTree.Descendants(toggle).OfType<Border>(), b => b.Width == 1 && b.Height > 0);
                Assert.NotNull(VisualTree.Named<Grid>(hint, "HoldRing"));
                var ring = VisualTree.Named<Grid>(toggle, "HoldRing");
                Assert.Equal(Visibility.Collapsed, ring.Visibility);
                selector.SetHoldProgress(Hint.RingFor(0.5));
                await Dispatcher.Yield(DispatcherPriority.Loaded);
                Layout();
                Assert.Equal(Visibility.Visible, ring.Visibility);
                Assert.Equal(selector.HoldDash, ring.Children.OfType<System.Windows.Shapes.Ellipse>().Last().StrokeDashArray);
                Assert.Equal(width, toggle.DesiredSize.Width);
                selector.SetHoldProgress(null);
                toggle.Content = ShelfSelector.CollectionPreview();
                await Dispatcher.Yield(DispatcherPriority.Loaded);
                Layout();
                Assert.Same(resources["NagiIconCollections"], VisualTree.Named<System.Windows.Shapes.Path>(toggle, "ModeIcon").Data);
                Assert.Equal(width, toggle.DesiredSize.Width);
                resources["NagiFooterHintsVisibility"] = Visibility.Collapsed;
                Layout();
                Assert.InRange(toggle.DesiredSize.Width, 44, width - 20);
            });
        }

        [Theory]
        [InlineData("en", -1, "No favorites yet", "A")]
        [InlineData("fr", -1, "Pas encore de favoris", "Enter")]
        [InlineData("en", 4, "This collection is empty", "Enter")]
        [InlineData("fr", 4, "Cette collection est vide", "A")]
        public void EmptyCollectionCardFitsTheTopShelfAndUsesTheSelectedIcon(string language, int icon, string title, string prompt)
        {
            WallpaperTests.OnDispatcher(() =>
            {
                Words.Use(language);
                try
                {
                    var resources = CollectionResources();
                    resources["NagiKeyA"] = prompt;
                    var model = new HomeModel();
                    var opens = 0;
                    model.Selector.Connect(null, () => { }, () => opens++);
                    var id = icon == -1 ? Guid.Empty : Guid.NewGuid();
                    var tab = new ShelfTab(id.ToString(), "Games", ShelfSelector.EmptyTitleKey(id), null, null, null);
                    tab.UseCollectionIcon(icon);
                    model.Selector.EmptyCollection = tab;
                    model.EmptyMessage = tab.EmptyMessage;
                    var host = new ContentControl
                    {
                        Resources = resources, Content = model, ContentTemplate = (DataTemplate)resources["NagiEmptyCollectionTemplate"]
                    };
                    host.Measure(new Size(420, double.PositiveInfinity));
                    Assert.InRange(host.DesiredSize.Height, 140, new HomeShelfLayout(HomeLayout.TopShelf, false).CoversHeight);
                    host.Arrange(new Rect(host.DesiredSize));
                    host.UpdateLayout();
                    var parts = VisualTree.Descendants(host).ToList();
                    Assert.Same(CollectionIcons.At(icon), Assert.Single(parts.OfType<System.Windows.Shapes.Path>()).Data);
                    var labels = parts.OfType<TextBlock>().ToList();
                    Assert.Equal(20, labels.Single(t => t.Text == title).FontSize);
                    Assert.Equal(16, labels.Single(t => t.Text == tab.EmptyDescription).FontSize);
                    Assert.Contains(labels, t => t.Text == prompt);
                    var button = Assert.Single(parts.OfType<Button>());
                    Assert.Equal(Words.Say("NagiCoreTextManageCollections"), button.Content);
                    Assert.True(button.ActualWidth <= host.ActualWidth - 48);
                    button.Command.Execute(null);
                    Assert.Equal(1, opens);
                }
                finally { Words.Use("en"); }
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void CollectionManagerPlacesBothGlassPanelsOverTheSettingsBackdrop()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var host = new Grid { Resources = CollectionResources() };
                new CollectionManager(null, null, null, null, null).Attach(host);
                host.Measure(new Size(1280, 720));
                host.Arrange(new Rect(0, 0, 1280, 720));
                var backdrop = VisualTree.Named<Grid>(host, "NagiCardBackdrop");
                Assert.Same(host.Resources["NagiBackdropTemplate"], Assert.IsType<Control>(backdrop.Children[0]).Template);
                var panels = VisualTree.Descendants(host).OfType<Border>().Where(b => Equals(b.Tag, "NagiCardGlass")).ToList();
                Assert.Equal(2, panels.Count);
                Assert.All(panels, panel => Assert.True(panel.ActualHeight > 700));
                return Task.CompletedTask;
            });
        }

        [Theory]
        [InlineData("NagiCoreTextSettings", 0)]
        [InlineData("NagiCoreTextHome", 6)]
        [InlineData("NagiCoreTextLibrary", 0)]
        [InlineData("NagiCoreTextGameSettings", 6)]
        [InlineData("NagiCoreTextManageCollections", 0)]
        public void CollectionHeaderAndDetailsFollowThePageAndGameCount(string backKey, int count)
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var host = new Grid { Resources = CollectionResources() };
                var manager = new CollectionManager(null, null, null, null, null);
                manager.Attach(host);
                var returned = false;
                manager.PageHeader(backKey, "Page title", () => returned = true);
                manager.BuildListPanel("Favorites", count);
                var size = new Size(1920, 1080);
                void Layout()
                {
                    host.Measure(size);
                    host.Arrange(new Rect(size));
                    host.UpdateLayout();
                }
                Layout();
                var parts = VisualTree.Descendants(host).ToList();
                var back = parts.OfType<Button>().Single(b => b.Style == host.Resources["NagiSectionBackButtonStyle"]);
                Assert.Equal(new Point(96, 28), back.TranslatePoint(new Point(), host));
                Assert.Equal(60, back.ActualHeight);
                Assert.False(back.Focusable);
                Assert.Equal("‹ " + Words.Say(backKey), VisualTree.Descendants(back).OfType<TextBlock>().Single().Text);
                var title = parts.OfType<TextBlock>().Single(t => t.Text == "Page title");
                Assert.Equal(64, title.FontSize);
                Assert.Equal(new Point(96, 100), title.TranslatePoint(new Point(), host));
                back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(returned);

                var panels = parts.OfType<Border>().Where(b => Equals(b.Tag, "NagiCardGlass")).ToList();
                Assert.Equal(552, panels[0].ActualWidth);
                Assert.Equal(96 + 552 + 36, panels[1].TranslatePoint(new Point(), host).X);
                Assert.Equal(100 + title.ActualHeight + 24, panels[1].TranslatePoint(new Point(), host).Y, 2);
                var panel = (Grid)panels[1].Child;
                Assert.Equal(count == 0 ? 3 : 4, panel.RowDefinitions.Count);
                Assert.Single(parts.OfType<Button>(), b => (b.Content as TextBlock)?.Text == "+  Add games");
                if (count == 0)
                {
                    Assert.Single(parts.OfType<TextBlock>(), t => t.Text == "No games yet");
                    Assert.DoesNotContain(parts.OfType<TextBlock>(), t => t.Text == "Add games");
                    Assert.True(panel.RowDefinitions[2].Height.IsStar);
                }
                else
                {
                    var tiles = parts.OfType<System.Windows.Controls.Primitives.UniformGrid>().Single(g => g.Rows == 2);
                    for (var i = 0; i < count; i++)
                        tiles.Children.Add(new Border { Width = 256, Height = 256, Margin = new Thickness(12) });
                    Layout();
                    var details = panel.Children.OfType<Border>().Single(b => Grid.GetRow(b) == 3);
                    Assert.Equal(88, details.ActualHeight);
                    var last = (Border)tiles.Children[count - 1];
                    Assert.True(last.TranslatePoint(new Point(0, last.ActualHeight), panel).Y + 10 < details.TranslatePoint(new Point(), panel).Y);
                }
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void CollectionCoversUseTheSharedFocusMotion()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml"));
            var style = main.Descendants().Single(e => (string)e.Attribute(x + "Key") == "NagiCollectionCoverButton");
            var lift = style.Descendants().Single(e => (string)e.Attribute(x + "Name") == MotionPublisher.LiftPartName);
            Assert.Contains(lift.Descendants(), e => e.Name.LocalName == "ScaleTransform");
            foreach (var part in new[] { MotionPublisher.RingPartName, MotionPublisher.ShadowPartName, MotionPublisher.SheenPartName })
                Assert.Contains(lift.Descendants(), e => (string)e.Attribute(x + "Name") == part);
        }

        [Fact]
        public void MouseHighlightsAndTooltipsFollowTheInputRouter()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var resource = "{DynamicResource " + Nagi.Core.MouseFeedback.Key + "}";
            foreach (var file in Directory.GetFiles(ThemeFolder(), "*.xaml", SearchOption.AllDirectories))
            {
                var elements = XDocument.Load(file).Descendants().ToList();
                foreach (var owner in elements.Where(e => e.Attribute("ToolTip") != null))
                    Assert.Equal(resource, (string)owner.Attribute("ToolTipService.IsEnabled"));
                foreach (var hover in elements.Where(e => (string)e.Attribute("Property") == "IsMouseOver"))
                {
                    Assert.Equal("Condition", hover.Name.LocalName);
                    var gate = hover.Parent.Elements().Single(e => (string)e.Attribute("Property") == "ToolTipService.IsEnabled");
                    var template = hover.Ancestors().First(e => e.Name.LocalName == "ControlTemplate");
                    var root = template.Elements().First();
                    Assert.Equal((string)root.Attribute(x + "Name"), (string)gate.Attribute("SourceName"));
                    Assert.Equal(resource, (string)root.Attribute("ToolTipService.IsEnabled"));
                }
            }
        }

        private static string[] Keys(string xaml) =>
            Regex.Matches(xaml, @"x:Key=""([^""]+)""").Cast<Match>().Select(m => m.Groups[1].Value).ToArray();

        [Fact]
        public void LibraryKeepsPlayniteCoversVisibleWithoutCore()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var constants = XDocument.Load(Path.Combine(ThemeFolder(), "Constants.xaml"));
            var template = XDocument.Load(Path.Combine(ThemeFolder(), "DerivedStyles", "ListGameItemStyle.xaml"));
            var native = template.Descendants().Single(e => (string)e.Attribute(x + "Name") == "NagiLibraryNativeCover");
            Assert.Equal("ContentPresenter", native.Name.LocalName);
            Assert.Equal("{DynamicResource NagiLibraryNativeCoverVisibility}", (string)native.Attribute("Visibility"));
            Assert.Equal("Visible", constants.Root.Elements().Single(e =>
                (string)e.Attribute(x + "Key") == "NagiLibraryNativeCoverVisibility").Value);
        }

        [Fact]
        public void OpaqueLibraryArtDrawsItsCornersAndNativeArtRestoresTheSharedClip()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                XNamespace design = "http://schemas.microsoft.com/expression/blend/2008";
                var xaml = XDocument.Load(Path.Combine(ThemeFolder(), "DerivedStyles", "ListGameItemStyle.xaml"));
                xaml.Descendants().Attributes(design + "DataContext").Remove();
                var resources = (ResourceDictionary)XamlReader.Parse(xaml.Root.ToString());
                var item = new ListBoxItem { Style = (Style)resources["ListGameItemStyle"] };
                item.Resources["NagiLibraryNativeCoverVisibility"] = Visibility.Collapsed;
                item.Resources["NagiCornerRadius"] = new CornerRadius(12);
                item.Resources["NagiCornerSize"] = 12.0;
                item.Resources["NagiLibraryCoverRect"] = new Rect(0, 0, 64, 64);
                item.Resources["NagiSurfaceBrush"] = Brushes.Red;
                item.ApplyTemplate();
                var art = (Border)item.Template.FindName("NagiLibrarySquareArt", item);
                var native = (ContentPresenter)item.Template.FindName("NagiLibraryNativeCover", item);
                var face = (Grid)item.Template.FindName("Face", item);
                var underlay = (Border)item.Template.FindName("CoverBase", item);
                Assert.Same(Brushes.Red, underlay.Background);
                art.Background = Brushes.Blue;
                Assert.Null(underlay.Background);
                Assert.Null(face.Clip);
                Assert.True(art.IsHitTestVisible);
                Assert.Equal(new CornerRadius(12), art.CornerRadius);
                item.Measure(new Size(64, 64));
                item.Arrange(new Rect(0, 0, 64, 64));
                item.UpdateLayout();
                var pixels = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
                pixels.Render(item);
                var sample = new byte[4];
                pixels.CopyPixels(new Int32Rect(0, 0, 1, 1), sample, 4, 0);
                Assert.Equal(0, sample[3]);
                pixels.CopyPixels(new Int32Rect(32, 32, 1, 1), sample, 4, 0);
                Assert.Equal(255, sample[0]);

                native.Visibility = Visibility.Visible;
                Assert.IsType<RectangleGeometry>(face.Clip);
                Assert.Same(Brushes.Red, underlay.Background);
                Assert.False(art.IsHitTestVisible);
                Assert.Equal(new CornerRadius(0), art.CornerRadius);
                native.ClearValue(UIElement.VisibilityProperty);
                item.Resources["NagiCornerRadius"] = new CornerRadius(4);
                Assert.Equal(new CornerRadius(4), art.CornerRadius);
                art.ClearValue(Border.BackgroundProperty);
                Assert.Same(Brushes.Red, underlay.Background);
                await Dispatcher.Yield(DispatcherPriority.Background);
            });
        }

        [Fact]
        public void HiddenPlayniteCoverReleasesItsContentAndRestoresTheCurrentItem()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                XNamespace design = "http://schemas.microsoft.com/expression/blend/2008";
                var xaml = XDocument.Load(Path.Combine(ThemeFolder(), "DerivedStyles", "ListGameItemStyle.xaml"));
                xaml.Descendants().Attributes(design + "DataContext").Remove();
                var resources = (ResourceDictionary)XamlReader.Parse(xaml.Root.ToString());
                var item = new ListBoxItem { Style = (Style)resources["ListGameItemStyle"], Content = "First" };
                item.Resources["NagiLibraryNativeCoverVisibility"] = Visibility.Visible;
                item.ApplyTemplate();
                var cover = (ContentPresenter)item.Template.FindName("NagiLibraryNativeCover", item);
                var template = new DataTemplate();
                item.ContentTemplate = template;
                Assert.Equal("First", cover.Content);
                Assert.Same(template, cover.ContentTemplate);

                item.Resources["NagiLibraryNativeCoverVisibility"] = Visibility.Collapsed;
                item.Content = "Second";
                Assert.Null(cover.Content);
                Assert.Null(cover.ContentTemplate);

                cover.Visibility = Visibility.Visible;
                Assert.Equal("Second", cover.Content);
                Assert.Same(template, cover.ContentTemplate);
                cover.ClearValue(UIElement.VisibilityProperty);
                Assert.Null(cover.Content);
                item.ContentTemplate = null;
                item.ContentTemplateSelector = new DataTemplateSelector();
                Assert.Null(cover.ContentTemplateSelector);
                item.Resources["NagiLibraryNativeCoverVisibility"] = Visibility.Visible;
                Assert.Same(item.ContentTemplateSelector, cover.ContentTemplateSelector);
                await Dispatcher.Yield(DispatcherPriority.Background);
            });
        }

        [Fact]
        public void ADeepMilestoneScrollsToItsAchievementWithoutBuildingEveryRow()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
                var style = main.Elements().Single(e => (string)e.Attribute(x + "Key") == "NagiAchievementList");
                var tab = new TrophyTab(standalone: true);
                var list = new ItemsControl
                {
                    Name = TrophyTab.ListName,
                    Style = (Style)XamlReader.Parse(new XElement(style.Name, new XAttribute("TargetType", "ItemsControl"), style.Elements()).ToString()),
                    ItemsSource = tab.Model.Rows
                };
                var window = new Window
                {
                    Content = list, Width = 600, Height = 280, ShowActivated = false, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                try
                {
                    tab.Attach(list);
                    window.Show();
                    var items = Enumerable.Range(0, 300).Select(i => new Trophy { Order = i, Name = "Unlock " + i }).ToArray();
                    tab.Start(items[220], TrophyListOrder.Default);
                    tab.Use(new TrophySet(Guid.NewGuid(), "Game", items));
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var target = Assert.IsAssignableFrom<FrameworkElement>(list.ItemContainerGenerator.ContainerFromIndex(220));
                    var scroll = VisualTree.Descendants(list).OfType<ScrollViewer>().First();
                    Assert.InRange(target.TranslatePoint(new Point(), scroll).Y, -0.1, scroll.ActualHeight - target.ActualHeight + 0.1);
                    Assert.True(tab.Model.Rows[220].IsFocused);
                    Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(0));
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void GameSettingsToggleRingIncludesTheSpaceAroundTheCircle()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var menu = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "GameMenu.xaml"));
            XElement Style(string key) => menu.Root.Elements().Single(node => (string)node.Attribute(x + "Key") == key);
            var toggle = Style("NagiGameMenuToggleStyle");
            int Size(string property) => (int)toggle.Elements().Single(node => (string)node.Attribute("Property") == property).Attribute("Value");
            Assert.Equal(Size("Width"), Size("Height"));
            var template = Style("NagiGameMenuItemStyle");
            var ring = template.Descendants().Single(node => (string)node.Attribute(x + "Name") == "Ring");
            var circle = template.Descendants().Single(node => (string)node.Attribute("Value") == "Circle");
            var radius = circle.Elements().Single(node => (string)node.Attribute("TargetName") == "Ring" &&
                (string)node.Attribute("Property") == "CornerRadius");
            Assert.Equal(Size("Width") / 2 - (int)ring.Attribute("Margin"), (int)radius.Attribute("Value"));
        }

        [Fact]
        public void GameSettingsStartsHiddenAboveThePageInTheQuickMenuLayer()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml"));
            XElement Named(string name) => main.Descendants().Single(node => (string)node.Attribute(x + "Name") == name);
            var host = Named("NagiGameMenuHost");
            Assert.Same(Named("NagiQuickMenuHost").Parent, host.Parent);
            Assert.Contains(Named("PART_ViewHost"), host.ElementsBeforeSelf());
            Assert.Equal("True", (string)host.Attribute("FocusManager.IsFocusScope"));
            Assert.Equal("True", (string)Named("NagiGameImagePickerHost").Attribute("FocusManager.IsFocusScope"));
            Assert.Equal("Collapsed", (string)host.Attribute("Visibility"));
        }

        [Fact]
        public void PopUpsShowAPictureOnlyWhenTheyHaveOneAndTheSessionCardIsGone()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
            var template = main.Elements().Single(node => (string)node.Attribute(x + "Key") == "NagiPopUpTemplate");
            var picture = template.Descendants().Single(node => (string)node.Attribute(x + "Name") == "Picture");
            var brush = picture.Descendants().Single(node => node.Name.LocalName == "ImageBrush");
            var hidden = template.Descendants().Single(node => node.Name.LocalName == "DataTrigger"
                && (string)node.Attribute("Binding") == "{Binding " + nameof(PopUp.Picture) + "}");

            Assert.Equal("{Binding " + nameof(PopUp.Picture) + "}", (string)brush.Attribute("ImageSource"));
            Assert.Equal("{x:Null}", (string)hidden.Attribute("Value"));
            Assert.Contains(hidden.Elements(), setter => (string)setter.Attribute("TargetName") == "Picture"
                && (string)setter.Attribute("Value") == "Collapsed");
            Assert.DoesNotContain("NagiSessionCard", File.ReadAllText(Path.Combine(ThemeFolder(), "Views", "Main.xaml")));
        }

        [Fact]
        public void TrailerPreviewUsesTheGameArtFrameAndStartsHidden()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var details = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "GameDetails.xaml")).Root;
            var host = details.Descendants().Single(e => (string)e.Attribute(x + "Name") == GamePage.TrailerPreviewHostName);

            Assert.Equal(details.Name.Namespace + "Grid", host.Name);
            Assert.Equal("{DynamicResource NagiFixedGameArtFrameStyle}", (string)host.Parent.Attribute("Style"));
            Assert.Equal("0", (string)host.Attribute("Opacity"));
            Assert.Equal("False", (string)host.Attribute("IsHitTestVisible"));
            Assert.Equal("False", (string)host.Attribute("Focusable"));
        }

        [Fact]
        public void HomeRepositionsOneShelfAndInfoBlockAndWrapsOnlyTheGrid()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var keys = new[] { "NagiFocusShadowStyle", "NagiFocusSheenStyle", "NagiCoverStyle", "NagiSpotlightTemplate",
                    "NagiHomeCoverContainerStyle", "NagiHomeGridFadeStyle", "NagiHomeTemplate",
                    "NagiEmptyCollectionTemplate", "NagiHomeEmptyMessage",
                    "NagiInfoTemplate", "NagiCompactActionHeight", "NagiMainActionStyle", "NagiGlassButtonStyle",
                    "NagiCompactGlassButtonStyle", "NagiChipOutlineStyle" };
                var dictionary = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    new XAttribute(XNamespace.Xmlns + "sys", main.GetNamespaceOfPrefix("sys").NamespaceName),
                    main.Elements().Where(e => keys.Contains((string)e.Attribute(x + "Key"))));
                var template = dictionary.Elements().Last();
                template.Elements().First().Elements(main.Name.Namespace + "ItemsControl").Single().Remove();
                foreach (var button in template.Descendants(main.Name.Namespace + "Button"))
                {
                    if ((string)button.Attribute("Style") == "{StaticResource NagiCoverStyle}") continue;
                    button.Attribute("Style").Remove();
                    button.SetAttributeValue("Width", "{DynamicResource NagiHomeTileWidth}");
                    button.SetAttributeValue("Height", "{DynamicResource NagiHomeTileHeight}");
                }
                var resources = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
                var model = new HomeModel();
                for (var i = 0; i < 8; i++) model.Games.Add(new HomeGame(new Playnite.SDK.Models.Game("Game"), _ => null));
                model.Info = model.Games[0];
                var host = new ContentControl { Content = model, ContentTemplate = (DataTemplate)resources["NagiHomeTemplate"] };
                host.Resources["NagiScreenEdge"] = 96d;
                host.Resources["NagiFullScreenGameArt"] = false;
                host.Resources["NagiFooterHintsVisibility"] = Visibility.Visible;
                host.Resources["NagiFooterRowHeight"] = new GridLength(80);
                var size = new Size(1920, 1080);

                void Arrange(HomeLayout mode, bool square = false)
                {
                    model.Layout = new HomeShelfLayout(mode, square);
                    host.Resources["NagiHomeTileWidth"] = model.Layout.TileWidth;
                    host.Resources["NagiHomeTileHeight"] = model.Layout.TileHeight;
                    host.Measure(size);
                    host.Arrange(new Rect(size));
                    host.UpdateLayout();
                }

                Arrange(HomeLayout.BottomShelf);
                var info = VisualTree.Named<ContentControl>(host, HomeScreen.InfoName);
                var shelf = VisualTree.Named<ItemsControl>(host, HomeScreen.ShelfName);
                Point Position(int at) => ((UIElement)shelf.ItemContainerGenerator.ContainerFromIndex(at)).TranslatePoint(new Point(), host);
                var title = VisualTree.Named<Grid>(info, TextEntrance.TitleName);
                var play = VisualTree.Named<Button>(info, "NagiHomeMainAction");
                Assert.Equal(64, play.ActualHeight);
                Assert.Equal(56, VisualTree.Named<Button>(info, "NagiHomeDetails").ActualHeight);
                Assert.True(info.TranslatePoint(new Point(), host).Y < Position(0).Y);
                var footer = VisualTree.Named<Border>(host, "TopShelfFooter");
                Assert.Equal(Visibility.Collapsed, footer.Visibility);
                Assert.Equal(692d, Position(0).Y);
                Assert.Equal(Position(0).Y, Position(7).Y);
                Arrange(HomeLayout.TopShelf);
                Assert.Equal(Visibility.Visible, footer.Visibility);
                host.Resources["NagiFullScreenGameArt"] = true;
                Arrange(HomeLayout.TopShelf);
                Assert.Equal(Visibility.Collapsed, footer.Visibility);
                host.Resources["NagiFullScreenGameArt"] = false;
                Assert.True(info.TranslatePoint(new Point(), host).Y > Position(0).Y + 240);
                Arrange(HomeLayout.VerticalGrid);
                Assert.True(info.TranslatePoint(new Point(), host).X > Position(3).X + 144);
                Assert.Equal(0.78, title.LayoutTransform.Value.M11);
                Assert.Equal(56, play.ActualHeight);
                Assert.Equal(Position(0).Y + 240, Position(4).Y);
                Assert.Equal(Position(0).X, Position(4).X);
                Arrange(HomeLayout.VerticalGrid, true);
                Assert.Equal(Position(0).Y + 240, Position(3).Y);
                Arrange(HomeLayout.LeftShelf, true);
                Assert.Equal(1.1, title.LayoutTransform.Value.M11);
                Assert.True(double.IsNaN(title.Height));
                var actions = VisualTree.Named<StackPanel>(info, "HomeActions");
                var left = Position(0).X + model.Layout.TileWidth + size.Width * 0.07;
                foreach (var element in new FrameworkElement[] { title, actions, info, play, VisualTree.Named<StackPanel>(info, "Badges") })
                    Assert.Equal(left, element.TranslatePoint(new Point(), host).X, 2);
                Assert.Equal(Position(0).Y + model.Layout.CoversHeight / 2,
                    info.TranslatePoint(new Point(0, info.ActualHeight / 2), host).Y, 2);
                Assert.Equal(64, play.ActualHeight);
                Button Row(int at) => VisualTree.Descendants(shelf.ItemContainerGenerator.ContainerFromIndex(at)).OfType<Button>().First();
                model.Games[1] = new HomeGame(new Playnite.SDK.Models.Game("A long game title that should wrap to two lines in the highlighted row"), _ => null);
                model.Selected = model.Games[1];
                Arrange(HomeLayout.LeftShelf, true);
                var name = VisualTree.Named<TextBlock>(Row(1), "SpotlightName");
                Assert.Equal(TextWrapping.Wrap, name.TextWrapping);
                Assert.Equal(62, name.ActualHeight);
                Assert.Equal(80, Row(0).ActualHeight);
                Assert.Equal(176, Row(1).ActualHeight);
                Assert.Equal(124, VisualTree.Named<Grid>(Row(1), "SpotlightThumb").Width);
                Assert.Equal(Visibility.Collapsed, VisualTree.Named<Grid>(Row(1), "SpotlightThumb").Visibility);
                Assert.Equal(Position(0).Y + 304, Position(2).Y);
                Assert.Equal(Position(0).Y + 696, Position(5).Y + Row(5).ActualHeight);
                var motion = new MotionPublisher(resources);
                HomeScreen.AnimateSpotlight(Row(1), motion, motion.Profile.Move, model.Selected);
                HomeScreen.AnimateSpotlight(Row(2), motion, motion.Profile.Move, null);
                model.Selected = model.Games[2];
                var banner = VisualTree.Named<Grid>(Row(2), "SpotlightBanner");
                Assert.True(banner.HasAnimatedProperties);
                await Task.Delay(450);
                Arrange(HomeLayout.LeftShelf);
                Assert.Equal(Visibility.Collapsed, banner.Visibility);
                Assert.Equal(80, Row(1).ActualHeight);
                Assert.Equal(176, Row(2).ActualHeight);
                Assert.Equal(92, VisualTree.Named<Grid>(Row(2), "SpotlightThumb").Width);
                motion.Apply(new NagiSettings { Motion = MotionStyle.Reduced });
                HomeScreen.AnimateSpotlight(Row(3), motion, motion.Profile.Move, null);
                model.Selected = model.Games[3];
                model.Selected.SpotlightArt = new DrawingImage();
                HomeScreen.RevealSpotlightArt(Row(3), motion);
                Arrange(HomeLayout.LeftShelf);
                var still = VisualTree.Named<Grid>(Row(3), "SpotlightBanner");
                Assert.False(still.HasAnimatedProperties);
                Assert.Equal(Visibility.Visible, still.Visibility);
                Assert.Equal(1, still.Opacity);
                Assert.Equal(Position(0).X, Position(2).X);
                Arrange(HomeLayout.BottomShelf, true);
                Assert.Same(shelf, VisualTree.Named<ItemsControl>(host, HomeScreen.ShelfName));
                Assert.Same(info, VisualTree.Named<ContentControl>(host, HomeScreen.InfoName));
                Assert.Equal(Position(0).Y, Position(7).Y);

                model.Games.Clear();
                model.Selected = model.Info = null;
                var empty = VisualTree.Named<ContentControl>(host, HomeScreen.EmptyName);
                host.Resources.MergedDictionaries.Add(resources);
                var tab = new ShelfTab("Favorites", "Favorites", ShelfSelector.EmptyTitleKey(Guid.Empty), null, null, null);
                tab.UseCollectionIcon(-1);
                model.Selector.EmptyCollection = tab;
                model.EmptyMessage = tab.EmptyMessage;
                Arrange(HomeLayout.TopShelf);
                Assert.Equal(Visibility.Visible, empty.Visibility);
                Assert.Same(resources["NagiEmptyCollectionTemplate"], empty.ContentTemplate);
                model.Selector.EmptyCollection = null;
                model.EmptyMessage = "No games are installed.";
                Arrange(HomeLayout.TopShelf);
                Assert.Same(resources["NagiHomeEmptyMessage"], empty.ContentTemplate);
                Assert.Empty(VisualTree.Descendants(empty).OfType<Button>());
            });
        }

        [Fact]
        public void VerticalListRevealsArtworkAndShadingTogetherAfterTheImageArrives()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var dictionary = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    main.Elements().Single(e => (string)e.Attribute(x + "Key") == "NagiSpotlightTemplate"));
                var resources = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
                var motion = new MotionPublisher(resources);
                var game = new HomeGame(new Playnite.SDK.Models.Game("Game"), _ => null) { IsSelected = true };
                var row = new Button { Template = (ControlTemplate)resources["NagiSpotlightTemplate"], DataContext = game, Tag = true };
                row.Measure(new Size(520, 176));
                row.Arrange(new Rect(0, 0, 520, 176));
                row.UpdateLayout();
                var banner = VisualTree.Named<Grid>(row, "SpotlightBanner");
                var art = VisualTree.Named<Border>(row, "SpotlightArt");
                Assert.Equal(Visibility.Collapsed, banner.Visibility);
                Assert.Same(banner, art.Parent);
                Assert.Contains(banner.Children.OfType<Border>(), b => b.Background is LinearGradientBrush);

                game.SpotlightArt = new DrawingImage(new GeometryDrawing(Brushes.White, null,
                    new RectangleGeometry(new Rect(0, 0, 160, 90))));
                HomeScreen.RevealSpotlightArt(row, motion);
                Assert.Equal(Visibility.Visible, banner.Visibility);
                Assert.Equal(0, banner.Opacity);
                Assert.Equal(1d, (double)banner.GetAnimationBaseValue(UIElement.OpacityProperty));
                var image = Assert.IsType<ImageBrush>(art.Background);
                Assert.Same(game.SpotlightArt, image.ImageSource);
                var scale = Assert.IsType<ScaleTransform>(image.RelativeTransform);
                Assert.Equal(1.06, scale.ScaleX, 6);
                Assert.Equal(scale.ScaleX, scale.ScaleY);
                Assert.Equal(1d, (double)scale.GetAnimationBaseValue(ScaleTransform.ScaleXProperty));
                Assert.Equal(1d, (double)scale.GetAnimationBaseValue(ScaleTransform.ScaleYProperty));
                await Task.Delay(motion.Profile.Focus.TimeSpan + TimeSpan.FromMilliseconds(100));
                Assert.Equal(1, banner.Opacity);

                HomeScreen.AnimateSpotlight(row, motion, motion.Profile.Move, game);
                game.IsSelected = false;
                row.Tag = false;
                await Task.Delay(motion.Profile.Move.TimeSpan + TimeSpan.FromMilliseconds(100));
                Assert.Null(game.SpotlightArt);
                Assert.Equal(Visibility.Collapsed, banner.Visibility);
            });
        }

        [Fact]
        public void TopShelfMovesTheFrameDownAndKeepsArtAndTrailerUpright()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var dictionary = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    XDocument.Load(Path.Combine(ThemeFolder(), "Constants.xaml")).Root.Elements()
                        .Where(e => (string)e.Attribute(x + "Key") == "NagiGameArtFrameStyle"
                            || (string)e.Attribute(x + "Key") == "NagiColumnGameArtFrameStyle"),
                    main.Elements().Where(e => (string)e.Attribute(x + "Key") == "NagiHomeArtPlacement"
                        || (string)e.Attribute(x + "Key") == "NagiHomeArtTemplate"
                        || (string)e.Attribute(x + "Key") == "NagiHomeArtVeilMask"));
                dictionary.Descendants().Single(e => e.Name.LocalName == "FadeImage").Remove();
                var resources = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
                var model = new HomeModel();
                var host = new ContentControl { Content = model, ContentTemplate = (DataTemplate)resources["NagiHomeArtTemplate"] };
                host.Resources.MergedDictionaries.Add(resources);
                host.Resources["NagiArtMask"] = Brushes.Red;
                host.Resources["NagiFullScreenArtMask"] = Brushes.Blue;
                var size = new Size(1920, 1080);
                void Check(HomeLayout mode, bool full, double y)
                {
                    model.Layout = new HomeShelfLayout(mode, false);
                    host.Resources["NagiHomeFullScreenGameArt"] = full;
                    host.Measure(size);
                    host.Arrange(new Rect(size));
                    host.UpdateLayout();
                    var frame = VisualTree.Named<Grid>(host, TrailerArtMask.FrameName);
                    Assert.Same(full ? Brushes.Blue : Brushes.Red, frame.OpacityMask);
                    var frameTop = frame.TranslatePoint(new Point(), host).Y;
                    var frameBottom = frame.TranslatePoint(new Point(0, frame.ActualHeight), host).Y;
                    Assert.Equal(mode == HomeLayout.TopShelf && !full, frameTop > frameBottom);
                    foreach (var name in new[] { HomeScreen.ArtZoomName, HomeScreen.TrailerPreviewHostName })
                    {
                        var layer = VisualTree.Named<Grid>(host, name);
                        if (mode == HomeLayout.TopShelf)
                        {
                            Assert.Equal(full ? size.Width : 600 * 16d / 9, layer.ActualWidth, 3);
                            Assert.Equal(size.Height - y, layer.ActualHeight, 3);
                        }
                        Assert.Equal(y, layer.TranslatePoint(new Point(), host).Y, 3);
                        Assert.Equal(y + 10, layer.TranslatePoint(new Point(0, 10), host).Y, 3);
                    }

                    // A full-screen trailer covers the wallpaper with the palette background as it fades in.
                    var preview = VisualTree.Named<Grid>(host, HomeScreen.TrailerPreviewHostName);
                    var ground = VisualTree.Named<Border>(host, "NagiHomeTrailerGround");
                    Assert.Equal(0, ground.Opacity);
                    preview.Opacity = 0.5;
                    Assert.Equal(full ? 0.5 : 0, ground.Opacity);
                    preview.Opacity = 0;
                }

                Check(HomeLayout.BottomShelf, false, 0);
                Check(HomeLayout.TopShelf, false, 480);
                Check(HomeLayout.TopShelf, true, 0);
                host.Resources["NagiWallpaperVideo"] = Brushes.Green;
                host.Resources["NagiWallpaper"] = new DrawingImage();
                Assert.Equal(Visibility.Visible, VisualTree.Named<Grid>(host, HomeScreen.ArtZoomName).Visibility);
                Check(HomeLayout.VerticalGrid, false, 0);
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void HomePreviewStartsHiddenInTheArtworkFrameBelowItsFade()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
            var host = main.Descendants().Single(e => (string)e.Attribute(x + "Name") == HomeScreen.TrailerPreviewHostName);

            Assert.Equal("{DynamicResource NagiColumnGameArtFrameStyle}", (string)host.Parent.Attribute("Style"));
            var fade = host.ElementsAfterSelf().First();
            Assert.Equal(HomeTrailerFocus.ArtFadeName, (string)fade.Attribute(x + "Name"));
            Assert.Equal("{DynamicResource NagiArtFadeStyle}", (string)fade.Attribute("Style"));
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

        [Theory]
        [InlineData("NagiHomeArtVeilMask", 880)]
        [InlineData("NagiUpperGameArtVeilMask", 400)]
        public void CachedGameArtFadesKeepBothGradientsAndFollowThePalette(string vertical, int height)
        {
            WallpaperTests.OnDispatcher(() =>
            {
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var constants = XDocument.Load(Path.Combine(ThemeFolder(), "Constants.xaml"));
                var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml"));
                var ns = main.Root.Name.Namespace;
                var drawing = main.Descendants(ns + "DrawingGroup").Single(g => ((string)g.Attribute("OpacityMask"))?.Contains(vertical) == true);
                var border = drawing.Ancestors(ns + "Border").First();
                var panel = border.Parent;
                var resources = new XElement(ns + "Border.Resources", constants.Root.Elements().Concat(main.Root.Elements())
                    .Single(e => (string)e.Attribute(x + "Key") == vertical));
                var markup = new XElement(ns + "Border", new XAttribute(XNamespace.Xmlns + "x", x),
                    resources, border.Element(ns + "Border.Background"));
                var sample = (Border)XamlReader.Parse(markup.ToString());
                var shape = new XElement(constants.Root.Elements().Single(e => (string)e.Attribute(x + "Key") == "NagiLeftGameArtFadeShape"));
                shape.Attribute(x + "Key").Remove();
                var horizontal = (LinearGradientBrush)XamlReader.Parse(shape.ToString());
                var width = (int)panel.Attribute("Width");
                Assert.Equal(horizontal.EndPoint.X, width);
                Assert.Equal(height, (int)panel.Attribute("Height"));
                var size = new Size(width, height);
                sample.Measure(size);
                sample.Arrange(new Rect(size));
                foreach (var color in new[] { Colors.Red, Colors.Blue })
                {
                    sample.Resources["NagiLeftGameArtFade"] = PaletteFades.Tint(horizontal, color);
                    sample.UpdateLayout();
                    var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(sample);
                    byte[] Pixel(int left, int top)
                    {
                        var pixel = new byte[4];
                        bitmap.CopyPixels(new Int32Rect(left, top, 1, 1), pixel, 4, 0);
                        return pixel;
                    }
                    var y = height == 400 ? 240 : 260;
                    Assert.Equal(new byte[] { color.B, color.G, color.R, 255 }, Pixel(400, y));
                    Assert.InRange(Pixel(964, y)[3], (byte)110, (byte)145);
                    Assert.InRange(Pixel(width - 1, y)[3], (byte)0, (byte)2);
                    Assert.InRange(Pixel(400, 0)[3], (byte)0, (byte)2);
                }
                return Task.CompletedTask;
            });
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

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ManageTrailerOpensInsideGameSettingsWhenItsHandlerIsAvailable(bool supported)
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var host = new Border();
                var fields = new DataTemplate();
                var screenshots = new DataTemplate();
                var trailer = new DataTemplate();
                host.Resources["GameMenuSetFieldsTemplate"] = fields;
                host.Resources["NagiScreenshotSourceMenuTemplate"] = screenshots;
                host.Resources["NagiManageTrailerMenuTemplate"] = trailer;
                var rows = new List<MenuRow> { new MenuRow(null, "Edit fields") { Template = fields } };
                var opened = false;
                var closed = false;
                var model = new { CloseCommand = new RelayCommand(() => closed = true) };
                Action manage = supported ? (Action)(() => opened = true) : null;

                Assert.True(PlayniteMain.AddGameMenuRows(model, rows, host, null, null, () => { }, manage));
                Assert.Equal(supported ? new[] { fields, screenshots, trailer } : new[] { fields, screenshots },
                    rows.Select(row => row.Template));
                if (supported)
                {
                    rows[2].Command.Execute(null);
                    Assert.True(opened);
                    Assert.False(closed);
                }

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
        [InlineData(MotionStyle.Fluid, 220)]
        [InlineData(MotionStyle.Calm, 352)]
        [InlineData(MotionStyle.Snappy, 121)]
        [InlineData(MotionStyle.Reduced, 140)]
        public void TheChipPillSlidesOverTheChipDuration(MotionStyle style, double duration)
        {
            Assert.Equal(duration, MotionProfile.For(new NagiSettings { Motion = style }).Chip.TimeSpan.TotalMilliseconds);
        }

        [Theory]
        [InlineData(null, 0.7, true)]
        [InlineData("NagiSlidingPill", 0.7, false)]
        public void TheCurrentChipSwapsToItsAccentNameAndOutlinesUnlessARowPillDoes(string tag, double tintOpacity, bool tintShown)
        {
            WallpaperTests.OnDispatcher(() =>
            {
                const string styleKey = "NagiFilterChipStyle";
                var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var constants = XDocument.Load(Path.Combine(ThemeFolder(), "Constants.xaml")).Root;
                var dictionary = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    new XAttribute(XNamespace.Xmlns + "sys", "clr-namespace:System;assembly=mscorlib"),
                    constants.Elements().Where(e => (string)e.Attribute(x + "Key") == "NagiSelectedOutlineOpacity" || (string)e.Attribute(x + "Key") == "NagiSelectedOutlineBorder"),
                    main.Elements().Single(e => (string)e.Attribute(x + "Key") == styleKey));
                var resources = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
                var model = new PageTabItem(GamePageTab.Overview, _ => { });
                var button = new Button { DataContext = model, Style = (Style)resources[styleKey], Tag = tag };
                var window = new Window
                {
                    // The outline's opacity is a DynamicResource, found through the window as the app's resources would be.
                    Resources = resources,
                    Content = button, Width = 200, Height = 100, ShowActivated = false, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                try
                {
                    window.Show();
                    var tint = Assert.IsType<Border>(button.Template.FindName("NagiChipTint", button));
                    var name = Assert.IsType<DockPanel>(button.Template.FindName(SlidingPill.ChipLabelName, button));
                    var accent = Assert.IsType<DockPanel>(button.Template.FindName(SlidingPill.ChipLabelOnName, button));
                    Assert.Equal(1, name.Opacity);
                    Assert.Equal(0, accent.Opacity);
                    Assert.False(((FrameworkElement)button.Template.FindName("ChipIcon", button)).IsVisible);

                    model.IsCurrent = true;
                    Assert.Equal(0, name.Opacity);
                    Assert.Equal(1, accent.Opacity);
                    Assert.Equal(tintOpacity, tint.Opacity, 3);
                    Assert.Null(tint.Background);
                    Assert.Equal(new Thickness(1.5), tint.BorderThickness);
                    Assert.Equal(tintShown, tint.IsVisible);
                }
                finally { window.Close(); }
                return Task.CompletedTask;
            });
        }

        [Theory]
        [InlineData(SectionLabels.Text, null, false, "Steam", true)]
        [InlineData(SectionLabels.TextAndIcon, null, true, "Steam", true)]
        [InlineData(SectionLabels.TextAndIcon, 120, true, "Steam · 120", true)]
        [InlineData(SectionLabels.Icon, 120, true, "120", true)]
        [InlineData(SectionLabels.Icon, null, true, null, false)]
        public void PresetChipsShowTheirIconAsPresetLabelsSay(SectionLabels labels, int? count, bool iconShown, string text, bool textShown)
        {
            var chip = IconChip("Steam");
            chip.Labels = labels;
            chip.Count = count;
            ShowChip(chip, double.PositiveInfinity, button =>
            {
                foreach (var suffix in new[] { "", "On" })
                {
                    var icon = (FrameworkElement)button.Template.FindName("ChipIcon" + suffix, button);
                    var label = Assert.IsType<TextBlock>(button.Template.FindName("ChipText" + suffix, button));
                    Assert.Equal(iconShown, icon.Visibility == Visibility.Visible);
                    Assert.Equal(textShown, label.Visibility == Visibility.Visible);
                    if (textShown) Assert.Equal(text, label.Text);
                }
                var logo = (System.Windows.Shapes.Path)button.Template.FindName("ChipLogo", button);
                Assert.Same(chip.Icon, logo.Data);
            });
        }

        [Fact]
        public void ALongPresetNameStillTrimsBesideItsIcon()
        {
            var chip = IconChip("Steam games I keep meaning to finish one of these days, honestly");
            chip.Labels = SectionLabels.TextAndIcon;
            ShowChip(chip, 320, button =>
            {
                var label = (TextBlock)button.Template.FindName("ChipText", button);
                // 320 less the chip's 20 px padding each side and the 20 px icon with its 8 px gap.
                Assert.True(label.ActualWidth <= 320 - 40 - 28, $"name is {label.ActualWidth} px wide");
            });
        }

        private static FilterChip IconChip(string name)
        {
            var chip = LibraryFilters.Chip(new GameTab("1", name, new Playnite.SDK.Models.FilterPreset { Id = Guid.NewGuid(), Name = name }), _ => { });
            chip.ShowIcon("NagiPlatformSteam", _ => Geometry.Parse("M0,0 L10,0 L10,10 Z"));
            return chip;
        }

        private static void ShowChip(FilterChip chip, double maxWidth, Action<Button> check)
        {
            WallpaperTests.OnDispatcher(() =>
            {
                const string styleKey = "NagiFilterChipStyle";
                var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var dictionary = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    main.Elements().Single(e => (string)e.Attribute(x + "Key") == styleKey));
                var resources = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
                var button = new Button
                {
                    DataContext = chip, Style = (Style)resources[styleKey], Content = chip.Text, MaxWidth = maxWidth,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                var window = new Window
                {
                    Content = button, Width = 800, Height = 100, ShowActivated = false, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                try
                {
                    window.Show();
                    check(button);
                }
                finally { window.Close(); }
                return Task.CompletedTask;
            });
        }

        [Theory]
        [InlineData("en_US", "en-US")]
        [InlineData("fr_FR", "fr-CA")]
        [InlineData("zh_CN", "zh-CN")]
        [InlineData("ru_RU", "ru-RU")]
        [InlineData("de_DE", "de-DE")]
        [InlineData("es_ES", "es-ES")]
        [InlineData("pt_BR", "pt-BR")]
        public void QuickMenuLabelsFitOnOneLineWithAllSixPowerButtons(string language, string cultureName)
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var theme = ThemeFolder();
            var path = Path.Combine(Path.GetDirectoryName(theme), "NagiCore", "Localization", language + ".xaml");
            var labels = XDocument.Load(path).Root.Elements().ToDictionary(element => (string)element.Attribute(x + "Key"), element => element.Value);
            var culture = System.Globalization.CultureInfo.GetCultureInfo(cultureName);
            var tooWide = new List<string>();

            var panelWidth = (string)XDocument.Load(Path.Combine(theme, "Views", "Main.xaml")).Descendants()
                .Single(element => (string)element.Attribute(x + "Name") == QuickMenu.PanelName).Attribute("Width");
            Assert.Equal("{DynamicResource NagiQuickMenuWidth}", panelWidth);
            var themeDefault = XDocument.Load(Path.Combine(theme, "Constants.xaml")).Descendants()
                .Single(element => (string)element.Attribute(x + "Key") == "NagiQuickMenuWidth").Value;
            Assert.Equal(FontChoices.QuickMenuWidth(FontChoice.Inter), double.Parse(themeDefault, System.Globalization.CultureInfo.InvariantCulture));

            foreach (var choice in FontChoices.All)
            {
                var font = FontChoices.Create(theme, choice);
                // A tile gives its text half the panel less margins, padding and icon; a power label a sixth less its margins.
                var width = FontChoices.QuickMenuWidth(choice);
                var tileText = width / 2 - 75;
                var powerLabel = Math.Floor(width / 6 - 7);

                void Fits(double available, double size, FontWeight weight, params string[] keys)
                {
                    var typeface = new Typeface(font, FontStyles.Normal, weight, FontStretches.Normal);
                    foreach (var key in keys)
                    {
                        var label = labels["NagiCoreText" + key];
                        var text = new FormattedText(label, culture, FlowDirection.LeftToRight, typeface, size, Brushes.White, 1.0);
                        if (text.Width > available)
                            tooWide.Add($"{label} in {FontChoices.Name(choice)} {weight} {size}: {text.Width:0} > {available}");
                    }
                }

                Fits(tileText, 20, FontWeights.ExtraBold, "Themes", "UpdateLibrary", "NagiSettings", "PlayniteSettings");
                Fits(tileText, 13, FontWeights.Regular, "PaletteAccentCorners", "FindNewAndRemovedGames", "LookScreensControls", "LanguageDisplayAudio", "Updating");
                Fits(powerLabel, 13, FontWeights.SemiBold, "QuickEndStream", "Sleep", "Restart", "ShutDown", "Desktop", "QuickExit");
            }

            Assert.True(tooWide.Count == 0, "Wider than their Quick menu slot: " + string.Join("; ", tooWide));
        }

        [Fact]
        public void ThemeDefaultFontIsInterWithInterDisplayForTitles()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var elements = XDocument.Load(Path.Combine(ThemeFolder(), "Constants.xaml")).Descendants().ToList();
            string Resource(string key) => elements.Single(element => (string)element.Attribute(x + "Key") == key).Value;
            Assert.Equal(FontChoices.Family(FontChoice.Inter), Resource("NagiFont"));
            Assert.Equal(FontChoices.DisplayFamily(FontChoice.Inter), Resource("NagiDisplayFont"));

            foreach (var style in new[] { "NagiDisplayText", "NagiTitleText", "NagiHeadingText" })
            {
                var font = elements.Single(element => (string)element.Attribute(x + "Key") == style).Elements()
                    .Single(setter => (string)setter.Attribute("Property") == "FontFamily");
                Assert.Equal("{DynamicResource NagiDisplayFont}", (string)font.Attribute("Value"));
            }
        }

        [Fact]
        public void SectionArtAndBothWallpaperLayersFadeTogether()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml"));
                var backdrop = main.Descendants().Single(e => (string)e.Attribute(x + "Name") == "NagiBackdrop");
                var ns = backdrop.Name.Namespace;
                var library = backdrop.Elements().Single(e => (string)e.Attribute(x + "Name") == "NagiLibraryArt");
                var frame = library.Elements().Single(e => (string)e.Attribute(x + "Name") == "NagiLibraryArtFrame");
                frame.ReplaceWith(new XElement(ns + "Grid", new XAttribute("Grid.ColumnSpan", "2"),
                    new XAttribute("Background", "{DynamicResource LibraryPicture}"), new XAttribute("OpacityMask", "#20FFFFFF"),
                    new XElement(ns + "MediaElement", new XAttribute(x + "Name", "PART_ImageBackground"))));
                var homeHost = backdrop.Elements().Single(e => (string)e.Attribute(x + "Name") == "NagiHomeArt");
                homeHost.SetAttributeValue("Visibility", "Hidden");
                homeHost.Attribute("ContentTemplate").Remove();
                homeHost.Add(new XElement(ns + "ContentControl.ContentTemplate", new XElement(ns + "DataTemplate",
                    new XElement(ns + "Border", new XAttribute("Background", "{DynamicResource HomePicture}"), new XAttribute("OpacityMask", "#20FFFFFF")))));
                var template = new XElement(ns + "ControlTemplate", new XAttribute(XNamespace.Xmlns + "x", x), backdrop);
                var host = new Control { Template = (ControlTemplate)XamlReader.Parse(template.ToString()) };
                host.ApplyTemplate();
                object Part(string name) => host.Template.FindName(name, host);
                host.Resources["NagiBackgroundBrush"] = Brushes.Black;
                host.Resources["LibraryPicture"] = host.Resources["HomePicture"] = Brushes.White;
                var art = (Grid)Part("NagiLibraryArt");
                var home = (ContentControl)Part("NagiHomeArt");
                var source = (MediaElement)Part("PART_ImageBackground");
                source.LoadedBehavior = MediaState.Manual;
                var ground = (Border)Part("NagiArtGround");
                var frost = (Grid)Part("NagiGlassBase");
                var glass = new DrawingGroup();
                GlassSurfaces.FollowSectionArt(glass, art);
                var wallpapers = new[] { (Control)frost.Children[0], (Control)((Grid)Part("NagiBackdropBase")).Children[0] };
                var window = new Window { Content = host, Width = 320, Height = 240, ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
                try
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    void CheckGround(double opacity)
                    {
                        Assert.Equal(opacity, ground.Opacity);
                        Assert.All(wallpapers, layer =>
                        {
                            Assert.Equal(opacity < 1, layer.IsVisible);
                            Assert.Equal(opacity < 1 ? Visibility.Visible : Visibility.Hidden, layer.Visibility);
                        });
                    }

                    CheckGround(0);
                    var glassSource = (Grid)Part("NagiGlassSource");
                    Assert.Same(glassSource, frost.Parent);
                    Assert.Equal(0, glassSource.Opacity);
                    var sample = new DrawingVisual();
                    using (var dc = sample.RenderOpen())
                        dc.DrawRectangle(new VisualBrush(frost), null, new Rect(0, 0, 8, 8));
                    byte[] CenterPixel(Brush color)
                    {
                        frost.Background = color;
                        frost.UpdateLayout();
                        var bitmap = new RenderTargetBitmap(8, 8, 96, 96, PixelFormats.Pbgra32);
                        bitmap.Render(sample);
                        var pixel = new byte[4];
                        bitmap.CopyPixels(new Int32Rect(4, 4, 1, 1), pixel, 4, 0);
                        return pixel;
                    }
                    Assert.Equal(new byte[] { 0, 0, 255, 255 }, CenterPixel(Brushes.Red));
                    Assert.Equal(new byte[] { 255, 0, 0, 255 }, CenterPixel(Brushes.Blue));

                    source.Source = new Uri("file:///library.jpg");
                    CheckGround(1);
                    art.Opacity = 0.4;
                    CheckGround(0.4);
                    Assert.Equal(0.4, glass.Opacity);
                    art.Visibility = Visibility.Hidden;
                    CheckGround(0);
                    home.Content = new { Art = "game.jpg", ArtIsCover = false };
                    home.Opacity = 0.6;
                    home.Visibility = Visibility.Visible;
                    GlassSurfaces.FollowSectionArt(glass, home);
                    CheckGround(0.6);
                    host.Resources["NagiWallpaperVideo"] = Brushes.Green;
                    host.Resources["NagiWallpaper"] = new DrawingImage();
                    CheckGround(0.6);
                    home.Opacity = 1;
                    CheckGround(1);
                    home.Content = new { Art = (string)null, ArtIsCover = false };
                    CheckGround(0);
                    home.Content = new { Art = "game.jpg", ArtIsCover = false };
                    home.Opacity = 0.6;
                    home.Visibility = Visibility.Hidden;
                    art.Visibility = Visibility.Visible;
                    CheckGround(0.4);
                    home.Visibility = Visibility.Visible;
                    CheckGround(1);
                    int Corner()
                    {
                        host.UpdateLayout();
                        var bitmap = new RenderTargetBitmap(16, 16, 96, 96, PixelFormats.Pbgra32);
                        bitmap.Render(host);
                        var pixel = new byte[4];
                        bitmap.CopyPixels(new Int32Rect(8, 8, 1, 1), pixel, 4, 0);
                        return pixel[0];
                    }

                    // Both pictures leave the same amount of palette visible in this corner.
                    art.Opacity = 1;
                    foreach (var opacity in new[] { 0d, 0.25, 0.5, 0.75, 1 })
                    {
                        home.Opacity = opacity;
                        Assert.InRange(Corner(), 31, 33);
                    }
                    host.Resources["HomePicture"] = Brushes.Gray;
                    home.Opacity = 0.5;
                    Assert.InRange(Corner(), 23, 25);
                    home.Opacity = 0.6;
                    art.Visibility = Visibility.Hidden;
                    CheckGround(0.6);
                    Assert.Equal(0.6, glass.Opacity);
                    home.Content = new { Art = "cover.jpg", ArtIsCover = true };
                    CheckGround(0);

                    // A section without game art blends from its wallpaper at the same corner.
                    wallpapers[1].Template = (ControlTemplate)XamlReader.Parse(new XElement(ns + "ControlTemplate",
                        new XElement(ns + "Border", new XAttribute("Background", "Gray"))).ToString());
                    host.Resources["HomePicture"] = Brushes.Transparent;
                    home.Opacity = 1;
                    Assert.InRange(Corner(), 127, 129);
                    art.Visibility = Visibility.Visible;
                    Assert.InRange(Corner(), 127, 129);
                    home.Opacity = 0.5;
                    Assert.InRange(Corner(), 79, 81);

                    source.Source = null;
                    host.Resources["LibraryPicture"] = Brushes.Transparent;
                    home.Content = new { Art = "game.jpg", ArtIsCover = false };
                    host.Resources["HomePicture"] = Brushes.White;
                    Assert.InRange(Corner(), 79, 81);
                }
                finally { window.Close(); }
            });
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void GameMenuShowsCompletionBesideAchievementsOrAsTheFirstAction(bool achievements)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var menu = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "GameMenu.xaml")).Root;
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var dictionary = new XElement(menu.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    menu.Elements().SkipWhile(e => (string)e.Attribute(x + "Key") != "NagiGameMenuItemStyle"));
                var resources = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
                var completion = new GameMenuEntry(GameMenuRole.Completion, "Completion", null, null) { Value = "Played" };
                var entries = new List<GameMenuEntry> { new GameMenuEntry(GameMenuRole.EditImages, "Edit images", null, null), completion };
                if (achievements) entries.Add(new GameMenuEntry(GameMenuRole.Achievements, "Achievements", null, null));
                var plan = GameMenuPlan.Arrange(entries, entry => entry.Role);
                var host = new ContentControl
                {
                    ContentTemplate = (DataTemplate)resources["NagiGameMenuTemplate"],
                    Content = new GameMenuModel { Tiles = plan.Tiles, List = plan.List, Toggles = plan.Toggles, Danger = plan.Danger }
                };
                var window = new Window { Content = host, Width = 552, Height = 720, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                window.Resources.MergedDictionaries.Add(resources);
                try
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var tiles = VisualTree.Named<ItemsControl>(host, "NagiGameMenuTiles");
                    Assert.Equal(achievements, tiles.IsVisible);
                    var button = Assert.Single(VisualTree.Descendants(host).OfType<Button>(), b => b.DataContext == completion);
                    Assert.True(button.IsVisible);
                    Assert.Equal(achievements, VisualTree.IsInside(tiles, button));
                    var value = Assert.Single(VisualTree.Descendants(button).OfType<TextBlock>(), t => t.Text == "Played");
                    if (!achievements)
                    {
                        Assert.Equal(0, Grid.GetRow(value));
                        Assert.Equal(1, Grid.GetColumn(value));
                    }
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void NativeAndControllerDialogActionsShareOneFocusTemplate()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            XElement Resource(string file, string key) => XDocument.Load(Path.Combine(ThemeFolder(), file)).Root
                .Elements().Single(element => (string)element.Attribute(x + "Key") == key);
            var actionText = Resource("Constants.xaml", "NagiDialogActionText");
            Assert.Equal("{StaticResource NagiBodyText}", (string)actionText.Attribute("BasedOn"));
            Assert.Contains(actionText.Elements(), node => (string)node.Attribute("Property") == "FontWeight" &&
                (string)node.Attribute("Value") == "ExtraBold");
            var primary = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "GameMenu.xaml"))
                .Descendants().Single(node => (string)node.Attribute(x + "Name") == "NagiGameMenuPrimary");
            foreach (var action in new[] { primary, Resource("Views/Main.xaml", "NagiQuickLabelTemplate") })
                Assert.Contains(action.Descendants(), node => (string)node.Attribute("Style") == "{DynamicResource NagiDialogActionText}");

            var template = Resource("Constants.xaml", "NagiDialogButtonTemplate");
            Assert.Contains(template.Descendants(), node => (string)node.Attribute("Property") == "IsKeyboardFocused");
            Assert.Contains(template.Descendants(), node => (string)node.Attribute("Property") == "Tag");
            foreach (var style in new[]
            {
                Resource("Views/MessageBox.xaml", "MessageBoxButton"),
                Resource("Views/ItemSelection.xaml", "ItemSelectionFooterButton"),
                Resource("Views/NotificationsMenu.xaml", "NotificationsMenuDismissButton"),
                Resource("Views/GameMenu.xaml", "NagiGameMenuPillStyle")
            })
            {
                Assert.Contains(style.Elements(), node => (string)node.Attribute("Value") == "{DynamicResource NagiDialogButtonTemplate}");
                Assert.DoesNotContain(style.Elements(), node => (string)node.Attribute("Property") == "Focusable" &&
                    (string)node.Attribute("Value") == "False");
            }
        }

        [Fact]
        public void CompanionDialogUsesGlassAndGroupsAllFiveCompanions()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
                var constants = XDocument.Load(Path.Combine(ThemeFolder(), "Constants.xaml")).Root;
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var keys = new[]
                {
                    "NagiGlassStyle", "NagiDialogGlassStyle", "NagiHintsPanel", "NagiHintTemplate", "NagiDialogButtonTemplate", "NagiPadDialogButtonStyle",
                    "NagiDialogButtonStyle", "NagiMainActionStyle", "NagiCompactActionHeight", "NagiQuickSurfaceBrush",
                    "NagiQuickEdgeBrush", "NagiQuickCardStyle", "NagiCompanionAddonsTemplate"
                };
                var dictionary = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    new XAttribute(XNamespace.Xmlns + "sys", main.GetNamespaceOfPrefix("sys").NamespaceName),
                    main.Elements().Concat(constants.Elements()).Where(e => keys.Contains((string)e.Attribute(x + "Key"))));
                var resources = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
                var host = new ContentControl
                {
                    Name = CompanionAddonsCard.HostName,
                    ContentTemplate = (DataTemplate)resources["NagiCompanionAddonsTemplate"]
                };
                var window = new Window { Content = host, Width = 1280, Height = 720, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                window.Resources.MergedDictionaries.Add(resources);
                try
                {
                    window.Show();
                    var checks = CompanionAddons.Check(Array.Empty<string>(), Array.Empty<string>(), new[] { HltbReader.AddonId });
                    var card = new CompanionAddonsCard(new LiveState(), checks);
                    card.Attach(window);
                    Assert.True(card.Open(false));
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var borders = VisualTree.Descendants(host).OfType<Border>().ToList();
                    Assert.Single(borders, b => Equals(b.Tag, GlassSurfaces.ModalTag));
                    Assert.Equal(5, borders.Count(b => b.Style == resources["NagiQuickCardStyle"]));
                    Assert.Equal(4, VisualTree.Descendants(host).OfType<Button>().Count(b => b.Name == "InstallAddon" && b.IsVisible));
                }
                finally { window.Close(); }
            });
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
                    "NagiWallpaperLayersTemplate", "NagiBackdropTemplate", "NagiGlassStyle", "NagiDialogGlassStyle", "NagiHintsPanel",
                    "NagiHintTemplate", "NagiDialogButtonTemplate", "NagiPadDialogButtonStyle", "NagiDialogButtonStyle", "NagiWizardStepsPanel", "NagiWizardStepTemplate", "NagiMainActionStyle", "NagiCompactActionHeight",
                    "NagiQuickSurfaceBrush", "NagiQuickEdgeBrush", "NagiQuickCardStyle", "NagiSettingChevronStyle",
                    "NagiSettingRowStyle", "NagiWizardPreferencesTemplate"
                };
                var dictionary = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    new XAttribute(XNamespace.Xmlns + "sys", main.GetNamespaceOfPrefix("sys").NamespaceName),
                    main.Elements().Concat(constants.Elements()).Where(e => keys.Contains((string)e.Attribute(x + "Key"))));
                var resources = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
                var wizard = new WizardPreferences(new LiveState(), new SettingsStore("unused.json"), _ => true);
                var host = new ContentControl
                {
                    Name = "NagiWizardPreferencesHost", ContentTemplate = (DataTemplate)resources["NagiWizardPreferencesTemplate"]
                };
                var window = new Window
                {
                    Content = host, Width = 1920, Height = 1080, WindowStyle = WindowStyle.None, ShowActivated = false,
                    ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                window.Resources.MergedDictionaries.Add(resources);
                var wallpaper = new ImageBrush();
                window.Resources["NagiWallpaperLayerA"] = wallpaper;
                window.Resources["NagiBackgroundBrush"] = Brushes.MistyRose;
                window.Resources["NagiSurfaceBrush"] = Brushes.SlateGray;
                window.Resources[DialogBackdrop.ShadeResource] = Brushes.DarkSlateGray;
                var glass = new GlassSurfaces(window.Dispatcher, new MotionPublisher(window.Resources), null);
                try
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    wizard.Attach(window);
                    Assert.True(wizard.Open(new NagiSettings()));
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var model = Assert.IsType<WizardPreferencesModel>(host.Content);
                    var switchRow = VisualTree.Descendants(host).OfType<Button>().First(b => b.Command == model.Rows[2].Pick);
                    Assert.True(VisualTree.Named<Border>(switchRow, "Track").IsVisible);
                    var choice = model.Rows[1];
                    var buttons = VisualTree.Descendants(host).OfType<Button>().Where(b => b.IsVisible).ToList();
                    Assert.Contains(buttons, b => b.Command == choice.PreviousValue);
                    Assert.Contains(buttons, b => b.Command == choice.NextValue);
                    var back = Assert.Single(buttons, b => b.Command == model.Back);
                    var next = Assert.Single(buttons, b => b.Command == model.Finish);
                    var template = Assert.IsType<ControlTemplate>(resources["NagiDialogButtonTemplate"]);
                    Assert.Same(template, back.Template);
                    Assert.Same(template, next.Template);
                    window.Resources["NagiFocusBrush"] = Brushes.White;
                    window.Resources["NagiOnFocusBrush"] = Brushes.Black;
                    void Press(PadButton key) =>
                        wizard.Handle(new NagiInput(key, ButtonGrammar.ActionFor(key), InputKind.Press, InputSource.Controller));
                    foreach (var row in model.Rows) Press(PadButton.Down);
                    window.UpdateLayout();
                    Assert.True(((Border)template.FindName("Ring", next)).IsVisible);
                    Assert.False(((Border)template.FindName("Ring", back)).IsVisible);
                    Press(PadButton.Left);
                    window.UpdateLayout();
                    Assert.False(((Border)template.FindName("Ring", next)).IsVisible);
                    Assert.True(((Border)template.FindName("Ring", back)).IsVisible);
                    Assert.Same(Brushes.White, ((Border)template.FindName("Fill", back)).Background);
                    Assert.Same(Brushes.Black, back.Foreground);
                    Assert.Equal(52, back.ActualHeight);
                    Assert.True(back.TranslatePoint(new Point(), host).X < next.TranslatePoint(new Point(), host).X);
                    Assert.DoesNotContain(VisualTree.Descendants(host).OfType<Border>(), b => Equals(b.Tag, "NagiCardGlass"));
                    var backdrop = VisualTree.Named<Grid>(host, "NagiGlassBackdrop");
                    var surface = Assert.Single(VisualTree.Descendants(host).OfType<Border>(),
                        border => Equals(border.Tag, GlassSurfaces.ModalTag));
                    Assert.True(surface.IsVisible);
                    Assert.Same(backdrop, Assert.IsType<Viewbox>(surface.Parent).Tag);
                    var material = Assert.IsType<DrawingBrush>(surface.Background);
                    var glassLayers = Assert.IsType<DrawingGroup>(material.Drawing);
                    var behind = Assert.IsType<DrawingGroup>(glassLayers.Children[0]);
                    Assert.Equal(2, behind.Children.Count);
                    Assert.Same(PageGlass.Surface(backdrop), behind.Children[0]);
                    Assert.Same(Brushes.DarkSlateGray, Assert.IsType<GeometryDrawing>(behind.Children[1]).Brush);
                    glass.Enabled = false;
                    Assert.Same(Brushes.SlateGray, surface.Background);
                    glass.Enabled = true;
                    Assert.IsType<DrawingBrush>(surface.Background);
                    var layers = VisualTree.Named<Control>(backdrop, "WallpaperLayers");
                    Assert.True(layers.IsVisible);
                    Assert.Same(wallpaper, VisualTree.Named<System.Windows.Shapes.Rectangle>(layers, "LayerA").Fill);
                    Assert.Same(Brushes.MistyRose, Assert.IsType<Grid>(VisualTreeHelper.GetParent(layers)).Background);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void InPageDialogsShareTheQuickMenuGlassAndShade()
        {
            var theme = ThemeFolder();
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(theme, "Views", "Main.xaml"));
            var details = XDocument.Load(Path.Combine(theme, "Views", "GameDetails.xaml"));

            XElement Named(XContainer document, string name) =>
                document.Descendants().Single(element => (string)element.Attribute(x + "Name") == name);

            void AssertTreatment(XElement template, XElement panel, XElement shade)
            {
                Assert.Contains(panel, template.Descendants());
                Assert.Contains(shade, template.Descendants());
                Assert.Equal("{DynamicResource NagiDialogGlassStyle}", (string)panel.Attribute("Style"));
                Assert.Equal("{DynamicResource NagiScrimSoftBrush}", (string)shade.Attribute("Background"));
            }

            var reader = Named(details, "NagiNewsReader");
            AssertTreatment(reader, Named(reader, "NagiNewsReaderCard"), Named(reader, "NagiNewsReaderShade"));
            var achievement = main.Root.Elements().Single(element => (string)element.Attribute(x + "Key") == "NagiAchievementLargeTemplate");
            var achievementLayers = achievement.Element(achievement.Name.Namespace + "Grid").Elements().ToArray();
            AssertTreatment(achievement, achievementLayers[1], achievementLayers[0]);

            var friends = main.Root.Elements().Single(element => (string)element.Attribute(x + "Key") == "NagiFriendsTemplate");
            var profile = Named(friends, "Profile");
            var profileLayers = profile.Elements().ToArray();
            AssertTreatment(profile, profileLayers[1], profileLayers[0]);
            var sound = main.Root.Elements().Single(element => (string)element.Attribute(x + "Key") == "NagiSoundPackBrowserTemplate");
            AssertTreatment(sound, Named(sound, "NagiSoundPackDialog"), Named(sound, "NagiSoundPackShade"));
            var call = main.Root.Elements().Single(element => (string)element.Attribute(x + "Key") == "NagiIncomingCallTemplate");
            var callCard = Named(call, IncomingCallDialog.CardName);
            AssertTreatment(call, callCard, callCard.ElementsBeforeSelf().Single());
            // Nagi Core moves focus to these by name.
            foreach (var name in new[] { "NagiSoundPackResults", "NagiSoundPackCatalog", "NagiSoundPackInstalled", "NagiSoundPackSearch", "NagiSoundPackRetry" })
                Named(sound, name);

            var constants = XDocument.Load(Path.Combine(theme, "Constants.xaml"));
            var style = constants.Root.Elements().Single(e => (string)e.Attribute(x + "Key") == "NagiDialogGlassStyle");
            Assert.Equal("{StaticResource NagiGlassStyle}", (string)style.Attribute("BasedOn"));
            Assert.Equal(GlassSurfaces.ModalTag, (string)style.Elements().Single(e =>
                (string)e.Attribute("Property") == "Tag").Attribute("Value"));
            var profileStyle = constants.Root.Elements().Single(e => (string)e.Attribute(x + "Key") == "NagiProfileCardStyle");
            Assert.Equal("{StaticResource NagiDialogGlassStyle}", (string)profileStyle.Attribute("BasedOn"));
            var look = Named(main, "NagiProfilesLook");
            Assert.Equal("{Binding ElementName=NagiGlassBackdrop}", (string)look.Attribute("Tag"));
            foreach (var step in new[] { "NameVisibility", "AvatarStepVisibility" })
            {
                var pair = look.Elements().Where(e => (string)e.Attribute("Visibility") == "{Binding " + step + "}").ToList();
                Assert.Equal(2, pair.Count);
                Assert.Equal("{DynamicResource NagiScrimSoftBrush}", (string)pair[0].Attribute("Background"));
                Assert.Equal("{DynamicResource NagiProfileCardStyle}", (string)pair[1].Attribute("Style"));
                Assert.Null(pair[1].Attribute("Tag"));
            }
            var confirm = main.Descendants().Single(e => (string)e.Attribute("Visibility") == "{Binding ConfirmVisibility}");
            Assert.Equal("{Binding ElementName=NagiGlassBackdrop}", (string)confirm.Attribute("Tag"));
            Assert.Equal("{DynamicResource NagiScrimSoftBrush}", (string)confirm.Attribute("Background"));
            Assert.Null(confirm.Elements().First().Attribute("Tag"));
            var addons = main.Root.Elements().Single(e => (string)e.Attribute(x + "Key") == "NagiCompanionAddonsTemplate");
            var borders = addons.Descendants().Where(e => e.Name.LocalName == "Border").ToList();
            AssertTreatment(addons, borders[1], borders[0]);
            var signIn = main.Root.Elements().Single(e => (string)e.Attribute(x + "Key") == "NagiSignInTemplate");
            Assert.Equal("{DynamicResource NagiScrimSoftBrush}", (string)signIn.Elements().First().Attribute("Background"));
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
                    "NagiSectionKeyStyle", "NagiSpotlightTemplate", "NagiCoverStyle", "NagiHomeArtVeilMask", "NagiThemeGridPanel",
                    "NagiThemeFocusRingStyle", "NagiThemeAppliedTemplate", "NagiThemePaletteStyle", "NagiThemeTileStyle",
                    "NagiWallpaperItemStyle", "NagiWallpaperGroupTemplate", "NagiThemeSectionPreviewTemplate",
                    "NagiHomeArtPlacement", "NagiHomeGridFadeStyle", "NagiHomeCoverContainerStyle", "NagiThemeHomePreviewTemplate", "NagiWizardStepsPanel", "NagiWizardStepTemplate", "NagiThemesTemplate", "NagiGlassStyle", "NagiDialogGlassStyle", "NagiCardGlassStyle",
                    "NagiFocusRingBorder", "NagiThemeFocusRingRadius", "NagiFooterRowHeight", "NagiCompactActionHeight", "NagiMainActionStyle",
                    "NagiGlassButtonStyle", "NagiCompactGlassButtonStyle", "NagiThemeTileTemplate", "NagiSectionBackButtonStyle", "NagiTitleText", "NagiTextTitle",
                    "NagiTwoColumnListWidth", "NagiTwoColumnGutter"
                };
                var dictionary = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    new XAttribute(XNamespace.Xmlns + "sys", main.GetNamespaceOfPrefix("sys").NamespaceName),
                    main.Elements().Concat(constants.Elements()).Where(e => keys.Contains((string)e.Attribute(x + "Key"))));
                var resources = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
                var palette = Palette.Parse("nagi", "{}", null);
                var applied = new PaletteItem(palette) { IsApplied = true };
                var focused = new PaletteItem(Palette.Parse("night", "{}", null)) { IsFocused = true };
                var settings = ThemesScreen.TileRows.Concat(new[] { "NagiCoreTextVeil", "NagiCoreTextShuffleMyWallpapers" })
                    .Select(key => new ThemeTile(SettingRow.Info(key, "", () => "Normal"))).ToList();
                foreach (var tile in settings) tile.Row.Refresh(new NagiSettings());
                var blur = new ThemeTile(SettingRow.Slider("NagiCoreTextWallpaperBlur", "", s => s.WallpaperBlur,
                    (s, v) => s.WallpaperBlur = v, 0, 100, 5, v => v + "%"));
                blur.Row.Refresh(new NagiSettings { WallpaperBlur = 25 });
                settings.Insert(3, blur);
                var finished = false;
                var done = new ThemeTile(SettingRow.ActionRow(() => "Terminer", () => "", () => { }))
                {
                    Pick = new ActionCommand(() => finished = true)
                };
                settings.Add(done);
                var model = new ThemesModel(new[] { applied, focused }, settings) { FocusedPalette = focused, BackLabel = "Settings" };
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
                window.Resources["NagiFocusBrush"] = Brushes.White;
                window.Resources["NagiOnFocusBrush"] = Brushes.Black;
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

                    var page = VisualTree.Named<Grid>(host, "ThemesPage");
                    var pill = VisualTree.Named<Button>(host, "ThemesBackPill");
                    Point At(FrameworkElement element) => element.TranslatePoint(new Point(), page);
                    Assert.True(pill.IsVisible);
                    Assert.False(pill.Focusable);
                    Assert.Equal("Settings", pill.Content);
                    Assert.Equal(96, At(pill).X, 1);
                    Assert.Equal(28, At(pill).Y, 1);
                    var title = VisualTree.Descendants(VisualTree.Named<StackPanel>(host, "ThemesPageHeader")).OfType<TextBlock>()
                        .Single(text => text.Style == resources["NagiTitleText"]);
                    Assert.Equal(28 + pill.ActualHeight + 12, At(title).Y, 1);
                    var choices = VisualTree.Named<Border>(host, "ThemeChoicesPanel");
                    Assert.Equal(96, At(choices).X, 1);
                    Assert.Equal(At(title).Y + title.ActualHeight + 24, At(choices).Y, 1);
                    Assert.Equal(1080 - 96, At(choices).Y + choices.ActualHeight, 1);
                    Assert.Equal(96 + choices.ActualWidth + 36, At(homePreview).X, 1);
                    Assert.True(At(homePreview).Y + homePreview.ActualHeight <= 1080 - 96);

                    var paletteButton = ButtonFor(applied);
                    // Three fixed-width thumbnails a row: neighbours keep a gap instead of covering each other's names.
                    var firstThumb = (FrameworkElement)VisualTreeHelper.GetChild(paletteButton, 0);
                    var secondThumb = (FrameworkElement)VisualTreeHelper.GetChild(ButtonFor(focused), 0);
                    Assert.True(At(secondThumb).X - (At(firstThumb).X + firstThumb.ActualWidth) >= 8, "Theme thumbnails overlap");
                    Assert.True(At(firstThumb).X >= At(choices).X, "Theme thumbnails run out of their panel");
                    Assert.True(
((Control)paletteButton.Template.FindName("Applied", paletteButton)).IsVisible);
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
                    // A setting tile focuses like a settings row: the filled pill alone, no ring.
                    Assert.Null(settingButton.Template.FindName("Ring", settingButton));
                    settings[0].IsFocused = false;
                    Assert.True(card.IsVisible);
                    Assert.Equal(Colors.Transparent, ((SolidColorBrush)settingFill.Background).Color);

                    var doneButton = ButtonFor(done);
                    Assert.Same(resources["NagiCompactGlassButtonStyle"], doneButton.Style.BasedOn);
                    Assert.Equal("Terminer", doneButton.Content);
                    var customize = VisualTree.Named<StackPanel>(host, "CustomizePreview");
                    var secondRow = VisualTree.Named<ItemsControl>(host, "SecondThemeTileRow");
                    var blurButton = ButtonFor(blur);
                    Assert.Equal(3, secondRow.Items.Count);
                    Assert.Equal(settingButton.ActualWidth, blurButton.ActualWidth, 2);
                    var track = Assert.IsType<Grid>(blurButton.Template.FindName("BlurTrack", blurButton));
                    Assert.True(track.IsVisible && track.ActualWidth > 0);
                    Assert.Equal(.25, Assert.IsType<ScaleTransform>(track.Children[1].RenderTransform).ScaleX);
                    Assert.False(((Grid)settingButton.Template.FindName("BlurTrack", settingButton)).IsVisible);
                    var doneOrigin = doneButton.TranslatePoint(new Point(), customize);
                    Assert.Equal(customize.ActualWidth / 2, doneOrigin.X + doneButton.ActualWidth / 2, 3);
                    Assert.True(doneOrigin.Y > secondRow.TranslatePoint(new Point(0, secondRow.ActualHeight), customize).Y);
                    Assert.True(At(customize).Y + customize.ActualHeight <= 1080 - 96, "Customize runs into the hints");
                    Assert.False(doneButton.Focusable);
                    var doneRing = Assert.IsType<Border>(doneButton.Template.FindName("Ring", doneButton));
                    var doneSelection = Assert.IsType<Border>(doneButton.Template.FindName("Selection", doneButton));
                    Assert.Null(doneSelection.Background);
                    done.IsFocused = true;
                    // Focus fills Done like the Hub editor's buttons, with no ring.
                    Assert.Same(Brushes.White, doneSelection.Background);
                    Assert.False(doneRing.IsVisible);
                    doneButton.Command.Execute(null);
                    Assert.True(finished);

                    var preview = VisualTree.Named<ContentControl>(host, "SectionPreview");
                    var previewBackdrop = VisualTree.Named<Grid>(preview, "NagiGlassBackdrop");
                    Assert.Equal(3, GlassFor(previewBackdrop).Length);
                    Assert.All(GlassFor(previewBackdrop), border => Assert.Same(Brushes.SlateGray, border.Background));

                    var content = VisualTree.Named<Grid>(host, "NagiThemesContent");
                    var panel = VisualTree.Named<Border>(host, "ThemeChoicesPanel");
                    window.Resources[DialogBackdrop.ShadeResource] = Brushes.DarkSlateGray;
                    model.FirstSetup = true;
                    Assert.False(doneButton.IsVisible);
                    Assert.Same(Brushes.DarkSlateGray, content.Background);
                    Assert.Same(pickerBackdrop, content.Tag);
                    Assert.Equal(GlassSurfaces.ModalTag, panel.Tag);
                    Assert.False(pill.IsVisible);
                    Assert.True(VisualTree.Named<StackPanel>(host, "ThemesWizardHeader").IsVisible);
                    model.IsCustomizeStep = false;
                    Assert.Same(pickerBackdrop, homePreview.Tag);
                    Assert.Equal(GlassSurfaces.ModalTag, VisualTree.Named<Border>(host, "ThemeCaptionPanel").Tag);
                    model.FirstSetup = false;
                    Assert.Null(content.Background);
                    Assert.Equal(2, GlassFor(pickerBackdrop).Length);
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

        [Theory]
        [InlineData("Main.xaml", "NagiHomeChips", "NagiShelfChipStyle")]
        [InlineData("Main.xaml", "NagiLibraryChips", "NagiFilterChipStyle")]
        [InlineData("GameDetails.xaml", "NagiGamePageTabs", "NagiShelfChipStyle")]
        [InlineData("Main.xaml", "NagiStoreTabs", "NagiFilterChipStyle")]
        public void ChipRowsShareOneSlidingTint(string file, string row, string chipStyle)
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", file)).Root;
            var chips = main.Descendants().Single(e => (string)e.Attribute(x + "Name") == row);
            var group = chips.Parent;
            var pill = group.Elements(main.Name.Namespace + "Canvas").Single()
                .Elements(main.Name.Namespace + "Path").Single();
            var button = chips.Descendants(main.Name.Namespace + "Button").Single();

            Assert.Equal(main.Name.Namespace + "Grid", group.Name);
            Assert.Equal(SlidingPill.ChipPillName, (string)pill.Attribute(x + "Name"));
            Assert.Equal("False", (string)pill.Parent.Attribute("IsHitTestVisible"));
            Assert.Contains(main.Name.Namespace + "RectangleGeometry", pill.Descendants().Select(e => e.Name));
            Assert.Equal("NagiSlidingPill", (string)button.Attribute("Tag"));
            Assert.Contains(chipStyle, (string)button.Attribute("Style"));
        }

        [Fact]
        public void ChipsStackTheirNamesForTheCrossfadeAndHideTheirTintUnderASlidingPill()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
            var style = main.Elements().Single(e => (string)e.Attribute(x + "Key") == "NagiFilterChipStyle");
            var names = style.Descendants().Select(e => (string)e.Attribute(x + "Name")).Where(n => n != null).ToArray();

            Assert.Contains(SlidingPill.ChipLabelName, names);
            Assert.Contains(SlidingPill.ChipLabelOnName, names);
            // Rows without a pill (the theme preview) still tint the current chip themselves.
            Assert.Contains("NagiChipTint", names);
            var tagged = style.Descendants().Single(e => (string)e.Attribute("Property") == "Tag" && (string)e.Attribute("Value") == "NagiSlidingPill");
            Assert.Contains(tagged.Elements(), e => (string)e.Attribute("TargetName") == "NagiChipTint" && (string)e.Attribute("Value") == "Collapsed");
        }

        [Fact]
        public void ReachedBadgeKeepsTheBellHitAreaAndUsesThePaletteForContrast()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                XElement Load(string file) => XDocument.Load(Path.Combine(ThemeFolder(), file)).Root;
                var main = Load("Views/Main.xaml");
                var keys = new[] { "NagiGlassStyle", "NagiIconStyle", "NagiIconBell", "NagiIconCheck",
                    "NagiFriendsRingStyle", "NagiStoreTileTemplate", "NagiFriendsButton" };
                var root = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    Load("Constants.xaml").Elements().Concat(Load("Media.xaml").Elements()).Concat(main.Elements())
                        .Where(e => keys.Contains((string)e.Attribute(x + "Key"))));
                var resources = (ResourceDictionary)XamlReader.Parse(root.ToString());
                resources["NagiSuccessBrush"] = Brushes.LightGreen;
                resources["NagiBackgroundBrush"] = Brushes.Black;
                var host = new ContentControl { Resources = resources, ContentTemplate = (DataTemplate)resources["NagiStoreTileTemplate"] };
                var edit = new ActionCommand(() => { });
                var game = new StoreGame { Name = "Sample", Discount = 40 };
                foreach (bool reached in new[] { true, false })
                {
                    host.Content = new StoreTile(game, false) { Reached = reached, AlertText = "Status", EditAlert = edit };
                    host.Measure(new Size(320, 320));
                    host.Arrange(new Rect(0, 0, 320, 320));
                    host.UpdateLayout();
                    var button = VisualTree.Named<Button>(host, "AlertBell");
                    var badge = VisualTree.Named<Border>(host, "ReachedBadge");
                    var bell = VisualTree.Named<Border>(host, "BellGlass");
                    Assert.Same(edit, button.Command);
                    Assert.Equal(new Size(38, 38), button.RenderSize);
                    Assert.Equal(reached ? Visibility.Collapsed : Visibility.Visible, bell.Visibility);
                    Assert.Equal(reached ? Visibility.Visible : Visibility.Collapsed, badge.Visibility);
                    if (!reached) continue;

                    Assert.Equal(new Size(28, 28), badge.RenderSize);
                    Assert.Equal(new Point(10, 0), badge.TranslatePoint(new Point(), button));
                    var check = Assert.IsType<System.Windows.Shapes.Path>(badge.Child);
                    Assert.Same(resources["NagiIconCheck"], check.Data);
                    Assert.Same(Brushes.LightGreen, badge.Background);
                    Assert.Same(Brushes.Black, check.Stroke);
                    Assert.Same(Brushes.LightGreen, VisualTree.Named<TextBlock>(host, "AlertCaption").Foreground);
                    resources["NagiSuccessBrush"] = Brushes.DarkGreen;
                    resources["NagiBackgroundBrush"] = Brushes.White;
                    Assert.Same(Brushes.DarkGreen, badge.Background);
                    Assert.Same(Brushes.White, check.Stroke);
                }
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void WishlistOverlaysCollapseWithoutCoreAndOnlyTheEditorReceivesInput()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
            XElement Named(string name) => main.Descendants().Single(e => (string)e.Attribute(x + "Name") == name);
            foreach (var host in new[] { Named("NagiAlertNotice"), Named("NagiAlertEditor") })
            {
                var trigger = host.Descendants(main.Name.Namespace + "Trigger").Single();
                Assert.Equal("{x:Null}", (string)trigger.Attribute("Value"));
                Assert.Equal("Collapsed", (string)trigger.Elements().Single().Attribute("Value"));
            }
            Assert.Equal("False", (string)Named("NagiAlertNotice").Attribute("IsHitTestVisible"));
            foreach (var art in new[] { "EditorArt", "NoticeArt" })
            {
                var template = Named(art).Ancestors(main.Name.Namespace + "DataTemplate").First();
                var hide = template.Descendants(main.Name.Namespace + "DataTrigger")
                    .Single(t => (string)t.Attribute("Binding") == "{Binding Tile.Picture}");
                Assert.Equal("{x:Null}", (string)hide.Attribute("Value"));
                Assert.Equal(art, (string)hide.Elements().Single().Attribute("TargetName"));
                Assert.Equal("Collapsed", (string)hide.Elements().Single().Attribute("Value"));
            }
            Assert.Equal("Collapsed", (string)Named("WishlistPlaceholder").Attribute("Visibility"));
            Assert.Equal("Collapsed", (string)Named("AlertBell").Attribute("Visibility"));
            Assert.Equal("Collapsed", (string)Named("AlertStatus").Attribute("Visibility"));
            Assert.Contains(Named("AlertBell").Parent.Elements(), e => (string)e.Attribute(x + "Name") == "Low");
            Assert.All(Named("AlertPanel").Descendants(main.Name.Namespace + "Button"),
                b => Assert.Equal("{DynamicResource NagiPadDialogButtonStyle}", (string)b.Attribute("Style")));
        }

        [Fact]
        public void TheStatusRowHoldsEveryTopRightPillSoTheStorePageGlassesThemAll()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
            var row = main.Descendants().Single(e => (string)e.Attribute(x + "Name") == GlassSurfaces.StatusRowName);
            var names = row.Descendants().Select(e => (string)e.Attribute(x + "Name")).Where(n => n != null).ToArray();

            Assert.Contains(row.Ancestors(), e => (string)e.Attribute(x + "Name") == TopBar.ElementName);
            Assert.Contains("PART_ButtonNotifications", names);
            Assert.Contains("NagiFriendsPill", names);
            Assert.Contains("NagiStatusPill", names);
        }

        [Fact]
        public void SettingsGamePreviewProtectsHintsOnlyWhileArtIsPresent()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
                var preview = new XElement(main.Descendants().Single(e => (string)e.Attribute(x + "Name") == "NagiSettingsGamePreview"));
                preview.SetAttributeValue(XNamespace.Xmlns + "x", x.NamespaceName);
                var grid = (Grid)XamlReader.Parse(preview.ToString());
                grid.Resources["NagiFooterFade"] = Brushes.White;
                var model = new SettingsModel(new SettingsGroup[0]);
                grid.DataContext = model;
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                Assert.Equal(Visibility.Collapsed, grid.Visibility);
                model.GameArt = new DrawingImage();
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                Assert.Equal(Visibility.Visible, grid.Visibility);
                var footer = grid.Children.OfType<Border>().Single(b => b.VerticalAlignment == VerticalAlignment.Bottom);
                Assert.Same(Brushes.White, footer.Background);
                grid.Resources["NagiFooterHintsVisibility"] = Visibility.Collapsed;
                Assert.Equal(Visibility.Collapsed, footer.Visibility);
                model.GameArt = null;
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                Assert.Equal(Visibility.Collapsed, grid.Visibility);
            });
        }

        [Fact]
        public void CustomizeGuideSamplesItsOwnWallpaperForGlass()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var theme = ThemeFolder();
                var main = XDocument.Load(Path.Combine(theme, "Views", "Main.xaml")).Root;
                var constants = XDocument.Load(Path.Combine(theme, "Constants.xaml")).Root;
                XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
                var keys = new[]
                {
                    "NagiWallpaperLayersTemplate", "NagiBackdropTemplate", "NagiGlassStyle", "NagiSectionBackButtonStyle",
                    "NagiGuideEditorTemplate", "NagiGuideButton", "NagiGuideRowTemplate", "NagiSettingChevronStyle",
                    "NagiGuideTemplate", "NagiGuideActionTemplate", "NagiQuickCardStyle"
                };
                var dictionary = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                    new XAttribute(XNamespace.Xmlns + "sys", main.GetNamespaceOfPrefix("sys").NamespaceName),
                    constants.Elements().Concat(main.Elements()).Where(e => keys.Contains((string)e.Attribute(x + "Key"))));
                var resources = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
                var host = new ContentControl
                {
                    ContentTemplate = (DataTemplate)resources["NagiGuideEditorTemplate"],
                    Content = new GuideEditor(new SettingsStore("unused.json"), "Player", null).Model()
                };
                var window = new Window
                {
                    Content = host, Width = 960, Height = 540, WindowStyle = WindowStyle.None, ShowActivated = false,
                    ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                window.Resources.MergedDictionaries.Add(resources);
                window.Resources["NagiSurfaceBrush"] = Brushes.SlateGray;
                var glass = new GlassSurfaces(window.Dispatcher, new MotionPublisher(window.Resources), null);
                try
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var backdrop = VisualTree.Named<Grid>(host, "NagiGlassBackdrop");
                    Assert.True(VisualTree.Named<Control>(backdrop, "WallpaperLayers").IsVisible);
                    var surfaces = VisualTree.Descendants(host).OfType<Border>()
                        .Where(b => b.Tag == backdrop || b.Name == "BackPill").ToArray();
                    Assert.Equal(3, surfaces.Length);
                    foreach (var border in surfaces)
                    {
                        var material = Assert.IsType<DrawingBrush>(border.Background);
                        var layers = Assert.IsType<DrawingGroup>(material.Drawing);
                        var behind = Assert.IsType<DrawingGroup>(layers.Children[0]);
                        Assert.Same(PageGlass.Surface(backdrop), behind.Children[0]);
                    }
                    glass.Enabled = false;
                    Assert.All(surfaces, border => Assert.Same(Brushes.SlateGray, border.Background));
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void GuideSharesQuickActionsAndTheSettingsPageHeader()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
            var editor = main.Elements().Single(e => (string)e.Attribute(x + "Key") == "NagiGuideEditorTemplate");
            Assert.Contains(editor.Descendants(), e => (string)e.Attribute("Style") == "{StaticResource NagiSectionBackButtonStyle}" &&
                (string)e.Attribute("Command") == "{Binding GoBack}");
            Assert.Contains(editor.Descendants(), e => (string)e.Attribute("Style") == "{DynamicResource NagiTitleText}");
            var guide = main.Elements().Single(e => (string)e.Attribute(x + "Key") == "NagiGuideTemplate");
            var buttons = guide.Descendants(main.Name.Namespace + "Button")
                .Where(e => (string)e.Attribute("ContentTemplate") == "{StaticResource NagiGuideActionTemplate}").ToArray();
            Assert.Equal(new[] { "{Binding Resume}", "{Binding Home}" }, buttons.Select(e => (string)e.Attribute("DataContext")));
            Assert.Same(buttons[0].Parent, buttons[1].Parent);
            Assert.Equal("1", (string)buttons[1].Attribute("Grid.Column"));
            Assert.All(buttons, e => Assert.Equal("{DynamicResource NagiPadDialogButtonStyle}", (string)e.Attribute("Style")));
        }

        [Fact]
        public void GameBlurIsLimitedToStillBackdropLayers()
        {
            var views = new[] { "Main.xaml", "GameDetails.xaml" }
                .Select(file => XDocument.Load(Path.Combine(ThemeFolder(), "Views", file)));
            var layers = views.SelectMany(view => view.Descendants())
                .Where(e => (string)e.Attribute("Style") == "{DynamicResource NagiGameArtBlurStyle}").ToArray();
            Assert.Equal(8, layers.Length);
            Assert.Equal(5, layers.Count(e => e.Name.LocalName == "Image"));
            Assert.DoesNotContain(layers.SelectMany(e => e.DescendantsAndSelf()),
                e => e.Attributes().Any(a => a.Value.Contains("TrailerPreview")));
        }

        [Fact]
        public void LibraryArtHasAZoomPartAroundItsPicture()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
            var zoom = main.Descendants().Single(e => (string)e.Attribute(x + "Name") == "NagiLibraryArtZoom");

            Assert.Equal("NagiLibraryArtFrame", (string)zoom.Parent.Attribute(x + "Name"));
            Assert.Contains(main.Name.Namespace + "ScaleTransform", zoom.Descendants().Select(e => e.Name));
            Assert.Contains(zoom.Elements(), e => (string)e.Attribute(x + "Name") == "PART_ImageBackground");
        }

        [Fact]
        public void SectionNamesSitOnOneSharedPill()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
            var pill = main.Descendants().Single(e => (string)e.Attribute(x + "Name") == SlidingPill.SectionPillName);
            var style = main.Elements().Single(e => (string)e.Attribute(x + "Key") == "NagiSectionStyle");
            var names = style.Descendants().Select(e => (string)e.Attribute(x + "Name")).Where(n => n != null).ToArray();

            Assert.Equal(main.Name.Namespace + "Path", pill.Name);
            Assert.Equal(main.Name.Namespace + "Canvas", pill.Parent.Name);
            Assert.Contains(main.Name.Namespace + "RectangleGeometry", pill.Descendants().Select(e => e.Name));
            Assert.Contains(SlidingPill.SectionLabelName, names);
            Assert.Contains(SlidingPill.SectionLabelOnName, names);
            Assert.DoesNotContain(style.Descendants(), e => (string)e.Attribute("Property") == "Background");
        }

        [Fact]
        public void GameAndCallShareTheCompactLayoutOnlyWhenBothAreActive()
        {
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
            var hide = main.Descendants().Single(e => (string)e.Attribute("TargetName") == "RunningStatusBadge");
            Assert.Equal("Visibility", (string)hide.Attribute("Property"));
            Assert.Equal("Collapsed", (string)hide.Attribute("Value"));
            var compact = hide.Parent;
            Assert.Equal(main.Name.Namespace + "MultiDataTrigger", compact.Name);
            var conditions = compact.Descendants(main.Name.Namespace + "Condition").ToArray();
            Assert.Equal(new[] { "{Binding HasRunning}", "{Binding HasVoice}" }, conditions.Select(c => (string)c.Attribute("Binding")));
            Assert.All(conditions, c => Assert.Equal("True", (string)c.Attribute("Value")));
            Assert.Contains(compact.Elements(), e => (string)e.Attribute("TargetName") == "QuickVoiceHeader" && (string)e.Attribute("Value") == "Compact");
        }

        [Fact]
        public void EveryQuickMenuCardActionUsesTheSameTile()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
            var buttons = main.Descendants(main.Name.Namespace + "Button").ToArray();
            foreach (var item in new[] { "{Binding StreamItem}", "{Binding ReturnItem}", "{Binding CloseItem}" })
                Assert.Equal("{StaticResource NagiQuickCardActionStyle}",
                    (string)buttons.Single(b => (string)b.Attribute("DataContext") == item).Attribute("Style"));
            var voice = main.Descendants().Single(e => (string)e.Attribute(x + "Name") == "QuickVoiceActions");
            Assert.Equal("{StaticResource NagiQuickCardActionStyle}", (string)voice.Descendants(main.Name.Namespace + "Button").Single().Attribute("Style"));
        }

        [Fact]
        public void FriendsServicesUseAnIndependentPillWithTheSectionLabelTemplate()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
            var services = main.Descendants().Single(e => (string)e.Attribute(x + "Name") == "ServiceTabs");
            var pill = services.Descendants().Single(e => (string)e.Attribute(x + "Name") == SlidingPill.ServicePillName);
            Assert.Equal(main.Name.Namespace + "Canvas", pill.Parent.Name);
            var buttons = services.Descendants(main.Name.Namespace + "Button").ToArray();
            Assert.Equal(2, buttons.Length);
            Assert.All(buttons, button => Assert.Equal("{StaticResource NagiSectionStyle}", (string)button.Attribute("Style")));
        }

        [Fact]
        public void SectionNamesFollowTheSectionLabelsSetting()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var main = XDocument.Load(Path.Combine(ThemeFolder(), "Views", "Main.xaml")).Root;
            var style = main.Elements().Single(e => (string)e.Attribute(x + "Key") == "NagiSectionStyle");
            var labels = style.Descendants(main.Name.Namespace + "DataTrigger")
                .Where(t => (string)t.Attribute("Binding") == "{Binding Labels}").Select(t => (string)t.Attribute("Value"));

            Assert.Equal(new[] { nameof(SectionLabels.TextAndIcon), nameof(SectionLabels.Icon), nameof(SectionLabels.Compact) }, labels);
            Assert.Equal(2, style.Descendants().Count(e => (string)e.Attribute("Style") == "{StaticResource NagiSectionIconStyle}"));
            var names = style.Descendants().Select(e => (string)e.Attribute(x + "Name")).Where(n => n != null).ToList();
            Assert.Contains(SlidingPill.SectionTextName, names);
            Assert.Contains(SlidingPill.SectionTextOnName, names);
            // Compact closes the names through MaxWidth, never Visibility, so they can open with the slide.
            var compact = style.Descendants().Where(e => e.Name.LocalName == "Setter"
                && ((string)e.Attribute("TargetName") ?? "").StartsWith(SlidingPill.SectionTextName)
                && (e.Parent.Attribute("Value")?.Value == nameof(SectionLabels.Compact)
                    || e.Parent.Descendants().Any(c => c.Name.LocalName == "Condition" && (string)c.Attribute("Value") == nameof(SectionLabels.Compact)))).ToList();
            Assert.NotEmpty(compact);
            Assert.DoesNotContain(compact, e => (string)e.Attribute("Property") == "Visibility");
            Assert.Contains(main.Descendants(), e => (string)e.Attribute(x + "Name") == TopBar.SectionGroupName);
        }

        [Theory]
        [InlineData("Views/Main.xaml", "NagiCoverStyle")]
        [InlineData("Views/Main.xaml", "NagiActivityShelfStyle")]
        [InlineData("DerivedStyles/ListGameItemStyle.xaml", "ListGameItemStyle")]
        public void LiftingCoversNameTheirRingShadowAndLight(string file, string key)
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var root = XDocument.Load(Path.Combine(ThemeFolder(), file)).Root;
            var style = root.Elements().Single(e => (string)e.Attribute(x + "Key") == key);
            var parts = style.Descendants().Where(e => e.Attribute(x + "Name") != null).ToDictionary(e => (string)e.Attribute(x + "Name"));

            Assert.Contains(MotionPublisher.LiftPartName, parts.Keys);
            Assert.Contains(MotionPublisher.RingPartName, parts.Keys);
            Assert.Contains(MotionPublisher.ShadowPartName, parts.Keys);
            Assert.Contains(MotionPublisher.SheenPartName, parts.Keys);
            Assert.Contains(style.Descendants(), e => (string)e.Attribute("TargetName") == MotionPublisher.RingPartName && (string)e.Attribute("Value") == "Visible");
            Assert.DoesNotContain(style.Descendants(), e => (string)e.Attribute("TargetName") == "Ring");
            Assert.Contains(parts[MotionPublisher.ShadowPartName].Descendants(), e => e.Name.LocalName == "DropShadowEffect");
            foreach (var hidden in new[] { MotionPublisher.ShadowPartName, MotionPublisher.SheenPartName })
            {
                var part = parts[hidden];
                Assert.True((string)part.Attribute("Visibility") == "Collapsed" || ((string)part.Attribute("Style") ?? "").Contains("NagiFocus"),
                    $"{hidden} in {key} must start collapsed");
            }
        }
    }
}
