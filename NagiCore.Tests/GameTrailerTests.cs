using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class GameTrailerTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "nagi-trailer-" + Guid.NewGuid());
        private readonly Guid id = Guid.NewGuid();

        public void Dispose()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        private string GameFolder()
        {
            var path = Path.Combine(folder, "ExtraMetadata", "games", id.ToString());
            Directory.CreateDirectory(path);
            return path;
        }

        [Fact]
        public void FindsTheFullTrailer()
        {
            var file = Path.Combine(GameFolder(), "VideoTrailer.mp4");
            File.WriteAllText(file, "x");
            Assert.Equal(file, GameTrailer.PathFor(folder, id));
        }

        [Theory]
        [InlineData(TrailerPreviewVideo.FullTrailer)]
        [InlineData(TrailerPreviewVideo.ShortClip)]
        public void TheShortClipIsNotATrailerButStillPreviews(TrailerPreviewVideo preference)
        {
            var clip = Path.Combine(GameFolder(), "VideoMicrotrailer.mp4");
            File.WriteAllText(clip, "x");
            Assert.Null(GameTrailer.PathFor(folder, id));
            Assert.Null(GameTrailer.ActivePath(folder, id));
            Assert.Equal(clip, GameTrailer.PreviewPath(folder, id, preference));
        }

        [Fact]
        public void PreviewVideoChoosesBetweenTheTrailerAndTheShortClip()
        {
            var trailer = Path.Combine(GameFolder(), GameTrailer.FileName);
            var clip = Path.Combine(GameFolder(), GameTrailer.ShortClipName);
            File.WriteAllText(trailer, "trailer");
            Assert.Equal(trailer, GameTrailer.PreviewPath(folder, id, TrailerPreviewVideo.ShortClip));

            File.WriteAllText(clip, "clip");
            Assert.Equal(trailer, GameTrailer.PreviewPath(folder, id, TrailerPreviewVideo.FullTrailer));
            Assert.Equal(clip, GameTrailer.PreviewPath(folder, id, TrailerPreviewVideo.ShortClip));
            Assert.Equal(trailer, GameTrailer.ActivePath(folder, id));

            GameTrailer.SelectSteam(folder, id, 42, new SteamTrailerOption
            {
                Id = 28, Name = "Official trailer",
                Stream = new Uri("https://cdn.fastly.steamstatic.com/steam/apps/28/master.m3u8")
            });
            Assert.Equal("https://cdn.fastly.steamstatic.com/steam/apps/28/master.m3u8",
                GameTrailer.PreviewPath(folder, id, TrailerPreviewVideo.FullTrailer));
            Assert.Equal(clip, GameTrailer.PreviewPath(folder, id, TrailerPreviewVideo.ShortClip));

            GameTrailer.SelectLocal(folder, id);
            GameTrailer.Remove(folder, id);
            Assert.Equal(clip, GameTrailer.PreviewPath(folder, id, TrailerPreviewVideo.FullTrailer));
            Assert.Equal("clip", File.ReadAllText(clip));
        }

        [Fact]
        public void OnlyALocalShortClipLoops()
        {
            Assert.True(GameTrailer.IsShortClip(Path.Combine(GameFolder(), "videomicrotrailer.MP4")));
            Assert.False(GameTrailer.IsShortClip(Path.Combine(GameFolder(), GameTrailer.FileName)));
            Assert.False(GameTrailer.IsShortClip("https://cdn.fastly.steamstatic.com/steam/apps/28/VideoMicrotrailer.mp4"));
            Assert.False(GameTrailer.IsShortClip(null));
            Assert.Null(GameTrailer.PreviewPath(null, id, TrailerPreviewVideo.ShortClip));
        }

        [Fact]
        public async Task ImportPublishesOnlyTheFullTrailerAndReplaceKeepsTheOriginalUntilValidation()
        {
            var destination = Path.Combine(GameFolder(), GameTrailer.FileName);
            var source = Path.Combine(folder, "candidate.mp4");
            var other = Guid.NewGuid();
            var otherFolder = Directory.CreateDirectory(Path.Combine(folder, "ExtraMetadata", "games", other.ToString()));
            var otherTrailer = Path.Combine(otherFolder.FullName, GameTrailer.FileName);
            var logo = Path.Combine(GameFolder(), "Logo.png");
            var shortClip = Path.Combine(GameFolder(), "VideoMicrotrailer.mp4");
            File.WriteAllText(otherTrailer, "other");
            File.WriteAllText(logo, "logo");
            File.WriteAllText(shortClip, "short");
            File.WriteAllText(source, "first");
            Assert.True(await GameTrailer.Import(folder, id, source, false, (path, token) =>
            {
                Assert.Equal("first", File.ReadAllText(path));
                Assert.Null(GameTrailer.PathFor(folder, id));
                return Task.FromResult(true);
            }, CancellationToken.None));

            File.WriteAllText(source, "second");
            Assert.True(await GameTrailer.Import(folder, id, source, true, (path, token) =>
            {
                Assert.Equal("second", File.ReadAllText(path));
                Assert.Equal("first", File.ReadAllText(destination));
                return Task.FromResult(true);
            }, CancellationToken.None));
            Assert.Equal("second", File.ReadAllText(destination));

            GameTrailer.Remove(folder, id);
            Assert.Null(GameTrailer.PathFor(folder, id));
            Assert.Equal("short", File.ReadAllText(shortClip));
            Assert.Equal("logo", File.ReadAllText(logo));
            Assert.Equal("other", File.ReadAllText(otherTrailer));
            Assert.Equal("second", File.ReadAllText(source));
        }

        [Fact]
        public async Task FailedCancelledOrSameFileImportPreservesTheTrailer()
        {
            var destination = Path.Combine(GameFolder(), GameTrailer.FileName);
            var source = Path.Combine(folder, "candidate.mp4");
            File.WriteAllText(destination, "existing");
            File.WriteAllText(source, "candidate");

            Assert.False(await GameTrailer.Import(folder, id, destination, true,
                (path, token) => throw new InvalidOperationException(), CancellationToken.None));
            await Assert.ThrowsAsync<InvalidDataException>(() => GameTrailer.Import(folder, id, source, true,
                (path, token) => Task.FromResult(false), CancellationToken.None));

            using (var cancellation = new CancellationTokenSource())
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GameTrailer.Import(folder, id, source, true,
                    (path, token) =>
                    {
                        cancellation.Cancel();
                        return Task.FromResult(true);
                    }, cancellation.Token));
            }

            Assert.Equal("existing", File.ReadAllText(destination));
            Assert.Empty(Directory.GetFiles(GameFolder(), ".nagi-trailer-*"));
        }

        [Fact]
        public async Task AnExternalChangeDuringImportIsPreserved()
        {
            var destination = Path.Combine(GameFolder(), GameTrailer.FileName);
            var source = Path.Combine(folder, "candidate.mp4");
            File.WriteAllText(destination, "old");
            File.WriteAllText(source, "candidate");

            await Assert.ThrowsAsync<IOException>(() => GameTrailer.Import(folder, id, source, true,
                (path, token) =>
                {
                    File.WriteAllText(destination, "external change");
                    return Task.FromResult(true);
                }, CancellationToken.None));

            Assert.Equal("external change", File.ReadAllText(destination));
            Assert.Empty(Directory.GetFiles(GameFolder(), ".nagi-trailer-*"));
        }

        [Fact]
        public void SteamSelectionOverridesTheLocalTrailerAndClearingItRestoresTheSameFile()
        {
            var original = Path.Combine(GameFolder(), GameTrailer.FileName);
            File.WriteAllText(original, "original");
            var option = new SteamTrailerOption
            {
                Id = 28, Name = "Official trailer",
                Stream = new Uri("https://cdn.fastly.steamstatic.com/steam/apps/28/master.m3u8"),
                Thumbnail = new Uri("https://cdn.fastly.steamstatic.com/steam/apps/28/poster.jpg")
            };

            GameTrailer.SelectSteam(folder, id, 42, option);
            var choice = GameTrailer.SteamFor(folder, id);
            Assert.Equal(42, choice.AppId);
            Assert.Equal(28, choice.MovieId);
            Assert.Equal(option.Thumbnail, choice.Thumbnail);
            Assert.Equal(option.Stream.AbsoluteUri, GameTrailer.ActivePath(folder, id));
            Assert.Equal(original, GameTrailer.PathFor(folder, id));

            option.Stream = new Uri("https://example.com/master.m3u8");
            Assert.Throws<ArgumentException>(() => GameTrailer.SelectSteam(folder, id, 42, option));
            Assert.Equal(choice.Url, GameTrailer.ActivePath(folder, id));

            GameTrailer.SelectLocal(folder, id);
            Assert.Equal(original, GameTrailer.ActivePath(folder, id));
            Assert.Equal("original", File.ReadAllText(original));
        }

        [Fact]
        public void SteamCatalogKeepsEachPlayableChoiceAndTheHighlightedStoreDefault()
        {
            const string catalog = @"{""42"":{""data"":{""movies"":[
                {""id"":11,""name"":""Gameplay"",""mp4"":{""480"":""http://cdn.fastly.steamstatic.com/11.mp4""}},
                {""id"":12,""name"":""Launch"",""highlight"":true,""hls_h264"":""https://cdn.fastly.steamstatic.com/12.m3u8"",
                    ""thumbnail"":""https://cdn.fastly.steamstatic.com/12.jpg""},
                {""id"":13,""hls_h264"":""https://example.com/13.m3u8""}]}}}";

            var found = StoreDetails.Parse(catalog, 42);
            Assert.Collection(found.Trailers,
                item => { Assert.Equal(12, item.Id); Assert.Equal("Launch", item.Name); },
                item => { Assert.Equal(11, item.Id); Assert.Equal("https", item.Stream.Scheme); });
            Assert.Equal(found.Trailers[0].Stream, found.Trailer);
            Assert.Equal(found.Trailers[0].Thumbnail, found.TrailerThumbnail);
        }

        [Fact]
        public void NoFolderOrNoExtraMetadataMeansNoTrailer()
        {
            Assert.Null(GameTrailer.PathFor(folder, id));
            Assert.Null(GameTrailer.PreviewPath(folder, id, TrailerPreviewVideo.FullTrailer));
            Assert.Null(GameTrailer.PathFor(null, id));
            Assert.Null(GameTrailer.PathFor((Playnite.SDK.IPlayniteAPI)null, null));
        }
    }
}
