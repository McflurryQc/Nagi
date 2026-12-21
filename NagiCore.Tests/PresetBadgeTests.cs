using System;
using System.Collections.Generic;
using Nagi.Core;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class PresetBadgeTests
    {
        private static readonly Guid SteamLibrary = Guid.NewGuid();
        private static readonly Guid XboxLibrary = Guid.NewGuid();
        private static readonly Guid EpicSource = Guid.NewGuid();
        private static readonly Guid GogSource = Guid.NewGuid();
        private static readonly Guid Ps5 = Guid.NewGuid();
        private static readonly Guid Switch2 = Guid.NewGuid();
        private static readonly Guid Windows = Guid.NewGuid();
        private static readonly Guid Gone = Guid.NewGuid();

        private static readonly Dictionary<Guid, string> Libraries = new Dictionary<Guid, string>
        {
            { SteamLibrary, "Steam" }, { XboxLibrary, "Xbox" }
        };

        private static readonly Dictionary<Guid, string> Sources = new Dictionary<Guid, string>
        {
            { EpicSource, "Epic" }, { GogSource, "GOG" }
        };

        private static readonly Dictionary<Guid, Platform> Platforms = new Dictionary<Guid, Platform>
        {
            { Ps5, new Platform { SpecificationId = "sony_playstation5", Name = "PlayStation 5" } },
            { Switch2, new Platform { SpecificationId = "nintendo_switch_2", Name = "Nintendo Switch 2" } },
            { Windows, new Platform { SpecificationId = "pc_windows", Name = "PC (Windows)" } }
        };

        private static string KeyFor(string name, FilterPresetSettings settings = null) =>
            PresetBadge.KeyFor(new FilterPreset { Name = name, Settings = settings },
                id => Libraries.TryGetValue(id, out var n) ? n : null,
                id => Sources.TryGetValue(id, out var n) ? n : null,
                id => Platforms.TryGetValue(id, out var p) ? p : null);

        private static IdItemFilterItemProperties Ids(params Guid[] ids) => new IdItemFilterItemProperties { Ids = new List<Guid>(ids) };

        [Fact]
        public void ASingleLibraryGivesItsStore() =>
            Assert.Equal("NagiPlatformSteam", KeyFor("My PC games", new FilterPresetSettings { Library = Ids(SteamLibrary) }));

        [Fact]
        public void ASingleSourceGivesItsStore() =>
            Assert.Equal("NagiPlatformEpicGames", KeyFor("Free stuff", new FilterPresetSettings { Source = Ids(EpicSource) }));

        [Fact]
        public void ASinglePlatformGivesItsConsoleOrThePc()
        {
            Assert.Equal("NagiPlatformPlaystation", KeyFor("Couch", new FilterPresetSettings { Platform = Ids(Ps5) }));
            Assert.Equal("NagiPlatformSwitch", KeyFor("Handheld", new FilterPresetSettings { Platform = Ids(Switch2) }));
            Assert.Equal(PlatformBadge.PcIcon, KeyFor("Desk", new FilterPresetSettings { Platform = Ids(Windows) }));
        }

        [Fact]
        public void TheLibraryComesBeforeTheSourceAndThePlatform() =>
            Assert.Equal("NagiPlatformSteam", KeyFor("Mixed",
                new FilterPresetSettings { Library = Ids(SteamLibrary), Source = Ids(GogSource), Platform = Ids(Ps5) }));

        [Fact]
        public void SeveralIdsOrAMissingOneMatchNothing()
        {
            Assert.Null(KeyFor("Stores", new FilterPresetSettings { Source = Ids(EpicSource, GogSource) }));
            Assert.Null(KeyFor("Old", new FilterPresetSettings { Source = Ids(Gone) }));
            Assert.Equal("NagiPlatformSteam", KeyFor("Steam", new FilterPresetSettings { Library = Ids(Gone) }));
        }

        [Fact]
        public void AStoreWithoutAnIconGivesWayToTheNextFilter() =>
            Assert.Equal("NagiPlatformGog", KeyFor("Mine",
                new FilterPresetSettings { Library = Ids(XboxLibrary), Source = Ids(GogSource) }));

        [Fact]
        public void TheFilterComesBeforeTheName() =>
            Assert.Equal("NagiPlatformGog", KeyFor("Steam", new FilterPresetSettings { Source = Ids(GogSource) }));

        [Theory]
        [InlineData("Steam", "NagiPlatformSteam")]
        [InlineData("epic games store", "NagiPlatformEpicGames")]
        [InlineData("GOG Galaxy", "NagiPlatformGog")]
        [InlineData("EA app", "NagiPlatformEa")]
        [InlineData("Ubisoft Connect", "NagiPlatformUbisoft")]
        [InlineData("Battle.net", "NagiPlatformBattlenet")]
        [InlineData("itch.io", "NagiPlatformItchio")]
        [InlineData("PlayStation", "NagiPlatformPlaystation")]
        [InlineData("Nintendo Switch 2", "NagiPlatformSwitch")]
        [InlineData(" PC ", "NagiIconMonitor")]
        [InlineData("Epic adventures", null)]
        [InlineData("Steam Deck verified", null)]
        [InlineData("Xbox", null)]
        [InlineData("Backlog", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void TheNameMatchesAWholeStoreOrConsoleName(string name, string expected) =>
            Assert.Equal(expected, KeyFor(name, new FilterPresetSettings()));

        [Fact]
        public void APresetWithoutSettingsGoesByItsName() =>
            Assert.Equal("NagiPlatformBattlenet", KeyFor("Blizzard"));

        [Fact]
        public void NoPresetHasNoIcon() =>
            Assert.Null(PresetBadge.KeyFor(null, null, null, null));
    }
}
