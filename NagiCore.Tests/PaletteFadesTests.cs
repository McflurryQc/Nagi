using System.Linq;
using System.Windows;
using System.Windows.Media;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class PaletteFadesTests
    {
        [Fact]
        public void AFadeIsItsShapeInThePaletteColourWithBothAlphasMultiplied()
        {
            var shape = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.1),
                new GradientStop(Color.FromArgb(0x80, 0, 0, 0), 0.5),
                new GradientStop(Color.FromArgb(0xFF, 0, 0, 0), 1)
            }, 90);

            var fade = PaletteFades.Tint(shape, Color.FromArgb(0xC4, 0x12, 0x34, 0x56));

            Assert.True(fade.IsFrozen);
            Assert.Equal(new[] { 0.1, 0.5, 1 }, fade.GradientStops.Select(s => s.Offset));
            Assert.Equal(new byte[] { 0, 0x62, 0xC4 }, fade.GradientStops.Select(s => s.Color.A));
            Assert.All(fade.GradientStops, s => Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), Color.FromRgb(s.Color.R, s.Color.G, s.Color.B)));
            Assert.Equal(((LinearGradientBrush)shape).EndPoint, ((LinearGradientBrush)fade).EndPoint);
        }

        [Fact]
        public void EachFadeTakesItsRolesColourFromThePaletteLayer()
        {
            var theme = new ResourceDictionary();
            foreach (var key in PaletteFades.Keys)
                theme[key + PaletteFades.ShapeSuffix] = new LinearGradientBrush(Colors.Transparent, Colors.Black, 90);
            var layer = new ResourceDictionary
            {
                [Palette.ResourceKey("Background")] = Colors.Navy,
                [Palette.ResourceKey("Surface")] = Colors.Teal,
                [Palette.ResourceKey("GameArtVeil")] = Color.FromArgb(200, 10, 20, 30)
            };

            PaletteFades.Add(layer, theme);

            Assert.Equal(Colors.Navy.B, ((GradientBrush)layer["NagiFooterFade"]).GradientStops[1].Color.B);
            Assert.Equal(Colors.Teal.G, ((GradientBrush)layer["NagiRunningCardFade"]).GradientStops[1].Color.G);
            Assert.Equal(200, ((GradientBrush)layer["NagiAboutVeilFade"]).GradientStops[1].Color.A);
            Assert.All(PaletteFades.Keys, key => Assert.IsAssignableFrom<GradientBrush>(layer[key]));
        }

        [Fact]
        public void AFadeWithoutItsShapeIsLeftOut()
        {
            var layer = new ResourceDictionary { [Palette.ResourceKey("Background")] = Colors.Navy };

            PaletteFades.Add(layer, new ResourceDictionary());

            Assert.All(PaletteFades.Keys, key => Assert.False(layer.Contains(key)));
        }
    }
}
