using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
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
            online = new Wallhaven(folder, Fetch);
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

        [Fact]
        public async Task ImportPreservesOriginalAndExistingPicturesAndRejectsInvalidFiles()
        {
            var path = Path.Combine(folder, "Hill.png");
            File.WriteAllBytes(path, Bitmap(32));
            var original = AddFile("Hill.png");
            var added = await sources.Import(path, false, CancellationToken.None);
            Assert.Equal("file:Hill (2).png", added.Source.Key);
            Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(added.Source.Path));
            Assert.Equal(8, WallpaperPictures.Width(original));
            Assert.Equal(added.Source.Key, (await sources.Import(added.Source.Path, false, CancellationToken.None)).Source.Key);
            Assert.Null(await sources.Import(path, true, CancellationToken.None));
            File.WriteAllText(path, "invalid");
            Assert.Null(await sources.Import(path, false, CancellationToken.None));
            await Assert.ThrowsAsync<OperationCanceledException>(() => sources.Import(path, false, new CancellationToken(true)));
            Assert.Equal(2, Directory.GetFiles(sources.Folder).Length);
            Assert.Single(Directory.GetFiles(folder));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AddTileReturnsFocusOnCancelAndPreviewsImportUntilUse(bool immediate)
        {
            OnDispatcher(async () =>
            {
                var store = new SettingsStore(Path.Combine(folder, "player.json"));
                store.Load();
                var root = new Grid();
                var host = new ContentControl { Name = ThemesScreen.HostName };
                root.Children.Add(host);
                var screen = new ThemesScreen(new LiveState(), store, new MotionPublisher(root.Resources),
                    new[] { PaletteFor("nagi") }, _ => { }, () => "Player", () => ThemePreview.Empty, sources);
                Assert.True(screen.Attach(root));
                screen.Open();
                void Press(PadButton button, NagiAction action) =>
                    screen.Handle(new NagiInput(button, action, InputKind.Press, InputSource.Controller));
                Press(PadButton.A, NagiAction.Confirm);
                var model = (ThemesModel)host.Content;
                await Until(() => model.Picker != null);
                Press(PadButton.Down, NagiAction.MoveDown);
                var add = model.Picker.Focused;
                Assert.Null(add.Key);
                Assert.Equal(HintPlace.ThemesList, screen.HintPlace);
                Press(PadButton.A, NagiAction.Confirm);
                Assert.False(add.IsFocused);
                var location = Directory.CreateDirectory(Path.Combine(folder, "Pictures")).FullName;
                screen.WallpaperLocations = () => new[] { new WallpaperEntry(location, "Pictures") };
                Press(PadButton.A, NagiAction.Confirm);
                Assert.NotNull(model.WallpaperDialog.Browser);
                Press(PadButton.B, NagiAction.Back);
                Assert.Null(model.WallpaperDialog.Browser);
                Press(PadButton.B, NagiAction.Back);
                Assert.True(add.IsFocused);
                Assert.Null(model.WallpaperDialog);
                var path = Path.Combine(location, "Hill.png");
                File.WriteAllBytes(path, Bitmap());
                add.Pick.Execute(null);
                Press(PadButton.A, NagiAction.Confirm);
                var browser = model.WallpaperDialog.Browser;
                await Until(() => browser.Rows.Length == 1);
                Press(PadButton.A, NagiAction.Confirm);
                await Until(() => browser.Rows.FirstOrDefault()?.Label == "Hill.png");
                Press(PadButton.A, NagiAction.Confirm);
                if (immediate) Press(PadButton.A, NagiAction.Confirm);
                await Until(() => model.WallpaperDialog == null);
                Assert.Equal("file:Hill.png", model.Picker.Focused.Key);
                Assert.NotNull(model.Picker.Focused.Thumbnail);
                Assert.Same(add, model.Picker.Groups[1].Items.Last());
                if (!immediate)
                {
                    Assert.Equal("", store.Current.Wallpaper);
                    Press(PadButton.A, NagiAction.Confirm);
                }
                Assert.Equal("file:Hill.png", store.Current.Wallpaper);
                Assert.True(model.Picker.Focused.IsApplied);
                Assert.True(model.FirstTileRow[0].IsFocused);
                screen.Close(false);
            });
        }

        [Fact]
        public void BrowserPagesFiltersAndRestoresParentFocus()
        {
            OnDispatcher(async () =>
            {
                for (var i = 0; i < 8; i++) AddFile("Folder" + i + "/Pic.jpg");
                var clip = AddFile(Path.Combine("Folder7", "Loop.MP4"));
                string selected = null;
                var browser = new WallpaperBrowser(true, null, CancellationToken.None,
                    (path, video) => selected = video ? path : null, () => { });
                await browser.Open(sources.Folder);
                Assert.True(browser.HasPages);
                Assert.False(browser.BackFocused);
                Assert.Contains(HintSets.For(HintPlace.WallpaperBrowserPages, ButtonStyle.Xbox),
                    hint => hint.Key == HintSets.LeftRight && hint.LabelKey == "NagiCoreTextSwitchPage");
                browser.Handle(NagiAction.MoveRight, true);
                browser.Handle(NagiAction.MoveDown, true);
                Assert.Equal("Folder7", browser.Rows.Single(r => r.IsFocused).Label);
                browser.Handle(NagiAction.Confirm, true);
                await Until(() => browser.Rows.Length == 1);
                Assert.True(browser.Rows.Single().Video);
                browser.Handle(NagiAction.Confirm, true);
                Assert.Equal(clip, selected);
                browser.Handle(NagiAction.Back, true);
                await Until(() => browser.Rows.Length == 2);
                Assert.Equal("Folder7", browser.Rows.Single(r => r.IsFocused).Label);
                await browser.Open(Path.Combine(folder, "missing"));
                Assert.Empty(browser.Rows);
                Assert.True(browser.BackFocused);
                Assert.NotNull(browser.Status);
                await browser.Open(Directory.CreateDirectory(Path.Combine(folder, "Empty")).FullName);
                Assert.True(browser.BackFocused);
            });
        }

        [Fact]
        public void DeleteRejectsOutsideFilesAndChangesAfterConfirmation()
        {
            var path = AddFile("sub/Hill.png");
            var version = WallpaperClips.Version(path);
            var outside = Path.Combine(folder, "original.png");
            File.Copy(path, outside);
            Assert.False(sources.Delete("file:../original.png", version));
            Assert.False(sources.Delete("online:hill", version));
            File.AppendAllText(path, "changed");
            Assert.False(sources.Delete("file:sub/Hill.png", version));
            Assert.True(File.Exists(path));
            Assert.True(sources.Delete("file:sub/Hill.png", WallpaperClips.Version(path)));
            Assert.False(File.Exists(path));
            Assert.True(File.Exists(outside));
        }

        [Fact]
        public void DeleteRequiresExplicitConfirmationAndFallsBackToPlain()
        {
            OnDispatcher(async () =>
            {
                var path = AddFile("Hill.png");
                var store = new SettingsStore(Path.Combine(folder, "player.json"));
                store.Load();
                store.Update(s => s.Wallpaper = "file:Hill.png");
                var root = new Grid();
                var host = new ContentControl { Name = ThemesScreen.HostName };
                root.Children.Add(host);
                var screen = new ThemesScreen(new LiveState(), store, new MotionPublisher(root.Resources),
                    new[] { PaletteFor("nagi") }, _ => { }, () => "Player", () => ThemePreview.Empty, sources);
                Assert.True(screen.Attach(root));
                screen.Open();
                void Press(PadButton button, NagiAction action) =>
                    screen.Handle(new NagiInput(button, action, InputKind.Press, InputSource.Controller));
                Press(PadButton.A, NagiAction.Confirm);
                var model = (ThemesModel)host.Content;
                await Until(() => model.Picker != null);
                Assert.Equal(HintPlace.CustomWallpaper, screen.HintPlace);
                Assert.Contains(HintSets.For(screen.HintPlace, ButtonStyle.Xbox), h => h.LabelKey == "NagiCoreTextDeleteWallpaperAction");
                Press(PadButton.Y, NagiAction.Search);
                Assert.Contains("Hill.png", model.WallpaperDialog.Message);
                Assert.True(model.WallpaperDialog.IsConfirmation);
                Assert.True(model.WallpaperDialog.Choices[0].IsFocused);
                Assert.False(model.WallpaperDialog.Choices[0].Warning);
                Assert.True(model.WallpaperDialog.Choices[1].Warning);
                Press(PadButton.Down, NagiAction.MoveDown);
                Assert.True(model.WallpaperDialog.Choices[0].IsFocused);
                Press(PadButton.A, NagiAction.Confirm);
                Assert.True(File.Exists(path));
                Assert.Null(model.WallpaperDialog);
                Press(PadButton.Y, NagiAction.Search);
                Press(PadButton.Right, NagiAction.MoveRight);
                Press(PadButton.B, NagiAction.Back);
                Assert.True(File.Exists(path));
                Press(PadButton.Y, NagiAction.Search);
                Press(PadButton.Right, NagiAction.MoveRight);
                Press(PadButton.A, NagiAction.Confirm);
                Assert.False(File.Exists(path));
                Assert.Equal("", store.Current.Wallpaper);
                Assert.True(model.Picker.Groups[0].Items[0].IsApplied);
                Assert.Null(model.Picker.Focused.Key);
                Press(PadButton.Y, NagiAction.Search);
                Assert.Null(model.WallpaperDialog);
                screen.Close(false);
            });
        }

        [Fact]
        public void LiveKeysSurviveReloadAndStayOutOfPictureShuffle()
        {
            var path = AddFile(@"Scenes\Night.MP4");
            AddFile("Night.mp4");
            var videos = sources.Videos();
            Assert.Equal(2, videos.Count);
            Assert.All(videos, v => Assert.Equal("Night", v.Label));
            Assert.Empty(sources.Own());
            var profile = new SettingsStore(Path.Combine(folder, "saved.json"));
            profile.Load();
            profile.Update(s => s.Wallpaper = @"live:Scenes\Night.MP4");
            profile.Load();
            Assert.Equal(path, sources.Resolve(profile.Current.Wallpaper).Path);
            var other = new SettingsStore(Path.Combine(folder, "other.json"));
            other.Load();
            Assert.Equal("", other.Current.Wallpaper);
            Assert.Null(sources.Resolve(@"live:..\Night.mp4"));
            Assert.Null(sources.Resolve("live:https://example.org/Night.mp4"));
            Assert.Null(sources.Resolve("file:Night.mp4"));
            AddFile("A.jpg");
            AddFile("B.jpg");
            profile.Update(s => s.ShuffleWallpapers = true);
            sources.Shuffle(profile, new Random(1));
            Assert.StartsWith("file:", profile.Current.Wallpaper);
        }

        [Fact]
        public async Task LivePosterCacheChecksVersionDurationAndFrame()
        {
            var bitmap = BitmapSource.Create(8, 4, 96, 96, PixelFormats.Gray8, null, new byte[32], 8);
            bitmap.Freeze();
            int count = 0;
            var cache = new WallpaperClips(Path.Combine(folder, "cache"), (p, token) =>
            {
                count++;
                return Task.FromResult(Tuple.Create(p.EndsWith("bad.mp4") ? 0L : 18L, p.EndsWith("audio.mp4") ? null : bitmap));
            });
            for (int i = 0; i < 40; i++) AddFile(i + ".mp4");
            var videos = sources.Videos();
            foreach (var v in videos) Assert.True((await cache.Read(v.Key, v, true, CancellationToken.None)).Available);
            foreach (var v in videos) Assert.True((await cache.Read(v.Key, v, false, CancellationToken.None)).Available);
            Assert.Equal(40, count);
            var first = videos.First();
            File.AppendAllText(first.Path, "new");
            Assert.False((await cache.Read(first.Key, first, false, CancellationToken.None)).Available);
            var changed = await cache.Read(first.Key, first, true, CancellationToken.None);
            Assert.Equal(41, count);
            File.Delete(first.Path);
            Assert.False(changed.Available);
            Assert.Equal(changed.Poster, (await cache.Read(first.Key, null, true, CancellationToken.None)).Poster);
            foreach (var name in new[] { "bad.mp4", "audio.mp4" })
            {
                AddFile(name);
                var key = "live:" + name;
                Assert.Null((await cache.Read(key, sources.Resolve(key), true, CancellationToken.None)).Poster);
            }
            var slow = new WallpaperClips(folder, async (p, token) => { await Task.Delay(-1, token); return null; }, 20);
            Assert.Null((await slow.Read(videos[1].Key, videos[1], true, CancellationToken.None)).Source);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slow.Read(first.Key, null, true, new CancellationToken(true)));
        }

        [Fact]
        public void ApplicationResourcesCannotFreezeTheLoopPlayer()
        {
            OnDispatcher(() =>
            {
                var player = new MediaPlayer();
                Assert.False(WallpaperPlayer.BrushFor(player, 640, 360).CanFreeze);
                player.Close();
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void MissingLiveSourceUsesOnlyItsOwnPosterOrClearsTheWallpaper()
        {
            OnDispatcher(async () =>
            {
                var resources = new ResourceDictionary();
                using (var playback = new LiveWallpaper(resources, () => false))
                {
                    sources.Playback = playback;
                    var backdrop = new WallpaperBackdrop(resources, sources.Pictures, new MotionPublisher(resources),
                        key => Task.FromResult<string>(null), sources);
                    var look = new NagiSettings { Wallpaper = "live:missing.mp4" };
                    await backdrop.Apply(look, null);
                    Assert.Null(resources["NagiWallpaper"]);
                    var saved = new WallpaperClip { Poster = AddFile("still.png") };
                    await backdrop.Apply(look, null, reload: true, clip: saved);
                    Assert.NotNull(resources["NagiWallpaper"]);
                    Assert.False(playback.Playing);
                    look.Wallpaper = "";
                    await backdrop.Apply(look, null);
                    Assert.Null(resources["NagiWallpaper"]);
                }
            });
        }

        private sealed class FakeVideo : IWallpaperPlayer
        {
            internal Action<Brush> Ready;
            internal Action Ended, Failed;
            internal bool Closed, Paused;
            internal int Loops;

            public void Open(string path, Action<Brush> ready, Action ended, Action failed)
            {
                Ready = ready;
                Ended = ended;
                Failed = failed;
            }

            public void Dispose() => Closed = true;
            public void Restart() => Loops++;
            public void Pause(bool pause) => Paused = pause;
        }

        [Fact]
        public void LiveBackgroundHandsOffPreviewAndWaitsForEveryRestriction()
        {
            OnDispatcher(() =>
            {
                var opened = new List<FakeVideo>();
                var resources = new ResourceDictionary();
                bool visible = true;
                var playback = new LiveWallpaper(resources, () => visible, () =>
                {
                    var next = new FakeVideo();
                    Assert.All(opened, p => Assert.True(p.Closed));
                    opened.Add(next);
                    return next;
                });
                var clip = new WallpaperClip { Source = new WallpaperSource("live:A.mp4", "A", "A.mp4") };
                playback.Select(clip, false);
                var first = Assert.Single(opened);
                first.Ended();
                Assert.Equal(1, first.Loops);
                playback.Select(new WallpaperClip { Source = new WallpaperSource("live:B.mp4", "B", "B.mp4") }, true);
                first.Ready(Brushes.Red);
                first.Failed();
                Assert.False(resources.Contains("NagiWallpaperVideo"));
                var preview = opened.Last();
                preview.Ready(Brushes.Blue);
                playback.Toggle();
                Assert.True(preview.Paused);
                playback.Toggle();
                Assert.False(preview.Paused);
                playback.Select(null, true, leave: true);
                Assert.True(preview.Closed);
                playback.Game = true;
                playback.Trailer = true;
                playback.Settings(new NagiSettings { Motion = MotionStyle.Reduced });
                playback.Game = false;
                playback.Settings(new NagiSettings());
                Assert.False(playback.Playing);
                playback.Trailer = false;
                playback.Settings(new NagiSettings { PerformanceMode = true });
                Assert.False(playback.Playing);
                visible = false;
                playback.Settings(new NagiSettings());
                Assert.False(playback.Playing);
                visible = true;
                playback.Refresh();
                Assert.True(playback.Playing);
                opened.Last().Failed();
                playback.Refresh();
                Assert.False(playback.Playing);
                playback.Select(null, false);
                playback.Select(clip, false);
                Assert.True(playback.Playing);
                playback.Dispose();
                Assert.All(opened, p => Assert.True(p.Closed));
                return Task.CompletedTask;
            });
        }

        [Fact]
        public async Task LiveGroupKeepsFocusAndRejectsRemovalBeforeUse()
        {
            var path = AddFile("Lake.mp4");
            var source = sources.Videos().Single();
            var clip = new WallpaperClip { Source = source, Poster = AddFile("poster.png"),
                Version = WallpaperClips.Version(path), Seconds = 78 };
            string selected = null;
            var picker = new WallpaperPicker(new[] { PaletteFor("A") }, "A", "", sources.Own(), sources.Games(),
                online, item => { }, key => selected = key);
            picker.AddClip(clip, "");
            Assert.Equal("", picker.Focused.Key);
            picker.Move(0, 1);
            Assert.Equal("1:18", picker.Focused.Duration);
            await picker.Use();
            Assert.Equal(source.Key, selected);
            selected = null;
            File.Delete(path);
            await picker.Use();
            Assert.Null(selected);
            Assert.True(picker.Focused.IsUnavailable);
        }

        private Task<byte[]> Fetch(string url)
        {
            lock (requests) requests.Add(url);
            if (offline) throw new IOException("offline");
            return Task.FromResult(Bitmap());
        }

        private static Palette PaletteFor(string id) => Palette.Parse(id, "{\"Wallpapers\":[" +
            "\"https://w.wallhaven.cc/full/ab/wallhaven-ab1234.png\", \"invalid\", false," +
            "\"https://w.wallhaven.cc/full/xy/wallhaven-xy5678.jpeg\"]}", null);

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
            Assert.Equal(new[] { "Alps", "lake", "Trees" }, list.Select(s => s.Label));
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
        public async Task PaletteThumbnailsSkipMissingAndLoadedTilesAndRetryFailedLoads()
        {
            Assert.False(new PaletteItem(Palette.Parse("empty", "{}", null)).NeedsThumbnail);
            var tile = new PaletteItem(PaletteFor("Nord"));
            offline = true;
            await tile.Visible(online);
            Assert.True(tile.NeedsThumbnail);
            offline = false;
            var load = tile.Visible(online);
            Assert.False(tile.NeedsThumbnail);
            await load;
            Assert.NotNull(tile.Thumbnail);
            Assert.False(tile.NeedsThumbnail);
            Assert.Equal(2, requests.Count);
        }

        [Fact]
        public async Task ListedPicturesUseSeparatePermanentCachesAndRetiredChoicesStillResolve()
        {
            var p = PaletteFor("Nord");
            Assert.Equal(new[] { "ab1234", "xy5678" }, p.Wallpapers.Select(i => i.Id));
            Assert.Empty(requests);
            var first = online.Saved(p.Id, "ab1234", p);
            Assert.Same(p.Wallpapers[0], first);
            var tile = new PaletteItem(p);
            await tile.Visible(online);
            Assert.NotNull(tile.Thumbnail);
            Assert.Equal("https://th.wallhaven.cc/lg/ab/ab1234.jpg", Assert.Single(requests));
            var full = await online.FileFor(p.Id, first, true);
            Assert.EndsWith(@"full\ab1234.png", full);
            Assert.Equal(first.Full, requests.Last());
            offline = true;
            File.SetLastWriteTimeUtc(full, DateTime.UtcNow.AddYears(-2));
            var restarted = new Wallhaven(folder, Fetch);
            Assert.Equal(full, await restarted.FileFor(p.Id, restarted.Saved(p.Id, first.Id, null), true));
            Assert.Equal(2, requests.Count);
        }

        [Theory]
        [InlineData("http://w.wallhaven.cc/full/ab/wallhaven-ab1234.jpg")]
        [InlineData("https://example.com/full/ab/wallhaven-ab1234.jpg")]
        [InlineData("https://w.wallhaven.cc/full/ab/wallhaven-xy5678.jpg")]
        [InlineData("https://w.wallhaven.cc/full/ab/wallhaven-ab1234.gif")]
        [InlineData("https://w.wallhaven.cc/full/ab/wallhaven-ab1234.jpg?raw")]
        public void InvalidFullAddressesAreSkipped(string address)
        {
            Assert.Null(WallhavenPicture.Parse(address));
        }

        [Theory]
        [InlineData(true, "Not available")]
        [InlineData(false, "Not available offline")]
        public async Task FailedDownloadReportsNetworkStatus(bool connected, string label)
        {
            offline = true;
            var picker = new WallpaperPicker(new[] { PaletteFor("Nord") }, "Nord", "online:Nord:ab1234", sources.Own(), sources.Games(),
                online, item => { }, key => { }, networkAvailable: () => connected);
            Assert.Equal("Nord 1", picker.Focused.Label);
            await picker.Visible(picker.Focused);
            Assert.True(picker.Focused.IsUnavailable);
            Assert.Equal(label, picker.Focused.UnavailableText);
        }

        [Fact]
        public async Task CancellingDuringAFullDownloadCannotCommitTheChoice()
        {
            var pending = new TaskCompletionSource<byte[]>();
            var started = new TaskCompletionSource<bool>();
            var web = new Wallhaven(folder, url =>
            {
                started.TrySetResult(true);
                return pending.Task;
            });
            var palette = PaletteFor("A");
            var saved = "";
            var picker = new WallpaperPicker(new[] { palette }, "A", "missing", sources.Own(), sources.Games(),
                web, item => { }, key => saved = key);
            picker.Move(1, 0);
            var choosing = picker.Use();
            await started.Task;
            picker.Close();
            pending.SetResult(Bitmap());
            await choosing;
            Assert.Equal("", saved);
        }

        [Fact]
        public void GameBackgroundRespectsSourceWidthAndDisplayLimit()
        {
            var file = AddFile("background.png");
            var small = WallpaperPictures.DecodeAtMost(file, 16);
            Assert.Equal(8, small.PixelWidth);
            Assert.Equal(4, small.PixelHeight);
            Assert.True(small.IsFrozen);
            Assert.Equal(8, WallpaperPictures.DecodeAtMost(file, 8).PixelWidth);

            File.WriteAllBytes(file, Bitmap(32));
            var large = WallpaperPictures.DecodeAtMost(file, 16);
            Assert.Equal(16, large.PixelWidth);
            Assert.Equal(2, large.PixelHeight);
            File.WriteAllText(file, "invalid image");
            Assert.Null(WallpaperPictures.DecodeAtMost(file, 16));
            File.Delete(file);
            Assert.Null(WallpaperPictures.DecodeAtMost(file, 16));
        }

        [Fact]
        public async Task DecodeFreezesAndNeverUpscalesAndEvictsAfterSix()
        {
            var decoder = new WallpaperPictures();
            var file = AddFile("one.png");
            var first = await decoder.Load(file, 3840);
            Assert.Equal(8, Assert.IsAssignableFrom<BitmapSource>(first.Image).PixelWidth);
            Assert.True(first.Image.IsFrozen);
            Assert.Same(first, await decoder.Load(file, 3840));
            Assert.Equal(4, Assert.IsAssignableFrom<BitmapSource>((await decoder.Load(file, 4)).Image).PixelWidth);
            for (int i = 0; i < 6; i++) await decoder.Load(AddFile(i + ".png"), 3840);
            Assert.NotSame(first, await decoder.Load(file, 3840));
            Assert.Equal(8, WallpaperPictures.Thumbnail(file).PixelWidth);
            File.WriteAllBytes(file, Bitmap(800));
            Assert.Equal(400, WallpaperPictures.Thumbnail(file).PixelWidth);
        }

        [Fact]
        public async Task WallpaperFrostIsSmallAndSharesThePicturesCrop()
        {
            var path = Path.Combine(folder, "striped.png");
            const int width = 960, height = 320;
            var pixels = Enumerable.Range(0, width * height)
                .Select(i => (byte)(i % width < width / 2 ? 0 : 255)).ToArray();
            using (var file = File.Create(path))
            {
                var encoder = new PngBitmapEncoder();
                var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, pixels, width);
                encoder.Frames.Add(BitmapFrame.Create(source));
                encoder.Save(file);
            }

            var pictures = new WallpaperPictures();
            var plain = await pictures.Load(path, width);
            Assert.Null(plain.Frost);
            var picture = await pictures.Load(path, width, true);
            Assert.Same(plain, picture);
            var soft = await picture.Softened(65);
            Assert.Same(picture, await picture.Softened(0));
            Assert.NotSame(picture.Image, soft.Image);
            Assert.Same(picture.Frost, soft.Frost);
            Assert.Equal(picture.Luminance, soft.Luminance);
            foreach (WallpaperVeil level in Enum.GetValues(typeof(WallpaperVeil)))
            {
                Assert.Equal(WallpaperPictures.Veil(picture.Luminance, false, level),
                    WallpaperPictures.Veil(soft.Luminance, false, level));
            }
            Assert.Equal(GlassPicture.DecodeWidth, picture.Frost.PixelWidth);
            Assert.Equal(picture.Frost.PixelWidth / 3, picture.Frost.PixelHeight);
            var row = new byte[picture.Frost.PixelWidth * 4];
            picture.Frost.CopyPixels(new Int32Rect(0, 20, picture.Frost.PixelWidth, 1), row, row.Length, 0);
            Assert.InRange((int)row[(picture.Frost.PixelWidth / 2) * 4], 1, 254);
        }

        [Fact]
        public void MeasureFavoursTheLeftAndIncludesTopAndBottom()
        {
            double Measure(Func<int, int, bool> white)
            {
                var bytes = Enumerable.Range(0, 192 * 108).Select(i => white(i % 192, i / 192) ? (byte)255 : (byte)0).ToArray();
                return WallpaperPictures.Measure(BitmapSource.Create(192, 108, 96, 96, PixelFormats.Gray8, null, bytes, 192)).Average;
            }
            Assert.Equal(0, Measure((x, y) => false));
            Assert.Equal(1, Measure((x, y) => true), 8);
            Assert.True(Measure((x, y) => x < 96) > .8);
            Assert.True(Measure((x, y) => x > 96 && y < 12) > 0);
            Assert.True(Measure((x, y) => x > 96 && y > 98) > 0);
            Assert.Equal(0, Measure((x, y) => x > 96 && y == 54));
        }

        [Fact]
        public void PickerInheritsUntilReadyAndCanRetryAnInterruptedPreview()
        {
            OnDispatcher(async () =>
            {
                var parent = new Grid();
                var host = new Grid();
                parent.Children.Add(host);
                var inherited = new ImageBrush();
                parent.Resources["NagiWallpaperLayerA"] = inherited;
                var source = AddFile("new.png");
                var slow = new TaskCompletionSource<string>();
                var attempts = 0;
                var backdrop = new WallpaperBackdrop(host.Resources, sources.Pictures, new MotionPublisher(host.Resources),
                    key => ++attempts == 1 ? slow.Task : Task.FromResult(source), sources, picker: true);
                var look = new NagiSettings { Wallpaper = "file:new.png", WallpaperBlur = 35 };
                var interrupted = backdrop.Apply(look, null);
                Assert.Same(inherited, host.FindResource("NagiWallpaperLayerA"));
                backdrop.CancelPending();
                await backdrop.Apply(look, null);
                var frame = host.Resources["NagiWallpaper"];
                Assert.NotNull(frame);
                await backdrop.Apply(look, null, source);
                Assert.Same(frame, host.Resources["NagiWallpaper"]);
                slow.SetResult(null);
                await interrupted;
                Assert.Same(frame, host.Resources["NagiWallpaper"]);
                backdrop.Detach();
                Assert.Same(inherited, host.FindResource("NagiWallpaperLayerA"));
            });
        }

        [Fact]
        public void ChangingOnlyWallpaperBlurKeepsTheCurrentFadeAndResetsInPerformanceMode()
        {
            var path = AddFile("wallpaper.png");
            OnDispatcher(async () =>
            {
                var resources = new Grid().Resources;
                var backdrop = new WallpaperBackdrop(resources, new WallpaperPictures(), new MotionPublisher(resources),
                    _ => Task.FromResult(path));
                var settings = new NagiSettings { Wallpaper = "file:wallpaper.png", PerformanceMode = true };
                await backdrop.Apply(settings, Light);
                var original = resources["NagiWallpaper"];
                var veil = resources["NagiWallpaperVeil"];
                settings.WallpaperBlur = 50;
                await backdrop.Apply(settings, Light);
                Assert.NotSame(original, resources["NagiWallpaper"]);
                Assert.Same(resources["NagiWallpaper"], ((ImageBrush)resources["NagiWallpaperLayerB"]).ImageSource);
                Assert.Null(((ImageBrush)resources["NagiWallpaperFrostB"]).ImageSource);
                Assert.Equal(veil, resources["NagiWallpaperVeil"]);
                settings.WallpaperBlur = 75;
                var older = backdrop.Apply(settings, Light);
                settings.WallpaperBlur = 0;
                await backdrop.Apply(settings, Light);
                await older;
                Assert.Same(original, resources["NagiWallpaper"]);
                settings.Wallpaper = "";
                settings.WallpaperBlur = 100;
                await backdrop.Apply(settings, Light);
                Assert.Null(resources["NagiWallpaper"]);
            });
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
                var pending = backdrop.Apply(settings, null);
                Assert.Equal("Black", screen.Resources["NagiIntroBackdrop"]);
                settings.Wallpaper = "file:trial.png";
                await backdrop.Apply(settings, null);
                var image = Assert.IsAssignableFrom<BitmapSource>(screen.Resources["NagiWallpaper"]);
                Assert.True(image.IsFrozen);
                Assert.Equal("Picture", screen.Resources["NagiIntroBackdrop"]);
                Assert.Same(image, ((ImageBrush)screen.Resources["NagiWallpaperLayerB"]).ImageSource);
                var frost = (ImageBrush)screen.Resources["NagiWallpaperFrostB"];
                Assert.True(((BitmapSource)frost.ImageSource).IsFrozen);
                var layer = (ImageBrush)screen.Resources["NagiWallpaperLayerB"];
                Assert.Equal(layer.Stretch, frost.Stretch);
                Assert.Equal(layer.AlignmentX, frost.AlignmentX);
                Assert.Equal(layer.AlignmentY, frost.AlignmentY);
                var expectedFrost = frost.ImageSource;
                slow.SetResult(null);
                await pending;
                Assert.Same(expectedFrost, frost.ImageSource);
                Assert.Same(image, screen.Resources["NagiWallpaper"]);

                var trial = new WallpaperBackdrop(host.Resources, pictures, motion, key => Task.FromResult(path));
                await trial.Apply(new NagiSettings(), null);
                Assert.Null(host.Resources["NagiWallpaper"]);
                Assert.Equal(0d, host.Resources["NagiWallpaperVeil"]);
                trial.Detach();
                Assert.Same(image, host.FindResource("NagiWallpaper"));
                settings.WallpaperBehindLogo = false;
                await backdrop.Apply(settings, null);
                Assert.Equal("Black", screen.Resources["NagiIntroBackdrop"]);
                Assert.Same(image, screen.Resources["NagiWallpaper"]);
                File.Delete(path);
                backdrop.FileChanged(settings, settings.Wallpaper);
                await Until(() => screen.Resources["NagiWallpaper"] == null);
                Assert.Null(((ImageBrush)screen.Resources["NagiWallpaperFrostA"]).ImageSource);
                Assert.Equal(0d, screen.Resources["NagiWallpaperVeil"]);
            });
        }

        [Fact]
        public void GameBlurPreviewTracksRowFocusAndDiscardsLatePictures()
        {
            OnDispatcher(async () =>
            {
                var host = new Window { Name = SettingsScreen.HostName };
                var store = new SettingsStore(Path.Combine(folder, "settings.json"));
                var screen = new SettingsScreen(new LiveState(), store, new MotionPublisher(host.Resources), new Palette[0], "");
                store.Update(s => s.WallpaperBlur = 5);
                var late = new TaskCompletionSource<ImageSource>();
                var picture = new DrawingImage();
                screen.LoadGameArt = () => late.Task;
                Assert.True(screen.Attach(host));
                screen.Open();
                var model = (SettingsModel)host.Content;
                void Press(PadButton button, NagiAction action) =>
                    Assert.True(screen.Handle(new NagiInput(button, action, InputKind.Press, InputSource.Controller)));
                Press(PadButton.A, NagiAction.Confirm);
                for (var i = 0; i < 5; i++) Press(PadButton.Down, NagiAction.MoveDown);
                Press(PadButton.Up, NagiAction.MoveUp);
                late.SetResult(picture);
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.Null(model.GameArt);

                screen.LoadGameArt = () => Task.FromResult<ImageSource>(picture);
                Press(PadButton.Down, NagiAction.MoveDown);
                Assert.Same(picture, model.GameArt);
                Press(PadButton.Right, NagiAction.MoveRight);
                Press(PadButton.Right, NagiAction.MoveRight);
                Press(PadButton.Left, NagiAction.MoveLeft);
                Assert.Equal(5, store.Current.GameArtBlur);
                Press(PadButton.X, NagiAction.GameMenu);
                Assert.Equal(0, store.Current.GameArtBlur);
                Assert.Equal(5, store.Current.WallpaperBlur);
                Press(PadButton.B, NagiAction.Back);
                Assert.Null(model.GameArt);
                screen.LoadGameArt = () => Task.FromResult<ImageSource>(null);
                var row = screen.Row("NagiCoreTextGameArtBlur");
                row.Pick.Execute(null);
                Assert.Null(model.GameArt);
                Assert.Equal("No game artwork is available to preview.", row.Description);
                Press(PadButton.Right, NagiAction.MoveRight);
                Assert.Equal(5, store.Current.GameArtBlur);
                screen.Close();
                Assert.Null(model.GameArt);
                host.Close();
            });
        }

        [Fact]
        public void GameBlurFollowsFadeImagesAndRestoresTheirOriginalDrawing()
        {
            OnDispatcher(async () =>
            {
                var root = new Grid();
                var zoom = new Grid();
                var holder = new Grid();
                zoom.Children.Add(new UserControl { Content = holder });
                var first = new Image { Source = Picture(48), Opacity = .3, Stretch = Stretch.UniformToFill };
                var next = new Image { Source = Picture(200), Opacity = .7 };
                holder.Children.Add(first);
                holder.Children.Add(next);
                root.Children.Add(zoom);
                var trailer = new Image { Source = Picture(100) };
                root.Children.Add(trailer);
                var standalone = new Image { Source = Picture(27) };
                root.Children.Add(standalone);
                var window = new Window
                {
                    Content = root, Width = 320, Height = 240, ShowActivated = false, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                zoom.SetResourceReference(FrameworkElement.StyleProperty, "NagiGameArtBlurStyle");
                standalone.SetResourceReference(FrameworkElement.StyleProperty, "NagiGameArtBlurStyle");
                try
                {
                    window.Show();
                    Assert.Null(first.Clip);
                    Assert.Null(standalone.Clip);
                    var publisher = new AppearancePublisher(window.Resources, new Palette[0]);
                    publisher.Apply(new NagiSettings { GameArtBlur = 40 });
                    await Until(() => holder.Children.Count == 4 && root.Children.Count == 4);
                    Assert.Null(trailer.Clip);
                    Assert.Same(Geometry.Empty, standalone.Clip);
                    var previewLayer = Assert.IsType<GameArtLayer>(root.Children[3]);
                    // Top shelf flips the frame and counter-flips its preview image.
                    standalone.LayoutTransform = new ScaleTransform(1, -1);
                    Assert.Equal(-1, previewLayer.LayoutTransform.Value.M22);
                    standalone.LayoutTransform = Transform.Identity;
                    Assert.Equal(1, previewLayer.LayoutTransform.Value.M22);
                    var layer = Assert.IsType<GameArtLayer>(holder.Children[1]);
                    Assert.Equal(.3, layer.Opacity);
                    first.OpacityMask = Brushes.Gray;
                    Assert.Same(first.OpacityMask, layer.OpacityMask);
                    first.Opacity = .8;
                    first.RenderTransform = new ScaleTransform(1.1, 1.1);
                    Assert.Equal(.8, layer.Opacity);
                    Assert.Same(first.RenderTransform, layer.RenderTransform);
                    var last = Picture(220);
                    first.Source = Picture(12);
                    first.Source = last;
                    await Until(() => VisualTreeHelper.GetDrawing(layer)?.Children.OfType<ImageDrawing>()
                        .Any(d => Shade(d.ImageSource) == 220) == true);
                    Assert.Same(last, first.Source);
                    next.DataContext = new HomeModel { ArtIsCover = true };
                    next.Source = Picture(80);
                    await Until(() => holder.Children.Count == 3);
                    Assert.Null(next.Clip);
                    root.Children.Remove(zoom);
                    await Until(() => first.Clip == null);
                    root.Children.Add(zoom);
                    await Until(() => first.Clip != null);
                    publisher.Apply(new NagiSettings { FullScreenGameArt = true });
                    await Until(() => holder.Children.Count == 2 && root.Children.Count == 3);
                    Assert.Null(first.Clip);
                    Assert.Null(standalone.Clip);
                }
                finally { window.Close(); }
            });

            BitmapSource Picture(byte shade)
            {
                var bitmap = BitmapSource.Create(64, 32, 96, 96, PixelFormats.Gray8, null,
                    Enumerable.Repeat(shade, 64 * 32).ToArray(), 64);
                bitmap.Freeze();
                return bitmap;
            }

            byte Shade(ImageSource image)
            {
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                    context.DrawImage(image, new Rect(0, 0, 64, 32));
                var bitmap = new RenderTargetBitmap(64, 32, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var pixel = new byte[4];
                bitmap.CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
                return pixel[0];
            }
        }

        [Fact]
        public void GlassToneIsSharedOnlyWithinItsDispatcher()
        {
            GlassToneEffect first = null;
            OnDispatcher(() =>
            {
                first = PageGlass.Tone;
                Assert.Same(first, PageGlass.Tone);
                return Task.CompletedTask;
            });
            OnDispatcher(() =>
            {
                Assert.NotSame(first, PageGlass.Tone);
                PageGlass.Tone.Use(GlassTone.None);
                Assert.Same(PageGlass.Tone, Assert.IsType<Border>(PageGlass.Brush(new Grid()).Visual).Effect);
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void GlassFollowsTheWindowBackdropOverlayHostAndVisiblePage()
        {
            OnDispatcher(async () =>
            {
                var fallback = new Style(typeof(Border));
                fallback.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.SlateGray));
                var overlay = new Border { Tag = GlassSurfaces.GlassTag, Style = fallback };
                var ordinary = new Border { Tag = GlassSurfaces.GlassTag, Style = fallback, Background = Brushes.Red };
                var scrim = new SolidColorBrush(Color.FromArgb(96, 0, 0, 0));
                var overlayGrid = new Grid { Background = scrim, Margin = new Thickness(10) };
                overlayGrid.Children.Add(overlay);
                var backdrop = new Grid { Name = "NagiBackdrop" };
                var view = new Grid();
                view.Children.Add(backdrop);
                var root = new Grid { Background = Brushes.White };
                root.Children.Add(view);
                root.Children.Add(ordinary);
                root.Children.Add(new ContentControl { Name = QuickMenu.HostName, Content = overlayGrid });
                var window = new Window
                {
                    Content = root, Width = 320, Height = 240, ShowActivated = false, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                var glass = new GlassSurfaces(window.Dispatcher, new MotionPublisher(window.Resources), null);
                window.Resources["NagiInkColor"] = Colors.White;
                window.Resources["NagiLightGlassColor"] = Colors.DarkGray;
                window.Resources["NagiCardGlassColor"] = Colors.DimGray;
                glass.Tone = new GlassTone(Colors.Black, false, Enumerable.Range(0, 256).Select(k => (byte)(k / 2)).ToArray());
                try
                {
                    window.Show();
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);

                    var layers = Assert.IsType<DrawingGroup>(Assert.IsType<DrawingBrush>(overlay.Background).Drawing);
                    AssertMaterial(layers, overlay, Colors.DarkGray);
                    var behind = Assert.IsType<DrawingGroup>(layers.Children[0]);
                    var fill = Assert.IsType<GeometryDrawing>(behind.Children[1]);
                    Assert.Same(scrim, fill.Brush);
                    Assert.Equal(new Rect(new Point(10, 10), overlayGrid.RenderSize), fill.Geometry.Bounds);
                    Assert.Equal(2, behind.Children.Count);
                    Assert.Same(Brushes.SlateGray, ordinary.Background);

                    if (RenderCapability.Tier >> 16 >= 2)
                    {
                        var shared = Assert.IsType<GeometryDrawing>(behind.Children[0]);
                        var brush = Assert.IsType<BitmapCacheBrush>(shared.Brush);
                        Assert.Equal(0.5, brush.BitmapCache.RenderAtScale);
                        var surface = Assert.IsType<Image>(brush.Target);
                        Assert.Equal(backdrop.RenderSize, surface.RenderSize);
                        var initialWidth = surface.ActualWidth;
                        window.Width += 32;
                        await Until(() => surface.ActualWidth > initialWidth);
                        Assert.Equal(backdrop.RenderSize, surface.RenderSize);
                        Assert.Equal(new Rect(backdrop.RenderSize), shared.Bounds);
                    }

                    CheckToneChangeKeepsCachedBlur(glass);

                    await CheckHomeTrailerGlass(view, backdrop, glass);

                    await CheckGameInformationDialogs(root, overlay, glass, fallback);
                    await CheckPageAndList(root, ordinary, glass, fallback);
                    glass.Enabled = false;
                    Assert.Same(Brushes.SlateGray, overlay.Background);
                }
                finally { window.Close(); }
                CheckMaskedCrossfade(glass);
            });
        }

        private static async Task CheckHomeTrailerGlass(Grid view, Grid backdrop, GlassSurfaces glass)
        {
            var ordinary = new Border { Tag = GlassSurfaces.GlassTag };
            view.Children.Add(ordinary);
            var top = new Grid { Name = TopBar.ElementName };
            var layout = new Grid { Name = HomeTrailerFocus.LayoutName };
            var containers = new Panel[] { top, layout };
            foreach (var container in containers) view.Children.Add(container);
            // The info and the shelf selector's row (an unnamed panel beside the tabs) both sit on Home's layout.
            var info = new Grid { Name = HomeScreen.InfoName };
            var selectorRow = new DockPanel();
            layout.Children.Add(info);
            layout.Children.Add(selectorRow);
            var pills = new Panel[] { top, info, selectorRow }.Select(container =>
            {
                var pill = new Border { Tag = GlassSurfaces.GlassTag };
                container.Children.Add(pill);
                return pill;
            }).ToList();
            try
            {
                await view.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);

                Drawing Sample(Border pill)
                {
                    var layers = Assert.IsType<DrawingGroup>(Assert.IsType<DrawingBrush>(pill.Background).Drawing);
                    return Assert.IsType<DrawingGroup>(layers.Children[0]).Children[0];
                }

                var art = Sample(ordinary);
                Assert.All(pills, pill => Assert.Same(art, Sample(pill)));

                glass.ShowHomeTrailerGlass(true);
                var live = PageGlass.Surface(backdrop);
                Assert.All(pills, pill => Assert.Same(live, Sample(pill)));
                Assert.Same(art, Sample(ordinary));

                glass.ShowHomeTrailerGlass(false);
                Assert.All(pills, pill => Assert.Same(art, Sample(pill)));
            }
            finally
            {
                glass.ShowHomeTrailerGlass(false);
                foreach (var container in containers) view.Children.Remove(container);
                view.Children.Remove(ordinary);
            }
        }

        private static void CheckMaskedCrossfade(GlassSurfaces glass)
        {
            var front = new Image();
            var frame = new Grid { OpacityMask = new SolidColorBrush(Colors.White) { Opacity = 0.5 } };
            frame.Children.Add(front);
            var incoming = new Image();
            var incomingFrame = new Grid { OpacityMask = new SolidColorBrush(Colors.White) { Opacity = 0.25 } };
            incomingFrame.Children.Add(incoming);
            var backdrop = new Grid { Children = { frame, incomingFrame } };
            var size = new Size(16, 16);
            backdrop.Measure(size);
            backdrop.Arrange(new Rect(size));

            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            System.Reflection.FieldInfo Field(string name) => typeof(GlassSurfaces).GetField(name, flags);
            void Invoke(string name, params object[] arguments) =>
                typeof(GlassSurfaces).GetMethod(name, flags).Invoke(glass, arguments);
            glass.Tone = GlassTone.None;
            Field("front").SetValue(glass, front);
            Field("backdrop").SetValue(glass, backdrop);
            Invoke("SizeScene");
            var scene = (DrawingGroup)Field("scene").GetValue(glass);
            var shared = (Drawing)Field("sharedScene").GetValue(glass);
            var next = (DrawingGroup)Field("next").GetValue(glass);

            BitmapSource Picture(byte shade) => BitmapSource.Create(
                1, 1, 96, 96, PixelFormats.Pbgra32, null, new byte[] { shade, shade, shade, 255 }, 4);
            int Shade(bool cached = false)
            {
                var visual = new DrawingVisual();
                using (var drawing = visual.RenderOpen()) drawing.DrawDrawing(cached ? shared : scene);
                var pixels = new RenderTargetBitmap(16, 16, 96, 96, PixelFormats.Pbgra32);
                pixels.Render(visual);
                var pixel = new byte[4];
                pixels.CopyPixels(new Int32Rect(8, 8, 1, 1), pixel, 4, 0);
                return pixel[0];
            }

            Invoke("Crossfade", Picture(240), "old", TimeSpan.Zero, false);
            Assert.InRange(Shade(), 119, 121);
            Assert.InRange(Shade(cached: true), 118, 122);
            // The arriving section has a different mask. The departing corner keeps its own shade.
            Field("front").SetValue(glass, incoming);
            Invoke("Crossfade", Picture(240), "new", TimeSpan.FromSeconds(1), true);
            Assert.InRange(Shade(), 119, 121);
            next.Opacity = 0.5;
            Assert.InRange(Shade(), 89, 91);
            Assert.InRange(Shade(cached: true), 88, 92);
            next.Opacity = 1;
            var endingShade = Shade();
            Invoke("Settle");
            var settledShade = Shade();
            Assert.InRange(settledShade, 59, 61);
            Assert.Equal(settledShade, endingShade);
            Assert.InRange(Shade(cached: true), 58, 62);

            Invoke("Crossfade", null, null, TimeSpan.FromSeconds(1), true);
            next.Opacity = 0.5;
            Assert.InRange(Shade(), 29, 31);
            next.Opacity = 1;
            Assert.Equal(0, Shade());
            Invoke("Settle");
            Assert.Equal(0, Shade());
        }

        private void CheckToneChangeKeepsCachedBlur(GlassSurfaces glass)
        {
            var cache = (PictureCache<BitmapSource>)typeof(GlassSurfaces).GetField("cache",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(glass);
            var path = AddFile("game-art.png");
            var blur = GlassPicture.Blur(path);
            Assert.NotNull(blur);
            cache.Add(path, blur);
            glass.Tone = new GlassTone(Colors.Black, false, Enumerable.Range(0, 256).Select(k => (byte)(k / 3)).ToArray());
            glass.Refresh();
            Assert.Same(blur, cache.Get(path));
        }

        private static async Task CheckGameInformationDialogs(Grid root, Border quick, GlassSurfaces glass, Style fallback)
        {
            var details = new Control
            {
                Name = GamePage.DetailsName,
                Template = (ControlTemplate)XamlReader.Parse(
                    "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Control'>" +
                    "<Grid Name='NagiCardBackdrop'/></ControlTemplate>")
            };
            var card = new Border { Tag = GlassSurfaces.CardTag, Style = fallback };
            var panel = new Border { Tag = GlassSurfaces.ModalTag, Style = fallback };
            var host = new Grid { Children = { details, card, panel } };
            Drawing Source(Border border)
            {
                var layers = (DrawingGroup)Assert.IsType<DrawingBrush>(border.Background).Drawing;
                return ((DrawingGroup)layers.Children[0]).Children[0];
            }

            var home = Source(quick);
            root.Children.Add(host);
            // The dialog can paint before the queued page refresh reaches the existing Quick menu.
            await Until(() => panel.Background is DrawingBrush && Source(quick) != home);
            var page = (Grid)details.Template.FindName("NagiCardBackdrop", details);
            var dialogs = Source(panel);
            Assert.Same(PageGlass.Surface(page), dialogs);
            Assert.Same(dialogs, Source(quick));
            Assert.Same(dialogs, Source(card));
            glass.Enabled = false;
            Assert.Same(Brushes.SlateGray, panel.Background);
            glass.Enabled = true;
            Assert.Same(dialogs, Source(panel));
            root.Children.Remove(host);
            await Until(() => Source(quick) == home);
        }

        private static async Task CheckPageAndList(Grid root, Border chip, GlassSurfaces glass, Style fallback)
        {
            var page = new Grid { Name = "NagiCardBackdrop", Background = Brushes.White };
            root.Children.Insert(0, page);
            var card = new Border { Tag = GlassSurfaces.CardTag, Style = fallback, Height = 90 };
            var rows = new StackPanel();
            rows.Children.Add(card);
            rows.Children.Add(new Border { Height = 240 });
            var list = new ScrollViewer { Tag = "NagiGlassCards", Margin = new Thickness(30), Content = rows };
            root.Children.Add(list);
            await Until(() => card.Background is DrawingBrush && chip.Background is DrawingBrush);
            var chipLayers = (DrawingGroup)((DrawingBrush)chip.Background).Drawing;
            var behind = (DrawingGroup)chipLayers.Children[0];
            Assert.Same(PageGlass.Surface(page), Assert.Single(behind.Children));
            Assert.Same(PageGlass.Tone, Assert.IsType<Border>(PageGlass.Brush(page).Visual).Effect);
            AssertMaterial(chipLayers, chip, Colors.DarkGray);

            var cardLayers = (DrawingGroup)((DrawingBrush)card.Background).Drawing;
            AssertMaterial(cardLayers, card, Colors.DimGray);
            var shifted = (DrawingGroup)cardLayers.Children[0];
            var scene = (DrawingGroup)Assert.Single(shifted.Children);
            Assert.Same(PageGlass.Surface(page), Assert.Single(scene.Children));
            Point Origin() => card.TranslatePoint(new Point(), page);
            Assert.Equal(new Point(), shifted.Transform.Transform(Origin()));
            var before = Origin();
            list.ScrollToVerticalOffset(20);
            await Until(() => Origin().Y < before.Y && shifted.Transform.Transform(Origin()) == new Point());
            Assert.Same(cardLayers, ((DrawingBrush)card.Background).Drawing);
            list.ScrollToEnd();
            await Until(() => card.Background == Brushes.SlateGray);
            glass.Refresh();
            Assert.Same(Brushes.SlateGray, card.Background);
        }

        private static void AssertMaterial(DrawingGroup layers, Border surface, Color tint)
        {
            Assert.Equal(2, layers.Children.Count);
            Brush Fill(int index)
            {
                var drawing = Assert.IsType<GeometryDrawing>(layers.Children[index]);
                Assert.Equal(new Rect(surface.RenderSize), drawing.Geometry.Bounds);
                return drawing.Brush;
            }
            Assert.Equal(tint, Assert.IsType<SolidColorBrush>(Fill(1)).Color);
        }

        internal static void OnDispatcher(Func<Task> work)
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
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        private static async Task Until(Func<bool> ready)
        {
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (!ready() && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.True(ready());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ThemesPreviewAndCommitIndependentlyAcrossBothSteps(bool useDoneShortcut)
        {
            AddFile("lake.png");
            OnDispatcher(async () =>
            {
                var store = new SettingsStore(Path.Combine(folder, "player.json"));
                store.Load();
                var window = new Grid();
                var host = new ContentControl { Name = ThemesScreen.HostName };
                window.Children.Add(host);
                string shownPalette = null;
                var previews = 0;
                var screen = new ThemesScreen(new LiveState(), store, new MotionPublisher(window.Resources),
                    new[] { PaletteFor("nagi"), PaletteFor("night") }, s => { shownPalette = s.Palette; previews++; },
                    () => "Player", () => ThemePreview.Empty, sources, online);
                Assert.True(screen.Attach(window));
                var model = (ThemesModel)host.Content;
                void Press(NagiAction action) => screen.Handle(new NagiInput(PadButton.A, action, InputKind.Press, InputSource.Controller));
                screen.Open();
                Assert.Equal("Themes", model.Title);
                Press(NagiAction.MoveRight);
                Assert.True(model.Palettes[1].IsFocused);
                Assert.NotEqual("night", shownPalette);
                await Until(() => shownPalette == "night");
                Assert.Equal("nagi", store.Current.Palette);
                Press(NagiAction.Back);
                Assert.False(screen.IsOpen);
                Assert.Equal("nagi", shownPalette);
                screen.Open();
                Press(NagiAction.MoveRight);
                Press(NagiAction.Confirm);
                await Until(() => model.Picker != null);
                Assert.Equal("Customize · night", model.Title);
                Assert.Equal("night", store.Current.Palette);
                Assert.True(model.IsCustomizeStep && model.Preview.ShowsSection);
                Assert.Equal(new[] { "Accent", "Corners", "Motion" }, model.FirstTileRow.Select(t => t.Row.Label));
                Assert.Equal(new[] { "Wallpaper blur", "Veil", "Shuffle my wallpapers" }, model.SecondTileRow.Select(t => t.Row.Label));
                Assert.Equal("Done", model.DoneTile.Row.Label);
                Assert.Equal("", store.Current.Wallpaper);
                Assert.Equal("Plain backdrop", model.Picker.Focused.Label);
                Press(NagiAction.MoveRight);
                Press(NagiAction.MoveRight);
                Assert.Equal("night 2", model.Picker.Focused.Label);
                Press(NagiAction.MoveRight);
                Assert.True(model.FirstTileRow[0].IsFocused);
                Assert.False(model.Picker.Focused.IsFocused);
                Press(NagiAction.MoveDown);
                Press(NagiAction.MoveRight);
                Press(NagiAction.Confirm);
                Press(NagiAction.MoveRight);
                Assert.Equal("High", model.SecondTileRow[1].Row.ValueText);
                var beforeRepeat = previews;
                screen.Handle(new NagiInput(PadButton.Left, NagiAction.MoveLeft, InputKind.Repeat, InputSource.Controller));
                screen.Handle(new NagiInput(PadButton.Right, NagiAction.MoveRight, InputKind.Repeat, InputSource.Controller));
                Assert.Equal("High", model.SecondTileRow[1].Row.ValueText);
                Assert.Equal(beforeRepeat, previews);
                await Until(() => previews > beforeRepeat);
                Assert.Equal(beforeRepeat + 1, previews);
                Press(NagiAction.Back);
                Assert.Equal("Normal", model.SecondTileRow[1].Row.ValueText);
                Press(NagiAction.MoveLeft);
                Press(NagiAction.MoveLeft);
                Assert.True(model.Picker.Focused.IsFocused);
                Press(NagiAction.MoveDown);
                Press(NagiAction.MoveLeft);
                await Until(() => host.Resources["NagiWallpaper"] is BitmapSource);
                Assert.Equal("", store.Current.Wallpaper);
                Press(NagiAction.Back);
                Assert.True(model.IsThemeStep && model.Palettes[1].IsFocused && model.Palettes[1].IsApplied);
                Assert.False(host.Resources.Contains("NagiWallpaper"));
                Press(NagiAction.Confirm);
                await Until(() => model.Picker != null);
                Press(NagiAction.MoveRight);
                Press(NagiAction.MoveRight);
                Press(NagiAction.MoveRight);
                Press(NagiAction.MoveDown);
                Press(NagiAction.MoveRight);
                Press(NagiAction.MoveRight);
                Press(NagiAction.Confirm);
                Assert.True(store.Current.ShuffleWallpapers);
                Press(NagiAction.MoveLeft);
                Press(NagiAction.MoveLeft);
                Press(NagiAction.MoveLeft);
                Assert.Equal("night 2", model.Picker.Focused.Label);
                Press(NagiAction.MoveDown);
                Press(NagiAction.MoveLeft);
                Assert.Equal("lake", model.Picker.Focused.Label);
                Press(NagiAction.Confirm);
                await Until(() => store.Current.Wallpaper == "file:lake.png");
                Assert.Equal("night", store.Current.Palette);
                Assert.True(screen.IsOpen);
                Assert.True(model.FirstTileRow[0].IsFocused);
                Assert.True(model.Picker.Focused.IsApplied);
                Assert.False(model.Picker.Focused.IsFocused);
                Press(NagiAction.MoveDown);
                var blur = model.SecondTileRow[0];
                Assert.True(blur.IsFocused && blur.Row.IsSlider);
                Assert.Equal(0, blur.Row.Stepped(-1));
                await Until(() => host.Resources["NagiWallpaper"] is BitmapSource);
                var original = host.Resources["NagiWallpaper"];
                Press(NagiAction.Confirm);
                Press(NagiAction.MoveRight);
                Assert.True(blur.IsEditing);
                Assert.Equal("5%", blur.Row.ValueText);
                Assert.Equal(0, store.Current.WallpaperBlur);
                await Until(() => host.Resources["NagiWallpaper"] is DrawingImage);
                Press(NagiAction.Back);
                await Until(() => ReferenceEquals(original, host.Resources["NagiWallpaper"]));
                Assert.True(blur.IsFocused && !blur.IsEditing);
                Assert.Equal("0%", blur.Row.ValueText);
                Press(NagiAction.Confirm);
                Press(NagiAction.MoveRight);
                Press(NagiAction.Confirm);
                Assert.Equal(5, store.Current.WallpaperBlur);
                Assert.Equal(0, store.Current.GameArtBlur);
                Assert.Equal(WallpaperVeil.Normal, store.Current.WallpaperVeil);
                Press(NagiAction.MoveRight);
                Press(NagiAction.Confirm);
                Press(NagiAction.MoveRight);
                Press(NagiAction.Confirm);
                Assert.Equal(WallpaperVeil.High, store.Current.WallpaperVeil);
                // Off comes first, before Low.
                Press(NagiAction.Confirm);
                for (var i = 0; i < 3; i++) Press(NagiAction.MoveLeft);
                Press(NagiAction.Confirm);
                Assert.Equal(WallpaperVeil.Off, store.Current.WallpaperVeil);
                Press(NagiAction.Confirm);
                for (var i = 0; i < 3; i++) Press(NagiAction.MoveRight);
                Press(NagiAction.Confirm);
                Assert.Equal(WallpaperVeil.High, store.Current.WallpaperVeil);
                Press(NagiAction.Back);
                Assert.Equal("lake", model.Picker.Focused.Label);
                Assert.True(model.Picker.Focused.IsFocused && model.Picker.Focused.IsApplied);
                model.Picker.Focused.Pick.Execute(null);
                await Until(() => model.FirstTileRow[0].IsFocused);
                if (useDoneShortcut) Press(NagiAction.GameMenu);
                else
                {
                    Press(NagiAction.MoveDown);
                    Press(NagiAction.MoveDown);
                    Assert.True(model.DoneTile.IsFocused);
                    Assert.Equal("NagiCoreTextDone", screen.HintAction);
                    Press(NagiAction.Confirm);
                }
                Assert.False(screen.IsOpen);
                Assert.Equal("file:lake.png", store.Current.Wallpaper);
                Assert.Equal(5, store.Current.WallpaperBlur);
                Assert.Equal(WallpaperVeil.High, store.Current.WallpaperVeil);
            });
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void LivePickerUsesXOnlyForPreviewAndAConfirmsOnce(bool setup)
        {
            OnDispatcher(async () =>
            {
                var store = new SettingsStore(Path.Combine(folder, "player.json"));
                store.Load();
                var root = new Grid();
                var host = new ContentControl { Name = ThemesScreen.HostName };
                root.Children.Add(host);
                using (var playback = new LiveWallpaper(root.Resources, () => true, () => new FakeVideo()))
                {
                    sources.Playback = playback;
                    var screen = new ThemesScreen(new LiveState(), store, new MotionPublisher(root.Resources),
                        new[] { PaletteFor("nagi") }, _ => { }, () => "Player", () => ThemePreview.Empty, sources);
                    Assert.True(screen.Attach(root));
                    var count = 0;
                    if (setup) screen.OpenSetup(store.Current, null, (palette, key) =>
                    {
                        Assert.Equal("live:Lake.mp4", key);
                        count++;
                        return true;
                    }, () => { }, null);
                    else screen.Open();
                    void Press(PadButton button, NagiAction action) =>
                        screen.Handle(new NagiInput(button, action, InputKind.Press, InputSource.Controller));
                    Press(PadButton.A, NagiAction.Confirm);
                    var model = (ThemesModel)host.Content;
                    await Until(() => model.Picker != null);
                    var path = AddFile("Lake.mp4");
                    var clip = new WallpaperClip { Source = sources.Videos().Single(), Poster = AddFile("still.png"),
                        Version = WallpaperClips.Version(path), Seconds = 18 };
                    model.Picker.AddClip(clip, "");
                    Press(PadButton.Down, NagiAction.MoveDown);
                    await Until(() => playback.Playing);
                    Assert.Equal("NagiCoreTextPausePreview", screen.HintAction);
                    Press(PadButton.X, NagiAction.GameMenu);
                    Assert.Equal("NagiCoreTextResumePreview", screen.HintAction);
                    Assert.Equal("", store.Current.Wallpaper);
                    Press(PadButton.A, NagiAction.Confirm);
                    await Until(() => !screen.IsOpen || screen.HintPlace == HintPlace.ThemesTile);
                    if (setup) Assert.Equal(1, count);
                    else
                    {
                        Assert.Equal("live:Lake.mp4", store.Current.Wallpaper);
                        Press(PadButton.X, NagiAction.GameMenu);
                        Assert.False(screen.IsOpen);
                    }
                }
            });
        }

        [Fact]
        public void FirstRunWallpaperStillAdvancesAppearanceSetup()
        {
            OnDispatcher(() =>
            {
                var store = new SettingsStore(Path.Combine(folder, "player.json"));
                store.Load();
                var root = new Grid();
                var host = new ContentControl { Name = ThemesScreen.HostName };
                root.Children.Add(host);
                var screen = new ThemesScreen(new LiveState(), store, new MotionPublisher(root.Resources),
                    new[] { PaletteFor("nagi") }, _ => { }, () => "Player", () => ThemePreview.Empty);
                Assert.True(screen.Attach(root));
                string finishedWallpaper = null;
                var completed = false;
                Assert.True(screen.OpenSetup(store.Current, null, (palette, wallpaper) =>
                {
                    finishedWallpaper = wallpaper;
                    return true;
                }, () => completed = true, null));
                var confirm = new NagiInput(PadButton.A, NagiAction.Confirm, InputKind.Press, InputSource.Controller);
                screen.Handle(confirm);
                Assert.True(screen.IsFirstSetupOpen);
                screen.Handle(confirm);
                Assert.False(screen.IsOpen);
                Assert.True(completed);
                Assert.Equal("", finishedWallpaper);
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void AdditionalProfileCanBackOutOfAppearanceWithoutChangingTheSignedInLook()
        {
            OnDispatcher(() =>
            {
                var store = new SettingsStore(Path.Combine(folder, "player.json"));
                store.Update(settings => settings.Palette = "nagi");
                var root = new Grid();
                var host = new ContentControl { Name = ThemesScreen.HostName };
                root.Children.Add(host);
                NagiSettings previewed = null;
                var screen = new ThemesScreen(new LiveState(), store, new MotionPublisher(root.Resources),
                    new[] { PaletteFor("nagi"), PaletteFor("nord") }, look => previewed = look, () => "Alex", () => ThemePreview.Empty);
                Assert.True(screen.Attach(root));
                var draft = new NagiSettings { Palette = "nord", Wallpaper = "file:lake.png" };
                var returned = false;
                Assert.True(screen.OpenSetup(draft, "Mia", (palette, wallpaper) => false, null, () => returned = true));
                Assert.Equal("nord", previewed.Palette);
                var back = new NagiInput(PadButton.B, NagiAction.Back, InputKind.Press, InputSource.Controller);
                screen.Handle(new NagiInput(PadButton.A, NagiAction.Confirm, InputKind.Press, InputSource.Controller));
                Assert.Equal(HintPlace.WallpaperPicker, screen.HintPlace);
                screen.Handle(back);
                Assert.True(screen.IsOpen);
                screen.Handle(back);
                Assert.True(returned);
                Assert.False(screen.IsOpen);
                Assert.Same(store.Current, previewed);
                Assert.Equal("file:lake.png", draft.Wallpaper);
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void BackPillNamesWhereThemesReturnsAndLeavesLikeB()
        {
            OnDispatcher(() =>
            {
                var store = new SettingsStore(Path.Combine(folder, "player.json"));
                store.Update(settings => settings.Palette = "nagi");
                var root = new Grid();
                var host = new ContentControl { Name = ThemesScreen.HostName };
                root.Children.Add(host);
                var screen = new ThemesScreen(new LiveState(), store, new MotionPublisher(root.Resources),
                    new[] { PaletteFor("nagi") }, _ => { }, () => "Player", () => ThemePreview.Empty);
                Assert.True(screen.Attach(root));
                var model = (ThemesModel)host.Content;
                var closed = 0;
                screen.Closed += () => closed++;
                screen.PlaceName = () => "Library";

                screen.OpenFromSettings();
                Assert.Equal(Words.Say("NagiCoreTextSettings"), model.BackLabel);
                model.GoBack.Execute(null);
                Assert.False(screen.IsOpen);

                screen.Open();
                Assert.Equal("Library", model.BackLabel);
                model.GoBack.Execute(null);
                Assert.False(screen.IsOpen);
                Assert.Equal(2, closed);

                Assert.True(screen.OpenSetup(store.Current, "Mia", (palette, wallpaper) => true, null, () => { }));
                Assert.Null(model.BackLabel);
                return Task.CompletedTask;
            });
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void DoneReturnsToNagiSettingsOnlyWhenThemesOpenedFromThem(bool fromSettings, bool leavesSettings)
        {
            OnDispatcher(() =>
            {
                var store = new SettingsStore(Path.Combine(folder, "player.json"));
                store.Update(settings => settings.Palette = "nagi");
                var root = new Grid();
                var host = new ContentControl { Name = ThemesScreen.HostName };
                root.Children.Add(host);
                var screen = new ThemesScreen(new LiveState(), store, new MotionPublisher(root.Resources),
                    new[] { PaletteFor("nagi") }, _ => { }, () => "Player", () => ThemePreview.Empty);
                Assert.True(screen.Attach(root));
                var left = false;
                screen.LeftSettings += () => left = true;
                if (fromSettings) screen.OpenFromSettings();
                else screen.Open();
                screen.Handle(new NagiInput(PadButton.A, NagiAction.Confirm, InputKind.Press, InputSource.Controller));
                Assert.Equal(HintPlace.WallpaperPicker, screen.HintPlace);
                // Right past the end of the first wallpaper row reaches the tiles, where Done is.
                for (var i = 0; i < 20 && screen.HintPlace != HintPlace.ThemesTile; i++)
                    screen.Handle(new NagiInput(PadButton.Right, NagiAction.MoveRight, InputKind.Press, InputSource.Controller));
                Assert.Equal(HintPlace.ThemesTile, screen.HintPlace);
                screen.Handle(new NagiInput(PadButton.Y, NagiAction.GameMenu, InputKind.Press, InputSource.Controller));
                Assert.False(screen.IsOpen);
                Assert.Equal(leavesSettings, left);
                return Task.CompletedTask;
            });
        }

        [Theory]
        [InlineData(0, false, WallpaperVeil.Normal, .3)]
        [InlineData(1, false, WallpaperVeil.Normal, .8)]
        [InlineData(0, true, WallpaperVeil.High, .55)]
        [InlineData(1, true, WallpaperVeil.Low, .08)]
        [InlineData(.29, true, WallpaperVeil.Normal, .307)]
        [InlineData(.5, false, WallpaperVeil.High, .6825)]
        [InlineData(1, false, WallpaperVeil.Off, 0)]
        [InlineData(0, true, WallpaperVeil.Off, 0)]
        public void VeilScalesAndReversesForLightPalettes(double brightness, bool light, WallpaperVeil level, double expected)
            => Assert.Equal(expected, WallpaperPictures.Veil(brightness, light, level), 8);

        [Fact]
        public void LightVeilStaysBelowTheDarkOneAndStillLightensDarkerPictures()
        {
            foreach (WallpaperVeil level in Enum.GetValues(typeof(WallpaperVeil)))
            {
                var previous = 0d;
                for (var step = 100; step >= 0; step--)
                {
                    var brightness = step / 100d;
                    var light = WallpaperPictures.Veil(brightness, true, level);
                    Assert.True(light <= WallpaperPictures.Veil(1 - brightness, false, level), $"{level} at {brightness}");
                    Assert.True(light >= previous, $"{level} at {brightness}");
                    previous = light;
                }
            }
            Assert.True(WallpaperPictures.Veil(.29, true, WallpaperVeil.Low) < WallpaperPictures.Veil(.29, true, WallpaperVeil.Normal));
            Assert.True(WallpaperPictures.Veil(.29, true, WallpaperVeil.Normal) < WallpaperPictures.Veil(.29, true, WallpaperVeil.High));
        }

        private static Palette Bundled(string id) =>
            Palette.Parse(id, File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Palettes", id + ".json")), null);

        private static Palette Light => Bundled("white");

        public static IEnumerable<object[]> LightPalettes() =>
            new[] { "white", "rose-pine-dawn", "catppuccin-latte", "flexoki-light", "lupine" }.Select(id => new object[] { id });

        [Fact]
        public void DarkPalettesKeepOneVeilAlsoDrawnOnTheLeft()
        {
            foreach (WallpaperVeil level in Enum.GetValues(typeof(WallpaperVeil)))
            foreach (var palette in new[] { null, Bundled("nagi"), Bundled("tokyo-night") })
            {
                var veils = WallpaperVeils.For(palette, new WallpaperShade(.29, .02, .01), level);
                Assert.Equal(WallpaperPictures.Veil(.29, false, level), veils.Flat, 8);
                Assert.Equal(veils.Flat, veils.Left, 8);
                Assert.Equal(0, veils.Hints);
                Assert.Null(veils.Ink);
                Assert.Null(veils.MutedInk);
            }
        }

        [Theory]
        [MemberData(nameof(LightPalettes))]
        public void LightPalettesProtectTheTextAreasAndDarkenInkOnlyAsNeeded(string id)
        {
            var palette = Bundled(id);
            var background = palette.Colors["Background"];
            foreach (WallpaperVeil level in Enum.GetValues(typeof(WallpaperVeil)))
            foreach (var shade in new[] { 0, .05, .2, .45, .7, 1 })
            {
                var veils = WallpaperVeils.For(palette, new WallpaperShade(shade, shade, shade), level);
                var where = $"{id} {level} over {shade}";
                Assert.Equal(WallpaperPictures.Veil(shade, true, level), veils.Flat, 8);
                Assert.True(veils.Left >= veils.Flat, where);
                Assert.InRange(veils.Left, 0, 1);
                Assert.InRange(veils.Hints, 0, 1);

                var hintGround = WallpaperVeils.Ground(background, shade, WallpaperVeils.Combined(veils.Flat, veils.Hints));
                var leftGround = WallpaperVeils.Ground(background, shade,
                    WallpaperVeils.Combined(veils.Flat, veils.Left * WallpaperVeils.LeftFadeAtText));
                Assert.True(Contrast.Ratio(Colors.Black, hintGround) >= WallpaperVeils.BlackTarget - .05, where);
                if (veils.Left < 1) Assert.True(Contrast.Ratio(Colors.Black, leftGround) >= WallpaperVeils.BlackTarget - .05, where);

                foreach (var role in new[] { "Ink", "MutedInk" })
                {
                    var own = Contrast.Over(palette.Colors[role], background);
                    var shown = (role == "Ink" ? veils.Ink : veils.MutedInk) ?? own;
                    foreach (var ground in new[] { hintGround, leftGround })
                        Assert.True(Contrast.Ratio(shown, ground) >= Contrast.Text || shown == Colors.Black, $"{where}: {role}");
                    if (shown != own) Assert.True(Contrast.Luminance(shown) < Contrast.Luminance(own), $"{where}: {role}");
                }
            }
        }

        [Fact]
        public void DarkerInkKeepsTheHueAndBrightPicturesKeepThePalette()
        {
            var palette = Bundled("rose-pine-dawn");
            var veils = WallpaperVeils.For(palette, new WallpaperShade(.05, .05, .05), WallpaperVeil.Low);
            var ink = veils.Ink.Value;
            var own = palette.Colors["Ink"];
            // A shade toward black keeps the channels' proportions.
            Assert.Equal(own.B / (double)own.R, ink.B / (double)Math.Max((byte)1, ink.R), 1);
            var bright = WallpaperVeils.For(palette, new WallpaperShade(.95, .95, .95), WallpaperVeil.Low);
            Assert.Null(bright.Ink);
            Assert.Null(bright.MutedInk);
            Assert.Equal(0, bright.Hints);
        }

        [Fact]
        public void TheGlassToneFollowsTheInkTheWallpaperNeeds()
        {
            var path = AddFile("dark.png");
            OnDispatcher(async () =>
            {
                var resources = new Grid().Resources;
                var white = Light;
                var nagi = Bundled("nagi");
                var publisher = new AppearancePublisher(resources, new[] { white, nagi });
                var backdrop = new WallpaperBackdrop(resources, new WallpaperPictures(), new MotionPublisher(resources),
                    _ => Task.FromResult(path));
                publisher.Wallpaper = backdrop;
                var changes = 0;
                publisher.ToneChanged += () => changes++;
                var settings = new NagiSettings { Palette = "white", Wallpaper = "file:dark.png" };
                publisher.Apply(settings);
                await backdrop.Apply(settings, white, reload: true);
                Assert.True(changes > 0, "no tone change");
                Assert.NotNull(backdrop.MutedInk);
                Assert.Equal(publisher.ToneFor(white, backdrop.Ink, backdrop.MutedInk), publisher.Tone);
                // The accent keeps a floor under the lift, so the darker ink lowers it at most down to that.
                Assert.True(publisher.Tone.Lift(0) <= publisher.ToneFor(white).Lift(0), $"lift {publisher.Tone.Lift(0)} against {publisher.ToneFor(white).Lift(0)}");

                settings.Palette = "nagi";
                publisher.Apply(settings);
                await backdrop.Apply(settings, nagi, reload: true);
                Assert.Null(backdrop.MutedInk);
                Assert.Equal(publisher.ToneFor(nagi), publisher.Tone);
            });
        }

        [Fact]
        public void LightPaletteOverADarkPicturePublishesItsVeilsAndInkUntilThePlainBackdrop()
        {
            var path = AddFile("dark.png");
            OnDispatcher(async () =>
            {
                var resources = new Grid().Resources;
                var backdrop = new WallpaperBackdrop(resources, new WallpaperPictures(), new MotionPublisher(resources),
                    _ => Task.FromResult(path));
                var settings = new NagiSettings { Wallpaper = "file:dark.png", WallpaperVeil = WallpaperVeil.Low };
                await backdrop.Apply(settings, Light);
                Assert.True((double)resources["NagiWallpaperHintVeil"] > 0);
                Assert.True((double)resources["NagiWallpaperTextVeil"] > (double)resources["NagiWallpaperVeil"]);
                var muted = Assert.IsType<SolidColorBrush>(resources["NagiMutedInkBrush"]);
                Assert.True(muted.IsFrozen);
                Assert.True(Contrast.Luminance(muted.Color) < Contrast.Luminance(Light.Colors["MutedInk"]));

                await backdrop.Apply(settings, Bundled("nagi"));
                Assert.Equal(0d, resources["NagiWallpaperHintVeil"]);
                Assert.Equal(resources["NagiWallpaperVeil"], resources["NagiWallpaperTextVeil"]);
                Assert.False(resources.Contains("NagiMutedInkBrush"));
                Assert.False(resources.Contains("NagiInkBrush"));

                await backdrop.Apply(settings, Light);
                Assert.True(resources.Contains("NagiMutedInkBrush"));
                settings.Wallpaper = "";
                await backdrop.Apply(settings, Light);
                Assert.Equal(0d, resources["NagiWallpaperVeil"]);
                Assert.Equal(0d, resources["NagiWallpaperTextVeil"]);
                Assert.False(resources.Contains("NagiMutedInkBrush"));

                settings.Wallpaper = "file:dark.png";
                await backdrop.Apply(settings, Light);
                Assert.True(resources.Contains("NagiMutedInkBrush"));
                backdrop.Detach();
                Assert.False(resources.Contains("NagiMutedInkBrush"));
                Assert.False(resources.Contains("NagiWallpaperHintVeil"));
            });
        }

        [Fact]
        public void VeilOffClearsThePictureButLightPalettesKeepTheTextFades()
        {
            foreach (var palette in new[] { null, Bundled("nagi") })
            {
                var dark = WallpaperVeils.For(palette, new WallpaperShade(.9, .9, .9), WallpaperVeil.Off);
                Assert.Equal(0, dark.Flat);
                Assert.Equal(0, dark.Left);
                Assert.Equal(0, dark.Hints);
            }

            var path = AddFile("dark.png");
            OnDispatcher(async () =>
            {
                var resources = new Grid().Resources;
                var backdrop = new WallpaperBackdrop(resources, new WallpaperPictures(), new MotionPublisher(resources),
                    _ => Task.FromResult(path));
                var settings = new NagiSettings { Wallpaper = "file:dark.png", WallpaperVeil = WallpaperVeil.Off };
                await backdrop.Apply(settings, Light);
                Assert.Equal(0d, resources["NagiWallpaperVeil"]);
                Assert.True((double)resources["NagiWallpaperTextVeil"] > 0);
                Assert.True((double)resources["NagiWallpaperHintVeil"] > 0);
                await backdrop.Apply(settings, Bundled("nagi"));
                Assert.Equal(0d, resources["NagiWallpaperVeil"]);
                Assert.Equal(0d, resources["NagiWallpaperTextVeil"]);
                Assert.Equal(0d, resources["NagiWallpaperHintVeil"]);
            });
        }

        [Fact]
        public void LogoUsesBlackWhileWaitingAndItsRowFollowsTheStartupSwitch()
        {
            var settings = new NagiSettings();
            var look = SettingsCatalog.Build(new Palette[0])[0];
            var labels = look.Rows.Select(r => r.Key).ToList();
            Assert.Equal(labels.IndexOf("Startup logo") + 1, labels.IndexOf("Wallpaper behind the logo"));
            var behind = look.Rows.Single(r => r.Key == "Wallpaper behind the logo");
            behind.Refresh(settings);
            Assert.True(behind.IsEnabled);
            settings.StartupLogo = false;
            behind.Refresh(settings);
            Assert.False(behind.IsEnabled);
            Assert.Contains(behind, look.Rows);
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
            WallpaperPicker Open() => new WallpaperPicker(palettes, "b", saved, own, sources.Games(), online,
                item => preview = item.Key, key => saved = key);
            var picker = Open();
            Assert.Equal(new[] { "b", "Your wallpapers", "Your games", "a", "c" }, picker.Groups.Select(g => g.Label));
            Assert.Equal(saved, picker.Focused.Key);
            Assert.Empty(picker.Groups.Last().Items);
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
            Assert.Equal(new[] { "Plain backdrop", "b 1", "b 2" }, picker.Groups[0].Items.Select(i => i.Label));
            Assert.Equal("Add wallpaper", picker.Groups[1].Items.Last().Label);
            picker.Move(0, -1);
            Assert.Equal("Plain backdrop", picker.Focused.Label);
            picker.Move(1, 0);
            picker.Move(1, 0);
            Assert.Equal("b 2", picker.Focused.Label);
            await picker.Visible(picker.Focused);
            Assert.NotNull(picker.Focused.Thumbnail);
            Assert.Equal("online:b:xy5678", preview);
            Assert.Single(requests);
            await picker.Use();
            Assert.Equal("online:b:xy5678", saved);
            Assert.Equal(2, requests.Count);
            saved = "online:c:xy5678";
            Assert.Equal(saved, Open().Focused.Key);
        }
    }
}
