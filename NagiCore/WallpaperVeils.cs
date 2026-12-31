using System;
using System.Windows.Media;

namespace Nagi.Core
{
    // How a wallpaper is veiled for the palette in use. Dark palettes keep one veil, also drawn as the left fade. Light
    // palettes keep the whole-picture veil light and put the strength where text sits, the left fade and a fade behind
    // the hints, each sized to what that part of the picture needs, and darken their ink just enough to read there.
    // With the veil off the whole-picture veil is gone, but light palettes keep those two fades so the text still reads.
    internal sealed class WallpaperVeils
    {
        internal static readonly WallpaperVeils None = new WallpaperVeils(0, 0, 0, null, null);

        // The page text ends about 30% across, where the left fade (gone at 75%) keeps 60% of its strength.
        internal const double LeftFadeAtText = .6;

        // Black over the protected parts aims a little above 4.5:1, so a shade of the palette's ink can still reach it.
        internal const double BlackTarget = 4.8;

        private WallpaperVeils(double flat, double left, double hints, Color? ink, Color? mutedInk)
        {
            Flat = flat;
            Left = left;
            Hints = hints;
            Ink = ink;
            MutedInk = mutedInk;
        }

        public double Flat { get; }
        public double Left { get; }
        public double Hints { get; }

        // Null where the palette's own colour already reads.
        public Color? Ink { get; }
        public Color? MutedInk { get; }

        internal static WallpaperVeils For(Palette palette, WallpaperShade shade, WallpaperVeil level)
        {
            var light = palette?.IsLight == true;
            var flat = WallpaperPictures.Veil(shade.Average, light, level);
            if (!light) return new WallpaperVeils(flat, flat, 0, null, null);

            var background = palette.Colors["Background"];
            var hints = OnTop(Needed(background, shade.Hints), flat);
            var left = Math.Max(flat, Math.Min(1, OnTop(Needed(background, shade.Left), flat) / LeftFadeAtText));
            var leftGround = Ground(background, shade.Left, Combined(flat, left * LeftFadeAtText));
            var hintGround = Ground(background, shade.Hints, Combined(flat, hints));
            var ground = Contrast.Luminance(leftGround) < Contrast.Luminance(hintGround) ? leftGround : hintGround;
            return new WallpaperVeils(flat, left, hints,
                Readable(palette.Colors["Ink"], background, ground), Readable(palette.Colors["MutedInk"], background, ground));
        }

        // The least veil of the background over a grey of this brightness that lets black reach the target.
        internal static double Needed(Color background, double brightness)
        {
            for (var alpha = 0; alpha < 255; alpha++)
                if (Contrast.Ratio(Colors.Black, Ground(background, brightness, alpha / 255.0)) >= BlackTarget) return alpha / 255.0;
            return 1;
        }

        internal static double Combined(double below, double above) => 1 - (1 - below) * (1 - above);

        internal static Color Ground(Color background, double brightness, double veil)
        {
            var grey = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, brightness)));
            var tint = Color.FromArgb((byte)Math.Round(255 * Math.Max(0, Math.Min(1, veil))), background.R, background.G, background.B);
            return Contrast.Over(tint, Color.FromRgb(grey, grey, grey));
        }

        // What a layer must add over the flat veil to reach the total.
        private static double OnTop(double total, double flat) => total <= flat ? 0 : 1 - (1 - total) / (1 - flat);

        // The palette's ink when it reads on the ground, otherwise its first darker shade, in the same hue, that does.
        internal static Color? Readable(Color ink, Color background, Color ground)
        {
            var solid = Contrast.Over(ink, background);
            if (Contrast.Ratio(solid, ground) >= Contrast.Text) return null;
            for (var strength = 254; strength > 0; strength--)
            {
                solid.A = (byte)strength;
                var shade = Contrast.Over(solid, Colors.Black);
                if (Contrast.Ratio(shade, ground) >= Contrast.Text) return shade;
            }
            return Colors.Black;
        }
    }
}
