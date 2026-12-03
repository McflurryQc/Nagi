using System;
using System.Collections.Generic;
using System.Linq;
using Nagi.Core;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class LibraryFiltersTests
    {
        [Fact]
        public void BuiltInChipsComeInOrderWithTheirFilters()
        {
            var chips = LibraryFilters.BuiltIn(c => { }).ToList();

            Assert.Equal(new[] { "All", "Installed", "Favorites", "Never played" }, chips.Select(c => c.Label));
            Assert.True(chips[1].Preset.Settings.IsInstalled);
            Assert.True(chips[2].Preset.Settings.Favorite);
            Assert.Contains((int)PlaytimeCategory.NotPlayed, chips[3].Preset.Settings.PlayTime.Values);
            Assert.Equal("Nothing installed", chips[1].EmptyMessage);
        }

        [Fact]
        public void BuiltInChipsCarryNoSortAndNoId()
        {
            foreach (var chip in LibraryFilters.BuiltIn(c => { }))
            {
                Assert.Equal(Guid.Empty, chip.Preset.Id);
                Assert.Null(chip.Preset.SortingOrder);
                Assert.Null(chip.Preset.SortingOrderDirection);
            }
        }

        [Fact]
        public void ChipTextShowsTheCountOnceKnown()
        {
            var chip = LibraryFilters.BuiltIn(c => { }).First();
            Assert.Equal("All", chip.Text);

            chip.Count = 412;

            Assert.Equal("All · 412", chip.Text);
        }

        [Fact]
        public void PickingRunsTheChipsAction()
        {
            FilterChip picked = null;
            var chip = LibraryFilters.BuiltIn(c => picked = c).ElementAt(2);

            chip.Pick.Execute(null);

            Assert.Same(chip, picked);
        }

        [Theory]
        [InlineData(0, -1, 0)]
        [InlineData(0, 1, 1)]
        [InlineData(5, 1, 5)]
        [InlineData(3, -1, 2)]
        public void StepStopsAtTheEnds(int current, int by, int expected) =>
            Assert.Equal(expected, LibraryFilters.Step(current, 6, by));

        [Fact]
        public void PresetsNamedLikeABuiltInAreLeftOut()
        {
            var presets = new[] { Preset("Favorites"), Preset(" all "), Preset("FAVORIS"), Preset("Recently played"), Preset(null) };

            var kept = LibraryFilters.WithoutNames(presets, new[] { "All", "Favorites", "Favoris" });

            Assert.Equal(new[] { "Recently played", null }, kept.Select(p => p.Name));
        }

        [Fact]
        public void BuiltInsGoByTheirLabelAndPlaynitesWords()
        {
            var words = new Dictionary<string, string[]>
            {
                { "LOCQuickFilterFavorites", new[] { "Favorites", "Favoris" } },
                { "LOCGameFavoriteTitle", new[] { "LOCGameFavoriteTitle" } }
            };
            IEnumerable<string> Lookup(string key) => words.TryGetValue(key, out var found) ? found : new[] { key };

            Assert.Equal(new[] { "Favorites", "Favorites", "Favoris" }, LibraryFilters.NamesOf("Favorites", "Favorites", Lookup));
            Assert.Equal(new[] { "Jump back in" }, LibraryFilters.NamesOf("JumpBackIn", "Jump back in", Lookup));
            Assert.Equal(new[] { "All" }, LibraryFilters.NamesOf("All", "All", k => null));
        }

        [Fact]
        public void PlaynitesTranslationsGiveEveryLanguagesWordForAKey()
        {
            const string french = "<ResourceDictionary>\n" +
                "    <sys:String x:Key=\"LOCQuickFilterAllGames\">Tous</sys:String>\n" +
                "    <sys:String x:Key=\"LOCGameIsInstalledTitle\">Installés</sys:String>\n" +
                "    <sys:String x:Key=\"LOCAllGames\">Tous</sys:String>\n" +
                "</ResourceDictionary>";
            const string german = "<sys:String x:Key=\"LOCQuickFilterAllGames\">Alle &amp; mehr</sys:String>" +
                "<sys:String x:Key=\"LOCGameIsInstalledTitle\"></sys:String>";

            var words = PlayniteWords.In(new[] { french, german, null }, LibraryFilters.PlayniteResourceKeys);

            Assert.Equal(new[] { "Tous", "Alle & mehr" }, words["LOCQuickFilterAllGames"]);
            Assert.Equal(new[] { "Installés" }, words["LOCGameIsInstalledTitle"]);
            Assert.False(words.ContainsKey("LOCAllGames"));
        }

        [Fact]
        public void PresetsNamedInAnotherLanguageOfPlayniteAreLeftOut()
        {
            var shipped = PlayniteWords.In(new[]
            {
                "<sys:String x:Key=\"LOCQuickFilterAllGames\">Tous</sys:String>" +
                "<sys:String x:Key=\"LOCGameIsInstalledTitle\">Installés</sys:String>"
            }, LibraryFilters.PlayniteResourceKeys);
            IEnumerable<string> Lookup(string key) => shipped.TryGetValue(key, out var found) ? found : Enumerable.Empty<string>();
            var names = LibraryFilters.BuiltIn(c => { }).SelectMany(c => LibraryFilters.NamesOf(c.Key, c.Label, Lookup));
            var presets = new[] { Preset("Tous"), Preset("Installés"), Preset("Récents"), Preset("Applications") };

            Assert.Equal(new[] { "Récents", "Applications" }, LibraryFilters.WithoutNames(presets, names).Select(p => p.Name));
        }

        private static FilterPreset Preset(string name) => new FilterPreset { Id = Guid.NewGuid(), Name = name };
    }
}
