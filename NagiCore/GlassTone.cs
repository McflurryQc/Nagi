using System;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    // Only the parts of a blur too bright (too dark, on a light palette) for text through glass are leaned toward the
    // palette's background, each by just enough that ink and muted ink keep 4.5:1 through every tint. The amount depends
    // on a pixel's brightest channel: brightness is monotonic in every channel, so the grey of that channel is the
    // worst pixel that shares it. Darker parts of the picture, and the plain background, are left as they are.
    public sealed class GlassTone : IEquatable<GlassTone>
    {
        public static readonly GlassTone None = new GlassTone(Colors.Black, false, new byte[256]);

        private readonly byte[] lift;
        private BitmapSource table;

        public GlassTone(Color background, bool lightPalette, byte[] lift)
        {
            Background = background;
            LightPalette = lightPalette;
            this.lift = lift;
        }

        public Color Background { get; }

        public bool LightPalette { get; }

        public byte Lift(int key) => lift[key];

        public static GlassTone For(Palette palette, params Color[] tints)
        {
            var ink = palette.Colors["Ink"];
            var muted = palette.Colors["MutedInk"];
            var background = palette.Colors["Background"];
            var light = Contrast.Luminance(ink) < Contrast.Luminance(background);

            bool Readable(Color ground) => tints.All(tint =>
            {
                var through = Contrast.Over(tint, ground);
                return Contrast.Ratio(ink, through) >= Contrast.Text && Contrast.Ratio(muted, through) >= Contrast.Text;
            });

            var lift = new byte[256];
            for (var key = 0; key < 256; key++)
            {
                var grey = Color.FromRgb((byte)key, (byte)key, (byte)key);
                // Leaning toward the background only adds contrast with the ink, so the least readable amount is a
                // binary search; the Themes screen builds a tone on every palette it previews.
                int low = 0, high = 255;
                while (low < high)
                {
                    var amount = (low + high) / 2;
                    if (Readable(Contrast.Over(Color.FromArgb((byte)amount, background.R, background.G, background.B), grey))) high = amount;
                    else low = amount + 1;
                }
                lift[key] = (byte)low;
            }

            // A sampled key can land a step off its true value, so each step also covers its worse neighbour.
            var spread = (byte[])lift.Clone();
            for (var key = 0; key < 256; key++)
            {
                var neighbour = light ? key - 1 : key + 1;
                if (neighbour >= 0 && neighbour < 256) spread[key] = Math.Max(lift[key], lift[neighbour]);
            }
            return new GlassTone(background, light, spread);
        }

        // Pixels are premultiplied BGRA.
        public void Apply(byte[] pixels)
        {
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var alpha = pixels[i + 3];
                if (alpha == 0) continue;
                var b = pixels[i];
                var g = pixels[i + 1];
                var r = pixels[i + 2];
                var channel = LightPalette ? Math.Min(r, Math.Min(g, b)) : Math.Max(r, Math.Max(g, b));
                var amount = lift[Math.Min(255, (channel * 255 + alpha / 2) / alpha)];
                if (amount == 0) continue;
                pixels[i] = Lean(b, Background.B, alpha, amount);
                pixels[i + 1] = Lean(g, Background.G, alpha, amount);
                pixels[i + 2] = Lean(r, Background.R, alpha, amount);
            }
        }

        private static byte Lean(byte value, byte toward, byte alpha, byte amount) =>
            (byte)((value * (255 - amount) * 255 + toward * alpha * amount + 255 * 255 / 2) / (255 * 255));

        public BitmapSource Toned(BitmapSource picture)
        {
            if (picture == null || lift.All(a => a == 0)) return picture;
            var converted = new FormatConvertedBitmap(picture, PixelFormats.Pbgra32, null, 0);
            var width = converted.PixelWidth;
            var pixels = new byte[width * converted.PixelHeight * 4];
            converted.CopyPixels(pixels, width * 4, 0);
            Apply(pixels);
            var toned = BitmapSource.Create(width, converted.PixelHeight, picture.DpiX, picture.DpiY, PixelFormats.Pbgra32, null, pixels, width * 4);
            toned.Freeze();
            return toned;
        }

        // The lift as a 256 by 1 picture, for the shader that tones live blurs.
        public BitmapSource Table
        {
            get
            {
                if (table != null) return table;
                var pixels = new byte[256 * 4];
                for (var key = 0; key < 256; key++)
                {
                    pixels[key * 4] = pixels[key * 4 + 1] = pixels[key * 4 + 2] = lift[key];
                    pixels[key * 4 + 3] = 255;
                }
                table = BitmapSource.Create(256, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 256 * 4);
                table.Freeze();
                return table;
            }
        }

        public bool Equals(GlassTone other) =>
            other != null && Background == other.Background && LightPalette == other.LightPalette && lift.SequenceEqual(other.lift);

        public override bool Equals(object obj) => Equals(obj as GlassTone);

        public override int GetHashCode() => Background.GetHashCode() ^ lift.Aggregate(LightPalette ? 1 : 0, (h, a) => h * 31 + a);
    }
}
