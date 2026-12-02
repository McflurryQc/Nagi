using System;
using System.Windows.Media;

namespace Nagi.Core
{
    // The blurred art behind glass is squeezed into the range of greys over which the palette's ink and muted ink stay
    // readable through the glass tint, so white art under a dark palette (or black art under a light one) cannot wash
    // the text out. Brightness is monotonic in every channel, so the worst pixel is the grey at the range's far end.
    public struct GlassTone : IEquatable<GlassTone>
    {
        public static readonly GlassTone None = new GlassTone(0, 255);

        public GlassTone(byte low, byte high)
        {
            Low = low;
            High = high;
        }

        public byte Low { get; }

        public byte High { get; }

        public static GlassTone For(Palette palette)
        {
            var glass = palette.Colors["Glass"];
            var ink = palette.Colors["Ink"];
            var muted = palette.Colors["MutedInk"];

            bool Readable(int grey)
            {
                var ground = Contrast.Over(glass, Color.FromRgb((byte)grey, (byte)grey, (byte)grey));
                return Contrast.Ratio(ink, ground) >= Contrast.Text && Contrast.Ratio(muted, ground) >= Contrast.Text;
            }

            if (Contrast.Luminance(ink) > Contrast.Luminance(palette.Colors["Background"]))
            {
                var high = 0;
                while (high < 255 && Readable(high + 1)) high++;
                return new GlassTone(0, (byte)high);
            }

            var low = 255;
            while (low > 0 && Readable(low - 1)) low--;
            return new GlassTone((byte)low, 255);
        }

        // Pixels are premultiplied BGRA, so the floor scales with each pixel's alpha.
        public void Apply(byte[] pixels)
        {
            if (Equals(None)) return;
            var span = High - Low;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var alpha = pixels[i + 3];
                for (var c = 0; c < 3; c++)
                {
                    pixels[i + c] = (byte)((Low * alpha + pixels[i + c] * span + 127) / 255);
                }
            }
        }

        public bool Equals(GlassTone other) => Low == other.Low && High == other.High;

        public override bool Equals(object obj) => obj is GlassTone other && Equals(other);

        public override int GetHashCode() => Low << 8 | High;

        public override string ToString() => $"{Low}-{High}";
    }
}
