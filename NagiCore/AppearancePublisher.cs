using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Nagi.Core
{
    public class AppearancePublisher
    {
        private readonly ResourceDictionary resources;
        private readonly IReadOnlyList<Palette> palettes;
        private readonly string themeFolder;
        private readonly Dictionary<Tuple<Palette, Color?, Color?, Color>, GlassTone> tones = new Dictionary<Tuple<Palette, Color?, Color?, Color>, GlassTone>();
        private readonly Dictionary<FontChoice, FontFamily> fonts = new Dictionary<FontChoice, FontFamily>();
        private readonly Dictionary<FontChoice, FontFamily> displayFonts = new Dictionary<FontChoice, FontFamily>();
        private ResourceDictionary colors;
        private ResourceDictionary layout;

        public AppearancePublisher(ResourceDictionary resources, IReadOnlyList<Palette> palettes, string themeFolder = null)
        {
            this.resources = resources;
            this.palettes = palettes;
            this.themeFolder = themeFolder;
            resources["NagiGameArtBlurStyle"] = GameArtLayer.CreateStyle();
        }

        private WallpaperBackdrop wallpaper;
        private Palette applied;
        private Color? appliedAccent;

        internal WallpaperBackdrop Wallpaper
        {
            get => wallpaper;
            set
            {
                if (wallpaper != null) wallpaper.InksChanged -= OnInksChanged;
                wallpaper = value;
                if (wallpaper != null) wallpaper.InksChanged += OnInksChanged;
            }
        }

        // The glass tone changes with the ink the wallpaper needs, after the picture has loaded.
        internal event Action ToneChanged;

        internal GlassTone Tone => ToneFor(applied, wallpaper?.Ink, wallpaper?.MutedInk, appliedAccent);

        private void OnInksChanged() => ToneChanged?.Invoke();

        internal GlassTone ToneFor(Palette palette, Color? ink = null, Color? mutedInk = null, Color? accent = null)
        {
            if (palette == null) return GlassTone.None;
            var shownAccent = accent ?? AccentShades.Shown(palette);
            var key = Tuple.Create(palette, ink, mutedInk, shownAccent);
            if (!tones.TryGetValue(key, out var tone))
            {
                tone = GlassTone.ForText(palette, ink ?? palette.Colors["Ink"], mutedInk ?? palette.Colors["MutedInk"], shownAccent,
                    LightGlass(palette), CardGlass(palette));
                tones.Add(key, tone);
            }
            return tone;
        }

        public Palette Apply(NagiSettings settings)
        {
            var palette = palettes.FirstOrDefault(p => p.Id == settings.Palette)
                ?? palettes.FirstOrDefault(p => p.Id == Palette.DefaultId);
            var next = PaletteResources(settings, palette);
            appliedAccent = palette == null ? (Color?)null : (Color)next[Palette.ResourceKey("Accent")];
            Publish(ref colors, next);
            PublishLayout(settings);
            applied = palette;
            _ = Wallpaper?.Apply(settings, palette);
            return palette;
        }

        internal ResourceDictionary PaletteResources(NagiSettings settings, Palette palette)
        {
            var next = new ResourceDictionary();
            if (colors != null && palette == null)
                foreach (var key in colors.Keys) next[key] = colors[key];
            if (palette != null)
            {
                foreach (var color in palette.Colors) SetColor(next, color.Key, color.Value);
                SetColor(next, "QuickSurface", palette.Colors["Ink"], 0.06);
                SetColor(next, "QuickEdge", palette.Colors["Ink"], 0.08);
                next["NagiLightGlassColor"] = LightGlass(palette);
                next["NagiCardGlassColor"] = CardGlass(palette);
                next["NagiGameLogoShadowColor"] = palette.IsLight ? Colors.Black : palette.Colors["Background"];
                next["NagiGameLogoShadowRadius"] = palette.IsLight ? 12d : 32d;
                next["NagiGameLogoShadowOpacity"] = palette.IsLight ? 1d : 0.7d;
                next["NagiRunningStatusFadeOpacity"] = palette.IsLight ? 0.9d : 0.55d;
                // The theme's pale silver vanishes on light cards once the wallpaper shows through them.
                if (palette.IsLight) next["NagiGradeSilverBrush"] = LightSilver;
                else next.Remove("NagiGradeSilverBrush");
                var artVeil = GameArtVeil(palette);
                SetColor(next, "GameArtVeil", artVeil);
                SetColor(next, "GameArtInk", GameArtForeground(palette, artVeil, settings.FullScreenGameArt, muted: false));
                SetColor(next, "GameArtMutedInk", GameArtForeground(palette, artVeil, settings.FullScreenGameArt, muted: true));
                PaletteFades.Add(next, resources);
            }

            if (palette != null) SetColor(next, "Accent", AccentShades.Shown(palette, settings.Accent));
            else if (!SettingsCatalog.HidesAccent(settings.Accent, false) && Palette.TryParseColor(settings.Accent, out var accent))
                SetColor(next, "Accent", accent);
            if (next.Contains(Palette.ResourceKey("Accent")) && next[Palette.ResourceKey("Accent")] is Color shownAccent)
            {
                SetColor(next, "OnAccent", OnAccent(shownAccent));
                SetColor(next, "AccentInk", palette == null ? shownAccent
                    : palette.IsLight ? AccentShades.Ink(palette, shownAccent)
                    : AccentInk(shownAccent, palette.Colors["Surface"], palette.Colors["Ink"]));
            }
            if (palette != null)
            {
                var ink = palette.Colors["Ink"];
                var text = $"#{ink.R:X2}{ink.G:X2}{ink.B:X2}";
                next["NagiReleaseNotesCss"] =
                    $"body, p, div, li, blockquote, pre, table, h1, h2, h3, h4, h5, h6 {{ color: {text}; font-family: '{FontChoices.Name(settings.Font)}', 'Segoe UI'; }} "
                    + $"p {{ font-size: 16px; }} li {{ font-size: 16px; }} a {{ color: {text}; text-decoration: underline; }}";
            }
            return next;
        }

        // Keep font, corner and artwork references out of WPF's invalidation pass when browsing colors.
        private void PublishLayout(NagiSettings settings)
        {
            var next = new ResourceDictionary();
            if (themeFolder != null)
            {
                next["NagiFont"] = Cached(fonts, settings.Font, FontChoices.Create);
                next["NagiDisplayFont"] = Cached(displayFonts, settings.Font, FontChoices.CreateDisplay);
            }
            next["NagiQuickMenuWidth"] = FontChoices.QuickMenuWidth(settings.Font);
            next["NagiCornerRadius"] = new CornerRadius(settings.Corners);
            next["NagiThemeFocusRingRadius"] = new CornerRadius(settings.Corners + 6);
            next["NagiFocusGapRadius"] = new CornerRadius(settings.Corners + 2);
            next["NagiFocusGapSize"] = settings.Corners + 2d;
            next["NagiCornerRadiusInner"] = new CornerRadius(Math.Max(0, settings.Corners - 8));
            next["NagiCornerSize"] = (double)settings.Corners;
            next["NagiGameArtBlur"] = settings.GameArtBlur;
            next["NagiFullScreenGameArt"] = settings.FullScreenGameArt;
            // Hidden leaves Home's frame empty, so a trailer preview fills the screen instead of the wallpaper.
            next["NagiHomeFullScreenGameArt"] = settings.FullScreenGameArt || settings.HideGameArt;
            next["NagiHideLibraryGameHeader"] = settings.HideLibraryGameHeader;
            next["NagiLibraryGameArtVisibility"] = settings.HideGameArt ? Visibility.Collapsed : Visibility.Visible;
            next["NagiLibraryListTopSpace"] = settings.HideLibraryGameHeader ? 16d : 232d;
            Publish(ref layout, next);
        }

        // One instance per font, so republishing the same Look leaves the font resources untouched and text is not laid out again.
        private FontFamily Cached(Dictionary<FontChoice, FontFamily> cache, FontChoice font, Func<string, FontChoice, FontFamily> create)
        {
            if (!cache.TryGetValue(font, out var family))
            {
                family = create(themeFolder, font);
                cache.Add(font, family);
            }
            return family;
        }

        // Every value written into the application's resources makes WPF walk every window's tree again, and a palette is
        // some thirty values: they go in as one merged dictionary, one walk. It stays after the theme's own dictionaries,
        // whose defaults it overrides.
        private void Publish(ref ResourceDictionary layer, ResourceDictionary next)
        {
            if (layer != null && Same(layer, next)) return;
            var merged = resources.MergedDictionaries;
            var at = layer == null ? -1 : merged.IndexOf(layer);
            if (at >= 0) merged[at] = next;
            else merged.Add(next);
            layer = next;
        }

        private static bool Same(ResourceDictionary a, ResourceDictionary b) =>
            a.Count == b.Count && b.Keys.Cast<object>().All(key => a.Contains(key) && Equals(ValueOf(a[key]), ValueOf(b[key])));

        private static object ValueOf(object value)
        {
            if (value is SolidColorBrush brush) return brush.Color;
            if (value is GradientBrush gradient)
                return gradient.GetType().Name + string.Join(";", gradient.GradientStops.Select(s => s.Color + "@" + s.Offset));
            return value;
        }

        // The tone keeps text readable wherever the art is too bright, so the tints only carry the palette's color: cards
        // take the palette's glass, and chrome floating over the scene a clearer version of it.
        internal static Color LightGlass(Palette palette)
        {
            var glass = palette.Colors["Glass"];
            var opacityLimit = palette.IsLight ? 0.34 : 0.42;
            var alpha = Math.Round(Math.Min(glass.A * 0.75, 255 * opacityLimit));
            return Color.FromArgb((byte)alpha, glass.R, glass.G, glass.B);
        }

        // Light palettes' glass is a strong white that hides the picture; cards take the dark palettes' strength and the
        // tone lightens what shows through only where the text needs it.
        internal static Color CardGlass(Palette palette)
        {
            var glass = palette.Colors["Glass"];
            if (palette.IsLight) glass.A = Math.Min(glass.A, DarkGlassAlpha);
            return glass;
        }

        internal const byte DarkGlassAlpha = 0x85;

        internal static readonly SolidColorBrush LightSilver = Frozen(Color.FromRgb(0x5C, 0x61, 0x67));

        private static SolidColorBrush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        internal static Color GameArtVeil(Palette palette)
        {
            var tint = palette.Colors["Scrim"];
            if (palette.IsLight)
            {
                tint.A = 146;
                return tint;
            }

            var ink = palette.Colors["Ink"];
            var mutedInk = palette.Colors["MutedInk"];

            for (var alpha = 196; alpha < byte.MaxValue; alpha++)
            {
                tint.A = (byte)alpha;
                var overWhite = Contrast.Over(tint, Colors.White);
                var overBlack = Contrast.Over(tint, Colors.Black);
                if (Contrast.Ratio(ink, overWhite) >= Contrast.Text && Contrast.Ratio(mutedInk, overWhite) >= Contrast.Text
                    && Contrast.Ratio(ink, overBlack) >= Contrast.Text && Contrast.Ratio(mutedInk, overBlack) >= Contrast.Text)
                {
                    return tint;
                }
            }

            tint.A = byte.MaxValue;
            return tint;
        }

        internal static Color GameArtForeground(Palette palette, Color veil, bool fullScreen, bool muted)
        {
            var ink = palette.Colors[muted ? "MutedInk" : "Ink"];
            if (!fullScreen || !palette.IsLight) return ink;

            var darkestGround = Contrast.Over(veil, Colors.Black);
            ink = Contrast.Over(ink, palette.Colors["Background"]);
            var minimumRatio = muted ? Contrast.Text : 5.5;

            // Find the darkest-art-safe shade while keeping the palette's hue.
            for (var strength = 255; strength > 0; strength--)
            {
                ink.A = (byte)strength;
                var shade = Contrast.Over(ink, Colors.Black);
                if (Contrast.Luminance(shade) < Contrast.Luminance(darkestGround)
                    && Contrast.Ratio(shade, darkestGround) >= minimumRatio)
                {
                    return shade;
                }
            }

            return Colors.Black;
        }

        internal static readonly Color DarkOnAccent = Color.FromRgb(0x0B, 0x0D, 0x12);
        internal static readonly Color LightOnAccent = Color.FromRgb(0xF7, 0xF8, 0xFA);

        // Text on the solid accent: black on a light accent, white on a dark one, whichever contrasts more.
        internal static Color OnAccent(Color accent)
        {
            var ground = Color.FromRgb(accent.R, accent.G, accent.B);
            return Contrast.Ratio(DarkOnAccent, ground) >= Contrast.Ratio(LightOnAccent, ground) ? DarkOnAccent : LightOnAccent;
        }

        // The accent as text and outline on a chip: the accent itself where it reads on the palette's surface, else blended
        // toward the palette's ink just far enough to, so a pale accent on a light palette stays readable and keeps its hue.
        internal static Color AccentInk(Color accent, Color surface, Color ink)
        {
            var ground = Color.FromRgb(surface.R, surface.G, surface.B);
            const int steps = 20;
            for (var step = 0; step <= steps; step++)
            {
                var amount = (double)step / steps;
                byte Mix(byte from, byte to) => (byte)Math.Round(from + (to - from) * amount);
                var color = Color.FromRgb(Mix(accent.R, ink.R), Mix(accent.G, ink.G), Mix(accent.B, ink.B));
                if (Contrast.Ratio(color, ground) >= Contrast.Text) return color;
            }
            return Color.FromRgb(ink.R, ink.G, ink.B);
        }

        private static void SetColor(ResourceDictionary into, string role, Color color, double opacity = 1)
        {
            var brush = new SolidColorBrush(color) { Opacity = opacity };
            brush.Freeze();
            into[Palette.ResourceKey(role)] = color;
            into["Nagi" + role + "Brush"] = brush;
        }
    }
}
