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
            if (palette != null)
            {
                foreach (var color in palette.Colors) SetColor(color.Key, color.Value);
            }

            if (Palette.TryParseColor(settings.Accent, out var accent)) SetColor("Accent", accent);
            ResourceWriter.Set(resources, "NagiCornerRadius", new CornerRadius(settings.Corners));
            ResourceWriter.Set(resources, "NagiCornerSize", (double)settings.Corners);
            _ = Wallpaper?.Apply(settings, palette?.IsLight == true);
            return palette;
        }

        private void SetColor(string role, Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            ResourceWriter.Set(resources, Palette.ResourceKey(role), color);
            ResourceWriter.Set(resources, "Nagi" + role + "Brush", brush);
        }
    }
}
