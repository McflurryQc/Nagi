using System;
using System.IO;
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
        public void GuideSwitchRequiresSupportAndResetsWithoutChangingPause()
        {
            Assert.DoesNotContain(SettingsCatalog.Build(new Palette[0]).SelectMany(g => g.Rows),
                r => r.Key == "In-game Guide");
            var inGame = SettingsCatalog.Build(new Palette[0], guideSupported: true).Single(g => g.Key == "In game");
            var row = inGame.Rows.Single(r => r.Key == "In-game Guide");
            Assert.Equal(new[] { "Pause games on Guide", "In-game Guide", "Customize Guide", "Session summary" },
                inGame.Rows.Select(r => r.Key));
            var settings = new NagiSettings { PauseOnGuide = false };
            row.Refresh(settings);
            Assert.False(row.IsOn);
            row.Write(settings, row.Activated());
            Assert.True(settings.InGameGuide);
            row.Write(settings, row.DefaultValue);
            Assert.False(settings.InGameGuide);
            Assert.False(settings.PauseOnGuide);
        }

        [Fact]
        public void TheGroupsComeInTheSpecsOrder()
        {
            var names = SettingsCatalog.Build(new Palette[0]).Select(g => g.Name);

            Assert.Equal(new[] { "Look", "Top bar", "Home", "Library", "Games", "In game", "Trailers", "Friends", "Store", "Accounts", "Controls", "Sound", "About" }, names);
        }

        [Theory]
        [InlineData("Look", "Style: Theme, Accent, Corners, Font, Game art, Game art blur | Motion: Motion, Performance mode | Startup and idle: Where to start, Startup logo, >Wallpaper behind the logo, Idle screen after, Idle screen style")]
        [InlineData("Top bar", "Sections: Section labels, Show Hub, >Hub greeting, Friends, Achievements, Store, Activity | Status: Clock, Controller battery")]
        [InlineData("Home", "Layout, Tabs, >Preset labels, Default shelf, Square tiles, Manage collections")]
        [InlineData("Games", "Details: HowLongToBeat times, Players online, Age rating | Tabs: Timeline, Steam news, Steam DLC, Achievements order")]
        [InlineData("In game", "Pause games on Guide, In-game Guide, Customize Guide, Session summary")]
        [InlineData("Friends", "Profile: Use Steam avatar and name, Steam status ring | Pop-ups: Friend comes online, Friend starts a game, Friend sends a message | Discord: Show Discord, >Discord messages and calls")]
        [InlineData("Accounts", "Steam account, SteamGridDB key, GG.deals key, IsThereAnyDeal key")]
        [InlineData("Controls", "Button hints, Button style")]
        public void EachGroupHoldsItsRowsInPlace(string group, string expected)
        {
            var found = SettingsCatalog.Build(new Palette[0], guideSupported: true).Single(g => g.Key == group);
            string Rows(SettingsSection section) => string.Join(", ", section.Rows.Select(r => (r.IsChild ? ">" : "") + r.Key));
            var layout = string.Join(" | ", found.Sections.Select(s => s.LabelKey == null ? Rows(s) : Words.English(s.LabelKey) + ": " + Rows(s)));

            Assert.Equal(expected, layout);
        }

        [Fact]
        public void EveryRowAppearsInExactlyOneGroup()
        {
            var keys = SettingsCatalog.Build(new Palette[0], guideSupported: true).SelectMany(g => g.Rows).Select(r => r.LabelKey).ToList();

            Assert.Empty(keys.GroupBy(k => k).Where(g => g.Count() > 1 && g.Key != "NagiCoreTextSquareTiles").Select(g => g.Key));
        }

        [Fact]
        public void HubGreetingDimsWhileHubIsHiddenAndKeepsItsValue()
        {
            var row = SettingsCatalog.Build(new Palette[0]).SelectMany(g => g.Rows).Single(r => r.LabelKey == "NagiCoreTextHubGreeting");
            var settings = new NagiSettings { ShowHubSection = false, HubGreeting = false };

            row.Refresh(settings);
            Assert.False(row.IsEnabled);
            Assert.False(row.IsOn);
            settings.ShowHubSection = true;
            row.Refresh(settings);
            Assert.True(row.IsEnabled);
            Assert.False(row.IsOn);
        }

        [Fact]
        public void SectionLabelsComeFirstAndResetToCompact()
        {
            var row = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Top bar").Rows.First();
            var settings = new NagiSettings();
            Assert.Equal("Section labels", row.Label);
            Assert.Equal(SectionLabels.Compact, row.DefaultValue);
            row.Refresh(settings);
            Assert.Equal("Compact", row.ValueText);

            settings.SectionLabels = SectionLabels.Text;
            row.Refresh(settings);
            Assert.Equal("Text only", row.ValueText);

            row.Write(settings, row.Stepped(1));
            row.Refresh(settings);
            Assert.Equal(SectionLabels.TextAndIcon, settings.SectionLabels);
            Assert.Equal("Text and icon", row.ValueText);

            row.Write(settings, row.Stepped(1));
            row.Refresh(settings);
            Assert.Equal(SectionLabels.Icon, settings.SectionLabels);
            Assert.Equal("Icon only", row.ValueText);

            row.Write(settings, row.DefaultValue);
            Assert.Equal(SectionLabels.Compact, settings.SectionLabels);
        }

        [Fact]
        public void ManageCollectionsNeedsAnAvailableManager()
        {
            var row = Row("Manage collections");
            var settings = new NagiSettings();
            Assert.Equal(RowKind.Action, row.Kind);
            row.Refresh(settings);
            Assert.False(row.IsEnabled);
            var opened = false;
            row.Open = () => opened = true;
            row.Refresh(settings);
            Assert.True(row.IsEnabled);
            row.Open();
            Assert.True(opened);
            Assert.False(row.IsChanged);
        }

        [Fact]
        public void PresetLabelsDimUnlessTabsArePlaynitesPresetsAndResetToTextOnly()
        {
            var settings = new NagiSettings();
            var home = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Home");
            Assert.Equal(new[] { "Layout", "Tabs", "Preset labels", "Default shelf", "Square tiles", "Manage collections" }, home.Rows.Select(r => r.Label));
            var row = home.Rows[2];
            Assert.True(row.IsChild);
            row.Refresh(settings);
            Assert.False(row.IsEnabled);

            settings.TabSource = TabSource.Playnite;
            Assert.Equal(SectionLabels.Text, row.DefaultValue);
            row.Refresh(settings);
            Assert.True(row.IsEnabled);
            Assert.Equal("Text only", row.ValueText);
            row.Write(settings, row.Stepped(1));
            row.Refresh(settings);
            row.Write(settings, row.Stepped(1));
            row.Refresh(settings);
            Assert.Equal(SectionLabels.Icon, settings.PresetLabels);
            Assert.Equal("Icon only", row.ValueText);

            settings.TabSource = TabSource.Nagi;
            row.Refresh(settings);
            Assert.False(row.IsEnabled);
            Assert.Equal(row, home.Rows[2]);
            row.Write(settings, row.DefaultValue);
            Assert.Equal(SectionLabels.Icon, settings.PresetLabels);

            settings.TabSource = TabSource.Playnite;
            row.Write(settings, row.DefaultValue);
            Assert.Equal(SectionLabels.Text, settings.PresetLabels);
        }

        [Fact]
        public void SectionLabelsOffersCompactButPresetLabelsDoesNot()
        {
            var groups = SettingsCatalog.Build(new Palette[0]);
            var section = groups.Single(g => g.Name == "Top bar").Rows[0];
            var preset = groups.Single(g => g.Name == "Home").Rows[2];

            Assert.Equal(new[] { SectionLabels.Text, SectionLabels.TextAndIcon, SectionLabels.Icon, SectionLabels.Compact },
                section.Options.Select(o => (SectionLabels)o.Value));
            Assert.Equal("Compact", section.Options[3].Label);
            Assert.Equal(new[] { SectionLabels.Text, SectionLabels.TextAndIcon, SectionLabels.Icon },
                preset.Options.Select(o => (SectionLabels)o.Value));

            var settings = new NagiSettings { SectionLabels = SectionLabels.Text };
            section.Refresh(settings);
            for (var i = 0; i < 3; i++)
            {
                section.Write(settings, section.Stepped(1));
                section.Refresh(settings);
            }
            Assert.Equal(SectionLabels.Compact, settings.SectionLabels);
            section.Write(settings, section.DefaultValue);
            Assert.Equal(SectionLabels.Compact, settings.SectionLabels);
        }

        [Fact]
        public void TopBarSwitchesAreIndependentAndResetToOn()
        {
            var rows = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Top bar").Rows.Skip(3).ToList();
            Assert.Equal(new[] { "Friends", "Achievements", "Store", "Activity", "Clock", "Controller battery" }, rows.Select(row => row.Label));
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
        public void SoundPackSelectorStepsThroughChoicesAndResetsAnUnavailableSelection()
        {
            var row = Row("Sound pack");
            var settings = new NagiSettings();
            Assert.Equal(RowKind.Action, Row("Browse sound packs").Kind);
            row.SetOptions(new[]
            {
                SettingsCatalog.SoundPackOption(null),
                new SettingOption("bundled:handheld", "Handheld"),
                new SettingOption("custom:quiet", "Quiet")
            });
            row.Refresh(settings);
            Assert.Equal("Nagi", row.ValueText);
            row.Write(settings, row.Stepped(1));
            row.Refresh(settings);
            Assert.Equal("Handheld", row.ValueText);
            row.Write(settings, row.Stepped(1));
            row.Refresh(settings);
            Assert.Equal("Quiet", row.ValueText);

            row.SetOptions(new[] { SettingsCatalog.SoundPackOption(null) });
            row.Refresh(settings);
            Assert.Equal("Nagi (saved pack unavailable)", row.ValueText);
            Assert.True(row.IsChanged);
            Assert.Equal("custom:quiet", settings.SoundPack);
            row.Write(settings, row.DefaultValue);
            row.Refresh(settings);
            Assert.Equal("Nagi", row.ValueText);
            Assert.False(row.IsChanged);
        }

        [Fact]
        public void StartupIsFirstAndInterfaceSoundsControlsTheSoundPackSelector()
        {
            var rows = SettingsCatalog.Build(new Palette[0]).Single(group => group.Name == "Sound").Rows;
            Assert.Equal(new[] { "Startup sound", "Interface sounds", "Sound pack", "Browse sound packs" },
                rows.Take(4).Select(row => row.Key));
            Assert.DoesNotContain(rows, row => row.Key == "Open sound packs folder");
            var settings = new NagiSettings { SoundPack = "custom:quiet", InterfaceSounds = false };
            var pack = rows[2];
            pack.SetOptions(new[]
            {
                SettingsCatalog.SoundPackOption(null),
                new SettingOption("custom:quiet", "Quiet")
            });
            foreach (var row in rows.Take(4)) row.Refresh(settings);

            Assert.True(rows[0].IsEnabled);
            Assert.False(rows[3].IsEnabled);
            Assert.False(pack.IsEnabled);
            Assert.Equal("Quiet", pack.ValueText);
            Assert.Equal("custom:quiet", pack.Stepped(-1));
            Assert.Equal("custom:quiet", pack.Activated());
            pack.Write(settings, pack.DefaultValue);
            Assert.Equal("custom:quiet", settings.SoundPack);

            rows[1].Write(settings, true);
            pack.Refresh(settings);
            rows[3].Refresh(settings);
            Assert.True(pack.IsEnabled);
            Assert.True(rows[3].IsEnabled);
            Assert.Equal("Quiet", pack.ValueText);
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
        public void GameMusicLocationSwitchesAreOrderedIndependentAndResettable()
        {
            var rows = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Sound").Rows;
            Assert.Equal(new[] { "Game music", "Play on Home", "Play in Library", "Play on the game page", "Game music volume" },
                rows.Skip(4).Select(row => row.Key));
            var switches = rows.Skip(5).Take(3).ToArray();
            var settings = new NagiSettings { GameMusicVolume = 0 };
            var defaults = new object[] { true, true, false };

            Assert.Equal(defaults, switches.Select(row => row.DefaultValue));
            foreach (var row in switches)
            {
                Assert.Equal(RowKind.Switch, row.Kind);
                row.Refresh(settings);
                row.Write(settings, row.Activated());
                row.Refresh(settings);
                Assert.True(row.IsChanged);
                Assert.Equal(!(bool)row.DefaultValue, row.ValueIn(settings));
                Assert.All(switches.Where(other => other != row), other => Assert.Equal(other.DefaultValue, other.ValueIn(settings)));

                row.Write(settings, row.DefaultValue);
                row.Refresh(settings);
                Assert.False(row.IsChanged);
                Assert.Equal(row.DefaultValue, row.ValueIn(settings));
            }
        }

        [Fact]
        public void GameMusicLocationSwitchesKeepTheirValuesWhenTheMasterSwitchIsOff()
        {
            var rows = SettingsCatalog.Build(new Palette[0]).Single(group => group.Name == "Sound").Rows;
            var locations = rows.Skip(5).Take(3).ToArray();
            var settings = new NagiSettings
            {
                GameMusic = false,
                GameMusicOnHome = false,
                GameMusicInGameInformation = true
            };
            var saved = locations.Select(row => row.ValueIn(settings)).ToArray();

            foreach (var row in locations)
            {
                row.Refresh(settings);
                Assert.False(row.IsEnabled);
                Assert.Equal(row.Value, row.Activated());
                Assert.Equal(row.Value, row.Stepped(-1));
                Assert.Equal(row.Value, row.Stepped(1));
                row.Write(settings, !(bool)row.Value);
                row.Write(settings, row.DefaultValue);
            }
            Assert.Equal(saved, locations.Select(row => row.ValueIn(settings)));
            rows.Last().Refresh(settings);
            Assert.False(rows.Last().IsEnabled);

            settings.GameMusic = true;
            foreach (var row in locations.Concat(new[] { rows.Last() }))
            {
                row.Refresh(settings);
                Assert.True(row.IsEnabled);
            }
            Assert.Equal(saved, locations.Select(row => row.Value));
        }

        [Fact]
        public void AchievementsOrderUsesTheSameChoicesAsView()
        {
            var row = Row("Achievements order");
            Assert.Equal(RowKind.Choice, row.Kind);
            Assert.Equal(TrophyListOrder.Default, row.DefaultValue);
            Assert.Equal(new[] { TrophyListOrder.Default, TrophyListOrder.NewestUnlocked, TrophyListOrder.RarestFirst },
                row.Options.Select(option => (TrophyListOrder)option.Value));
            Assert.Equal(new[] { "Default order", "Newest unlocked", "Rarest first" },
                row.Options.Select(option => option.Label));
        }

        [Fact]
        public void SteamProfileSwitchesStartOffAndWorkIndependently()
        {
            var rows = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Friends").Rows;
            var identity = rows.Single(r => r.Key == "Use Steam avatar and name");
            var ring = rows.Single(r => r.Key == "Steam status ring");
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
        public void TheGamesGroupListsItsSettingsInOrder()
        {
            var games = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Games");

            Assert.Equal(new[] { "Details", "Tabs" }, games.Sections.Select(s => s.Name));
            Assert.Equal(new[] { "HowLongToBeat times", "Players online", "Age rating", "Timeline", "Steam news", "Steam DLC",
                "Achievements order" }, games.Rows.Select(r => r.Label));
        }

        [Fact]
        public void TrailerSoundWaitsForAutoplayAndDefaultsOff()
        {
            var settings = new NagiSettings();
            var sound = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Trailers")
                .Rows.Single(r => r.Label == "Start with sound");
            Assert.Equal(false, sound.DefaultValue);
            sound.Refresh(settings);
            Assert.False(sound.IsEnabled);
            sound.Write(settings, true);
            Assert.False(settings.TrailerPreviewSound);

            foreach (var location in new[] { TrailerAutoplay.Home, TrailerAutoplay.GameInfo, TrailerAutoplay.Both })
            {
                settings.TrailerPreviewLocation = location;
                sound.Refresh(settings);
                Assert.True(sound.IsEnabled);
            }

            sound.Write(settings, true);
            Assert.True(settings.TrailerPreviewSound);
        }

        [Fact]
        public void PreviewVideoWaitsForAutoplayAndDefaultsToTheFullTrailer()
        {
            var settings = new NagiSettings();
            var video = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Trailers")
                .Rows.Single(r => r.Label == "Preview video");
            Assert.Equal(TrailerPreviewVideo.FullTrailer, video.DefaultValue);
            Assert.Equal(new[] { "Full trailer", "Short clip" }, video.Options.Select(o => o.Label));
            video.Refresh(settings);
            Assert.False(video.IsEnabled);
            Assert.Equal("Full trailer", video.ValueText);

            settings.TrailerPreviewLocation = TrailerAutoplay.Home;
            video.Refresh(settings);
            Assert.True(video.IsEnabled);
            video.Write(settings, TrailerPreviewVideo.ShortClip);
            Assert.Equal(TrailerPreviewVideo.ShortClip, settings.TrailerPreviewVideo);
        }

        [Theory]
        [InlineData(TrailerAutoplay.Never, GameArtStyle.FullScreen, false)]
        [InlineData(TrailerAutoplay.GameInfo, GameArtStyle.FullScreen, false)]
        [InlineData(TrailerAutoplay.Home, GameArtStyle.Framed, false)]
        [InlineData(TrailerAutoplay.Home, GameArtStyle.FullScreen, true)]
        [InlineData(TrailerAutoplay.Home, GameArtStyle.Hidden, true)]
        [InlineData(TrailerAutoplay.Both, GameArtStyle.FullScreen, true)]
        public void FadeTheInterfaceDimsAndSaysWhyUnlessHomeTrailersPlayFullScreen(TrailerAutoplay location, GameArtStyle art, bool applies)
        {
            var settings = new NagiSettings { TrailerPreviewLocation = location };
            SettingsCatalog.SetGameArt(settings, art);
            var trailers = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Trailers");
            var fade = trailers.Rows.Single(r => r.Label == "Fade the interface");
            fade.Refresh(settings);

            Assert.Equal(new[] { "Autoplay trailer previews", "Preview video", "Start with sound", "Fade the interface" }, trailers.Rows.Select(r => r.Label));
            Assert.Equal(applies, fade.IsEnabled);
            Assert.Equal(applies, !fade.Description.StartsWith("Needs"));
            Assert.True(settings.TrailerPreviewFade);
            Assert.Equal(true, fade.DefaultValue);
        }

        [Fact]
        public void DependentRowsAreIndentedUnderTheirParent()
        {
            var children = SettingsCatalog.Build(new Palette[0]).SelectMany(g => g.Rows).Where(r => r.IsChild).Select(r => r.Key);

            Assert.Equal(new[] { "Wallpaper behind the logo", "Hub greeting", "Preset labels", "Preview video", "Start with sound", "Fade the interface", "Discord messages and calls", "Sound pack",
                "Browse sound packs", "Play on Home", "Play in Library", "Play on the game page", "Game music volume" }, children);
        }

        [Fact]
        public void SectionsSplitTheBusiestGroups()
        {
            var groups = SettingsCatalog.Build(new Palette[0]);
            string[] Sections(string group) => groups.Single(g => g.Name == group).Sections.Select(s => s.Name).ToArray();

            Assert.Equal(new[] { "Style", "Motion", "Startup and idle" }, Sections("Look"));
            Assert.Equal(new[] { "Sections", "Status" }, Sections("Top bar"));
            Assert.Equal(new[] { "Details", "Tabs" }, Sections("Games"));
            Assert.Equal(new[] { "Profile", "Pop-ups", "Discord" }, Sections("Friends"));
            Assert.Equal(new[] { "Interface", "Music" }, Sections("Sound"));
            Assert.Equal(new[] { null, "Support" }, Sections("About"));
            Assert.All(groups.Where(g => g.Sections.Count > 1).SelectMany(g => g.Sections).Where(s => s.Name != "Support"),
                s => Assert.True(s.Rows.Count >= 2));
            Assert.All(groups.Where(g => g.Sections.Count > 1),
                g => Assert.Equal(g.Sections.SelectMany(s => s.Rows), g.Rows));
            Assert.All(groups.Where(g => g.Sections.Count == 1), g => Assert.False(g.Sections[0].ShowsHeader));
            Assert.Equal(new[] { true, false, false }, groups[0].Sections.Select(s => s.IsFirst));
        }

        [Fact]
        public void AnEmptySectionHidesItsHeaderUntilItGainsARow()
        {
            var live = new System.Collections.ObjectModel.ObservableCollection<SettingRow>();
            var fixedRow = SettingRow.Info("NagiCoreTextConnection", null, () => "");
            var group = new SettingsGroup("NagiCoreTextStreaming", new SettingsSection("NagiCoreTextSetup", fixedRow, fixedRow),
                new SettingsSection("NagiCoreTextDevices", live));
            var notified = new System.Collections.Generic.List<string>();
            group.PropertyChanged += (s, e) => notified.Add(e.PropertyName);

            Assert.False(group.Sections[1].ShowsHeader);
            Assert.Equal(2, group.Rows.Count);
            var device = SettingRow.Info("NagiCoreTextNow", null, () => "");
            live.Add(device);

            Assert.True(group.Sections[1].ShowsHeader);
            Assert.Equal(device, group.Rows[2]);
            Assert.Contains(nameof(SettingsGroup.Rows), notified);
        }

        [Fact]
        public void TheStoreGroupHoldsCurrencyAndKeyshopPrices()
        {
            var store = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Store");
            Assert.Equal(new[] { "Currency", "Keyshop prices" }, store.Rows.Select(r => r.Label));
            Assert.True(new NagiSettings().KeyshopPrices);
        }

        [Fact]
        public void AccountsHoldsEverySignInAndKey()
        {
            var accounts = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Accounts");
            var settings = new NagiSettings();
            foreach (var row in accounts.Rows) row.Refresh(settings);

            Assert.Equal(new[] { "Steam account", "SteamGridDB key", "GG.deals key", "IsThereAnyDeal key" }, accounts.Rows.Select(r => r.Label));
            Assert.Equal(new[] { "Not signed in", "No key", "No key", "No key" }, accounts.Rows.Select(r => r.ValueText));
            Assert.Null(Assert.Single(accounts.Sections).Name);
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
            Assert.Equal("GG.deals didn’t accept the key", gg.ValueText);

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
            var link = about.Rows.First();
            link.Refresh(new NagiSettings());

            Assert.Equal("About", about.Name);
            Assert.Equal("Version 0.1.0", about.About.Version);
            Assert.True(link.IsLink);
            Assert.Equal("github.com/McflurryQc/Nagi", link.ValueText);
            Assert.False(link.IsChanged);
            Assert.Null(link.Stepped(1));
        }

        [Fact]
        public void AboutEndsWithASupportSectionWhoseLinkOpensKofi()
        {
            var about = SettingsCatalog.Build(new Palette[0], "0.1.0").Single(g => g.About != null);
            var support = about.Sections.Last();
            var link = support.Rows.Single();
            link.Refresh(new NagiSettings());

            Assert.Equal("Support", support.Name);
            Assert.True(support.ShowsHeader);
            Assert.False(about.Sections.First().ShowsHeader);
            Assert.Equal("Support me", link.Label);
            Assert.True(link.IsLink);
            Assert.Equal("https://ko-fi.com/mcflurryqc", link.Url);
            Assert.Equal("ko-fi.com/mcflurryqc", link.ValueText);
            Assert.False(link.IsChanged);
            Assert.Same(link, about.Rows.Last());
        }

        [Fact]
        public void AboutHasTheUpdateSwitchOnThenCheckForUpdatesThenCompanionAddons()
        {
            var status = "";
            var about = SettingsCatalog.Build(new Palette[0], "0.1.0", updateStatus: () => status).Single(g => g.About != null);
            Assert.Equal(new[] { "Repository", "Check for updates automatically", "Check for updates", "Companion add-ons", "Support me" },
                about.Rows.Select(r => r.Label));

            var settings = new NagiSettings();
            var automatic = about.Rows[1];
            automatic.Refresh(settings);
            Assert.True(automatic.IsSwitch);
            Assert.True(automatic.IsOn);
            Assert.False(automatic.IsChanged);
            automatic.Write(settings, false);
            automatic.Refresh(settings);
            Assert.True(automatic.IsChanged);
            Assert.Equal(true, automatic.DefaultValue);

            var check = about.Rows[2];
            check.Refresh(settings);
            Assert.True(check.IsAction);
            Assert.Equal("", check.ValueText);
            status = "NagiCoreTextUpToDate";
            check.Refresh(settings);
            Assert.Equal("Up to date", check.ValueText);
            Assert.False(check.IsChanged);
        }

        [Fact]
        public void CompanionAddonsShowsHowManyAreReady()
        {
            var checks = CompanionAddons.Check(new string[0], new string[0], new[] { HltbReader.AddonId, PlaySessions.AddonId });
            var row = SettingsCatalog.Build(new Palette[0], companionStatus: () => CompanionAddons.Summary(checks))
                .SelectMany(g => g.Rows).Single(r => r.Label == "Companion add-ons");
            row.Refresh(new NagiSettings());

            Assert.True(row.IsAction);
            Assert.Equal("2 of 5 ready", row.ValueText);
            Assert.False(row.IsChanged);
        }

        [Fact]
        public void RowsForMissingAddonsAreGreyedOutAndSayWhatTheyNeed()
        {
            var groups = SettingsCatalog.Build(new Palette[0]);
            SettingsCatalog.FollowAddons(groups, CompanionAddons.Check(new string[0], new string[0], new Guid[0]));
            var rows = groups.SelectMany(g => g.Rows).ToList();
            var settings = new NagiSettings { DefaultSort = LibrarySort.HowLongToBeat };
            foreach (var row in rows) row.Refresh(settings);

            var greyed = new[] { "HowLongToBeat times", "Achievements", "Activity" }.Select(label => rows.Single(r => r.Label == label)).ToList();
            Assert.All(greyed, row => Assert.False(row.IsEnabled));
            Assert.Equal(new[]
            {
                "Install and enable HowLongToBeat to show completion times.",
                "Install and enable Playnite Achievements to show Achievements.",
                "Install and enable GameActivity to show Activity."
            }, greyed.Select(row => row.Description));
            Assert.All(greyed, row => Assert.Equal(row.Value, row.Stepped(1)));
            var activity = greyed[2];
            activity.Write(settings, false);
            Assert.True(settings.ShowActivitySection);

            var sort = rows.Single(r => r.Label == "Default sort");
            Assert.True(sort.IsEnabled);
            Assert.Equal(new[] { "Last played", "Name A–Z", "Name Z–A", "Recently added", "Most played" }, sort.Options.Select(o => o.Label));
            Assert.Equal("Last played", sort.ValueText);
        }

        [Fact]
        public void RowsWithTheirAddonsStayAsTheyAre()
        {
            var groups = SettingsCatalog.Build(new Palette[0]);
            SettingsCatalog.FollowAddons(groups, CompanionAddons.Check(new string[0], new string[0],
                new[] { HltbReader.AddonId, PlaySessions.AddonId, CompanionAddons.PlayniteAchievementsId }));
            var rows = groups.SelectMany(g => g.Rows).ToList();
            foreach (var row in rows) row.Refresh(new NagiSettings());

            Assert.All(new[] { "HowLongToBeat times", "Achievements", "Activity" },
                label => Assert.True(rows.Single(r => r.Label == label).IsEnabled));
            Assert.Contains(rows.Single(r => r.Label == "Default sort").Options, o => Equals(o.Value, LibrarySort.HowLongToBeat));
        }

        [Fact]
        public void AnActionRowCanNameWhatAPressDoes()
        {
            string[] Read(string action) => HintSets.For(HintPlace.SettingsOpen, ButtonStyle.Xbox, false, action).Select(h => h.Key + " " + h.Label).ToArray();
            Assert.Equal(new[] { "A Check", "B Back" }, Read("NagiCoreTextCheck"));
            Assert.Equal(new[] { "A Open", "B Back" }, Read(null));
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
        public void LookHasOnlyGameArtBlurAndResetLeavesTheWallpaperAlone()
        {
            Assert.DoesNotContain(SettingsCatalog.Build(new Palette[0]).SelectMany(g => g.Rows), r => r.Label == "Wallpaper blur");
            var game = Row("Game art blur");
            var settings = new NagiSettings { WallpaperBlur = 100, WallpaperVeil = WallpaperVeil.High, PerformanceMode = true };
            game.Refresh(settings);
            Assert.True(game.IsEnabled && game.IsSlider);
            Assert.Equal(0, game.Stepped(-1));
            game.Write(settings, game.Stepped(1));
            game.Refresh(settings);
            Assert.Equal("5%", game.ValueText);
            game.Write(settings, 100);
            game.Refresh(settings);
            Assert.Equal(100, game.Stepped(1));
            game.Write(settings, game.DefaultValue);
            Assert.Equal(0, settings.GameArtBlur);
            Assert.Equal(100, settings.WallpaperBlur);
            Assert.Equal(WallpaperVeil.High, settings.WallpaperVeil);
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

            Assert.Equal("From theme", accent.ValueText);
            Assert.False(accent.IsChanged);
        }

        [Fact]
        public void TheAccentOffersEightPresetsInHueOrderWithWhiteLast()
        {
            Assert.Equal(new[] { "From theme", "Sky", "Jade", "Amber", "Coral", "Red", "Rose", "Lilac", "White" },
                Row("Accent").Options.Select(o => o.Label));
            var presets = SettingsCatalog.Accents.Skip(1).Select(o => (string)o.Value).ToList();
            Assert.Equal(presets.Count, presets.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(presets, hex => Assert.True(Palette.TryParseColor(hex, out _), hex));
        }

        [Fact]
        public void ALightPaletteHidesTheWhiteAccentAndKeepsItSaved()
        {
            var palettes = Palette.LoadFolder(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Palettes"));
            var accent = SettingsCatalog.Build(palettes).SelectMany(g => g.Rows).Single(r => r.Label == "Accent");
            var settings = new NagiSettings { Palette = "white", Accent = SettingsCatalog.WhiteAccent };

            accent.Refresh(settings);
            Assert.DoesNotContain("White", accent.Options.Select(o => o.Label));
            Assert.Equal("From theme", accent.ValueText);
            Assert.False(accent.IsChanged);
            Assert.Equal("#9CCBFF", accent.Stepped(1));
            Assert.Equal(SettingsCatalog.WhiteAccent, settings.Accent);

            settings.Palette = "tokyo-night";
            accent.Refresh(settings);
            Assert.Equal("White", accent.Options.Last().Label);
            Assert.Equal("White", accent.ValueText);
        }

        [Fact]
        public void OnlyThePaletteRowOpensThemes()
        {
            var rows = SettingsCatalog.Build(new Palette[0]).SelectMany(g => g.Rows).Where(r => r.OpensThemes);

            Assert.Equal(new[] { "Theme" }, rows.Select(r => r.Label));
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
            Assert.Equal(new[] { "A Open", "B Back" }, HintSets.For(HintPlace.SettingsGroups, ButtonStyle.Xbox).Select(h => h.Key + " " + h.Label));
        }
    }
}
