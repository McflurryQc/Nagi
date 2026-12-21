using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class CoverBackdropTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "nagi-cover-tests-" + Guid.NewGuid().ToString("N"));
        private readonly string previousFolder = CoverBackdrop.Folder;

        public CoverBackdropTests()
        {
            Directory.CreateDirectory(folder);
            CoverBackdrop.Folder = Path.Combine(folder, "blurred");
        }

        public void Dispose()
        {
            CoverBackdrop.Folder = previousFolder;
            Directory.Delete(folder, true);
        }

        private string Cover(int width, int height)
        {
            var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".png");
            var pixels = new byte[width * height * 4];
            for (var i = 0; i < pixels.Length; i += 4) pixels[i + (i / 4 % 2 == 0 ? 0 : 2)] = pixels[i + 3] = 255;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
            using (var file = File.Create(path)) encoder.Save(file);
            return path;
        }

        private static BitmapSource Read(string path)
        {
            using (var stream = File.OpenRead(path))
                return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }

        [Fact]
        public void SavesASmallBlurredCopyOnceAndReusesIt()
        {
            var cover = Cover(600, 900);

            var blurred = CoverBackdrop.For(cover);

            Assert.StartsWith(CoverBackdrop.Folder, blurred);
            var picture = Read(blurred);
            Assert.Equal(CoverBackdrop.DecodeWidth, picture.PixelWidth);
            Assert.Equal(360, picture.PixelHeight);
            Assert.Equal(blurred, CoverBackdrop.Cached(cover));
            var written = File.GetLastWriteTimeUtc(blurred);
            Assert.Equal(blurred, CoverBackdrop.For(cover));
            Assert.Equal(written, File.GetLastWriteTimeUtc(blurred));
        }

        [Fact]
        public void HasNothingForAMissingCover()
        {
            var cover = Path.Combine(folder, "missing.png");

            Assert.Null(CoverBackdrop.For(cover));
            Assert.Null(CoverBackdrop.Cached(cover));
        }
    }
}
