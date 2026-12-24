using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

namespace Nagi.Core.Tests
{
    public class BackdropBlurTests
    {
        private static BitmapSource Edge(int width = 800)
        {
            var pixels = Enumerable.Range(0, width * 8).Select(i => (byte)(i % width < width / 2 ? 0 : 255)).ToArray();
            var image = BitmapSource.Create(width, 8, 96, 96, PixelFormats.Gray8, null, pixels, width);
            image.Freeze();
            return image;
        }

        [Fact]
        public async Task StrengthSoftensAnEdgeAndLeavesTheOriginalAlone()
        {
            var source = Edge();
            Assert.Same(source, await BackdropBlur.Prepare(source, 0));
            var faint = Assert.IsAssignableFrom<BitmapSource>(await BackdropBlur.Prepare(source, 20));
            var strong = Assert.IsAssignableFrom<BitmapSource>(await BackdropBlur.Prepare(source, 100));
            Assert.True(strong.IsFrozen);
            Assert.Same(strong, await BackdropBlur.Prepare(source, 100));
            Assert.NotSame(strong, await BackdropBlur.Prepare(Edge(), 100));
            byte Sample(BitmapSource image)
            {
                var bytes = new byte[800 * 8 * 4];
                image.CopyPixels(bytes, 800 * 4, 0);
                return bytes[390 * 4];
            }
            Assert.Equal(0, Sample(faint));
            Assert.True(Sample(strong) > 0);
            var original = new byte[800 * 8];
            source.CopyPixels(original, 800, 0);
            Assert.Equal(0, original[399]);
            Assert.Equal(255, original[400]);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(5, .25)]
        [InlineData(10, .50)]
        [InlineData(15, .75)]
        [InlineData(20, 1)]
        [InlineData(25, 1.5)]
        [InlineData(50, 5)]
        [InlineData(75, 11)]
        [InlineData(100, 20)]
        public void SliderUsesProgressiveRadius(int strength, double radius)
        {
            Assert.Equal(radius, BackdropBlur.Radius(strength), 8);
        }

        [Theory]
        [InlineData(400)]
        [InlineData(1600)]
        public void LightStepsKeepNativeDetailAndIncreaseSoftness(int width)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var source = Edge(width);
                int EdgePixel(ImageSource image)
                {
                    var visual = new DrawingVisual();
                    using (var context = visual.RenderOpen())
                        context.DrawImage(image, new Rect(0, 0, width, 8));
                    var target = new RenderTargetBitmap(width, 8, 96, 96, PixelFormats.Pbgra32);
                    target.Render(visual);
                    var pixel = new byte[4];
                    target.CopyPixels(new Int32Rect(width / 2 - 1, 4, 1, 1), pixel, 4, 0);
                    return pixel[0];
                }

                var previous = EdgePixel(source);
                for (var strength = 5; strength <= 25; strength += 5)
                {
                    var image = await BackdropBlur.Prepare(source, strength);
                    Assert.True(image.IsFrozen);
                    if (strength < 20) Assert.Equal(source.Width, image.Width);
                    var next = EdgePixel(image);
                    Assert.True(next > previous, $"At {strength}% the edge changed from {previous} to {next}");
                    previous = next;
                }
                var size = System.Math.Min(width, 800);
                var maximum = await BackdropBlur.Prepare(source, 100);
                Assert.Equal(EdgePixel(GlassPicture.Blur(source, size, size / 40)), EdgePixel(maximum));
            });
        }

        [Fact]
        public async Task MissingOrSupersededPicturesProduceNoCopy()
        {
            Assert.Null(await BackdropBlur.Prepare(ArtLoader.Decode(null, 800), 50));
            Assert.Null(await BackdropBlur.Prepare(Edge(), 50, new CancellationToken(true)));
        }
    }
}
