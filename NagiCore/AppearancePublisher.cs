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
        private ResourceDictionary layer;

        public AppearancePublisher(ResourceDictionary resources, IReadOnlyList<Palette> palettes)
        {
            this.resources = resources;
            this.palettes = palettes;
        }

        internal WallpaperBackdrop Wallpaper { get; set; }

        public Palette Apply(NagiSettings settings)
        {
            var palette = palettes.FirstOrDefault(p => p.Id == settings.Palette)
                ?? palettes.FirstOrDefault(p => p.Id == Palette.DefaultId);
            var next = new ResourceDictionary();
            if (layer != null)
                foreach (var key in layer.Keys) next[key] = layer[key];
            if (palette != null)
            {
                foreach (var color in palette.Colors) SetColor(next, color.Key, color.Value);
                next["NagiLightGlassColor"] = LightGlass(palette);
                next["NagiCardGlassColor"] = CardGlass(palette);
            }

            if (Palette.TryParseColor(settings.Accent, out var accent)) SetColor(next, "Accent", accent);
            next["NagiCornerRadius"] = new CornerRadius(settings.Corners);
            next["NagiCornerRadiusInner"] = new CornerRadius(Math.Max(0, settings.Corners - 8));
            next["NagiCornerSize"] = (double)settings.Corners;
            next["NagiFullScreenGameArt"] = settings.FullScreenGameArt;
            Publish(next);
            _ = Wallpaper?.Apply(settings, palette?.IsLight == true);
            return palette;
        }

        // Every value written into the application's resources makes WPF walk every window's tree again, and a palette is
        // some thirty values: they go in as one merged dictionary, one walk. It stays after the theme's own dictionaries,
        // whose defaults it overrides.
        private void Publish(ResourceDictionary next)
        {
            if (layer != null && Same(layer, next)) return;
            var merged = resources.MergedDictionaries;
            var at = layer == null ? -1 : merged.IndexOf(layer);
            if (at >= 0 && at == merged.Count - 1) merged[at] = next;
            else
            {
                if (at >= 0) merged.RemoveAt(at);
                merged.Add(next);
            }
            layer = next;
        }

        private static bool Same(ResourceDictionary a, ResourceDictionary b) =>
            a.Count == b.Count && b.Keys.Cast<object>().All(key => a.Contains(key) && Equals(ValueOf(a[key]), ValueOf(b[key])));

        private static object ValueOf(object value) => value is SolidColorBrush brush ? (object)brush.Color : value;

        // The tone keeps text readable wherever the art is too bright, so the tints only carry the palette's color: cards
        // take the palette's glass, and chrome floating over the scene a clearer version of it.
        internal static Color LightGlass(Palette palette)
        {
            var glass = palette.Colors["Glass"];
            var alpha = Math.Round(Math.Min(glass.A * 0.75, 255 * 0.42));
            return Color.FromArgb((byte)alpha, glass.R, glass.G, glass.B);
        }

        internal static Color CardGlass(Palette palette) => palette.Colors["Glass"];

        private static void SetColor(ResourceDictionary into, string role, Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            into[Palette.ResourceKey(role)] = color;
            into["Nagi" + role + "Brush"] = brush;
        }
    }
}
