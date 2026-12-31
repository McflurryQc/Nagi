using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        public void LocalPalettePreviewMatchesTheAppliedPaletteWithoutChangingTheApplication()
        {
            var (resources, publisher) = NewPublisher();
            publisher.Apply(new NagiSettings { Palette = "nagi" });
            var original = resources["NagiBackgroundColor"];
            var tone = publisher.Tone;
            var trial = new NagiSettings { Palette = "catppuccin-latte" };
            var palette = Palette.LoadFolder(PaletteFolder).Single(p => p.Id == trial.Palette);
            var preview = publisher.PaletteResources(trial, palette);

            Assert.Equal(original, resources["NagiBackgroundColor"]);
            Assert.Same(tone, publisher.Tone);
            Assert.False(preview.Contains("NagiFont"));
            Assert.False(preview.Contains("NagiCornerRadius"));
            publisher.Apply(trial);
            Assert.NotEqual(original, resources["NagiBackgroundColor"]);
            foreach (var role in new[] { "Background", "Ink", "Accent", "OnAccent", "GameArtInk" })
                Assert.Equal(resources[Palette.ResourceKey(role)], preview[Palette.ResourceKey(role)]);
        }

        [Fact]
        public void PalettePreviewAndCancelKeepTheLayoutResourcesInPlace()
        {
            var (resources, publisher) = NewPublisher();
            var original = new NagiSettings { Palette = "nagi" };
            publisher.Apply(original);
            var layout = resources.MergedDictionaries.Single(layer => layer.Contains("NagiCornerRadius"));
            var background = resources["NagiBackgroundColor"];

            publisher.Apply(new NagiSettings { Palette = "catppuccin-latte" });
            Assert.NotEqual(background, resources["NagiBackgroundColor"]);
            Assert.Contains(layout, resources.MergedDictionaries);
            publisher.Apply(original);
            Assert.Equal(background, resources["NagiBackgroundColor"]);
            Assert.Contains(layout, resources.MergedDictionaries);
            Assert.Equal(2, resources.MergedDictionaries.Count);
        }

        [Fact]
        public void LightPalettesGetASilverThatShowsOnTheirCardsAndDarkOnesKeepTheThemes()
        {
            var (resources, publisher) = NewPublisher();
            foreach (var id in new[] { "white", "rose-pine-dawn", "catppuccin-latte", "flexoki-light", "lupine" })
            {
                var palette = publisher.Apply(new NagiSettings { Palette = id });
                var silver = Assert.IsType<SolidColorBrush>(resources["NagiGradeSilverBrush"]).Color;
                // A card over the darkest grey the light veil and tone leave behind it in the captures.
                foreach (var ground in new[] { palette.Colors["Background"], palette.Colors["Surface"], Color.FromRgb(0xB8, 0xBC, 0xBC) })
                    Assert.True(Contrast.Ratio(silver, ground) >= 3, $"{id}: silver on {ground} is {Contrast.Ratio(silver, ground):0.00}:1");
            }
            publisher.Apply(new NagiSettings { Palette = "nagi" });
            Assert.Null(resources["NagiGradeSilverBrush"]);
        }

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
            Assert.Equal(ColorOf("#85E6E9EF"), resources["NagiCardGlassColor"]);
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
            var own = AccentShades.Shown(light, light.Colors["Accent"]);
            Assert.Equal(own, (Color)resources["NagiAccentColor"]);
            Assert.Equal(AppearancePublisher.OnAccent(own), (Color)resources["NagiOnAccentColor"]);

            publisher.Apply(new NagiSettings { Palette = "tokyo-night", Accent = SettingsCatalog.WhiteAccent });
            Assert.Equal(ColorOf(SettingsCatalog.WhiteAccent), (Color)resources["NagiAccentColor"]);

            // The profile picker previews a profile's look the same way.
            var preview = new ProfileBackdropScene(light, null, WallpaperVeil.Normal, SettingsCatalog.WhiteAccent);
            Assert.True(preview.TryColor("Accent", out var shown));
            Assert.Equal(own, shown);
        }

        public static IEnumerable<object[]> LightPalettesAndAccents()
        {
            foreach (var id in new[] { "white", "rose-pine-dawn", "catppuccin-latte", "flexoki-light", "lupine" })
            foreach (var option in SettingsCatalog.Accents)
                yield return new object[] { id, (string)option.Value };
        }

        [Theory]
        [MemberData(nameof(LightPalettesAndAccents))]
        public void LightPalettesShowADeeperAccentThatReadsOnTheSurfaceAndThroughTheGlass(string id, string chosen)
        {
            var (resources, publisher) = NewPublisher();
            var palette = publisher.Apply(new NagiSettings { Palette = id, Accent = chosen });
            var surface = Contrast.Over(palette.Colors["Surface"], palette.Colors["Background"]);
            var accent = (Color)resources["NagiAccentColor"];
            var ink = (Color)resources["NagiAccentInkColor"];
            var where = $"{id} {chosen}";
            Assert.True(Contrast.Ratio(accent, surface) >= Contrast.Text, where);
            Assert.True(Contrast.Ratio(ink, surface) >= Contrast.Text, where);
            Assert.Equal(AppearancePublisher.OnAccent(accent), (Color)resources["NagiOnAccentColor"]);

            // Deeper, in the same hue: each channel scales by the same amount.
            var picked = SettingsCatalog.HidesAccent(chosen, true) || chosen == "" ? palette.Colors["Accent"] : ColorOf(chosen);
            Assert.True(Contrast.Luminance(accent) <= Contrast.Luminance(picked) + 1e-9, where);
            var scale = Math.Max(accent.R, Math.Max(accent.G, accent.B)) / (double)Math.Max(picked.R, Math.Max(picked.G, picked.B));
            foreach (var (from, to) in new[] { (picked.R, accent.R), (picked.G, accent.G), (picked.B, accent.B) })
                Assert.InRange(to, from * scale - 1.5, from * scale + 1.5);

            var tints = new[] { AppearancePublisher.LightGlass(palette), AppearancePublisher.CardGlass(palette) };
            var tone = publisher.ToneFor(palette, accent: accent);
            var random = new Random(where.GetHashCode());
            foreach (var picture in Enumerable.Range(0, 256).Select(g => Color.FromRgb((byte)g, (byte)g, (byte)g))
                .Concat(Enumerable.Range(0, 500).Select(i => Color.FromRgb((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)))))
            {
                var pixels = new byte[] { picture.B, picture.G, picture.R, 255 };
                tone.Apply(pixels);
                var toned = Color.FromRgb(pixels[2], pixels[1], pixels[0]);
                foreach (var tint in tints)
                {
                    var through = Contrast.Over(tint, toned);
                    Assert.True(Contrast.Ratio(accent, through) >= AccentShades.Icon - .05, $"{where}: accent through {tint} over {picture}");
                    Assert.True(Contrast.Ratio(ink, through) >= Contrast.Text - .05, $"{where}: accent text through {tint} over {picture}");
                }
            }
        }

        [Fact]
        public void DarkPalettesKeepThePastelAccent()
        {
            var (resources, publisher) = NewPublisher();
            foreach (var option in SettingsCatalog.Accents)
            {
                var palette = publisher.Apply(new NagiSettings { Palette = "nagi", Accent = (string)option.Value });
                var expected = (string)option.Value == "" ? palette.Colors["Accent"] : ColorOf((string)option.Value);
                Assert.Equal(expected, (Color)resources["NagiAccentColor"]);
            }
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
        public void HiddenGameArtCollapsesLibraryArtAndSpansHomesFrameForTrailers()
        {
            var (resources, publisher) = NewPublisher();
            var settings = new NagiSettings();
            publisher.Apply(settings);
            Assert.Equal(System.Windows.Visibility.Visible, resources["NagiLibraryGameArtVisibility"]);

            SettingsCatalog.SetGameArt(settings, GameArtStyle.Hidden);
            publisher.Apply(settings);
            Assert.Equal(System.Windows.Visibility.Collapsed, resources["NagiLibraryGameArtVisibility"]);
            Assert.False((bool)resources["NagiFullScreenGameArt"]);
            Assert.True((bool)resources["NagiHomeFullScreenGameArt"]);

            SettingsCatalog.SetGameArt(settings, GameArtStyle.Framed);
            publisher.Apply(settings);
            Assert.False((bool)resources["NagiHomeFullScreenGameArt"]);

            SettingsCatalog.SetGameArt(settings, GameArtStyle.FullScreen);
            publisher.Apply(settings);
            Assert.Equal(System.Windows.Visibility.Visible, resources["NagiLibraryGameArtVisibility"]);
            Assert.True((bool)resources["NagiFullScreenGameArt"]);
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
            Assert.Equal(new CornerRadius(6), resources["NagiFocusGapRadius"]);
            Assert.Equal(6d, resources["NagiFocusGapSize"]);
        }
    }
}
