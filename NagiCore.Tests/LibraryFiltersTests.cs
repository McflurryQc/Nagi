using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Media;
using Nagi.Core;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class LibraryFiltersTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TwentyFiveFullscreenPresetsStayInOrderAndDoNotWrap(bool home)
        {
            var presets = Enumerable.Range(1, 25).Select(i => Preset("Long personal preset number " + i)).ToArray();
            var tabs = LibraryFilters.BuildTabs(TabSource.Playnite, home, presets, NoWords).ToList();
            Assert.Equal(presets, tabs.Skip(1).Select(t => t.Preset));
            Assert.Equal(25, LibraryFilters.Step(25, tabs.Count, 1));
            Assert.Equal(0, LibraryFilters.Step(0, tabs.Count, -1));
        }

        [Fact]
        public void OnlyAnEmptyCollectionOffersManageAndOpensOncePerPress()
        {
            var model = new LibraryModel(null);
            var opens = 0;
            model.Selector.Connect(null, () => { }, () => opens++);
            var chip = new FilterChip("list", "Games", ShelfSelector.EmptyTitleKey(Guid.NewGuid()), null, null);
            chip.UseCollectionIcon(4);
            bool Confirm(InputKind kind) => model.Selector.HandleEmptyCollection(
                new NagiInput(PadButton.A, NagiAction.Confirm, kind, InputSource.Controller));

            model.ShowResults(0, chip, filteredOut: false);
            Assert.Same(chip, model.Selector.EmptyCollection);
            Assert.True(Confirm(InputKind.Press));
            Assert.True(Confirm(InputKind.Release));
            Assert.Equal(1, opens);

            model.ShowResults(0, chip, filteredOut: true);
            Assert.Null(model.Selector.EmptyCollection);
            Assert.Equal("Nothing matches this filter", model.EmptyMessage);
            Assert.False(Confirm(InputKind.Press));

            model.ShowResults(1, chip, filteredOut: false);
            Assert.Null(model.EmptyMessage);
            Assert.False(Confirm(InputKind.Press));
            Assert.Equal(1, opens);
        }

        [Fact]
        public void CollectionCountIsIndependentOfTheTrimmedLabel()
        {
            var chip = new FilterChip("list", "A very long name", "NagiCoreTextEmptyList", null, _ => { });
            chip.UseCollectionIcon(14);
            chip.Count = 0;
            Assert.Equal("A very long name", chip.Text);
            Assert.Equal(" · 0", chip.PersonalCount);
            chip.Count = 257;
            Assert.Equal(" · 257", chip.PersonalCount);
        }

        [Fact]
        public void CollectionIntersectionPreservesTheLibraryOrderAndIndependentFilters()
        {
            var games = new[] { new Game("A"), new Game("B"), new Game("C") };
            var ids = new HashSet<Guid> { games[2].Id, games[0].Id };
            var include = PersonalGames.Restrict(ids, item => item != games[0]);
            Assert.Equal(games[2], Assert.Single(games, g => include(g)));
            var all = PersonalGames.Restrict(ids, null);
            Assert.Equal(new[] { games[0], games[2] }, games.Where(g => all(g)));
            Assert.False(all(null));
        }

        [Fact]
        public void BuiltInChipsComeInOrderWithTheirFilters()
        {
            var chips = BuiltInChips(c => { }).ToList();

            Assert.Equal(new[] { "All", "Installed", "Favorites", "Unplayed" }, chips.Select(c => c.Label));
            Assert.True(chips[1].Preset.Settings.IsInstalled);
            Assert.True(chips[2].Preset.Settings.Favorite);
            Assert.Contains((int)PlaytimeCategory.NotPlayed, chips[3].Preset.Settings.PlayTime.Values);
            Assert.Equal("Nothing installed", chips[1].EmptyMessage);
        }

        [Fact]
        public void BuiltInChipsCarryNoSortAndNoId()
        {
            foreach (var chip in BuiltInChips(c => { }))
            {
                Assert.Equal(Guid.Empty, chip.Preset.Id);
                Assert.Null(chip.Preset.SortingOrder);
                Assert.Null(chip.Preset.SortingOrderDirection);
            }
        }

        [Fact]
        public void ChipTextShowsTheCountOnceKnown()
        {
            var chip = BuiltInChips(c => { }).First();
            Assert.Equal("All", chip.Text);

            chip.Count = 412;

            Assert.Equal("All · 412", chip.Text);
        }

        [Fact]
        public void PickingRunsTheChipsAction()
        {
            FilterChip picked = null;
            var chip = BuiltInChips(c => picked = c).ElementAt(2);

            chip.Pick.Execute(null);

            Assert.Same(chip, picked);
        }

        [Fact]
        public void SavedPresetsMatchAnExistingIdOrTheCriteriaOfABuiltIn()
        {
            var chips = BuiltInChips(_ => { }).ToList();
            var custom = new FilterPreset
            {
                Id = Guid.NewGuid(),
                Name = "Installed",
                Settings = new FilterPresetSettings { IsInstalled = true, Favorite = true }
            };

            IEnumerable<string> Names(string key) => key == "LOCAllGames" ? new[] { "All games" }
                : key == "LOCGameIsInstalledTitle" ? new[] { "Installés" } : Enumerable.Empty<string>();

            Assert.Same(chips[0], LibraryFilters.FindPresetChip(chips, new FilterPreset { Name = "All games" }, Names));
            Assert.Same(chips[1], LibraryFilters.FindPresetChip(chips, new FilterPreset
            {
                Name = "Installés",
                Settings = new FilterPresetSettings { IsInstalled = true }
            }, Names));
            Assert.Null(LibraryFilters.FindPresetChip(chips, custom, Names));
            Assert.Null(LibraryFilters.FindPresetChip(chips, new FilterPreset { Name = "Recently played" }, Names));

            var saved = LibraryFilters.Chip(new GameTab(custom.Id.ToString(), custom.Name, custom), _ => { });
            chips.Add(saved);
            Assert.Same(saved, LibraryFilters.FindPresetChip(chips, custom, Names));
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
            Assert.Equal(new[] { "Recent" }, LibraryFilters.NamesOf("JumpBackIn", "Recent", Lookup));
            Assert.Equal(new[] { "All", "All games" }, LibraryFilters.NamesOf("All", "All", k => null));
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
            Assert.Equal(new[] { "Tous" }, words["LOCAllGames"]);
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
            var names = BuiltInChips(c => { }).SelectMany(c => LibraryFilters.NamesOf(c.Key, c.Label, Lookup));
            var presets = new[] { Preset("Tous"), Preset("Installés"), Preset("Récents"), Preset("Applications") };

            Assert.Equal(new[] { "Récents", "Applications" }, LibraryFilters.WithoutNames(presets, names).Select(p => p.Name));
        }

        [Theory]
        [InlineData(true, "JumpBackIn", "Recent")]
        [InlineData(false, "All", "All")]
        public void NagiModeUsesOnlyTheBuiltIns(bool home, string firstKey, string firstLabel)
        {
            var tabs = LibraryFilters.BuildTabs(TabSource.Nagi, home, new[] { Preset("Backlog") }, NoWords).ToList();

            Assert.Equal(new[] { firstKey, "Installed", "Favorites", "NeverPlayed" }, tabs.Select(t => t.Key));
            Assert.Equal(new[] { firstLabel, "Installed", "Favorites", "Unplayed" }, tabs.Select(t => t.Label));
            Assert.All(tabs, t => Assert.Null(t.Preset));
        }

        [Theory]
        [InlineData("en", "All")]
        [InlineData("fr", "Tous")]
        public void BuiltInPresetAliasesSurviveLanguageChanges(string language, string label)
        {
            Words.Use(language);
            try
            {
                var custom = Preset("NagiCoreTextAll");
                var tabs = LibraryFilters.BuildTabs(TabSource.Playnite, false,
                    new[] { Preset("All"), Preset("Tous"), custom }, NoWords).ToList();
                Assert.Equal(new[] { label, custom.Name }, tabs.Select(tab => LibraryFilters.Chip(tab, _ => { }).Label));
                Assert.Same(custom, tabs[1].Preset);
            }
            finally { Words.Use("en"); }
        }

        [Theory]
        [InlineData(true, "Recent", "Recently Played", "LOCQuickFilterRecentlyPlayed")]
        [InlineData(false, "All", "All Games", "LOCQuickFilterAllGames")]
        public void PlayniteModeKeepsMarkedPresetsInOrderAndDropsClashesWithTheFirstTab(
            bool home, string first, string playniteLabel, string resource)
        {
            var backlog = Preset("Backlog");
            var installed = Preset("Installed");
            var presets = new[] { backlog, Preset(first.ToUpperInvariant()), Preset(playniteLabel), Preset("Unmarked", false), installed };
            var tabs = LibraryFilters.BuildTabs(TabSource.Playnite, home, presets,
                key => key == resource ? new[] { playniteLabel } : NoWords(key)).ToList();

            Assert.Equal(new[] { first, "Backlog", "Installed" }, tabs.Select(t => t.Label));
            Assert.Equal(new[] { backlog, installed }, tabs.Skip(1).Select(t => t.Preset));
        }

        [Theory]
        [InlineData(true, "Récents")]
        [InlineData(false, "Tous")]
        public void PlayniteModeDropsAPresetNamedLikeTheFirstTabInFrench(bool home, string french)
        {
            var tabs = LibraryFilters.BuildTabs(TabSource.Playnite, home, new[] { Preset(french), Preset("Backlog") }, NoWords);

            Assert.Equal("Backlog", tabs.Skip(1).Single().Label);
        }

        [Theory]
        [InlineData(true, "Recent")]
        [InlineData(false, "All")]
        public void PlayniteModeFallsBackOnlyWhenNoPresetsAreMarked(bool home, string first)
        {
            var unmarked = new[] { Preset("Backlog", false) };
            var clashes = new[] { Preset(first) };

            Assert.Equal(new[] { first, "Installed", "Favorites", "Unplayed" },
                LibraryFilters.BuildTabs(TabSource.Playnite, home, unmarked, NoWords).Select(t => t.Label));
            Assert.Equal(new[] { first },
                LibraryFilters.BuildTabs(TabSource.Playnite, home, clashes, NoWords).Select(t => t.Label));
        }

        [Fact]
        public void FirstAndCurrentChipsStayVisibleWithNoGames()
        {
            var chips = BuiltInChips(c => { }).ToList();
            var visible = new ObservableCollection<FilterChip>(chips);
            chips[0].Count = 0;
            chips[1].Count = 0;
            chips[2].Count = 0;
            chips[3].Count = 228;

            LibraryFilters.UpdateVisible(chips, visible, chips[1], c => c.Count);
            Assert.Equal(new[] { "All · 0", "Installed · 0", "Unplayed · 228" }, visible.Select(c => c.Text));

            LibraryFilters.UpdateVisible(chips, visible, chips[3], c => c.Count);
            Assert.Equal(new[] { "All", "Unplayed" }, visible.Select(c => c.Label));

            chips[2].Count = 1;
            LibraryFilters.UpdateVisible(chips, visible, chips[3], c => c.Count);
            Assert.Equal(new[] { "All", "Favorites", "Unplayed" }, visible.Select(c => c.Label));
        }

        [Fact]
        public void APresetChipWithoutAnIconKeepsItsName()
        {
            var chip = LibraryFilters.Chip(new GameTab("1", "Backlog", Preset("Backlog")), c => { });
            chip.ShowIcon(null, key => Geometry.Empty);

            chip.Labels = SectionLabels.Icon;

            Assert.Null(chip.Icon);
            Assert.Equal(SectionLabels.Text, chip.Labels);
        }

        [Fact]
        public void APresetChipWithAnIconFollowsPresetLabelsAndShowsItsCount()
        {
            var chip = LibraryFilters.Chip(new GameTab("1", "Steam", Preset("Steam")), c => { });
            chip.ShowIcon("NagiPlatformSteam", key => Geometry.Empty);
            Assert.False(chip.IconIsOutline);
            Assert.Null(chip.CountText);

            chip.Labels = SectionLabels.Icon;
            chip.Count = 120;

            Assert.Same(Geometry.Empty, chip.Icon);
            Assert.Equal(SectionLabels.Icon, chip.Labels);
            Assert.Equal("120", chip.CountText);
            Assert.Equal("Steam · 120", chip.Text);
        }

        [Fact]
        public void ThePcIconIsDrawnAsAnOutline()
        {
            var chip = LibraryFilters.Chip(new GameTab("1", "PC", Preset("PC")), c => { });
            chip.ShowIcon(PlatformBadge.PcIcon, key => Geometry.Empty);
            Assert.True(chip.IconIsOutline);
        }

        [Theory]
        [InlineData(TabSource.Playnite, SectionLabels.Icon, SectionLabels.Icon)]
        [InlineData(TabSource.Playnite, SectionLabels.TextAndIcon, SectionLabels.TextAndIcon)]
        [InlineData(TabSource.Nagi, SectionLabels.Icon, SectionLabels.Text)]
        public void PresetLabelsOnlyCountWithPlaynitesPresets(TabSource source, SectionLabels chosen, SectionLabels shown) =>
            Assert.Equal(shown, new NagiSettings { TabSource = source, PresetLabels = chosen }.ShownPresetLabels);

        private static IEnumerable<FilterChip> BuiltInChips(Action<FilterChip> pick) =>
            LibraryFilters.BuildTabs(TabSource.Nagi, false, Enumerable.Empty<FilterPreset>(), NoWords)
                .Select(tab => LibraryFilters.Chip(tab, pick));

        private static IEnumerable<string> NoWords(string key) => Enumerable.Empty<string>();

        private static FilterPreset Preset(string name, bool fullscreen = true) =>
            new FilterPreset { Id = Guid.NewGuid(), Name = name, ShowInFullscreeQuickSelection = fullscreen };
    }
}
