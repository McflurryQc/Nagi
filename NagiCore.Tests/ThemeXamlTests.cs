using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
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
    }
}
