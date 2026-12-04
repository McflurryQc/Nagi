using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Xml;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class PaletteTests
    {
        private static readonly string PaletteFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Palettes");

        private static string[] PaletteFiles => Directory.GetFiles(PaletteFolder, "*.json");

        [Fact]
        public void EveryBundledPaletteDefinesEveryRole()
        {
            Assert.NotEmpty(PaletteFiles);
            foreach (var file in PaletteFiles)
            {
                var palette = Palette.Parse(Path.GetFileNameWithoutExtension(file), File.ReadAllText(file), null);
                Assert.True(palette.MissingRoles.Count == 0, $"{palette.Id} misses {string.Join(", ", palette.MissingRoles)}");
                Assert.Equal(Palette.Roles.Length, palette.Colors.Count);
            }
        }

        [Fact]
        public void BundlesTwentyTwoPalettesWithNagiFirst()
        {
            var names = Palette.LoadFolder(PaletteFolder).Select(p => p.Name).ToList();

            Assert.Equal("Nagi", names[0]);
            Assert.Equal(
                new[]
                {
                    "Catppuccin Latte", "Catppuccin Mocha", "Ethereal", "Everforest", "Flexoki Light", "Frost", "Gruvbox", "Hackerman",
                    "Kanagawa", "Last Horizon", "Lupine", "Matte Black", "Miasma", "Nord", "Osaka Jade", "Retro 82", "Ristretto",
                    "Rosé Pine Dawn", "Tokyo Night", "Vantablack", "White"
                },
                names.Skip(1).OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void LightPalettes()
        {
            var light = Palette.LoadFolder(PaletteFolder).Where(p => p.IsLight).Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal);

            Assert.Equal(new[] { "Catppuccin Latte", "Flexoki Light", "Lupine", "Rosé Pine Dawn", "White" }, light);
        }

        [Fact]
        public void NagiPaletteMatchesTheThemeDefaults()
        {
            var nagi = Palette.LoadFolder(PaletteFolder).First();
            var constants = new XmlDocument();
            constants.Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Constants.xaml"));
            var names = new XmlNamespaceManager(constants.NameTable);
            names.AddNamespace("p", "http://schemas.microsoft.com/winfx/2006/xaml/presentation");
            names.AddNamespace("x", "http://schemas.microsoft.com/winfx/2006/xaml");

            foreach (var role in Palette.Roles)
            {
                var node = constants.SelectSingleNode($"//p:Color[@x:Key='{Palette.ResourceKey(role)}']", names);
                Assert.True(node != null, $"Constants.xaml has no {Palette.ResourceKey(role)}");
                Assert.Equal((Color)ColorConverter.ConvertFromString(node.InnerText.Trim()), nagi.Colors[role]);
            }
        }

        [Fact]
        public void MissingOrInvalidRoleFallsBackToNagi()
        {
            var nagi = Palette.Parse("nagi", File.ReadAllText(Path.Combine(PaletteFolder, "nagi.json")), null);

            var partial = Palette.Parse("partial", "{ \"Name\": \"Partial\", \"Colors\": { \"Background\": \"#FF000000\", \"Accent\": \"red\" } }", nagi);

            Assert.Equal(Color.FromArgb(0xFF, 0, 0, 0), partial.Colors["Background"]);
            Assert.Equal(nagi.Colors["Accent"], partial.Colors["Accent"]);
            Assert.Equal(nagi.Colors["Ink"], partial.Colors["Ink"]);
            Assert.Contains("Accent", partial.MissingRoles);
            Assert.DoesNotContain("Background", partial.MissingRoles);
            Assert.False(partial.IsLight);
        }

        [Fact]
        public void NameFallsBackToTheFileName()
        {
            var palette = Palette.Parse("mine", "{ \"Light\": true }", null);

            Assert.Equal("mine", palette.Name);
            Assert.True(palette.IsLight);
            Assert.Empty(palette.Colors);
        }
    }
}
