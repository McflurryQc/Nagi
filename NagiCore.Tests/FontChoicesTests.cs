using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class FontChoicesTests : IDisposable
    {
        private static readonly string PaletteFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Palettes");
        private readonly string folder = Path.Combine(Path.GetTempPath(), "NagiFontTests", Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        public static TheoryData<FontChoice> Fonts()
        {
            var data = new TheoryData<FontChoice>();
            foreach (var font in FontChoices.All) data.Add(font);
            return data;
        }

        [Theory]
        [MemberData(nameof(Fonts))]
        public void EveryFontLoadsFromTheThemeInTheWeightsNagiUses(FontChoice font)
        {
            var family = FontChoices.Create(ThemeXamlTests.ThemeFolder(), font);
            var english = CultureInfo.GetCultureInfo("en-US");
            foreach (var weight in new[] { FontWeights.Normal, FontWeights.Medium, FontWeights.SemiBold, FontWeights.Bold, FontWeights.ExtraBold })
            {
                var typeface = new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal);
                Assert.True(typeface.TryGetGlyphTypeface(out var glyphs), FontChoices.Name(font) + " " + weight + " did not load.");
                Assert.Equal(FontChoices.Name(font), glyphs.FamilyNames[english]);
                Assert.False(glyphs.StyleSimulations.HasFlag(StyleSimulations.BoldSimulation), FontChoices.Name(font) + " " + weight + " is synthesized.");
                Assert.True(glyphs.CharacterToGlyphMap.ContainsKey(0x0416), FontChoices.Name(font) + " has no Cyrillic.");
                Assert.True(glyphs.CharacterToGlyphMap.ContainsKey(0x00E9), FontChoices.Name(font) + " has no accented Latin.");
            }
        }

        [Theory]
        [MemberData(nameof(Fonts))]
        public void EveryFontFallsBackToYaHeiForChinese(FontChoice font)
        {
            Assert.EndsWith(", Microsoft YaHei UI", FontChoices.Family(font));
            Assert.StartsWith("./Fonts/#" + FontChoices.Name(font), FontChoices.Family(font));
            Assert.EndsWith(", Microsoft YaHei UI", FontChoices.DisplayFamily(font));
        }

        [Fact]
        public void InterTitlesUseInterDisplayInTheWeightsTitlesUse()
        {
            var family = FontChoices.CreateDisplay(ThemeXamlTests.ThemeFolder(), FontChoice.Inter);
            foreach (var weight in new[] { FontWeights.SemiBold, FontWeights.Bold, FontWeights.ExtraBold })
            {
                var typeface = new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal);
                Assert.True(typeface.TryGetGlyphTypeface(out var glyphs), "Inter Display " + weight + " did not load.");
                Assert.Equal("Inter Display", glyphs.FamilyNames[CultureInfo.GetCultureInfo("en-US")]);
                Assert.Equal(weight, glyphs.Weight);
            }
        }

        [Theory]
        [InlineData(FontChoice.Manrope)]
        [InlineData(FontChoice.JetBrainsMono)]
        [InlineData(FontChoice.Nunito)]
        [InlineData(FontChoice.IbmPlexSans)]
        public void OtherFontsUseTheSameCutForTitles(FontChoice font)
        {
            Assert.Equal(FontChoices.Family(font), FontChoices.DisplayFamily(font));
        }

        [Fact]
        public void FontDefaultsToInterAndIsKeptPerProfile()
        {
            var path = Path.Combine(folder, "keven.json");
            var store = new SettingsStore(path, sharedPath: Path.Combine(folder, "shared.json"));
            store.Load();
            Assert.Equal(FontChoice.Inter, store.Current.Font);

            store.Update(s => s.Font = FontChoice.JetBrainsMono);
            store.SwitchTo(Path.Combine(folder, "mia.json"));
            Assert.Equal(FontChoice.Inter, store.Current.Font);

            var reopened = new SettingsStore(path, sharedPath: Path.Combine(folder, "shared.json"));
            reopened.Load();
            Assert.Equal(FontChoice.JetBrainsMono, reopened.Current.Font);
        }

        [Theory]
        [InlineData("{\"Corners\":12}")]
        [InlineData("{\"Font\":\"Comic Sans\"}")]
        [InlineData("{\"Font\":3}")]
        public void OlderOrUnknownFontsBecomeInter(string json)
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "settings.json");
            File.WriteAllText(path, json);
            var store = new SettingsStore(path, (message, error) => { });
            store.Load();
            Assert.Equal(FontChoice.Inter, store.Current.Font);
        }

        [Fact]
        public void LookPublishesTheChosenFontOnlyWhenItChanges()
        {
            var resources = new ResourceDictionary();
            var publisher = new AppearancePublisher(resources, Palette.LoadFolder(PaletteFolder), ThemeXamlTests.ThemeFolder());

            publisher.Apply(new NagiSettings());
            var inter = (FontFamily)resources["NagiFont"];
            Assert.Equal(FontChoices.Family(FontChoice.Inter), inter.Source);
            Assert.Contains("font-family: 'Inter'", (string)resources["NagiReleaseNotesCss"]);
            var interDisplay = (FontFamily)resources["NagiDisplayFont"];
            Assert.Equal(FontChoices.DisplayFamily(FontChoice.Inter), interDisplay.Source);

            var layer = resources.MergedDictionaries.Last();
            publisher.Apply(new NagiSettings());
            Assert.Same(layer, resources.MergedDictionaries.Last());

            publisher.Apply(new NagiSettings { Font = FontChoice.IbmPlexSans });
            Assert.Equal(FontChoices.Family(FontChoice.IbmPlexSans), ((FontFamily)resources["NagiFont"]).Source);
            Assert.Contains("font-family: 'IBM Plex Sans'", (string)resources["NagiReleaseNotesCss"]);
            Assert.Equal(FontChoices.Family(FontChoice.IbmPlexSans), ((FontFamily)resources["NagiDisplayFont"]).Source);

            publisher.Apply(new NagiSettings());
            Assert.Same(inter, resources["NagiFont"]);
            Assert.Same(interDisplay, resources["NagiDisplayFont"]);
        }

        [Fact]
        public void OnlyJetBrainsMonoWidensTheQuickMenu()
        {
            var resources = new ResourceDictionary();
            var publisher = new AppearancePublisher(resources, Palette.LoadFolder(PaletteFolder), ThemeXamlTests.ThemeFolder());

            foreach (var font in FontChoices.All)
            {
                publisher.Apply(new NagiSettings { Font = font });
                Assert.Equal(font == FontChoice.JetBrainsMono ? 608d : 552d, resources["NagiQuickMenuWidth"]);
            }
        }

        [Fact]
        public void LookRowOffersEveryFontAfterCorners()
        {
            var look = SettingsCatalog.Build(new Palette[0]).First().Rows.Select(r => r.LabelKey).ToList();
            Assert.Equal(look.IndexOf("NagiCoreTextCorners") + 1, look.IndexOf("NagiCoreTextFont"));
            var row = SettingsCatalog.Build(new Palette[0]).First().Rows.Single(r => r.LabelKey == "NagiCoreTextFont");
            Assert.Equal(new[] { "Inter", "Manrope", "JetBrains Mono", "Nunito", "IBM Plex Sans" }, row.Options.Select(o => o.Label));
        }
    }
}
