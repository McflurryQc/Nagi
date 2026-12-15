using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Nagi.Core.Tests
{
    public class DescriptionImagesTests
    {
        private const string Pixel = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/aXkAAAAASUVORK5CYII=";

        [Fact]
        public async Task KeepsTextAndMarkupWithoutPictures()
        {
            const string html = "<p title=\"literal <img>\">Text &amp; links</p><!-- <img src=x> -->";
            var images = new DescriptionImages(url => throw new InvalidOperationException(url));
            Assert.Equal(html, DescriptionImages.WithoutImages(html));
            Assert.Equal(html, await images.WithLoadedImages(html));
        }

        [Fact]
        public async Task OmitsUnreadableAndUndecodablePictures()
        {
            var images = new DescriptionImages(url => url.EndsWith("/missing")
                ? Task.FromException<byte[]>(new IOException()) : Task.FromResult(new byte[] { 1, 2, 3 }));
            const string html = "one<img width=520 height=300 src='https://example.org/missing'>two<IMG SRC=https://example.org/bad>three";
            Assert.Equal("onetwothree", DescriptionImages.WithoutImages(html));
            Assert.Equal("onetwothree", await images.WithLoadedImages(html));
        }

        [Fact]
        public async Task EmbedsCheckedBytesAndSharesTheLoadAcrossDescriptions()
        {
            var calls = 0;
            var images = new DescriptionImages(url =>
            {
                Assert.Equal("https://example.org/shot?a=1&b=2", url);
                Interlocked.Increment(ref calls);
                return Task.FromResult(Convert.FromBase64String(Pixel));
            });
            const string html = "<p>Before</p><IMG alt='x > src=no' src='https://example.org/shot?a=1&amp;b=2'><p>After</p>";
            Assert.Equal("<p>Before</p><p>After</p>", DescriptionImages.WithoutImages(html));
            var checkedHtml = await Task.WhenAll(images.WithLoadedImages(html), images.WithLoadedImages(html));
            Assert.All(checkedHtml, result => Assert.Equal("<p>Before</p><IMG alt='x > src=no' src=\"data:image/png;base64," + Pixel + "\"><p>After</p>", result));
            Assert.Equal(1, calls);
        }

        [Fact]
        public async Task CachedDescriptionUsesOneLocalFileForIdenticalPictures()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nagi pictures " + Guid.NewGuid().ToString("N"));
            var bytes = Convert.FromBase64String(Pixel);
            try
            {
                var images = new DescriptionImages(_ => Task.FromResult(bytes), folder);
                var rendered = await images.WithLoadedImages("<img src='https://example.org/first'><img src='https://example.org/second'>");
                var path = Assert.Single(Directory.GetFiles(folder));
                Assert.Equal(bytes, File.ReadAllBytes(path));
                Assert.Equal($"<img src=\"{path}\"><img src=\"{path}\">", rendered);
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task Media_the_view_cannot_play_is_left_out()
        {
            var images = new DescriptionImages(url => Task.FromResult(new byte[0]));
            var html = "<p>Before</p><video autoplay muted><source src=\"a.webm\" type=\"video/webm\"></video><iframe src=\"x\"></iframe><p>After</p>";
            Assert.Equal("<p>Before</p><p>After</p>", DescriptionImages.WithoutImages(html));
            Assert.Equal("<p>Before</p><p>After</p>", await images.WithLoadedImages(html));
        }

        [Fact]
        public async Task A_picture_that_decodes_blank_is_left_out()
        {
            var tiff = new System.Windows.Media.Imaging.TiffBitmapEncoder();
            tiff.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(
                1, 1, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[4], 4)));
            byte[] bytes;
            using (var stream = new MemoryStream())
            {
                tiff.Save(stream);
                bytes = stream.ToArray();
            }

            var images = new DescriptionImages(url => Task.FromResult(bytes));
            Assert.Equal("<p>Before</p><p>After</p>", await images.WithLoadedImages("<p>Before</p><img src=\"https://example.org/a.avif\"><p>After</p>"));
        }
    }
}
