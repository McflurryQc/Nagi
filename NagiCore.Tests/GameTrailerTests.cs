using System;
using System.IO;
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

        [Fact]
        public void TheShortClipIsNotATrailer()
        {
            File.WriteAllText(Path.Combine(GameFolder(), "VideoMicrotrailer.mp4"), "x");
            Assert.Null(GameTrailer.PathFor(folder, id));
        }

        [Fact]
        public void NoFolderOrNoExtraMetadataMeansNoTrailer()
        {
            Assert.Null(GameTrailer.PathFor(folder, id));
            Assert.Null(GameTrailer.PathFor(null, id));
            Assert.Null(GameTrailer.PathFor((Playnite.SDK.IPlayniteAPI)null, null));
        }
    }
}
