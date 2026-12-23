using System;

namespace Nagi.Core
{
    // Three box passes approximate a Gaussian blur at a fraction of the cost, on 32-bit pixels (4 channels).
    public static class BoxBlur
    {
        internal const int DefaultPasses = 3;

        public static void Apply(byte[] pixels, int width, int height, int radius, int passes = DefaultPasses)
        {
            if (pixels == null) throw new ArgumentNullException(nameof(pixels));
            if (pixels.Length < width * height * 4) throw new ArgumentException("The buffer is smaller than width x height pixels.", nameof(pixels));
            if (radius < 1 || width < 1 || height < 1) return;

            var scratch = new byte[width * height * 4];
            for (var pass = 0; pass < passes; pass++)
            {
                Blur(pixels, scratch, width, height, radius, 4, width * 4);
                Blur(scratch, pixels, height, width, radius, width * 4, 4);
            }
        }

        // Blurs each line along its length and writes it to the same place in target; step is the distance between
        // neighbours on a line, lineStep the distance between lines. Edges repeat their last pixel.
        private static void Blur(byte[] source, byte[] target, int length, int lines, int radius, int step, int lineStep)
        {
            var window = radius * 2 + 1;
            for (var line = 0; line < lines; line++)
            {
                var start = line * lineStep;
                for (var channel = 0; channel < 4; channel++)
                {
                    var first = start + channel;
                    var last = first + (length - 1) * step;
                    var sum = source[first] * (radius + 1);
                    for (var i = 1; i <= radius; i++) sum += source[first + Math.Min(i, length - 1) * step];

                    for (var i = 0; i < length; i++)
                    {
                        target[first + i * step] = (byte)((sum + window / 2) / window);
                        var incoming = i + radius + 1 < length ? first + (i + radius + 1) * step : last;
                        var outgoing = i - radius >= 0 ? first + (i - radius) * step : first;
                        sum += source[incoming] - source[outgoing];
                    }
                }
            }
        }
    }
}
