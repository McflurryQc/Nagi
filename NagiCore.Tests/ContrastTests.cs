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
        public void BothGlassStrengthsKeepTextReadableIncludingAtPeakSheen(string id)
        {
            var palette = Load(id);
            void Check(string strength, Color tint)
            {
                var tone = GlassTone.For(palette, tint);
                var ink = palette.Colors["Ink"];
                var peak = Color.FromArgb(tone.SheenPeak, ink.R, ink.G, ink.B);
                Assert.InRange(tone.SheenPeak, (byte)0, (byte)26);
                    for (int grey = 0; grey <= 255; grey++)
                {
                    var g = (byte)grey;
                    var pixels = new byte[] { g, g, g, 255 };
                    tone.Apply(pixels);
                    var layer = Contrast.Over(tone.Layer, Color.FromRgb(g, g, g));
                    Assert.InRange(Math.Abs(layer.R - pixels[2]), 0, 1);
                    Assert.Equal(layer.R, layer.G);
                    Assert.Equal(layer.R, layer.B);
                    var ground = Contrast.Over(tint, layer);
                    AssertText(palette, ground, strength);
                    AssertText(palette, Contrast.Over(peak, ground), strength + " with sheen");
                }
                if (peak.A < 26)
                {
                    peak.A++;
                    var best = Contrast.Over(peak, Contrast.Over(tint, palette.IsLight ? White : Black));
                    Assert.True(Contrast.Ratio(ink, best) < Contrast.Text || Contrast.Ratio(palette.Colors["MutedInk"], best) < Contrast.Text);
                }
                output.WriteLine($"{id} | {strength} | {tone.SheenPeak} | {tone.Low}-{tone.High}");
            }

            Check("light", palette.Colors["Glass"]);
            Check("strong", AppearancePublisher.CardGlass(palette));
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
            var nagi = Load("nagi");
            var latte = Load("catppuccin-latte");
            var dark = GlassTone.For(nagi, nagi.Colors["Glass"]);
            var light = GlassTone.For(latte, latte.Colors["Glass"]);

            Assert.Equal(0, dark.Low);
            Assert.InRange(dark.High, 1, 254);
            Assert.InRange(light.Low, 1, 254);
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
