using System;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    // Tone the blur toward the palette background only as much as ink and muted ink need for 4.5:1 through both tints,
    // and on light palettes the accent 3:1.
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

        public static GlassTone For(Palette palette, params Color[] tints) =>
            ForText(palette, palette.Colors["Ink"], palette.Colors["MutedInk"], AccentShades.Shown(palette), tints);

        // For the ink and accent shown when they differ from the palette's: a darker ink over a light palette needs less
        // lift, and a light palette also lifts until the accent shows 3:1 as an icon.
        public static GlassTone ForText(Palette palette, Color ink, Color muted, Color accent, params Color[] tints)
        {
            var background = palette.Colors["Background"];
            var light = Contrast.Luminance(ink) < Contrast.Luminance(background);

            var backgroundMean = Contrast.WeightedRgb(background.R, background.G, background.B);
            var textLuminance = Math.Max(
                Contrast.Luminance(Contrast.Over(ink, Colors.White)),
                Contrast.Luminance(Contrast.Over(muted, Colors.White)));
            var minimumLightLuminance = Math.Max(Contrast.Text * (textLuminance + 0.05) - 0.05,
                palette.IsLight ? AccentShades.GlassGround(accent) : 0);

            bool Readable(byte key, int amount)
            {
                if (light)
                {
                    // Linearizing the weighted sRGB mean gives a lower luminance bound. This preserves the color of
                    // saturated art better than using its darkest channel. Leave one level for compositing rounding.
                    var groundMean = (backgroundMean * amount + key * (255 - amount)) / 255;
                    return tints.All(tint =>
                    {
                        var tintMean = Contrast.WeightedRgb(tint.R, tint.G, tint.B);
                        var mean = (tintMean * tint.A + groundMean * (255 - tint.A)) / 255;
                        var grey = (byte)Math.Max(0, Math.Floor(mean - 1));
                        return Contrast.Luminance(Color.FromRgb(grey, grey, grey)) >= minimumLightLuminance;
                    });
                }

                // The brightest channel still gives an upper bound for dark palettes.
                var neutral = Color.FromRgb(key, key, key);
                var ground = Contrast.Over(Color.FromArgb((byte)amount, background.R, background.G, background.B), neutral);
                return tints.All(tint =>
                {
                    var through = Contrast.Over(tint, ground);
                    return Contrast.Ratio(ink, through) >= Contrast.Text && Contrast.Ratio(muted, through) >= Contrast.Text;
                });
            }

            var lift = new byte[256];
            for (var key = 0; key < 256; key++)
            {
                // Leaning toward the background only adds contrast with the ink, so the least readable amount is a
                // binary search; the Themes screen builds a tone on every palette it previews.
                int low = 0, high = 255;
                while (low < high)
                {
                    var amount = (low + high) / 2;
                    if (Readable((byte)key, amount)) high = amount;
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
                var key = LightPalette ? (int)(Contrast.WeightedRgb(r, g, b) * 255 / alpha + 0.5)
                    : (Math.Max(r, Math.Max(g, b)) * 255 + alpha / 2) / alpha;
                var amount = lift[Math.Min(255, key)];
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
