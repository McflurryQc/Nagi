using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;

namespace Nagi.Core.Tests
{
    public sealed class StorageTests
    {
        private static StorageGame Item(string path, ulong? size = 1) => StorageGame.Read(
            new Game("Game") { InstallDirectory = path, IsInstalled = true, InstallSize = size },
            (game, value) => value.Replace("{Root}", @"C:\"));

        private static ResourceDictionary StorageStyles()
        {
            var theme = ThemeXamlTests.ThemeFolder();
            var main = XDocument.Load(System.IO.Path.Combine(theme, "Views", "Main.xaml")).Root;
            var menu = XDocument.Load(System.IO.Path.Combine(theme, "Views", "GameMenu.xaml")).Root;
            var media = XDocument.Load(System.IO.Path.Combine(theme, "Media.xaml")).Root;
            var constants = XDocument.Load(System.IO.Path.Combine(theme, "Constants.xaml")).Root;
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var keys = new[] { "NagiQuickItemStyle", "NagiStorageRowStyle", "NagiSectionBackButtonStyle",
                "NagiTitleText", "NagiBodyText", "NagiLabelText", "NagiHeadingText", "NagiDialogActionText",
                "NagiDialogButtonTemplate", "NagiGameMenuItemStyle", "NagiGameMenuIconStyle", "NagiGameMenuPillStyle",
                "NagiGameMenuDangerStyle", "NagiStorageFolder", "NagiIconInfo", "NagiIconPackageX" };
            var dictionary = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                new XAttribute(XNamespace.Xmlns + "sys", "clr-namespace:System;assembly=mscorlib"),
                constants.Elements().Concat(menu.Elements()).Concat(media.Elements()).Concat(main.Elements())
                    .Where(e => keys.Contains((string)e.Attribute(x + "Key"))));
            var styles = (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
            styles["NagiTextTitle"] = 64d;
            styles["NagiTextHeading"] = 38d;
            styles["NagiTextBody"] = 20d;
            styles["NagiTextLabel"] = 16d;
            styles["NagiQuickSurfaceBrush"] = Brushes.SlateGray;
            styles["NagiInkBrush"] = Brushes.White;
            styles["NagiAccentBrush"] = Brushes.MediumPurple;
            styles["NagiWarningBrush"] = Brushes.Orange;
            return styles;
        }

        private static void CheckDrawerActions(Grid drawer)
        {
            drawer.UpdateLayout();
            var buttons = VisualTree.Descendants(drawer).OfType<Button>().ToArray();
            Assert.Equal(3, buttons.Length);
            void Check(int index, string label, string icon, bool warning = false)
            {
                var button = buttons[index];
                Assert.Same(buttons[0].Parent, button.Parent);
                Assert.Equal(buttons[0].RenderSize, button.RenderSize);
                Assert.Equal(buttons[0].Margin, button.Margin);
                Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment);
                Assert.Same(Brushes.White, button.Foreground);
                var parts = VisualTree.Descendants(button);
                Assert.Contains(parts.OfType<TextBlock>(), t => t.Text == label && t.FontSize == 20);
                Assert.Same(drawer.FindResource(icon), Assert.Single(parts.OfType<System.Windows.Shapes.Path>()).Data);
                var fill = VisualTree.Named<Border>(button, "Fill");
                var ring = VisualTree.Named<Border>(button, "Ring");
                Assert.Same(Brushes.SlateGray, fill.Background);
                Assert.Equal(new CornerRadius(26), fill.CornerRadius);
                Assert.Same(warning ? Brushes.Orange : Brushes.MediumPurple, ring.BorderBrush);
                Assert.Equal(new Thickness(-5), ring.Margin);
                Assert.True(button.Margin.Left >= 5 && button.Margin.Right >= 5 && button.Margin.Top >= 5 && button.Margin.Bottom >= 5);
                Assert.InRange(button.TranslatePoint(new Point(0, button.ActualHeight + 5), drawer).Y, 0, 1080 - 96);
            }
            Check(0, "View game details", "NagiIconInfo");
            Check(1, "Open install folder", "NagiStorageFolder");
            Check(2, "Uninstall game…", "NagiIconPackageX", warning: true);
        }

        [Fact]
        public void ControllerNavigatesTheWindowAndOnlyTheTopLayerResponds()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var canvas = new Grid { Name = "NagiStorageCanvas", Width = 1920, Height = 1080 };
                var host = new Grid { Name = "NagiStorageHost", Children = { canvas } };
                var window = new Window { Content = host, ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
                window.Resources = StorageStyles();
                var panelStyle = new Style(typeof(Border));
                var actionStyle = new Style(typeof(Button));
                var dialogStyle = new Style(typeof(Button));
                window.Resources["NagiCardGlassStyle"] = panelStyle;
                window.Resources["NagiCompactGlassButtonStyle"] = actionStyle;
                window.Resources["NagiDialogButtonStyle"] = dialogStyle;
                var motion = new MotionPublisher(window.Resources);
                motion.Apply(new NagiSettings());
                int probes = 0, details = 0;
                var pending = new TaskCompletionSource<List<StorageVolume>>();
                var screen = new StorageScreen(null, () => window, () => false, _ => { details++; return true; }, motion, token =>
                {
                    if (++probes == 2) return pending.Task;
                    var disk = Disk();
                    disk.Games.AddRange(Enumerable.Range(1, 10000).Select(i => new StorageGame { Name = "Item " + i, Size = (ulong)i, Folder = @"C:\Games" }));
                    var second = new StorageVolume { Id = "drive2", Roots = new[] { @"D:\" }, Label = "Second" };
                    return Task.FromResult(new List<StorageVolume> { disk, second });
                });
                screen.Changed = () => { };
                void Press(PadButton button) => screen.Handle(new NagiInput(button, ButtonGrammar.ActionFor(button),
                    InputKind.Press, InputSource.Controller));
                try
                {
                    window.Show();
                    Assert.Equal(0, probes);
                    screen.Open();
                    Assert.Equal(HintPlace.StorageDrives, screen.Hints);
                    Assert.Equal(2, VisualTree.Descendants(canvas).OfType<Border>().Count(b => b.Style == panelStyle));
                    Assert.Equal(2, VisualTree.Descendants(canvas).OfType<Button>().Count(b => b.Style == actionStyle));
                    canvas.UpdateLayout();
                    Assert.Equal("‹ Settings", VisualTree.Named<Border>(canvas, "BackPill").Child is TextBlock pill ? pill.Text : null);
                    Assert.Contains(VisualTree.Descendants(canvas).OfType<TextBlock>(), t => t.Text == "Manage games" && t.FontSize == 64);
                    Press(PadButton.Right);
                    for (int i = 0; i < 6; i++) Press(PadButton.Down);
                    Assert.Equal(HintPlace.StorageGames, screen.Hints);
                    canvas.UpdateLayout();
                    var rows = VisualTree.Descendants(canvas).OfType<Button>().Where(b => Equals(b.Tag, "Game")).ToList();
                    Assert.Equal(StorageScreen.Page, rows.Count);
                    foreach (var row in rows)
                    {
                        var ring = VisualTree.Named<Border>(row, "Ring");
                        Assert.True(row.Margin.Left >= -ring.Margin.Left && row.Margin.Right >= -ring.Margin.Right);
                        Assert.True(row.Margin.Top >= -ring.Margin.Top && row.Margin.Bottom >= -ring.Margin.Bottom);
                        Assert.True(row.TranslatePoint(new Point(0, row.ActualHeight), canvas).Y - ring.Margin.Bottom <= 1080 - 96);
                        var labels = VisualTree.Descendants(row).OfType<TextBlock>().ToList();
                        Assert.Contains(labels, t => t.Text.StartsWith("Item ") && t.FontSize == 20);
                        Assert.Contains(labels, t => t.FontSize == 16);
                    }
                    Press(PadButton.X);
                    Assert.Equal(3, VisualTree.Descendants(canvas).OfType<Button>().Count(b => b.Style == dialogStyle));
                    Press(PadButton.Down);
                    Press(PadButton.A);
                    Press(PadButton.A);
                    Assert.Equal(HintPlace.LibraryFiltersList, screen.Hints);
                    var drawer = (Grid)canvas.Children[1];
                    Assert.True(drawer.Children[1].HasAnimatedProperties);
                    CheckDrawerActions(drawer);
                    await System.Windows.Threading.Dispatcher.Yield();
                    Assert.Same(drawer, canvas.Children[1]);
                    Press(PadButton.A);
                    Assert.Equal(0, details);
                    Press(PadButton.B);
                    Assert.Same(drawer, canvas.Children[1]);
                    Assert.False(drawer.IsHitTestVisible);
                    Assert.Equal(HintPlace.StorageGames, screen.Hints);
                    Press(PadButton.Y);
                    Press(PadButton.Y);
                    Assert.Equal(3, probes);
                    pending.SetResult(new List<StorageVolume>());
                    await System.Windows.Threading.Dispatcher.Yield();
                    Assert.Equal(HintPlace.StorageGames, screen.Hints);
                    Press(PadButton.B);
                    Press(PadButton.B);
                    Assert.False(screen.IsOpen);
                    Assert.Empty(canvas.Children);
                    screen.Open();
                    var back = VisualTree.Descendants(canvas).OfType<Button>().Single(b => Equals(b.Content, "Settings"));
                    back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.False(screen.IsOpen);

                    screen.Open("drive2");
                    canvas.UpdateLayout();
                    Assert.True(screen.FromHub);
                    var buttons = VisualTree.Descendants(canvas).OfType<Button>().ToArray();
                    Assert.Contains(buttons, b => Equals(b.Content, "Hub"));
                    var drive = buttons.Single(b => Equals(b.Tag, "Current"));
                    Assert.Contains(VisualTree.Descendants(drive).OfType<TextBlock>(), t => t.Text.Contains("Second"));
                    Press(PadButton.B);
                    Assert.False(screen.IsOpen);
                    Assert.False(screen.FromHub);
                }
                finally { screen.Close(); window.Close(); }
            });
        }

        [Fact]
        public void StorageIsAChildOfLibraryWithACollapsedHost()
        {
            var group = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Library");
            Assert.True(group.Rows.Last().IsAction);
            Assert.Equal("Manage games", group.Rows.Last().Label);
            var main = System.Xml.Linq.XDocument.Load(System.IO.Path.Combine(ThemeXamlTests.ThemeFolder(), "Views", "Main.xaml"));
            var host = main.Descendants().Single(e => e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == "NagiStorageHost"));
            Assert.Equal("Collapsed", host.Attribute("Visibility").Value);
            Assert.Contains(host.Descendants(), e => (string)e.Attribute("Template") == "{DynamicResource NagiBackdropTemplate}");
            var row = main.Descendants().Single(e => e.Attributes().Any(a => a.Name.LocalName == "Key" && a.Value == "NagiStorageRowStyle"));
            Assert.Equal("{StaticResource NagiQuickItemStyle}", row.Attribute("BasedOn").Value);
            Assert.DoesNotContain(row.Descendants(), e => e.Name.LocalName == "ControlTemplate");
            Assert.Contains(HintSets.For(HintPlace.StorageGames, ButtonStyle.Xbox), hint => hint.Label == "Manage game");
            Assert.Contains(HintSets.For(HintPlace.StorageDrives, ButtonStyle.Xbox), hint => hint.Label == "Refresh");
        }

        [Fact]
        public void OnlyTheVisibleWindowIsNeededForLongLists()
        {
            int start = 0;
            for (int i = 0; i < 10000; i++)
            {
                start = StorageScreen.WindowStart(start, i, 10000, StorageScreen.Page);
                Assert.InRange(i, start, start + StorageScreen.Page - 1);
            }
            Assert.Equal(0, StorageScreen.WindowStart(start, 1, 2, StorageScreen.Page));
        }

        [Fact]
        public void ConfirmationIsCancelFirstAndSingleUse()
        {
            var game = Item(@"C:\Games\one");
            var request = new StorageRequest();
            var calls = new List<Guid>();
            Assert.False(request.Begin(game, "disk", null));
            Assert.True(request.Begin(game, "disk", game.Folder));
            request.Cancel();
            Assert.False(request.Submit(game, "disk", game.Folder, calls.Add));
            foreach (var change in new Action<StorageGame>[] { g => g.Id = Guid.NewGuid(), g => g.Source = Guid.NewGuid(),
                g => g.Plugin = Guid.NewGuid(), g => g.Busy = true, g => g.Folder = null, g => g.Name = "Other" })
            {
                var current = Item(game.Folder);
                current.Id = game.Id;
                change(current);
                Assert.True(request.Begin(game, "disk", game.Folder));
                Assert.False(request.Submit(current, "disk", game.Folder, calls.Add));
            }
            Assert.True(request.Begin(game, "disk", game.Folder));
            Assert.False(request.Submit(game, "replacement", game.Folder, calls.Add));
            Assert.True(request.Begin(game, "disk", game.Folder));
            Assert.False(request.Submit(game, "disk", null, calls.Add));
            Assert.Empty(calls);
            Assert.True(request.Begin(game, "disk", game.Folder));
            Assert.True(request.Submit(game, "disk", game.Folder, calls.Add));
            Assert.False(request.Submit(game, "disk", game.Folder, calls.Add));
            Assert.Equal(game.Id, Assert.Single(calls));
        }

        [Fact]
        public void ARequestDoesNotPredictTheLauncherOutcome()
        {
            var disk = Disk();
            var game = Item(@"C:\Games\one", 135);
            disk.Games.Add(game);
            var request = new StorageRequest();
            request.Begin(game, disk.Id, game.Folder);
            Assert.Throws<InvalidOperationException>(() => request.Submit(game, disk.Id, game.Folder, _ => throw new InvalidOperationException()));
            Assert.False(request.Submit(game, disk.Id, game.Folder, _ => Assert.True(false)));
            Assert.True(request.Begin(game, disk.Id, game.Folder));
            Assert.True(request.Submit(game, disk.Id, game.Folder, _ => { }));
            Assert.Single(disk.Games);
            Assert.Equal(420, disk.Available);
            var next = StorageVolume.Group(new[] { Disk() }, Array.Empty<StorageGame>(), new HashSet<string>()).Single();
            Assert.Empty(next.Games);
            Assert.Equal(420, next.Available);
        }

        private static StorageVolume Disk() => new StorageVolume
        {
            Id = "disk", Total = 2000, Free = 420, Available = 420, Roots = new[] { @"C:\", @"E:\" }
        };

        [Fact]
        public void LocalAliasesMountsAndMissingVolumes()
        {
            var mount = new StorageVolume { Id = "second", Roots = new[] { @"C:\Games\" } };
            var games = new[] { Item(@"{Root}Games\a"), Item(@"E:\b"), Item(@"F:\c"), Item(@"\\host\share"),
                Item("relative"), Item(@"P:\mapped"), Item(null), Item(@"C:\games2\a") };
            var result = StorageVolume.Group(new[] { Disk(), mount }, games, new HashSet<string> { @"P:\" });
            Assert.Same(games[0], Assert.Single(mount.Games));
            Assert.Equal(2, result[0].Games.Count);
            Assert.True(result[2].Disconnected);
            Assert.Equal(4, result[3].Games.Count);
            Assert.Null(StorageGame.Read(new Game { Hidden = true, IsInstalled = true }, null));
            Assert.Null(StorageGame.Read(new Game(), null));
        }

        [Fact]
        public void FolderLaunchOnlyUsesTheVerifiedLocationOfTheSameGame()
        {
            var game = Item(@"D:\a");
            var opened = new List<string>();
            Assert.Null(game.Provider);
            Assert.Null(game.Cover);
            Assert.Null(game.Background);
            Assert.Null(game.Played);
            Assert.False(StorageRequest.OpenFolder(game, game, null, opened.Add));
            Assert.False(StorageRequest.OpenFolder(game, game, @"E:\", opened.Add));
            Assert.False(StorageRequest.OpenFolder(game, Item(@"D:\a"), game.Folder, opened.Add));
            Assert.True(StorageRequest.OpenFolder(game, game, game.Folder, opened.Add));
            Assert.Equal(game.Folder, Assert.Single(opened));
        }

        [Fact]
        public async Task RefreshSupersedesPendingProbesAndExitCancelsTheNextOne()
        {
            using (var lifetime = new CancellationTokenSource())
            using (var first = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            using (var second = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            using (var gate = new ManualResetEventSlim())
            {
                Func<string> wait = () => { gate.Wait(1500); return "old"; };
                var pending = StorageReader.Probe(wait, first.Token);
                first.Cancel();
                Assert.Null(await pending);
                Assert.Equal("new", await StorageReader.Probe(() => "new", second.Token));
                var pendingAgain = StorageReader.Probe(wait, second.Token);
                lifetime.Cancel();
                Assert.Null(await pendingAgain);
                gate.Set();
            }
        }

        [Fact]
        public void DistinctSizesAndUnreliableReadings()
        {
            var disk = Disk();
            var game = Item(@"C:\FH5", 135);
            disk.Games.AddRange(new[] { game, Item(@"C:\other", 1105) });
            disk.Calculate();
            Assert.Equal(1240L, disk.GameBytes);
            Assert.Equal(340L, disk.Total - disk.Available - disk.GameBytes);
            Assert.Equal(555L, disk.Available + disk.Recovery(game));
            disk.Free++;
            disk.Calculate();
            Assert.Null(disk.GameBytes);
            disk.Free--;
            foreach (var bad in new[] { Item(@"C:\x", 0), Item(@"C:\x", null), Item(@"C:\x", ulong.MaxValue),
                Item(@"E:\fh5"), Item(@"C:\fh5\dlc"), Item(@"C:\x", 500) })
            {
                disk.Games.Add(bad);
                disk.Calculate();
                Assert.Null(disk.GameBytes);
                if (bad.Shared) Assert.Null(disk.Recovery(game));
                disk.Games.Remove(bad);
            }
        }

        [Fact]
        public async Task ProbesRespectDeadlinesAndCancellation()
        {
            var calls = 0;
            var canceled = new CancellationToken(true);
            Assert.Null(await StorageReader.Probe(() => (++calls).ToString(), canceled));
            Assert.Equal(0, calls);
            using (var gate = new ManualResetEventSlim())
            {
                var slow = StorageReader.Probe(() => { gate.Wait(1000); return "late"; }, CancellationToken.None, 80);
                Assert.Equal("ready", await StorageReader.Probe(() => "ready", CancellationToken.None));
                Assert.Null(await slow);
                gate.Set();
            }
            Assert.Null(await StorageReader.Probe<string>(() => throw new UnauthorizedAccessException(), CancellationToken.None));
        }

        [Fact]
        public void LargeListKeepsIdentityAndFallsBackToNearestRow()
        {
            var disk = Disk();
            Assert.Equal(0, disk.Sort(StorageSort.Name, null, 0));
            disk.Games.AddRange(Enumerable.Range(0, 10000).Select(i => Item(@"C:\G" + i, (ulong)i)));
            var selected = disk.Games[17];
            selected.Played = DateTime.Today;
            disk.Games[18].Size = selected.Size;
            disk.Sort(StorageSort.Largest, null, 0);
            Assert.Equal(9999UL, disk.Games.First().Size);
            Assert.Null(disk.Games.Last().Size);
            Assert.Equal(0, disk.Sort(StorageSort.Recent, selected.Id, 50));
            disk.Games.Remove(selected);
            Assert.Equal(50, disk.Sort(StorageSort.Name, selected.Id, 50));
            Assert.Equal(disk.Games.OrderBy(g => g.Id).Select(g => g.Id), disk.Games.Select(g => g.Id));
        }
    }
}
