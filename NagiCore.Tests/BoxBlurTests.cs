using System.Linq;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class BoxBlurTests
    {
        private static byte[] Image(int width, int height, byte value)
        {
            return Enumerable.Repeat(value, width * height * 4).ToArray();
        }

        [Fact]
        public void AFlatImageStaysFlat()
        {
            var pixels = Image(9, 7, 120);

            BoxBlur.Apply(pixels, 9, 7, 3);

            Assert.All(pixels, p => Assert.Equal(120, p));
        }

        [Fact]
        public void ABrightDotSpreadsEvenlyAndKeepsItsLight()
        {
            const int size = 21;
            var pixels = Image(size, size, 0);
            var centre = (10 * size + 10) * 4;
            for (var c = 0; c < 4; c++) pixels[centre + c] = 255;

            BoxBlur.Apply(pixels, size, size, 2);

            int At(int x, int y) => pixels[(y * size + x) * 4];
            Assert.True(At(10, 10) < 255);
            Assert.True(At(10, 10) > At(12, 10));
            Assert.Equal(At(8, 10), At(12, 10));
            Assert.Equal(At(10, 8), At(10, 12));
            Assert.Equal(At(12, 10), At(10, 12));
            var total = Enumerable.Range(0, size * size).Sum(i => pixels[i * 4]);
            Assert.InRange(total, 235, 275);
        }

        [Fact]
        public void EdgesBlendOnlyWithTheirOwnSide()
        {
            const int width = 40, height = 3;
            var pixels = Image(width, height, 0);
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width / 2; x++)
                    for (var c = 0; c < 4; c++) pixels[(y * width + x) * 4 + c] = 200;

            BoxBlur.Apply(pixels, width, height, 2);

            Assert.Equal(200, pixels[0]);
            Assert.Equal(0, pixels[(width - 1) * 4]);
            Assert.InRange(pixels[19 * 4], 101, 199);
            Assert.InRange(pixels[20 * 4], 1, 99);
        }

        [Fact]
        public void ChannelsAreBlurredSeparately()
        {
            var pixels = new byte[5 * 1 * 4];
            for (var x = 0; x < 5; x++) { pixels[x * 4] = 255; pixels[x * 4 + 3] = 255; }

            BoxBlur.Apply(pixels, 5, 1, 1);

            for (var x = 0; x < 5; x++)
            {
                Assert.Equal(255, pixels[x * 4]);
                Assert.Equal(0, pixels[x * 4 + 1]);
                Assert.Equal(0, pixels[x * 4 + 2]);
                Assert.Equal(255, pixels[x * 4 + 3]);
            }
        }
    }
}
