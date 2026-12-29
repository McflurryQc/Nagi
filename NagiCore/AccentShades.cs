using System;
using System.Windows.Media;

namespace Nagi.Core
{
    // The accents are pastels made for dark palettes. A light palette shows a deeper shade of the same hue, dark enough for
    // text on its surface, and lets the glass lighten just enough for the accent to show as an icon through it.
    internal static class AccentShades
    {
        // Icons, rings and bars need 3:1, text 4.5:1.
        internal const double Icon = 3;

        // The accent shown: the player's choice, unless it is hidden on this palette, else the palette's own.
        internal static Color Shown(Palette palette, string chosen)
        {
            var accent = !SettingsCatalog.HidesAccent(chosen, palette.IsLight) && Palette.TryParseColor(chosen, out var parsed)
                ? parsed : Own(palette);
            return Shown(palette, accent);
        }

        // The palette's own accent, shown.
        internal static Color Shown(Palette palette) => Shown(palette, Own(palette));

        private static Color Own(Palette palette) => palette.Colors.TryGetValue("Accent", out var accent) ? accent : palette.Colors["Ink"];

        internal static Color Shown(Palette palette, Color accent) =>
            palette.IsLight ? Deepen(accent, Contrast.Luminance(Surface(palette)), Contrast.Text) : accent;

        // Light glass is toned until this accent reaches 3:1 through it, so text in the accent on glass needs a shade
        // that reads 4.5:1 on that least ground as well as on the surface.
        internal static Color Ink(Palette palette, Color shown)
        {
            var ground = Math.Min(Contrast.Luminance(Surface(palette)), GlassGround(shown));
            return Deepen(shown, ground, Contrast.Text);
        }

        // The least luminance light glass keeps for the accent to show 3:1 against it.
        internal static double GlassGround(Color accent) =>
            Icon * (Contrast.Luminance(Contrast.Over(accent, Colors.White)) + 0.05) - 0.05;

        // The colour itself when it reaches the ratio on a ground of this luminance, else its first darker shade that does.
        // A shade toward black keeps the channels' proportions, so the hue stays.
        internal static Color Deepen(Color color, double groundLuminance, double ratio)
        {
            for (var strength = 255; strength > 0; strength--)
            {
                var shade = Contrast.Over(Color.FromArgb((byte)strength, color.R, color.G, color.B), Colors.Black);
                if ((groundLuminance + 0.05) / (Contrast.Luminance(shade) + 0.05) >= ratio) return shade;
            }
            return Colors.Black;
        }

        private static Color Surface(Palette palette) => Contrast.Over(palette.Colors["Surface"], palette.Colors["Background"]);
    }
}
