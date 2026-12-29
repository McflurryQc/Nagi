using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class AppearancePublisherTests
    {
        private static readonly string PaletteFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Palettes");

        private static (ResourceDictionary, AppearancePublisher) NewPublisher()
        {
            var resources = new ResourceDictionary();
            return (resources, new AppearancePublisher(resources, Palette.LoadFolder(PaletteFolder)));
        }

        private static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        [Fact]
        public void PublishesEveryRoleOfTheChosenPalette()
        {
            var (resources, publisher) = NewPublisher();

            var palette = publisher.Apply(new NagiSettings { Palette = "tokyo-night" });

            Assert.Equal("tokyo-night", palette.Id);
            foreach (var role in Palette.Roles)
            {
                Assert.Equal(palette.Colors[role], (Color)resources[Palette.ResourceKey(role)]);
                Assert.Equal(palette.Colors[role], ((SolidColorBrush)resources["Nagi" + role + "Brush"]).Color);
            }
        }

        [Fact]
        public void SwitchingFromDarkToLightUpdatesGlassTintsAndLogoShadow()
        {
            var (resources, publisher) = NewPublisher();
            publisher.Apply(new NagiSettings { Palette = "nagi" });
            Assert.Equal(ColorOf("#85141820"), resources["NagiCardGlassColor"]);
            Assert.Equal(ColorOf("#64141820"), resources["NagiLightGlassColor"]);
            Assert.Equal(resources["NagiBackgroundColor"], resources["NagiGameLogoShadowColor"]);
            Assert.Equal(32d, resources["NagiGameLogoShadowRadius"]);
            Assert.Equal(0.7d, resources["NagiGameLogoShadowOpacity"]);
            Assert.Equal(0.55d, resources["NagiRunningStatusFadeOpacity"]);
            publisher.Apply(new NagiSettings { Palette = "catppuccin-latte" });
            Assert.Equal(ColorOf("#B3E6E9EF"), resources["NagiCardGlassColor"]);
            Assert.Equal(ColorOf("#57E6E9EF"), resources["NagiLightGlassColor"]);
            Assert.Equal(Colors.Black, resources["NagiGameLogoShadowColor"]);
            Assert.Equal(12d, resources["NagiGameLogoShadowRadius"]);
            Assert.Equal(1d, resources["NagiGameLogoShadowOpacity"]);
            Assert.Equal(0.9d, resources["NagiRunningStatusFadeOpacity"]);
        }

        [Fact]
        public void DialogTintsFollowLivePaletteChanges()
        {
            var (resources, publisher) = NewPublisher();
            foreach (var id in new[] { "nagi", "catppuccin-latte", "nagi" })
            {
                var palette = publisher.Apply(new NagiSettings { Palette = id });
                var surface = (SolidColorBrush)resources["NagiQuickSurfaceBrush"];
                var edge = (SolidColorBrush)resources["NagiQuickEdgeBrush"];
                Assert.Equal(palette.Colors["Ink"], surface.Color);
                Assert.Equal(palette.Colors["Ink"], edge.Color);
                Assert.Equal(0.06, surface.Opacity);
                Assert.Equal(0.08, edge.Opacity);
            }
        }

        [Fact]
        public void ReleaseNotesTextAndLinksFollowTheActiveInk()
        {
            var (resources, publisher) = NewPublisher();

            publisher.Apply(new NagiSettings { Palette = "nagi" });
            var dark = (string)resources["NagiReleaseNotesCss"];
            Assert.Contains("h6 { color: #F4F5F7;", dark);
            Assert.Contains("a { color: #F4F5F7; text-decoration: underline; }", dark);

            publisher.Apply(new NagiSettings { Palette = "catppuccin-latte" });
            var light = (string)resources["NagiReleaseNotesCss"];
            Assert.Contains("h6 { color: #4C4F69;", light);
            Assert.Contains("a { color: #4C4F69; text-decoration: underline; }", light);
        }

        [Fact]
        public void UnknownPaletteFallsBackToNagi()
        {
            var (resources, publisher) = NewPublisher();

            var palette = publisher.Apply(new NagiSettings { Palette = "gone" });

            Assert.Equal("nagi", palette.Id);
            Assert.Equal(ColorOf("#FF0B0D12"), (Color)resources["NagiBackgroundColor"]);
        }

        [Fact]
        public void ChosenAccentReplacesThePalettesAccent()
        {
            var (resources, publisher) = NewPublisher();

            publisher.Apply(new NagiSettings { Palette = "nord", Accent = "#FFF38BA8" });

            Assert.Equal(ColorOf("#FFF38BA8"), (Color)resources["NagiAccentColor"]);
            Assert.Equal(ColorOf("#FF2E3440"), (Color)resources["NagiBackgroundColor"]);
        }

        [Fact]
        public void TheWhiteAccentGivesWayToALightPalettesOwn()
        {
            var (resources, publisher) = NewPublisher();

            var light = publisher.Apply(new NagiSettings { Palette = "white", Accent = SettingsCatalog.WhiteAccent });
            Assert.True(light.IsLight);
            Assert.Equal(light.Colors["Accent"], (Color)resources["NagiAccentColor"]);
            Assert.Equal(AppearancePublisher.OnAccent(light.Colors["Accent"]), (Color)resources["NagiOnAccentColor"]);

            publisher.Apply(new NagiSettings { Palette = "tokyo-night", Accent = SettingsCatalog.WhiteAccent });
            Assert.Equal(ColorOf(SettingsCatalog.WhiteAccent), (Color)resources["NagiAccentColor"]);

            // The profile picker previews a profile's look the same way.
            var preview = new ProfileBackdropScene(light, null, WallpaperVeil.Normal, SettingsCatalog.WhiteAccent);
            Assert.True(preview.TryColor("Accent", out var shown));
            Assert.Equal(light.Colors["Accent"], shown);
        }

        [Theory]
        [InlineData("#FFF0605D", true)]
        [InlineData("#FFF2A0C4", true)]
        [InlineData("#FF9CCBFF", true)]
        [InlineData("#FFE8EAF0", true)]
        [InlineData("#FF1E3A8A", false)]
        [InlineData("#FF6D28D9", false)]
        public void TextOnTheAccentIsBlackOnLightAccentsAndWhiteOnDarkOnes(string accent, bool dark)
        {
            var (resources, publisher) = NewPublisher();

            publisher.Apply(new NagiSettings { Palette = "tokyo-night", Accent = accent });

            var expected = dark ? AppearancePublisher.DarkOnAccent : AppearancePublisher.LightOnAccent;
            Assert.Equal(expected, (Color)resources["NagiOnAccentColor"]);
            Assert.Equal(expected, ((SolidColorBrush)resources["NagiOnAccentBrush"]).Color);
        }

        [Theory]
        [InlineData("tokyo-night", "#FFF0605D")]
        [InlineData("white", "#FFF2A0C4")]
        [InlineData("catppuccin-latte", "#FF9CCBFF")]
        [InlineData("flexoki-light", "#FF9CCBFF")]
        public void TheCurrentFiltersAccentReadsOnThePalettesSurface(string paletteId, string accent)
        {
            var (resources, publisher) = NewPublisher();

            var palette = publisher.Apply(new NagiSettings { Palette = paletteId, Accent = accent });

            var ink = (Color)resources["NagiAccentInkColor"];
            Assert.True(Contrast.Ratio(ink, palette.Colors["Surface"]) >= Contrast.Text);
            Assert.Equal(ink, ((SolidColorBrush)resources["NagiAccentInkBrush"]).Color);
            // A pale accent on a light palette is deepened; one that already reads is left as it is.
            if (Contrast.Ratio(ColorOf(accent), palette.Colors["Surface"]) >= Contrast.Text) Assert.Equal(ColorOf(accent), ink);
            else Assert.NotEqual(ColorOf(accent), ink);
        }

        [Fact]
        public void TextOnTheAccentFollowsThePalettesOwnAccent()
        {
            var (resources, publisher) = NewPublisher();

            var palette = publisher.Apply(new NagiSettings { Palette = "nord" });

            Assert.Equal(AppearancePublisher.OnAccent(palette.Colors["Accent"]), (Color)resources["NagiOnAccentColor"]);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(8, 0)]
        [InlineData(18, 10)]
        public void PublishesTheInnerCornerRadius(int corners, int expected)
        {
            var (resources, publisher) = NewPublisher();

            publisher.Apply(new NagiSettings { Corners = corners });

            Assert.Equal(new CornerRadius(expected), resources["NagiCornerRadiusInner"]);
        }

        [Fact]
        public void PublishesFullScreenGameArtWhenTheSettingChanges()
        {
            var (resources, publisher) = NewPublisher();
            var settings = new NagiSettings();
            publisher.Apply(settings);
            Assert.False((bool)resources["NagiFullScreenGameArt"]);

            settings.FullScreenGameArt = true;
            publisher.Apply(settings);
            Assert.True((bool)resources["NagiFullScreenGameArt"]);

            settings.FullScreenGameArt = false;
            publisher.Apply(settings);
            Assert.False((bool)resources["NagiFullScreenGameArt"]);
        }

        [Fact]
        public void UpdatesLibraryHeaderAndGridSpacingTogether()
        {
            var (resources, publisher) = NewPublisher();
            var settings = new NagiSettings();

            foreach (var hideHeader in new[] { false, true, false })
            {
                settings.HideLibraryGameHeader = hideHeader;
                publisher.Apply(settings);

                Assert.Equal(hideHeader, (bool)resources["NagiHideLibraryGameHeader"]);
                Assert.Equal(hideHeader ? 16d : 232d, (double)resources["NagiLibraryListTopSpace"]);
            }
        }

        [Fact]
        public void PublishesTheCornerRadius()
        {
            var (resources, publisher) = NewPublisher();

            publisher.Apply(new NagiSettings { Corners = 4 });

            Assert.Equal(new CornerRadius(4), resources["NagiCornerRadius"]);
        }
    }
}
