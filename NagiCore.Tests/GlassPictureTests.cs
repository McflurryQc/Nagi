using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class GlassPictureTests
    {
        private static readonly Rect Screen = new Rect(0, 0, 1920, 1080);

        [Fact]
        public void AWidePictureFillsAWideScreenExactly()
        {
            var placed = GlassPicture.Place(new Size(240, 135), Screen, Stretch.UniformToFill, HorizontalAlignment.Stretch, VerticalAlignment.Stretch);

            Assert.Equal(Screen, placed);
        }

        [Fact]
        public void ATallPictureFillsTheWidthAndIsPinnedToTheTopUnderStretch()
        {
            var placed = GlassPicture.Place(new Size(240, 360), Screen, Stretch.UniformToFill, HorizontalAlignment.Stretch, VerticalAlignment.Stretch);

            Assert.Equal(new Rect(0, 0, 1920, 2880), placed);
        }

        [Fact]
        public void ACenteredTallPictureOverflowsEvenlyAboveAndBelow()
        {
            var placed = GlassPicture.Place(new Size(240, 360), Screen, Stretch.UniformToFill, HorizontalAlignment.Center, VerticalAlignment.Center);

            Assert.Equal(new Rect(0, -900, 1920, 2880), placed);
        }

        [Fact]
        public void AnUltraWidePictureFillsTheHeight()
        {
            var placed = GlassPicture.Place(new Size(240, 60), Screen, Stretch.UniformToFill, HorizontalAlignment.Center, VerticalAlignment.Top);

            Assert.Equal(new Rect(-1200, 0, 4320, 1080), placed);
        }

        [Fact]
        public void UniformFitsInsideTheSlot()
        {
            var placed = GlassPicture.Place(new Size(240, 360), new Rect(100, 0, 1920, 1080), Stretch.Uniform, HorizontalAlignment.Stretch, VerticalAlignment.Stretch);

            Assert.Equal(new Rect(100 + (1920 - 720) / 2.0, 0, 720, 1080), placed);
        }

        [Fact]
        public void BlurringPreservesTheColorOfUniformArt()
        {
            var pixels = new byte[] { 210, 220, 230, 255 };
            var picture = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Pbgra32, null, pixels, 4);
            var result = new byte[4];
            GlassPicture.Blur(picture).CopyPixels(result, 4, 0);
            Assert.Equal(pixels, result);
        }

        [Fact]
        public void TheCacheKeepsTheMostRecentlyUsed()
        {
            var cache = new PictureCache<string>(2);
            cache.Add(@"C:\a.jpg", "a");
            cache.Add(@"C:\b.jpg", "b");

            Assert.Equal("a", cache.Get(@"c:\A.JPG"));
            cache.Add(@"C:\c.jpg", "c");

            Assert.Equal(2, cache.Count);
            Assert.Equal("a", cache.Get(@"C:\a.jpg"));
            Assert.Null(cache.Get(@"C:\b.jpg"));
            Assert.Equal("c", cache.Get(@"C:\c.jpg"));
        }

        [Fact]
        public void AddingAPathAgainReplacesItsPicture()
        {
            var cache = new PictureCache<string>(2);
            cache.Add(@"C:\a.jpg", "old");
            cache.Add(@"C:\a.jpg", "new");

            Assert.Equal(1, cache.Count);
            Assert.Equal("new", cache.Get(@"C:\a.jpg"));
        }

        [Fact]
        public void ClearingForgetsEverything()
        {
            var cache = new PictureCache<string>(4);
            cache.Add(@"C:\a.jpg", "a");
            cache.Clear();

            Assert.Equal(0, cache.Count);
            Assert.Null(cache.Get(@"C:\a.jpg"));
        }
    }
}
