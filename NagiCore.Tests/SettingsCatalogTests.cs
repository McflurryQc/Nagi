using System.Linq;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class SettingsCatalogTests
    {
        private static SettingRow Row(string label) =>
            SettingsCatalog.Build(new Palette[0]).SelectMany(g => g.Rows).Single(r => r.Label == label);

        [Fact]
        public void TheGroupsComeInTheSpecsOrder()
        {
            var names = SettingsCatalog.Build(new Palette[0]).Select(g => g.Name);

            Assert.Equal(new[] { "Look", "Top bar", "Home", "Library", "Games", "Friends", "Store", "Controls", "Sound", "About" }, names);
        }

        [Fact]
        public void TopBarSwitchesAreIndependentAndResetToOn()
        {
            var rows = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Top bar").Rows;
            Assert.Equal(new[] { "Show Friends", "Show Achievements", "Show Store", "Show Activity" }, rows.Select(row => row.Label));
            var settings = new NagiSettings();

            foreach (var row in rows)
            {
                Assert.Equal(true, row.DefaultValue);
                row.Refresh(settings);
                Assert.True(row.IsOn);
                row.Write(settings, row.Activated());

                Assert.All(rows.Where(other => other != row), other => Assert.Equal(true, other.ValueIn(settings)));
                Assert.Equal(false, row.ValueIn(settings));
                row.Write(settings, row.DefaultValue);
                Assert.Equal(true, row.ValueIn(settings));
            }
        }

        [Fact]
        public void SoundHasSeparateControlsForGameMusicAndItsVolume()
        {
            var sound = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Sound");
            var music = sound.Rows.Single(r => r.Key == "Game music");
            var volume = sound.Rows.Single(r => r.Key == "Game music volume");
            var settings = new NagiSettings();
            music.Refresh(settings);
            volume.Refresh(settings);

            Assert.True(music.IsOn);
            Assert.True(volume.IsSlider);
            Assert.Equal(0, volume.Min);
            Assert.Equal(100, volume.Max);
            Assert.Equal("50%", volume.ValueText);

            volume.Write(settings, volume.Stepped(-1));
            music.Write(settings, music.Activated());
            Assert.False(settings.GameMusic);
            Assert.Equal(45, settings.GameMusicVolume);
        }

        [Fact]
        public void SteamProfileSwitchesStartOffAndWorkIndependently()
        {
            var rows = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Friends").Rows;
            var identity = rows.Single(r => r.Key == "Use Steam avatar and name");
            var ring = rows.Single(r => r.Key == "Show Steam status ring");
            var settings = new NagiSettings();
            Assert.Equal(false, identity.ValueIn(settings));
            Assert.Equal(false, ring.ValueIn(settings));
            ring.Write(settings, true);
            Assert.True(settings.ShowSteamStatusRing);
            Assert.False(settings.UseSteamProfile);
            identity.Write(settings, true);
            ring.Write(settings, false);
            Assert.True(settings.UseSteamProfile);
            Assert.False(settings.ShowSteamStatusRing);
        }

        [Fact]
        public void TheGamesGroupListsTimelineAfterPlayersOnline()
        {
            var games = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Games");

            Assert.Equal(new[] { "HowLongToBeat times", "Players online", "Timeline", "Pause games on Guide", "SteamGridDB key" }, games.Rows.Select(r => r.Label));
        }

        [Fact]
        public void TheStoreGroupHoldsCurrencyBothKeysAndKeyshopPrices()
        {
            var store = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Store");
            var settings = new NagiSettings();
            foreach (var row in store.Rows) row.Refresh(settings);

            Assert.Equal(new[] { "Currency", "GG.deals key", "IsThereAnyDeal key", "Keyshop prices" }, store.Rows.Select(r => r.Label));
            Assert.Equal("No key", store.Rows[1].ValueText);
            Assert.Equal("No key", store.Rows[2].ValueText);
            Assert.True(settings.KeyshopPrices);
        }

        [Fact]
        public void AKeyRowShowsTheLastFourCharactersOrTheRefusal()
        {
            var refused = false;
            var gg = SettingsCatalog.Build(new Palette[0], keyRefused: p => p == SecretPurpose.GgDeals && refused)
                .SelectMany(g => g.Rows).Single(r => r.Label == "GG.deals key");
            var settings = new NagiSettings { GgDealsKey = Secret.Protect("0123456789AB12", SecretPurpose.GgDeals) };

            gg.Refresh(settings);
            Assert.Equal("Key added (…AB12)", gg.ValueText);
            Assert.DoesNotContain("0123456789", gg.ValueText);

            refused = true;
            gg.Refresh(settings);
            Assert.Equal("GG.deals didn't accept the key", gg.ValueText);

            gg.Write(settings, null);
            Assert.Equal("", settings.GgDealsKey);
            gg.Refresh(settings);
            Assert.Equal("No key", gg.ValueText);
        }

        [Fact]
        public void AKeySealedForAnotherServiceCountsAsNone()
        {
            var itad = Row("IsThereAnyDeal key");
            itad.Refresh(new NagiSettings { IsThereAnyDealKey = Secret.Protect("abcd1234", SecretPurpose.GgDeals) });
            Assert.Equal("No key", itad.ValueText);
        }

        [Fact]
        public void CurrencyFollowsWindowsRegionUntilAnotherCountryIsChosen()
        {
            var currency = Row("Currency");
            var settings = new NagiSettings();
            Assert.Equal("", settings.StoreCountry);
            Assert.Equal(StoreCurrencies.For("", StoreCurrencies.WindowsRegion()).Country, currency.ValueIn(settings));
            settings.StoreCountry = "JP";
            currency.Refresh(settings);
            Assert.Equal("Japan · Japanese yen", currency.ValueText);
            Assert.Equal(StoreCurrencies.All.Length, currency.Options.Count());
            currency.Write(settings, StoreCurrencies.For("", StoreCurrencies.WindowsRegion()).Country);
            Assert.Equal("", settings.StoreCountry);
        }

        [Fact]
        public void AboutCarriesTheVersionAndALinkThatIsNeverAChangedSetting()
        {
            var about = SettingsCatalog.Build(new Palette[0], "0.1.0").Single(g => g.About != null);
            var link = about.Rows.Single();
            link.Refresh(new NagiSettings());

            Assert.Equal("About", about.Name);
            Assert.Equal("Version 0.1.0", about.About.Version);
            Assert.True(link.IsLink);
            Assert.Equal("github.com/McflurryQc/Nagi", link.ValueText);
            Assert.False(link.IsChanged);
            Assert.Null(link.Stepped(1));
        }

        [Fact]
        public void EveryRowHasADescription()
        {
            Assert.All(SettingsCatalog.Build(new Palette[0]).SelectMany(g => g.Rows), r => Assert.False(string.IsNullOrWhiteSpace(r.Description)));
        }

        [Fact]
        public void ASwitchFlipsWithAAndTurnsOffWithLeft()
        {
            var clock = Row("Clock");
            clock.Refresh(new NagiSettings());

            Assert.True(clock.IsOn);
            Assert.False(clock.IsChanged);
            Assert.Equal(false, clock.Activated());
            Assert.Equal(false, clock.Stepped(-1));
            Assert.Equal(true, clock.Stepped(1));
        }

        [Fact]
        public void AChangedChoiceShowsItsDotAndResetsToItsDefault()
        {
            var motion = Row("Motion");
            motion.Refresh(new NagiSettings { Motion = MotionStyle.Snappy });

            Assert.True(motion.IsChanged);
            Assert.Equal("Snappy", motion.ValueText);
            Assert.Equal(MotionStyle.Fluid, motion.DefaultValue);

            var settings = new NagiSettings { Motion = MotionStyle.Snappy };
            motion.Write(settings, motion.DefaultValue);
            motion.Refresh(settings);
            Assert.False(motion.IsChanged);
        }

        [Fact]
        public void AChoiceStopsAtItsEndsWithArrowsAndComesRoundWithA()
        {
            var style = Row("Button style");
            style.Refresh(new NagiSettings { ButtonStyle = ButtonStyle.Nintendo });

            Assert.Equal(ButtonStyle.Nintendo, style.Stepped(1));
            Assert.Equal(ButtonStyle.PlayStation, style.Stepped(-1));
            Assert.Equal(ButtonStyle.Automatic, style.Activated());
        }

        [Fact]
        public void TheCornersSliderMovesInStepsWithinItsRange()
        {
            var corners = Row("Corners");
            corners.Refresh(new NagiSettings { Corners = 28 });

            Assert.Equal(28, corners.Stepped(1));
            Assert.Equal(26, corners.Stepped(-1));
            Assert.Equal("28 px", corners.ValueText);
            Assert.Equal(1.0, corners.Fill);
        }

        [Fact]
        public void TheAccentOffersThePalettesOwnFirst()
        {
            var accent = Row("Accent");
            accent.Refresh(new NagiSettings());

            Assert.Equal("From palette", accent.ValueText);
            Assert.False(accent.IsChanged);
        }

        [Fact]
        public void OnlyThePaletteRowOpensThemes()
        {
            var rows = SettingsCatalog.Build(new Palette[0]).SelectMany(g => g.Rows).Where(r => r.OpensThemes);

            Assert.Equal(new[] { "Palette" }, rows.Select(r => r.Label));
        }

        [Theory]
        [InlineData(0, 1, 0, 1)]
        [InlineData(2, 1, 0, 2)]
        [InlineData(3, -1, 0, 3)]
        [InlineData(1, 0, 1, 4)]
        [InlineData(7, 0, 1, 7)]
        [InlineData(5, 0, 1, 8)]
        [InlineData(4, 0, -1, 1)]
        [InlineData(1, 0, -1, 1)]
        public void ThePaletteGridMovesByColumnAndRowAndStopsAtItsEdges(int at, int dx, int dy, int expected)
        {
            Assert.Equal(expected, GridMoves.Step(at, 9, 3, dx, dy));
        }

        [Fact]
        public void APartialLastRowIsReachableOnlyWhereItHasATile()
        {
            Assert.Equal(6, GridMoves.Step(3, 7, 3, 0, 1));
            Assert.Equal(4, GridMoves.Step(4, 7, 3, 0, 1));
            Assert.Equal(0, GridMoves.Step(0, 0, 3, 1, 0));
        }

        [Fact]
        public void SettingsHintsOfferResetOnlyOnAChangedRow()
        {
            var plain = HintSets.For(HintPlace.SettingsValue, ButtonStyle.Xbox);
            var changed = HintSets.For(HintPlace.SettingsValue, ButtonStyle.Xbox, true);

            Assert.Equal(new[] { "←→ Change", "B Back" }, plain.Select(h => h.Key + " " + h.Label));
            Assert.Equal(new[] { "←→ Change", "X Reset", "B Back" }, changed.Select(h => h.Key + " " + h.Label));
            Assert.Equal(new[] { "A Open", "B Close" }, HintSets.For(HintPlace.SettingsGroups, ButtonStyle.Xbox).Select(h => h.Key + " " + h.Label));
        }
    }
}
