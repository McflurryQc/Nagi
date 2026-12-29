using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using Nagi.Core;
using Xunit;
using Xunit.Abstractions;

namespace Nagi.Core.Tests
{
    public class ContrastTests
    {
        private readonly ITestOutputHelper output;

        public ContrastTests(ITestOutputHelper output) => this.output = output;

        private static readonly Color White = Colors.White;
        private static readonly Color Black = Colors.Black;

        public static IEnumerable<object[]> BundledPalettes() =>
            Directory.GetFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Palettes"), "*.json")
                .Select(f => new object[] { Path.GetFileNameWithoutExtension(f) });

        private static Palette Load(string id) =>
            Palette.Parse(id, File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Palettes", id + ".json")), null);

        private static void AssertText(Palette palette, Color ground, string where)
        {
            foreach (var role in new[] { "Ink", "MutedInk" })
            {
                var ratio = Contrast.Ratio(palette.Colors[role], ground);
                Assert.True(ratio >= Contrast.Text, $"{palette.Id}: {role} on {where} is {ratio:0.00}:1");
            }
        }

        [Fact]
        public void RatiosMatchWcag()
        {
            Assert.Equal(21, Contrast.Ratio(White, Black), 2);
            Assert.Equal(1, Contrast.Ratio(Colors.Gray, Colors.Gray), 2);
            Assert.Equal(4.54, Contrast.Ratio(Color.FromRgb(0x76, 0x76, 0x76), White), 2);
        }

        [Fact]
        public void HalfTransparentTextIsCompositedFirst()
        {
            var halfWhite = Color.FromArgb(128, 255, 255, 255);

            Assert.Equal(Contrast.Ratio(Color.FromRgb(128, 128, 128), Black), Contrast.Ratio(halfWhite, Black), 2);
        }

        [Theory]
        [MemberData(nameof(BundledPalettes))]
        public void TextIsReadableOnSolidGrounds(string id)
        {
            var palette = Load(id);

            AssertText(palette, palette.Colors["Background"], "background");
            AssertText(palette, palette.Colors["Surface"], "surface");
        }

        [Theory]
        [MemberData(nameof(BundledPalettes))]
        public void TextIsReadableOnTheScrimOverWhiteAndBlackArt(string id)
        {
            var palette = Load(id);

            AssertText(palette, Contrast.Over(palette.Colors["Scrim"], White), "scrim over white art");
            AssertText(palette, Contrast.Over(palette.Colors["Scrim"], Black), "scrim over black art");
        }

        [Theory]
        [MemberData(nameof(BundledPalettes))]
        public void FullScreenArtVeilKeepsTextReadable(string id)
        {
            var palette = Load(id);
            var veil = AppearancePublisher.GameArtVeil(palette);
            var artColors = new[] { White, Black, Colors.Red, Colors.Lime, Colors.Blue, Colors.Yellow, Colors.Cyan, Colors.Magenta };

            var ink = AppearancePublisher.GameArtForeground(palette, veil, fullScreen: true, muted: false);
            var muted = AppearancePublisher.GameArtForeground(palette, veil, fullScreen: true, muted: true);

            if (palette.IsLight)
            {
                Assert.InRange(veil.A, 1, 153);
                Assert.Equal(palette.Colors["Ink"], AppearancePublisher.GameArtForeground(palette, veil, fullScreen: false, muted: false));
                Assert.Equal(palette.Colors["MutedInk"], AppearancePublisher.GameArtForeground(palette, veil, fullScreen: false, muted: true));
            }
            else
            {
                Assert.Equal(palette.Colors["Ink"], ink);
                Assert.Equal(palette.Colors["MutedInk"], muted);
            }

            foreach (var art in artColors)
            {
                var ground = Contrast.Over(veil, art);
                Assert.True(Contrast.Ratio(ink, ground) >= Contrast.Text, $"{id}: ink over {art}");
                Assert.True(Contrast.Ratio(muted, ground) >= Contrast.Text, $"{id}: muted ink over {art}");
            }
        }

        [Theory]
        [MemberData(nameof(BundledPalettes))]
        public void BothGlassStrengthsKeepTextReadableOverAnyPictureAndLeaveTheBackgroundAlone(string id)
        {
            var palette = Load(id);
            var background = palette.Colors["Background"];
            var shade = palette.Colors["ScrimSoft"];
            var tints = new[] { AppearancePublisher.LightGlass(palette), AppearancePublisher.CardGlass(palette) };
            var tone = GlassTone.For(palette, tints);

            Color Toned(Color pixel, byte alpha = 255)
            {
                var pixels = new byte[] { (byte)(pixel.B * alpha / 255), (byte)(pixel.G * alpha / 255), (byte)(pixel.R * alpha / 255), alpha };
                tone.Apply(pixels);
                return Color.FromArgb(alpha, (byte)(pixels[2] * 255 / alpha), (byte)(pixels[1] * 255 / alpha), (byte)(pixels[0] * 255 / alpha));
            }

            var random = new Random(id.GetHashCode());
            var pictures = Enumerable.Range(0, 256).Select(g => Color.FromRgb((byte)g, (byte)g, (byte)g))
                .Concat(Enumerable.Range(0, 3000).Select(i => Color.FromRgb((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256))));
            foreach (var picture in pictures)
            {
                var toned = Toned(picture);
                foreach (var tint in tints) AssertText(palette, Contrast.Over(tint, toned), $"tint {tint} over {picture}");
                var shaded = Contrast.Over(shade, toned);
                AssertText(palette, Contrast.Over(tints[0], shaded), $"dialog glass over {picture}");
            }

            var plain = Toned(background);
            Assert.InRange(Math.Abs(plain.R - background.R) + Math.Abs(plain.G - background.G) + Math.Abs(plain.B - background.B), 0, 3);

            var untouched = Enumerable.Range(0, 256).Count(key => tone.Lift(key) == 0);
            output.WriteLine($"{id} | keys left alone {untouched}/256 | lift at the worst key {tone.Lift(palette.IsLight ? 0 : 255)}/255");
        }

        [Theory]
        [MemberData(nameof(BundledPalettes))]
        public void CardsOnLightPalettesTakeTheDarkPalettesGlassStrength(string id)
        {
            var palette = Load(id);
            var glass = palette.Colors["Glass"];
            var card = AppearancePublisher.CardGlass(palette);
            Assert.Equal(Color.FromRgb(glass.R, glass.G, glass.B), Color.FromRgb(card.R, card.G, card.B));
            Assert.Equal(palette.IsLight ? Math.Min(glass.A, AppearancePublisher.DarkGlassAlpha) : glass.A, card.A);
        }

        [Theory]
        [InlineData("white")]
        [InlineData("rose-pine-dawn")]
        [InlineData("catppuccin-latte")]
        [InlineData("flexoki-light")]
        [InlineData("lupine")]
        public void TheDarkerInkOverADarkWallpaperNeedsLessLiftAndStillReadsThroughBothGlasses(string id)
        {
            var palette = Load(id);
            var veils = WallpaperVeils.For(palette, new WallpaperShade(.05, .05, .05), WallpaperVeil.Low);
            var ink = veils.Ink ?? Contrast.Over(palette.Colors["Ink"], palette.Colors["Background"]);
            var muted = veils.MutedInk ?? Contrast.Over(palette.Colors["MutedInk"], palette.Colors["Background"]);
            var tints = new[] { AppearancePublisher.LightGlass(palette), AppearancePublisher.CardGlass(palette) };
            var own = GlassTone.For(palette, tints);
            var accent = AccentShades.Shown(palette, palette.Colors["Accent"]);
            var darker = GlassTone.ForText(palette, ink, muted, accent, tints);
            var inkOnly = GlassTone.ForText(palette, ink, muted, Colors.Black, tints);
            // The accent keeps a floor under the lift, so the darker ink helps only down to it.
            Assert.True(darker.Lift(0) <= own.Lift(0), $"{id}: lift {darker.Lift(0)} against {own.Lift(0)}");
            Assert.True(inkOnly.Lift(0) < own.Lift(0), $"{id}: lift {inkOnly.Lift(0)} against {own.Lift(0)}");
            output.WriteLine($"{id} | lift at black: own {own.Lift(0)}, darker ink {darker.Lift(0)}, ink only {inkOnly.Lift(0)}");

            var random = new Random(id.GetHashCode());
            foreach (var picture in Enumerable.Range(0, 256).Select(g => Color.FromRgb((byte)g, (byte)g, (byte)g))
                .Concat(Enumerable.Range(0, 2000).Select(i => Color.FromRgb((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)))))
            {
                var pixels = new byte[] { picture.B, picture.G, picture.R, 255 };
                darker.Apply(pixels);
                var toned = Color.FromRgb(pixels[2], pixels[1], pixels[0]);
                foreach (var tint in tints)
                foreach (var text in new[] { ink, muted })
                {
                    var ratio = Contrast.Ratio(text, Contrast.Over(tint, toned));
                    Assert.True(ratio >= Contrast.Text, $"{id}: {text} through {tint} over {picture} is {ratio:0.00}:1");
                }
            }
        }

        [Fact]
        public void LightGlassKeepsSaturatedArtVisibleOnALightPalette()
        {
            var palette = Load("catppuccin-latte");
            var tint = AppearancePublisher.LightGlass(palette);
            Assert.Equal(87, tint.A);

            var pixels = new byte[] { 225, 180, 90, 255 };
            var tone = GlassTone.For(palette, tint, AppearancePublisher.CardGlass(palette));
            tone.Apply(pixels);
            var through = Contrast.Over(tint, Color.FromRgb(pixels[2], pixels[1], pixels[0]));
            Assert.True(through.B - through.R >= 30, $"The glass washed out the blue art to {through}.");
            AssertText(palette, through, "light glass over blue art");
        }

        [Fact]
        public void ToneLeavesDarkArtAloneAndLeansOnlyBrightArtOnADarkPalette()
        {
            var nagi = Load("nagi");
            var latte = Load("catppuccin-latte");
            var dark = GlassTone.For(nagi, AppearancePublisher.LightGlass(nagi), AppearancePublisher.CardGlass(nagi));
            var light = GlassTone.For(latte, AppearancePublisher.LightGlass(latte), AppearancePublisher.CardGlass(latte));

            Assert.Equal(0, dark.Lift(0));
            Assert.InRange(dark.Lift(255), 1, 254);
            Assert.Equal(0, light.Lift(255));
            Assert.InRange(light.Lift(0), 1, 254);
            for (var key = 1; key < 256; key++) Assert.True(dark.Lift(key) >= dark.Lift(key - 1));

            var pixels = new byte[] { 10, 20, 30, 255, 255, 255, 255, 255, 0, 0, 0, 0 };
            GlassTone.None.Apply(pixels);
            Assert.Equal(new byte[] { 10, 20, 30, 255, 255, 255, 255, 255, 0, 0, 0, 0 }, pixels);
            dark.Apply(pixels);
            Assert.Equal(new byte[] { 10, 20, 30, 255 }, pixels.Take(4));
            Assert.True(pixels[4] < 255);
            Assert.Equal(new byte[] { 0, 0, 0, 0 }, pixels.Skip(8));

            var table = new byte[256 * 4];
            dark.Table.CopyPixels(table, 256 * 4, 0);
            Assert.Equal(Enumerable.Range(0, 256).Select(key => dark.Lift(key)), Enumerable.Range(0, 256).Select(key => table[key * 4 + 2]));
        }
        [Theory]
        [MemberData(nameof(BundledPalettes))]
        public void AccentStandsOutOnSolidGrounds(string id)
        {
            var palette = Load(id);

            foreach (var ground in new[] { "Background", "Surface" })
            {
                var ratio = Contrast.Ratio(palette.Colors["Accent"], palette.Colors[ground]);
                Assert.True(ratio >= 3, $"{palette.Id}: accent on {ground} is {ratio:0.00}:1");
            }
        }
    }
}
