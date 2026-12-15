using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class LogoShapeTests
    {
        [Theory]
        [InlineData(12, true)]
        [InlineData(220, false)]
        public void StoreLogoShadowUsesVisiblePixels(int shade, bool needsLightShadow)
        {
            var pixels = new byte[] { (byte)shade, (byte)shade, (byte)shade, 255, 0, 0, 0, 0 };
            var logo = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 8);

            Assert.Equal(needsLightShadow, LogoShape.NeedsLightShadow(logo));
        }

        private static BitmapSource Picture(Func<int, int, byte> alpha)
        {
            var pixels = new byte[8 * 6 * 4];
            for (var y = 0; y < 6; y++)
                for (var x = 0; x < 8; x++)
                    pixels[(y * 8 + x) * 4 + 3] = alpha(x, y);
            var picture = BitmapSource.Create(8, 6, 96, 96, PixelFormats.Bgra32, null, pixels, 32);
            picture.Freeze();
            return picture;
        }

        [Fact]
        public void TrimKeepsOnlyTheArtwork()
        {
            var picture = Picture((x, y) => (byte)(x >= 2 && x <= 6 && y >= 1 && y <= 3 ? 255 : 8));
            var trimmed = Assert.IsType<CroppedBitmap>(LogoShape.Trim(picture));
            Assert.Equal(new Int32Rect(2, 1, 5, 3), trimmed.SourceRect);
            Assert.True(trimmed.IsFrozen);
        }

        [Fact]
        public void OpaqueArtworkKeepsItsOriginalBitmap()
        {
            var picture = Picture((x, y) => 255);
            Assert.Same(picture, LogoShape.Trim(picture));
        }

        [Fact]
        public void CachedLogoFollowsTheFileTimestamp()
        {
            var path = Path.GetTempFileName();
            try
            {
                WriteLogo(path, Picture((x, y) => 255));
                var first = ArtLoader.DecodeLogo(path);
                Assert.NotNull(first);
                Assert.Same(first, ArtLoader.DecodeLogo(path));

                var changed = File.GetLastWriteTimeUtc(path).AddMinutes(1);
                WriteLogo(path, Picture((x, y) => (byte)(x < 3 ? 255 : 0)));
                File.SetLastWriteTimeUtc(path, changed);
                var replacement = ArtLoader.DecodeLogo(path);
                Assert.True(replacement.PixelWidth < first.PixelWidth);
                Assert.True(replacement.IsFrozen);
            }
            finally { File.Delete(path); }
        }

        private static void WriteLogo(string path, BitmapSource bitmap)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }

        [Theory]
        [InlineData(4, 322.49, 80.62)]
        [InlineData(2, 224, 112)]
        [InlineData(1, 112, 112)]
        [InlineData(10, 420, 42)]
        public void BandLogosFitTheSmallerSlot(double ratio, double width, double height)
        {
            var size = LogoShape.Fit(ratio * 100, 100, LogoBox.Band);
            Assert.Equal(width, size.Width, 2);
            Assert.Equal(height, size.Height, 2);
        }

        [Theory]
        [InlineData(4.5, 57000)]
        [InlineData(2.2, 57000)]
        [InlineData(1.3, 52000)]
        [InlineData(12, 560 * 560 / 12.0)]
        [InlineData(0.5, 20000)]
        public void FitPreservesShapeAndAreaWithinTheSlot(double ratio, double area)
        {
            var size = LogoShape.Fit(ratio * 100, 100, LogoBox.Home);
            Assert.Equal(ratio, size.Width / size.Height, 6);
            Assert.Equal(area, size.Width * size.Height, 6);
            Assert.InRange(size.Width, 0, 560);
            Assert.InRange(size.Height, 0, 200);
            if (ratio <= 1.3) Assert.Equal(200, size.Height, 6);
        }
    }
}
