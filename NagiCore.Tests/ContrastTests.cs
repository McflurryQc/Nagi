using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class ContrastTests
    {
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

        private static Color ThroughGlass(Palette palette, Color art)
        {
            var pixel = new[] { art.B, art.G, art.R, art.A };
            GlassTone.For(palette).Apply(pixel);
            return Contrast.Over(palette.Colors["Glass"], Color.FromRgb(pixel[2], pixel[1], pixel[0]));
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
        public void TextIsReadableOnGlassOverWhiteAndBlackArt(string id)
        {
            var palette = Load(id);

            AssertText(palette, ThroughGlass(palette, White), "glass over white art");
            AssertText(palette, ThroughGlass(palette, Black), "glass over black art");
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

        [Fact]
        public void ToneKeepsArtOnTheReadableSideAndLeavesItAloneWhenNoneIsNeeded()
        {
            var dark = GlassTone.For(Load("nagi"));
            var light = GlassTone.For(Load("catppuccin-latte"));

            Assert.Equal(0, dark.Low);
            Assert.InRange(dark.High, 60, 200);
            Assert.InRange(light.Low, 60, 200);
            Assert.Equal(255, light.High);

            var pixels = new byte[] { 10, 20, 30, 255, 255, 255, 255, 255 };
            GlassTone.None.Apply(pixels);
            Assert.Equal(new byte[] { 10, 20, 30, 255, 255, 255, 255, 255 }, pixels);

            dark.Apply(pixels);
            Assert.Equal(dark.High, pixels[4]);
            Assert.Equal(255, pixels[7]);
        }
    }
}
