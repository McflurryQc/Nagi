using System;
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
    }
}
