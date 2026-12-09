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
        public void SwitchingFromDarkToLightUpdatesTheCardGlassTint()
        {
            var (resources, publisher) = NewPublisher();
            publisher.Apply(new NagiSettings { Palette = "nagi" });
            Assert.Equal(ColorOf("#C2141820"), resources["NagiCardGlassColor"]);
            publisher.Apply(new NagiSettings { Palette = "catppuccin-latte" });
            Assert.Equal(ColorOf("#D9E6E9EF"), resources["NagiCardGlassColor"]);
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
        public void PublishesTheCornerRadius()
        {
            var (resources, publisher) = NewPublisher();

            publisher.Apply(new NagiSettings { Corners = 4 });

            Assert.Equal(new CornerRadius(4), resources["NagiCornerRadius"]);
        }
    }
}
