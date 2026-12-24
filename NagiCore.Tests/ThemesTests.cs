using System.Linq;
using Nagi.Core;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class ThemesTests
    {
        private const int Palettes = 22;
        private const int Tiles = 7;

        private static ThemesFocus List(int palette) => new ThemesFocus(ThemesMode.List, palette, 0);

        private static ThemesFocus Move(ThemesFocus at, int dx, int dy) => ThemesMoves.Move(at, Palettes, Tiles, dx, dy);

        [Fact]
        public void TheThemeGridHasThreeColumns()
        {
            Assert.Equal(1, Move(List(0), 1, 0).Palette);
            Assert.Equal(3, Move(List(0), 0, 1).Palette);
            Assert.Equal(0, Move(List(1), -1, 0).Palette);
            Assert.Equal(0, Move(List(0), 0, -1).Palette);
            Assert.Equal(21, Move(List(21), 0, 1).Palette);
        }

        [Fact]
        public void ThemeGridAndCustomizeTilesHaveSeparateNavigation()
        {
            Assert.Equal(List(5), Move(List(5), 1, 0));
            var accent = new ThemesFocus(ThemesMode.Tiles, 7, 0);
            var blur = Move(accent, 0, 1);
            Assert.Equal(3, blur.Tile);
            Assert.Equal(ThemesMode.Picker, Move(blur, -1, 0).Mode);
            Assert.Equal(accent, Move(blur, 0, -1));
            var veil = Move(blur, 1, 0);
            Assert.Equal(4, veil.Tile);
            Assert.Equal(ThemesMode.Picker, Move(accent, -1, 0).Mode);
            var shuffle = Move(veil, 1, 0);
            Assert.Equal(5, shuffle.Tile);
            Assert.Equal(1, Move(veil, 0, -1).Tile);
            Assert.Equal(2, Move(shuffle, 0, -1).Tile);
            Assert.Equal(shuffle, Move(shuffle, 1, 0));
            var done = Move(shuffle, 0, 1);
            Assert.Equal(6, done.Tile);
            Assert.Equal(done, Move(blur, 0, 1));
            Assert.Equal(done, Move(veil, 0, 1));
            Assert.Equal(veil, Move(done, 0, -1));
            Assert.Equal(ThemesMode.Picker, Move(done, -1, 0).Mode);
            Assert.Equal(done, Move(done, 1, 0));
            Assert.Equal(done, Move(done, 0, 1));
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
            Assert.Equal(new[] { "Accent", "Corners", "Motion" }, ThemesScreen.TileRows.Select(Words.English));
            var settings = new NagiSettings();

            Assert.Equal("18 px", Tile("Corners", settings).ValueText);
            Assert.Equal("From theme", Tile("Accent", settings).ValueText);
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
        public void WithoutAGameThePreviewHasNoGameDetailsOrCovers()
        {
            var preview = ThemePreview.Empty;

            Assert.Equal("Nagi", preview.GameName);
            Assert.Null(preview.Info);
            Assert.Null(preview.Art);
            Assert.Empty(preview.Covers);
        }

        [Fact]
        public void EmptyGridPreviewKeepsItsLayoutAndMessage()
        {
            var layout = new HomeShelfLayout(HomeLayout.VerticalGrid, false);
            var preview = new ThemePreview(null, new HomeGame[0], new ShelfTab[0], "Empty", layout: layout);
            Assert.Empty(preview.Covers);
            Assert.True(preview.Layout.IsGrid);
            Assert.Equal("Empty", preview.EmptyMessage);
            Assert.Null(preview.Info);
        }

        [Theory]
        [InlineData(false, 12)]
        [InlineData(true, 9)]
        public void GridPreviewKeepsTheSelectedRowAndShape(bool square, int visible)
        {
            var games = Enumerable.Range(0, 30).Select(i => new HomeGame(new Game(i.ToString()), _ => null)).ToArray();
            var layout = new HomeShelfLayout(HomeLayout.VerticalGrid, square);
            var preview = new ThemePreview(games[12], games, new ShelfTab[0], null, layout: layout, firstVisible: 12);
            Assert.Equal(visible, preview.Covers.Count);
            Assert.True(preview.Covers.First().IsSelected);
            Assert.Same(games[12], preview.Covers.First().Game);
            var top = new ThemePreview(games[29], games, new ShelfTab[0], null, layout: new HomeShelfLayout(HomeLayout.TopShelf, square));
            Assert.True(top.Layout.IsTop);
            Assert.True(top.Covers.Last().IsSelected);
            Assert.True(top.CoverOffset < 0);
        }

        [Fact]
        public void SpotlightPreviewKeepsTheSelectedGameBetweenItsNeighbours()
        {
            var games = Enumerable.Range(0, 10).Select(i => new HomeGame(new Game(i.ToString()), _ => null)).ToArray();
            var layout = new HomeShelfLayout(HomeLayout.LeftShelf, false);
            var preview = new ThemePreview(games[3], games, new ShelfTab[0], null, layout: layout);
            Assert.Equal(games.Skip(1).Take(6), preview.Covers.Select(cover => cover.Game));
            Assert.True(preview.Covers[2].IsSelected);
            Assert.Equal(0, preview.CoverOffset);
        }

        [Fact]
        public void PreviewHighlightsTheSelectedGameInItsActualShelf()
        {
            var first = new HomeGame(new Game("First"), _ => null);
            var selected = new HomeGame(new Game("Selected"), _ => null);
            var preview = new ThemePreview(selected, new[] { first, selected }, new ShelfTab[0], null);

            Assert.Same(selected, preview.Info);
            Assert.Equal(new[] { first, selected }, preview.Covers.Select(cover => cover.Game));
            Assert.False(preview.Covers[0].IsSelected);
            Assert.True(preview.Covers[1].IsSelected);
        }

        [Theory]
        [InlineData(ButtonStyle.Xbox, "A", "B", "X")]
        [InlineData(ButtonStyle.PlayStation, "✕", "◯", "▢")]
        public void ThemesHints(ButtonStyle style, string a, string b, string x)
        {
            string Read(HintPlace place) => string.Join(" · ", HintSets.For(place, style).Select(h => h.Key + " " + h.Label));

            Assert.Equal(a + " Choose · " + b + " Back", Read(HintPlace.ThemesList));
            Assert.Equal(a + " Use · " + b + " Back", Read(HintPlace.WallpaperPicker));
            Assert.Equal(a + " Change · " + x + " Done · " + b + " Wallpapers", Read(HintPlace.ThemesTile));
            var finish = HintSets.For(HintPlace.ThemesTile, style, action: "NagiCoreTextDone");
            Assert.Equal(a + " Done · " + b + " Wallpapers", string.Join(" · ", finish.Select(h => h.Key + " " + h.Label)));
            Assert.Equal(a + " Keep · " + b + " Cancel", Read(HintPlace.ThemesEditing));
        }
    }
}
