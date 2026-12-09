using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class WallpaperTests : IDisposable
    {
        private readonly string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wallpaper-tests-" + Guid.NewGuid().ToString("N"));
        private readonly List<Game> games = new List<Game>();
        private readonly WallpaperSources sources;
        private readonly List<string> requests = new List<string>();
        private DateTime now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private bool offline;
        private readonly Wallhaven online;

        public WallpaperTests()
        {
            sources = new WallpaperSources(folder, () => games, p => p);
            online = new Wallhaven(folder, Fetch, () => now);
        }

        public void Dispose()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        private static byte[] Bitmap(int width = 8)
        {
            var source = BitmapSource.Create(width, 4, 96, 96, PixelFormats.Gray8, null, new byte[width * 4], width);
            using (var stream = new MemoryStream())
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(source));
                encoder.Save(stream);
                return stream.ToArray();
            }
        }

        private string AddFile(string relative)
        {
            var path = Path.Combine(sources.Folder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, Bitmap());
            return path;
        }

        private Task<byte[]> Fetch(string url)
        {
            lock (requests) requests.Add(url);
            if (offline) throw new IOException("offline");
            if (!url.Contains("/search?")) return Task.FromResult(Bitmap());
            var entries = Enumerable.Range(0, 5).Select(i =>
                "{\"id\":\"p" + i + "\",\"purity\":\"" + (i == 0 ? "sketchy" : "sfw") + "\",\"thumbs\":{\"large\":\"https://th.wallhaven.cc/" +
                i + ".jpg\"},\"path\":\"https://w.wallhaven.cc/" + i + ".png\"}");
            return Task.FromResult(Encoding.UTF8.GetBytes("{\"data\":[" + string.Join(",", entries) + "]}"));
        }

        private static Palette PaletteFor(string id) => Palette.Parse(id, "{\"Name\":\"" + id + "\"}", null);

        [Fact]
        public void OwnFolderIsRecursiveSortedAndSkipsUnreadableOrRemovedFiles()
        {
            Assert.Empty(sources.Own());
            Assert.True(Directory.Exists(sources.Folder));
            var lake = AddFile("lake.JPG");
            AddFile(@"nested\Alps.JPEG");
            AddFile("Trees.bmp");
            AddFile("other.txt");
            File.WriteAllText(Path.Combine(sources.Folder, "broken.png"), "broken");
            var list = sources.Own();
            Assert.Equal(new[] { "Alps.JPEG", "lake.JPG", "Trees.bmp" }, list.Select(s => s.Label));
            Assert.Equal(@"file:nested\Alps.JPEG", list[0].Key);
            Assert.Equal(lake, sources.Resolve("file:lake.JPG").Path);
            Assert.Null(sources.Resolve(@"file:..\private.jpg"));
            File.Delete(lake);
            Assert.Null(sources.Resolve("file:lake.JPG"));
        }

        [Fact]
        public void GamesUseLatestActivityAndSavedGamesCanOutliveTheList()
        {
            var path = AddFile("game.png");
            for (int i = 0; i < 30; i++)
                games.Add(new Game("Game " + i) { BackgroundImage = path, LastActivity = now.AddDays(i) });
            games.Add(new Game("Missing") { LastActivity = now.AddYears(1) });
            var result = sources.Games();
            Assert.Equal(24, result.Count);
            Assert.Equal("Game 29", result.First().Label);
            Assert.Equal("Game 6", result.Last().Label);
            Assert.Equal(path, sources.Resolve("game:" + games[0].Id).Path);
        }

        [Fact]
        public void ShuffleChangesOnlyTheLoadedProfileOncePerCallAndNeedsTwoPictures()
        {
            var store = new SettingsStore(Path.Combine(folder, "profile.json"));
            store.Load();
            store.Update(s => { s.ShuffleWallpapers = true; s.Wallpaper = "game:x"; });
            var random = new Random(9);
            sources.Shuffle(store, random);
            Assert.Equal("game:x", store.Current.Wallpaper);
            AddFile("one.png");
            sources.Shuffle(store, random);
            Assert.Equal("game:x", store.Current.Wallpaper);
            AddFile("two.png");
            sources.Shuffle(store, random);
            var first = store.Current.Wallpaper;
            sources.Shuffle(store, random);
            var second = store.Current.Wallpaper;
            Assert.NotEqual(first, second);
            store.Load();
            Assert.Equal(second, store.Current.Wallpaper);
            store.Update(s => s.ShuffleWallpapers = false);
            sources.Shuffle(store, random);
            Assert.Equal(second, store.Current.Wallpaper);
        }

        [Fact]
        public async Task WallhavenUsesThePhraseFiltersAndSeparateLazyCaches()
        {
            var p = Palette.Parse("night", "{\"Name\":\"Night\",\"WallpaperSearch\":\"blue & gold\"}", null);
            Assert.Equal("Nord wallpaper", PaletteFor("Nord").WallpaperSearch);
            var lists = await Task.WhenAll(online.Search(p), online.Search(p));
            var list = lists[0];
            Assert.Equal(new[] { "p1", "p2", "p3" }, list.Select(x => x.Id));
            Assert.Equal("https://wallhaven.cc/api/v1/search?q=blue%20%26%20gold&categories=110&purity=100&atleast=3840x2160&ratios=16x9&sorting=favorites&order=desc", Assert.Single(requests));
            now = now.AddDays(29);
            Assert.Equal(3, (await online.Search(p)).Length);
            var thumb = await online.FileFor(p.Id, list[0], false);
            Assert.EndsWith(@"thumbs\p1.jpg", thumb);
            Assert.Equal(2, requests.Count);
            var full = await online.FileFor(p.Id, list[0], true);
            Assert.EndsWith(@"full\p1.png", full);
            offline = true;
            now = now.AddDays(1);
            Assert.Equal(3, (await online.Search(p)).Length);
            Assert.Equal(4, requests.Count);
            File.Delete(Path.Combine(folder, "Cache", "Wallpapers", "night.json"));
            var restarted = new Wallhaven(folder, Fetch);
            Assert.Equal(full, await restarted.FileFor(p.Id, restarted.Saved(p.Id, "p1"), true));
            Assert.Equal(4, requests.Count);
            Assert.Empty(await restarted.Search(PaletteFor("new")));
        }

        [Fact]
        public async Task RetiredChoiceGetsInitialFocusUntilThePlayerMoves()
        {
            var p = PaletteFor("Nord");
            var old = (await online.Search(p))[1];
            await online.FileFor(p.Id, old, true);
            now = now.AddDays(31);
            var refreshed = new Wallhaven(folder, async url =>
            {
                var bytes = await Fetch(url);
                return url.Contains("/search?") ? Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("p2", "new2")) : bytes;
            }, () => now);
            var picker = new WallpaperPicker(new[] { p }, p.Id, "online:Nord:p2", sources.Own(), sources.Games(),
                sources.Folder, refreshed, item => { }, key => { });
            var group = picker.Groups[0];
            await picker.Visible(group);
            Assert.Equal(4, group.Items.Count);
            Assert.Equal("online:Nord:p2", picker.Focused.Key);
            picker.Move(1, 0);
            Assert.Contains(group.Items, i => i.Key == "online:Nord:new2");
            Assert.DoesNotContain(group.Items, i => i.Key == "online:Nord:p2");
        }

        [Fact]
        public async Task CancellingDuringAFullDownloadCannotCommitTheChoice()
        {
            var pending = new TaskCompletionSource<byte[]>();
            var started = new TaskCompletionSource<bool>();
            var web = new Wallhaven(folder, url =>
            {
                if (url.Contains("/search?")) return Fetch(url);
                started.TrySetResult(true);
                return pending.Task;
            });
            var palette = PaletteFor("A");
            var saved = "";
            var picker = new WallpaperPicker(new[] { palette }, "A", "", sources.Own(), sources.Games(), sources.Folder,
                web, item => { }, key => saved = key);
            await picker.Visible(picker.Groups[0]);
            picker.Move(1, 0);
            var choosing = picker.Use();
            await started.Task;
            picker.Close();
            pending.SetResult(Bitmap());
            await choosing;
            Assert.Equal("", saved);
        }

        [Fact]
        public async Task DecodeFreezesAndNeverUpscalesAndEvictsAfterSix()
        {
            var decoder = new WallpaperPictures();
            var file = AddFile("one.png");
            var first = await decoder.Load(file, 3840);
            Assert.Equal(8, first.Image.PixelWidth);
            Assert.True(first.Image.IsFrozen);
            Assert.Same(first, await decoder.Load(file, 3840));
            Assert.Equal(4, (await decoder.Load(file, 4)).Image.PixelWidth);
            for (int i = 0; i < 6; i++) await decoder.Load(AddFile(i + ".png"), 3840);
            Assert.NotSame(first, await decoder.Load(file, 3840));
            Assert.Equal(8, WallpaperPictures.Thumbnail(file).PixelWidth);
            File.WriteAllBytes(file, Bitmap(800));
            Assert.Equal(400, WallpaperPictures.Thumbnail(file).PixelWidth);
        }

        [Fact]
        public void MeasureFavoursTheLeftAndIncludesTopAndBottom()
        {
            double Measure(Func<int, int, bool> white)
            {
                var bytes = Enumerable.Range(0, 192 * 108).Select(i => white(i % 192, i / 192) ? (byte)255 : (byte)0).ToArray();
                return WallpaperPictures.Measure(BitmapSource.Create(192, 108, 96, 96, PixelFormats.Gray8, null, bytes, 192));
            }
            Assert.Equal(0, Measure((x, y) => false));
            Assert.Equal(1, Measure((x, y) => true), 8);
            Assert.True(Measure((x, y) => x < 96) > .8);
            Assert.True(Measure((x, y) => x > 96 && y < 12) > 0);
            Assert.True(Measure((x, y) => x > 96 && y > 98) > 0);
            Assert.Equal(0, Measure((x, y) => x > 96 && y == 54));
        }

        [Fact]
        public void OnlyTheLatestDecodePublishesAndClosingATrialRestoresInheritedResources()
        {
            var path = AddFile("trial.png");
            OnDispatcher(async () =>
            {
                var screen = new Grid();
                var host = new Grid();
                screen.Children.Add(host);
                var motion = new MotionPublisher(screen.Resources);
                var settings = new NagiSettings { Wallpaper = "file:slow.png" };
                var pictures = new WallpaperPictures();
                var slow = new TaskCompletionSource<string>();
                var backdrop = new WallpaperBackdrop(screen.Resources, pictures, motion,
                    key => key == "file:slow.png" ? slow.Task : Task.FromResult(path));
                var pending = backdrop.Apply(settings, false);
                Assert.Equal("Black", screen.Resources["NagiIntroBackdrop"]);
                settings.Wallpaper = "file:trial.png";
                await backdrop.Apply(settings, false);
                var image = Assert.IsAssignableFrom<BitmapSource>(screen.Resources["NagiWallpaper"]);
                Assert.True(image.IsFrozen);
                Assert.Equal("Picture", screen.Resources["NagiIntroBackdrop"]);
                Assert.Same(image, ((ImageBrush)screen.Resources["NagiWallpaperLayerB"]).ImageSource);
                slow.SetResult(null);
                await pending;
                Assert.Same(image, screen.Resources["NagiWallpaper"]);

                var trial = new WallpaperBackdrop(host.Resources, pictures, motion, key => Task.FromResult(path));
                await trial.Apply(new NagiSettings(), false);
                Assert.Null(host.Resources["NagiWallpaper"]);
                Assert.Equal(0d, host.Resources["NagiWallpaperVeil"]);
                trial.Detach();
                Assert.Same(image, host.FindResource("NagiWallpaper"));
                settings.WallpaperBehindLogo = false;
                await backdrop.Apply(settings, false);
                Assert.Equal("Black", screen.Resources["NagiIntroBackdrop"]);
                Assert.Same(image, screen.Resources["NagiWallpaper"]);
                File.Delete(path);
                backdrop.FileChanged(settings, settings.Wallpaper);
                await Until(() => screen.Resources["NagiWallpaper"] == null);
                Assert.Equal(0d, screen.Resources["NagiWallpaperVeil"]);
            });
        }

        private static void OnDispatcher(Func<Task> work)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                dispatcher.BeginInvoke(new Action(async () =>
                {
                    try { await work(); }
                    catch (Exception error) { failure = error; }
                    finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
                }));
                Dispatcher.Run();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
            if (failure != null) throw new InvalidOperationException("Wallpaper publication failed", failure);
        }

        private static async Task Until(Func<bool> ready)
        {
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (!ready() && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.True(ready());
        }

        [Fact]
        public void ThemesInputTrialsStayOnTheHostAndAOrBReturnsToWallpaper()
        {
            AddFile("lake.png");
            OnDispatcher(async () =>
            {
                var store = new SettingsStore(Path.Combine(folder, "player.json"));
                store.Load();
                var window = new Grid();
                var host = new ContentControl { Name = ThemesScreen.HostName };
                window.Children.Add(host);
                var screen = new ThemesScreen(new LiveState(), store, new MotionPublisher(window.Resources),
                    new[] { PaletteFor("nagi") }, s => { }, () => "Player", () => ThemePreview.Empty, sources, online);
                Assert.True(screen.Attach(window));
                var model = (ThemesModel)host.Content;
                void Press(NagiAction action) => screen.Handle(new NagiInput(PadButton.A, action, InputKind.Press, InputSource.Controller));
                screen.Open();
                Assert.Equal(new[] { "Accent", "Corners", "Motion", "Wallpaper" }, model.FirstTileRow.Select(t => t.Row.Label));
                Assert.Equal(new[] { "Veil", "Shuffle my wallpapers" }, model.SecondTileRow.Select(t => t.Row.Label));
                for (int i = 0; i < 4; i++) Press(NagiAction.MoveRight);
                Press(NagiAction.Confirm);
                await Until(() => model.IsPickerOpen);
                Assert.True(model.Preview.ShowsSection);
                Assert.Equal(HintPlace.WallpaperPicker, screen.HintPlace);
                Press(NagiAction.MoveDown);
                await Until(() => host.Resources["NagiWallpaper"] is BitmapSource);
                Assert.Equal("", store.Current.Wallpaper);
                Press(NagiAction.Back);
                Assert.False(model.IsPickerOpen);
                Assert.False(model.Preview.ShowsSection);
                Assert.False(host.Resources.Contains("NagiWallpaper"));
                Assert.True(model.FirstTileRow[3].IsFocused);
                Assert.Equal("", store.Current.Wallpaper);
                Press(NagiAction.Confirm);
                await Until(() => model.IsPickerOpen);
                Press(NagiAction.MoveDown);
                Press(NagiAction.Confirm);
                await Until(() => !model.IsPickerOpen);
                Assert.Equal("file:lake.png", store.Current.Wallpaper);
                Assert.Equal("lake.png", model.FirstTileRow[3].Row.ValueText);
                Press(NagiAction.MoveDown);
                Press(NagiAction.Confirm);
                Assert.True(store.Current.ShuffleWallpapers);
                Press(NagiAction.MoveLeft);
                Press(NagiAction.Confirm);
                Press(NagiAction.MoveRight);
                Assert.Equal("High", model.SecondTileRow[0].Row.ValueText);
                Press(NagiAction.Back);
                Assert.Equal("Normal", model.SecondTileRow[0].Row.ValueText);
                Press(NagiAction.Back);
            });
        }

        [Theory]
        [InlineData(0, false, WallpaperVeil.Normal, .3)]
        [InlineData(1, false, WallpaperVeil.Normal, .8)]
        [InlineData(0, true, WallpaperVeil.High, .9)]
        [InlineData(1, true, WallpaperVeil.Low, .21)]
        [InlineData(.5, false, WallpaperVeil.High, .6825)]
        public void VeilScalesAndReversesForLightPalettes(double brightness, bool light, WallpaperVeil level, double expected)
            => Assert.Equal(expected, WallpaperPictures.Veil(brightness, light, level), 8);

        [Fact]
        public void LogoUsesBlackWhileWaitingAndItsRowFollowsTheStartupSwitch()
        {
            var settings = new NagiSettings();
            var look = SettingsCatalog.Build(new Palette[0], current: () => settings)[0];
            look.RefreshVisibility();
            var labels = look.Rows.Select(r => r.Key).ToList();
            Assert.Equal(labels.IndexOf("Start-up logo") + 1, labels.IndexOf("Wallpaper behind the logo"));
            settings.StartupLogo = false;
            look.RefreshVisibility();
            Assert.DoesNotContain(look.Rows, r => r.Key == "Wallpaper behind the logo");
            Assert.Equal("Black", WallpaperBackdrop.Intro(true, false, false));
            Assert.Equal("Picture", WallpaperBackdrop.Intro(true, false, true));
            Assert.Equal("Palette", WallpaperBackdrop.Intro(true, true, false));
            Assert.Equal("Black", WallpaperBackdrop.Intro(false, false, true));
            Assert.Equal("Black", WallpaperBackdrop.Intro(false, true, false));
        }

        [Fact]
        public async Task PickerGroupsNavigateByRowsAndOnlyUseCommits()
        {
            AddFile("A.png");
            AddFile("B.png");
            var own = sources.Own();
            string preview = "", saved = own[1].Key;
            var palettes = new[] { PaletteFor("a"), PaletteFor("b"), PaletteFor("c") };
            WallpaperPicker Open() => new WallpaperPicker(palettes, "b", saved, own, sources.Games(), sources.Folder, online,
                item => preview = item.Key, key => saved = key);
            var picker = Open();
            Assert.Equal(new[] { "b", "Your wallpapers", "Your games", "a", "c" }, picker.Groups.Select(g => g.Label));
            Assert.Equal(saved, picker.Focused.Key);
            picker.Move(-1, 0);
            Assert.Equal(own[0].Key, preview);
            picker.Close();
            await picker.Use();
            Assert.Equal(own[1].Key, saved);
            picker = Open();
            Assert.Equal(saved, preview);
            picker.Move(-1, 0);
            await picker.Use();
            Assert.Equal(own[0].Key, saved);
            Assert.Empty(requests);
            await picker.Visible(picker.Groups[0]);
            Assert.Equal(new[] { "Palette's backdrop", "b 1", "b 2", "b 3" }, picker.Groups[0].Items.Select(i => i.Label));
            picker.Move(0, -1);
            Assert.Equal("b 2", picker.Focused.Label);
            await picker.Visible(picker.Focused);
            Assert.NotNull(picker.Focused.Thumbnail);
            Assert.Equal("online:b:p2", preview);
            Assert.Equal(2, requests.Count);
            await picker.Use();
            Assert.Equal("online:b:p2", saved);
            Assert.Equal(3, requests.Count);
            Assert.Single(picker.Groups.Last().Items);
            Assert.Equal(5, ThemesMoves.Move(new ThemesFocus(ThemesMode.Tiles, 1, 3), 3, 6, 0, 1).Tile);
            Assert.Equal(1, ThemesMoves.Move(new ThemesFocus(ThemesMode.Tiles, 1, 5), 3, 6, 0, -1).Tile);
        }
    }
}
