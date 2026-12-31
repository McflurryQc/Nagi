using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Nagi.Core
{
    // Shades that fade a palette colour over art or wallpaper. An opacity mask over a plain colour draws an extra layer
    // every frame, which a weak GPU can't keep up with, so the theme describes each fade as Nagi*FadeShape (black stops
    // whose alpha is the fade) and Nagi Core publishes Nagi*Fade: the same gradient in the palette's colour. The result
    // looks the same as the mask did: a colour's own alpha is multiplied by each stop's.
    public static class PaletteFades
    {
        public const string ShapeSuffix = "Shape";

        internal sealed class Fade
        {
            public Fade(string key, string role)
            {
                Key = key;
                Role = role;
            }

            public string Key { get; }

            public string Role { get; }
        }

        internal static readonly Fade[] All =
        {
            new Fade("NagiWallpaperVeilFade", "Background"),
            new Fade("NagiWallpaperHintFade", "Background"),
            new Fade("NagiRunningCardFade", "Surface"),
            new Fade("NagiFooterFade", "Background"),
            new Fade("NagiIdleArtworkFade", "Background"),
            new Fade("NagiIdleWallpaperFade", "Background"),
            new Fade("NagiRunningVignetteFade", "Background"),
            new Fade("NagiRunningBottomFade", "Background"),
            new Fade("NagiRunningStatusFade", "Background"),
            new Fade("NagiAboutVeilFade", "GameArtVeil"),
            new Fade("NagiLeftGameArtFade", "GameArtVeil"),
            new Fade("NagiHomeGridFade", "Background"),
            new Fade("NagiSpotlightFade", "Background"),
            new Fade("NagiArtFade", "Background"),
            new Fade("NagiFullScreenArtFade", "Background")
        };

        internal static IEnumerable<string> Keys => All.Select(f => f.Key);

        // Adds each fade whose shape the theme defines, in the colour the palette layer sets for its role.
        internal static void Add(ResourceDictionary into, ResourceDictionary theme)
        {
            foreach (var fade in All)
            {
                if (!(theme[fade.Key + ShapeSuffix] is GradientBrush shape)) continue;
                if (!(into[Palette.ResourceKey(fade.Role)] is Color color)) continue;
                into[fade.Key] = Tint(shape, color);
            }
        }

        internal static GradientBrush Tint(GradientBrush shape, Color color)
        {
            var brush = shape.Clone();
            foreach (var stop in brush.GradientStops)
                stop.Color = Color.FromArgb((byte)System.Math.Round(color.A * stop.Color.A / 255d), color.R, color.G, color.B);
            brush.Freeze();
            return brush;
        }
    }
}
