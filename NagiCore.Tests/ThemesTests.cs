using System.Linq;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class ThemesTests
    {
        private const int Palettes = 22;
        private const int Tiles = 3;

        private static ThemesFocus List(int palette) => new ThemesFocus(ThemesMode.List, palette, 0);

        private static ThemesFocus Move(ThemesFocus at, int dx, int dy) => ThemesMoves.Move(at, Palettes, Tiles, dx, dy);

        [Fact]
        public void TheListHasTwoColumns()
        {
            Assert.Equal(1, Move(List(0), 1, 0).Palette);
            Assert.Equal(2, Move(List(0), 0, 1).Palette);
            Assert.Equal(0, Move(List(1), -1, 0).Palette);
            Assert.Equal(0, Move(List(0), 0, -1).Palette);
            Assert.Equal(21, Move(List(21), 0, 1).Palette);
        }

        [Fact]
        public void RightFromTheRightColumnEntersAccent()
        {
            var at = Move(List(5), 1, 0);

            Assert.Equal(ThemesMode.Tiles, at.Mode);
            Assert.Equal(0, at.Tile);
            Assert.Equal(5, at.Palette);
        }

        [Fact]
        public void RightFromALoneLastPaletteEntersTheTiles()
        {
            Assert.Equal(ThemesMode.Tiles, ThemesMoves.Move(List(20), 21, Tiles, 1, 0).Mode);
        }

        [Fact]
        public void LeftFromAccentReturnsToTheLastPalette()
        {
            var at = Move(new ThemesFocus(ThemesMode.Tiles, 7, 0), -1, 0);

            Assert.Equal(ThemesMode.List, at.Mode);
            Assert.Equal(7, at.Palette);
        }

        [Fact]
        public void TilesMoveLeftAndRightOnly()
        {
            var accent = new ThemesFocus(ThemesMode.Tiles, 0, 0);

            Assert.Equal(1, Move(accent, 1, 0).Tile);
            Assert.Equal(2, Move(Move(accent, 1, 0), 1, 0).Tile);
            Assert.Equal(2, Move(new ThemesFocus(ThemesMode.Tiles, 0, 2), 1, 0).Tile);
            Assert.Equal(accent, Move(accent, 0, 1));
            Assert.Equal(accent, Move(accent, 0, -1));
        }

        [Fact]
        public void EditingKeepsFocus()
        {
            var editing = new ThemesFocus(ThemesMode.Editing, 3, 1);

            Assert.Equal(editing, Move(editing, -1, 0));
            Assert.Equal(editing, Move(editing, 0, 1));
        }

        private static SettingRow Tile(string label, NagiSettings settings)
        {
            var row = SettingsCatalog.Build(new Palette[0]).SelectMany(g => g.Rows).Single(r => r.Label == label);
            row.Refresh(settings);
            return row;
        }

        private static NagiSettings Step(string label, NagiSettings settings, int by, int times)
        {
            var row = Tile(label, settings);
            for (var i = 0; i < times; i++)
            {
                row.Write(settings, row.Stepped(by));
                row.Refresh(settings);
            }

            return settings;
        }

        [Fact]
        public void TheTilesAreTheSettingsRows()
        {
            Assert.Equal(new[] { "Accent", "Corners", "Motion" }, ThemesScreen.TileRows);
            var settings = new NagiSettings();

            Assert.Equal("18 px", Tile("Corners", settings).ValueText);
            Assert.Equal("From palette", Tile("Accent", settings).ValueText);
            Assert.Equal("Fluid", Tile("Motion", settings).ValueText);
        }

        [Fact]
        public void CornersStepTwoPixelsAndStopAtTheEnds()
        {
            Assert.Equal(12, Step("Corners", new NagiSettings(), -1, 3).Corners);
            Assert.Equal(NagiSettings.MinCorners, Step("Corners", new NagiSettings(), -1, 20).Corners);
            Assert.Equal(NagiSettings.MaxCorners, Step("Corners", new NagiSettings(), 1, 20).Corners);
        }

        [Fact]
        public void AccentAndMotionDoNotWrap()
        {
            Assert.Equal("", Step("Accent", new NagiSettings(), -1, 1).Accent);
            Assert.Equal(SettingsCatalog.Accents.Last().Value, Step("Accent", new NagiSettings(), 1, 20).Accent);
            Assert.Equal(MotionStyle.Reduced, Step("Motion", new NagiSettings(), 1, 10).Motion);
            Assert.Equal(MotionStyle.Fluid, Step("Motion", new NagiSettings(), -1, 1).Motion);
        }

        [Fact]
        public void WithoutAGameThePreviewShowsNagiAndPlainCovers()
        {
            var preview = ThemePreview.Empty;

            Assert.Equal("Nagi", preview.GameName);
            Assert.Null(preview.Art);
            Assert.Equal(7, preview.Covers.Count);
            Assert.True(preview.Covers[0].IsFirst);
            Assert.All(preview.Covers, c => Assert.Null(c.Image));
        }

        [Theory]
        [InlineData(ButtonStyle.Xbox, "A", "B")]
        [InlineData(ButtonStyle.PlayStation, "✕", "◯")]
        public void ThemesHints(ButtonStyle style, string a, string b)
        {
            string Read(HintPlace place) => string.Join(" · ", HintSets.For(place, style).Select(h => h.Key + " " + h.Label));

            Assert.Equal(a + " Apply · " + b + " Back", Read(HintPlace.ThemesList));
            Assert.Equal(a + " Change · " + b + " Back", Read(HintPlace.ThemesTile));
            Assert.Equal(a + " Keep · " + b + " Cancel", Read(HintPlace.ThemesEditing));
        }
    }
}
