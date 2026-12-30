using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class SettingsStoreTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "NagiSettingsTests", Guid.NewGuid().ToString("N"));
        private readonly List<string> errors = new List<string>();

        private string FilePath => Path.Combine(folder, "settings.json");

        private SettingsStore NewStore()
        {
            var store = new SettingsStore(FilePath, (message, error) => errors.Add(message));
            store.Load();
            return store;
        }

        public void Dispose()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [Fact]
        public void OlderProfilesKeepHomeAndEachGuideDraftBelongsToItsProfile()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"PauseOnGuide\":false}");
            var store = new SettingsStore(FilePath, sharedPath: Path.Combine(folder, "shared.json"));
            store.Load();
            Assert.False(store.Current.InGameGuide);
            Assert.Equal(GuidePreset.Compact, store.Current.GuidePreset);
            store.Update(s => s.InGameGuide = true);
            var draft = new GuideDraft(store);
            Assert.True(draft.Edit(new GuideLayout(draft.Layout.Cards.Reverse(), true, 30, 70)));
            Assert.True(draft.Save());
            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.False(store.Current.InGameGuide);
            Assert.False(draft.Save());
            Assert.False(new GuideDraft(store).Layout.Left);
            store.SwitchTo(FilePath);
            Assert.True(store.Current.InGameGuide);
            Assert.False(store.Current.PauseOnGuide);
            store.Update(s => s.InGameGuide = false);
            var restored = new GuideDraft(NewStore());
            Assert.Equal(GuidePreset.Custom, restored.Preset);
            Assert.Equal(draft.Layout.Encode(), restored.Layout.Encode());
        }

        [Fact]
        public void GuideCanRetryAfterFailedWriteAndCancelCustomReplacement()
        {
            var store = NewStore();
            var draft = new GuideDraft(store);
            var custom = new GuideLayout(draft.Layout.Cards, true);
            Assert.True(draft.Edit(custom));
            Directory.CreateDirectory(FilePath);
            Assert.False(draft.Save());
            Assert.True(draft.Dirty);
            Assert.Equal(GuidePreset.Compact, store.Current.GuidePreset);
            Directory.Delete(FilePath);
            Assert.True(draft.Save());
            draft = new GuideDraft(NewStore());
            Assert.False(draft.Dirty);
            Assert.False(draft.Preview(GuidePreset.Expanded).Left);
            Assert.True(draft.Layout.Left);
            draft.Select(GuidePreset.Expanded);
            var next = new GuideLayout(draft.Layout.Cards, width: 25);
            Assert.False(draft.Edit(next));
            Assert.Equal(GuidePreset.Expanded, draft.Preset);
            Assert.True(draft.Save());
            draft = new GuideDraft(NewStore());
            Assert.Equal(custom.Encode(), draft.Preview(GuidePreset.Custom).Encode());
            Assert.True(draft.Edit(next, true));
            Assert.True(draft.Save());
            Assert.Equal(25, new GuideDraft(NewStore()).Layout.Width);
        }

        [Fact]
        public void DiscordStartsOffAndStaysWithTheProfile()
        {
            var store = NewStore();
            Assert.False(store.Current.ShowDiscord);
            store.Update(s => s.ShowDiscord = true);
            Assert.True(NewStore().Current.ShowDiscord);
            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.False(store.Current.ShowDiscord);
        }

        [Fact]
        public void DiscordPopUpsRespectPreviousMuteThenPersistIndependentlyOfSteam()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"ShowDiscord\":true,\"FriendMessagePopUps\":false}");
            var store = NewStore();
            Assert.False(store.Current.DiscordMessagePopUps);
            store.Update(s => s.DiscordMessagePopUps = true);
            var reopened = NewStore();
            Assert.True(reopened.Current.DiscordMessagePopUps);
            Assert.False(reopened.Current.FriendMessagePopUps);
            reopened.Update(s => s.DiscordMessagePopUps = false);
            reopened.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.True(reopened.Current.DiscordMessagePopUps);
            reopened.SwitchTo(FilePath);
            Assert.False(reopened.Current.DiscordMessagePopUps);
        }

        [Fact]
        public void SoundPacksArePerProfileAndMissingChoicesAreKept()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"InterfaceSounds\":false}");
            var shared = Path.Combine(folder, "shared.json");
            var otherProfile = Path.Combine(folder, "other.json");
            var store = new SettingsStore(FilePath, sharedPath: shared);
            store.Load();
            Assert.Equal(SoundPacks.DefaultId, store.Current.SoundPack);

            store.Update(settings => { settings.SoundPack = "custom:Absent"; settings.CheckForUpdates = false; });
            Assert.DoesNotContain(nameof(NagiSettings.SoundPack), File.ReadAllText(shared));
            store.SwitchTo(otherProfile);
            Assert.Equal(SoundPacks.DefaultId, store.Current.SoundPack);
            store.Update(settings => settings.SoundPack = "custom:Other");

            var restarted = new SettingsStore(FilePath, sharedPath: shared);
            restarted.Load();
            Assert.Equal("custom:absent", restarted.Current.SoundPack);
            Assert.False(restarted.Current.InterfaceSounds);
            restarted.SwitchTo(otherProfile);
            Assert.Equal("custom:other", restarted.Current.SoundPack);
        }

        [Fact]
        public void WallpaperChoicesFollowTheProfileAndOlderFilesUseDefaults()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"Corners\":12}");
            var store = new SettingsStore(FilePath, sharedPath: Path.Combine(folder, "shared.json"));
            store.Load();
            Assert.Equal("", store.Current.Wallpaper);
            Assert.Equal(WallpaperVeil.Normal, store.Current.WallpaperVeil);
            Assert.Equal(0, store.Current.WallpaperBlur);
            Assert.Equal(0, store.Current.GameArtBlur);
            Assert.False(store.Current.ShuffleWallpapers);
            Assert.True(store.Current.WallpaperBehindLogo);

            store.Update(s =>
            {
                s.Wallpaper = "file:lake.png";
                s.WallpaperVeil = WallpaperVeil.High;
                s.WallpaperBlur = 40;
                s.GameArtBlur = 105;
                s.ShuffleWallpapers = true;
                s.WallpaperBehindLogo = false;
            });
            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.Equal("", store.Current.Wallpaper);
            Assert.Equal(WallpaperVeil.Normal, store.Current.WallpaperVeil);
            Assert.Equal(0, store.Current.WallpaperBlur);
            Assert.Equal(0, store.Current.GameArtBlur);
            Assert.False(store.Current.ShuffleWallpapers);
            Assert.True(store.Current.WallpaperBehindLogo);
            store.SwitchTo(FilePath);
            Assert.Equal("file:lake.png", store.Current.Wallpaper);
            Assert.Equal(WallpaperVeil.High, store.Current.WallpaperVeil);
            store.Update(s => s.WallpaperVeil = WallpaperVeil.Off);
            store.SwitchTo(Path.Combine(folder, "other.json"));
            store.SwitchTo(FilePath);
            Assert.Equal(WallpaperVeil.Off, store.Current.WallpaperVeil);
            Assert.Contains("\"Off\"", File.ReadAllText(FilePath));
            store.Update(s => s.WallpaperVeil = WallpaperVeil.High);
            Assert.Equal(40, store.Current.WallpaperBlur);
            Assert.Equal(100, store.Current.GameArtBlur);
            Assert.True(store.Current.ShuffleWallpapers);
            Assert.False(store.Current.WallpaperBehindLogo);
        }

        [Fact]
        public void TheUpdateCheckSwitchIsSharedByEveryProfileAndOnByDefault()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"Corners\":12}");
            var store = new SettingsStore(FilePath, sharedPath: Path.Combine(folder, "shared.json"));
            store.Load();
            Assert.True(store.Current.CheckForUpdates);

            store.Update(s => s.CheckForUpdates = false);
            store.SwitchTo(Path.Combine(folder, "mia.json"));
            Assert.False(store.Current.CheckForUpdates);
            Assert.DoesNotContain("CheckForUpdates", File.ReadAllText(FilePath));
        }

        [Fact]
        public void SectionVisibilityIsSavedPerProfileAndDefaultsToAllVisible()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"Corners\":12}");
            var store = new SettingsStore(FilePath, sharedPath: Path.Combine(folder, "shared.json"));
            store.Load();
            Assert.All(SectionChoices(store.Current), shown => Assert.True(shown));

            store.Update(settings =>
            {
                settings.ShowFriendsSection = false;
                settings.ShowAchievementsSection = false;
                settings.ShowStoreSection = false;
                settings.ShowActivitySection = false;
            });

            Assert.All(SectionChoices(NewStore().Current), shown => Assert.False(shown));
            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.All(SectionChoices(store.Current), shown => Assert.True(shown));
            store.SwitchTo(FilePath);
            Assert.All(SectionChoices(store.Current), shown => Assert.False(shown));
        }

        private static bool[] SectionChoices(NagiSettings settings) =>
            new[] { settings.ShowFriendsSection, settings.ShowAchievementsSection, settings.ShowStoreSection, settings.ShowActivitySection };

        [Fact]
        public void FirstLookSavesPaletteAndWallpaperTogetherAndCanRetry()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"Corners\":12}");
            var store = NewStore();
            var temp = FilePath + ".tmp";
            Directory.CreateDirectory(temp);
            Assert.False(store.SaveAppearance("nord", "file:lake.png"));
            Assert.Equal("nagi", store.Current.Palette);
            Assert.Empty(store.Current.Wallpaper);

            Directory.Delete(temp);
            Assert.True(store.SaveAppearance("nord", "file:lake.png"));
            var reloaded = NewStore();
            Assert.Equal("nord", reloaded.Current.Palette);
            Assert.Equal("file:lake.png", reloaded.Current.Wallpaper);
            Assert.Equal(12, reloaded.Current.Corners);
        }

        [Fact]
        public void WizardPreferencesPreserveTheSelectedPaletteAndWallpaper()
        {
            var store = NewStore();
            Assert.True(store.SaveAppearance("nord", "file:lake.png"));
            var draft = new NagiSettings
            {
                FullScreenGameArt = true,
                Motion = MotionStyle.Reduced,
                CoverSize = CoverSize.Small,
                InterfaceSounds = false,
                PerformanceMode = true,
                IdleScreenAfter = IdleDelay.TwentyMinutes,
                DefaultShelf = "NeverPlayed",
                SectionLabels = SectionLabels.Icon,
                TrailerPreviewLocation = TrailerAutoplay.GameInfo,
                ShowButtonHints = false,
                ButtonStyle = ButtonStyle.Nintendo,
                StartupSound = false,
                Corners = 0
            };
            var corners = store.Current.Corners;
            var temp = FilePath + ".tmp";
            Directory.CreateDirectory(temp);
            Assert.False(store.SaveFirstRunPreferences(draft));
            Assert.False(store.Current.FullScreenGameArt);
            Assert.True(store.Current.InterfaceSounds);
            Directory.Delete(temp);

            Assert.True(store.SaveFirstRunPreferences(draft));
            var reloaded = NewStore().Current;
            Assert.True(reloaded.FullScreenGameArt);
            Assert.Equal(MotionStyle.Reduced, reloaded.Motion);
            Assert.Equal(CoverSize.Small, reloaded.CoverSize);
            Assert.False(reloaded.InterfaceSounds);
            Assert.True(reloaded.PerformanceMode);
            Assert.Equal(IdleDelay.TwentyMinutes, reloaded.IdleScreenAfter);
            Assert.Equal("NeverPlayed", reloaded.DefaultShelf);
            Assert.Equal(SectionLabels.Icon, reloaded.SectionLabels);
            Assert.Equal(TrailerAutoplay.GameInfo, reloaded.TrailerPreviewLocation);
            Assert.False(reloaded.ShowButtonHints);
            Assert.Equal(ButtonStyle.Nintendo, reloaded.ButtonStyle);
            Assert.False(reloaded.StartupSound);
            Assert.Equal(corners, reloaded.Corners);
            Assert.Equal("nord", reloaded.Palette);
            Assert.Equal("file:lake.png", reloaded.Wallpaper);
        }

        [Fact]
        public void DefaultsMatchTheSpecs()
        {
            var settings = new NagiSettings();

            Assert.Equal("nagi", settings.Palette);
            Assert.Equal("", settings.Accent);
            Assert.Equal(18, settings.Corners);
            Assert.Equal(MotionStyle.Fluid, settings.Motion);
            Assert.False(settings.PerformanceMode);
            Assert.False(settings.FullScreenGameArt);
            Assert.True(settings.Clock);
            Assert.Equal(TabSource.Nagi, settings.TabSource);
            Assert.Equal("JumpBackIn", settings.DefaultShelf);
            Assert.Equal(CoverSize.Medium, settings.CoverSize);
            Assert.Equal(LibrarySort.LastPlayed, settings.DefaultSort);
            Assert.Equal(HltbTimes.MainStory, settings.HltbTimes);
            Assert.Equal(ButtonStyle.Automatic, settings.ButtonStyle);
            Assert.True(settings.InterfaceSounds);
            Assert.True(settings.StartupSound);
            Assert.True(settings.Timeline);
        }

        [Fact]
        public void MusicPreferencesFollowTheProfileAndKeepVolumeInRange()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{}");
            var other = Path.Combine(folder, "other.json");
            File.WriteAllText(other, "{\"GameMusicVolume\":130}");
            var store = NewStore();
            Assert.True(store.Current.GameMusic);
            Assert.Equal(50, store.Current.GameMusicVolume);

            store.Update(settings =>
            {
                settings.GameMusic = false;
                settings.GameMusicVolume = 35;
            });
            store.SwitchTo(other);
            Assert.True(store.Current.GameMusic);
            Assert.Equal(100, store.Current.GameMusicVolume);
            store.Update(settings => settings.GameMusicVolume = -10);
            Assert.Equal(0, store.Current.GameMusicVolume);

            store.SwitchTo(FilePath);
            Assert.False(store.Current.GameMusic);
            Assert.Equal(35, store.Current.GameMusicVolume);
        }

        [Fact]
        public void GameMusicLocationsAreLoadedAndSavedPerProfile()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"GameMusic\":false,\"GameMusicVolume\":30}");
            var other = Path.Combine(folder, "other.json");
            File.WriteAllText(other, "{\"GameMusicInLibrary\":false}");
            var store = new SettingsStore(FilePath, sharedPath: Path.Combine(folder, "shared.json"));
            store.Load();

            Assert.True(store.Current.GameMusicOnHome);
            Assert.True(store.Current.GameMusicInLibrary);
            Assert.False(store.Current.GameMusicInGameInformation);
            store.Update(settings =>
            {
                settings.GameMusicOnHome = false;
                settings.GameMusicInLibrary = false;
                settings.GameMusicInGameInformation = true;
            });

            store.SwitchTo(other);
            Assert.True(store.Current.GameMusicOnHome);
            Assert.False(store.Current.GameMusicInLibrary);
            Assert.False(store.Current.GameMusicInGameInformation);

            File.WriteAllText(other, "{\"GameMusicInGameInformation\":true}");
            Assert.True(store.Reload());
            Assert.True(store.Current.GameMusicOnHome);
            Assert.True(store.Current.GameMusicInLibrary);
            Assert.True(store.Current.GameMusicInGameInformation);

            store.SwitchTo(FilePath);
            Assert.False(store.Current.GameMusic);
            Assert.Equal(30, store.Current.GameMusicVolume);
            Assert.False(store.Current.GameMusicOnHome);
            Assert.False(store.Current.GameMusicInLibrary);
            Assert.True(store.Current.GameMusicInGameInformation);
        }

        [Fact]
        public void GameArtChoiceUsesTheProfileAndDefaultsToFramedInOlderFiles()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"Corners\":12}");
            var store = new SettingsStore(FilePath, sharedPath: Path.Combine(folder, "shared.json"));
            store.Load();
            var look = SettingsCatalog.Build(new Palette[0]).Single(group => group.Name == "Look");
            var row = look.Rows.Single(setting => setting.Label == "Game art");
            row.Refresh(store.Current);

            Assert.Equal(new[] { "Hidden", "Framed", "Full screen" }, row.Options.Select(o => o.Label));
            Assert.Equal(GameArtStyle.Framed, row.Value);
            Assert.Equal(GameArtStyle.Framed, row.DefaultValue);
            ((ISettingsSource)store).Update(row, row.Stepped(1));
            Assert.True(store.Current.FullScreenGameArt);
            Assert.False(store.Current.HideGameArt);

            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.False(store.Current.FullScreenGameArt);
            store.SwitchTo(FilePath);
            Assert.True(store.Current.FullScreenGameArt);
        }

        [Theory]
        [InlineData("{\"FullScreenGameArt\":true}", GameArtStyle.FullScreen)]
        [InlineData("{\"FullScreenGameArt\":false}", GameArtStyle.Framed)]
        [InlineData("{\"FullScreenGameArt\":false,\"HideGameArt\":true}", GameArtStyle.Hidden)]
        public void GameArtReadsTheSavedFields(string saved, GameArtStyle expected)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, saved);
            var store = new SettingsStore(FilePath);
            store.Load();
            Assert.Equal(expected, SettingsCatalog.GameArtOf(store.Current));
        }

        [Fact]
        public void HidingGameArtTurnsFullScreenOffAndDimsTheBlur()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"FullScreenGameArt\":true}");
            var store = new SettingsStore(FilePath);
            store.Load();
            var look = SettingsCatalog.Build(new Palette[0]).Single(group => group.Name == "Look");
            var art = look.Rows.Single(setting => setting.Label == "Game art");
            var blur = look.Rows.Single(setting => setting.Label == "Game art blur");
            art.Refresh(store.Current);
            ((ISettingsSource)store).Update(art, GameArtStyle.Hidden);
            blur.Refresh(store.Current);

            Assert.True(store.Current.HideGameArt);
            Assert.False(store.Current.FullScreenGameArt);
            Assert.False(blur.IsEnabled);
            Assert.StartsWith("Needs Game art", blur.Description);
            Assert.True(NewStore().Current.HideGameArt);

            ((ISettingsSource)store).Update(art, GameArtStyle.Framed);
            blur.Refresh(store.Current);
            Assert.False(store.Current.HideGameArt);
            Assert.True(blur.IsEnabled);
        }

        [Fact]
        public void TrailerPreviewChoiceCanBeSavedAndResetPerProfile()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"Corners\":12}");
            var store = new SettingsStore(FilePath, sharedPath: Path.Combine(folder, "shared.json"));
            store.Load();
            var row = SettingsCatalog.Build(new Palette[0]).Single(group => group.Name == "Trailers")
                .Rows.Single(setting => setting.Label == "Autoplay trailer previews");
            Assert.Equal(TrailerAutoplay.Never, store.Current.TrailerPreviewLocation);
            Assert.Equal(TrailerAutoplay.Never, row.DefaultValue);
            foreach (var next in new[] { TrailerAutoplay.Home, TrailerAutoplay.GameInfo, TrailerAutoplay.Both })
            {
                row.Refresh(store.Current);
                Assert.Equal(next, row.Stepped(1));
                ((ISettingsSource)store).Update(row, row.Stepped(1));
            }

            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.Equal(TrailerAutoplay.Never, store.Current.TrailerPreviewLocation);
            store.SwitchTo(FilePath);
            Assert.Equal(TrailerAutoplay.Both, store.Current.TrailerPreviewLocation);
            Assert.Equal(TrailerAutoplay.Both, NewStore().Current.TrailerPreviewLocation);

            ((ISettingsSource)store).Update(row, row.DefaultValue);
            Assert.Equal(TrailerAutoplay.Never, NewStore().Current.TrailerPreviewLocation);
        }

        [Fact]
        public void TrailerSoundAndFadeAreSavedAndResetPerProfile()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"TrailerPreviewLocation\":\"Home\",\"FullScreenGameArt\":true}");
            var store = NewStore();
            var rows = SettingsCatalog.Build(new Palette[0]).Single(group => group.Name == "Trailers").Rows;
            var sound = rows.Single(setting => setting.Label == "Start with sound");
            var fade = rows.Single(setting => setting.Label == "Fade the interface");
            Assert.False(store.Current.TrailerPreviewSound);
            Assert.True(store.Current.TrailerPreviewFade);

            ((ISettingsSource)store).Update(sound, true);
            ((ISettingsSource)store).Update(fade, false);
            Assert.True(NewStore().Current.TrailerPreviewSound);
            Assert.False(NewStore().Current.TrailerPreviewFade);

            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.False(store.Current.TrailerPreviewSound);
            Assert.True(store.Current.TrailerPreviewFade);
            store.SwitchTo(FilePath);
            ((ISettingsSource)store).Update(sound, sound.DefaultValue);
            ((ISettingsSource)store).Update(fade, fade.DefaultValue);
            Assert.False(NewStore().Current.TrailerPreviewSound);
            Assert.True(NewStore().Current.TrailerPreviewFade);
        }

        [Fact]
        public void PreviewVideoIsSavedAndResetPerProfile()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"TrailerPreviewLocation\":\"Both\"}");
            var store = NewStore();
            var video = SettingsCatalog.Build(new Palette[0]).Single(group => group.Name == "Trailers").Rows
                .Single(setting => setting.Label == "Preview video");
            Assert.Equal(TrailerPreviewVideo.FullTrailer, store.Current.TrailerPreviewVideo);

            ((ISettingsSource)store).Update(video, TrailerPreviewVideo.ShortClip);
            Assert.Equal(TrailerPreviewVideo.ShortClip, NewStore().Current.TrailerPreviewVideo);

            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.Equal(TrailerPreviewVideo.FullTrailer, store.Current.TrailerPreviewVideo);
            store.SwitchTo(FilePath);
            ((ISettingsSource)store).Update(video, video.DefaultValue);
            Assert.Equal(TrailerPreviewVideo.FullTrailer, NewStore().Current.TrailerPreviewVideo);
        }

        [Theory]
        [InlineData("{\"AutoplayTrailerPreviews\":true}", TrailerAutoplay.GameInfo)]
        [InlineData("{\"AutoplayTrailerPreviews\":false}", TrailerAutoplay.Never)]
        [InlineData("{\"AutoplayTrailerPreviews\":true,\"TrailerPreviewLocation\":\"Never\"}", TrailerAutoplay.Never)]
        [InlineData("{\"AutoplayTrailerPreviews\":false,\"TrailerPreviewLocation\":\"Home\"}", TrailerAutoplay.Home)]
        [InlineData("{\"AutoplayTrailerPreviews\":true,\"TrailerPreviewLocation\":\"invalid\"}", TrailerAutoplay.GameInfo)]
        [InlineData("{\"TrailerPreviewLocation\":\"invalid\"}", TrailerAutoplay.Never)]
        public void LegacyTrailerPreferenceIsMigratedUnlessTheNewPreferenceIsValid(string json, TrailerAutoplay expected)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, json);
            var store = NewStore();

            Assert.Equal(expected, store.Current.TrailerPreviewLocation);
            store.Update(s => s.Corners = 12);
            Assert.DoesNotContain("AutoplayTrailerPreviews", File.ReadAllText(FilePath));
            Assert.Equal(expected, NewStore().Current.TrailerPreviewLocation);
        }

        [Fact]
        public void AchievementsOrderDefaultsAndPersistsPerProfile()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{}");
            var store = NewStore();
            var row = SettingsCatalog.Build(new Palette[0]).Single(group => group.Name == "Games")
                .Rows.Single(setting => setting.Label == "Achievements order");

            Assert.Equal(TrophyListOrder.Default, store.Current.AchievementsOrder);
            ((ISettingsSource)store).Update(row, TrophyListOrder.NewestUnlocked);
            Assert.Equal(TrophyListOrder.NewestUnlocked, NewStore().Current.AchievementsOrder);

            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.Equal(TrophyListOrder.Default, store.Current.AchievementsOrder);
            store.SwitchTo(FilePath);
            Assert.Equal(TrophyListOrder.NewestUnlocked, store.Current.AchievementsOrder);
            ((ISettingsSource)store).Update(row, row.DefaultValue);
            Assert.Equal(TrophyListOrder.Default, NewStore().Current.AchievementsOrder);
        }

        [Fact]
        public void AgeRatingSwitchDefaultsOffAndCanBeSavedAndResetPerProfile()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"Corners\":12}");
            var sharedPath = Path.Combine(folder, "shared.json");
            var store = new SettingsStore(FilePath, sharedPath: sharedPath);
            store.Load();
            var row = SettingsCatalog.Build(new Palette[0]).Single(group => group.Name == "Games")
                .Rows.Single(setting => setting.Label == "Age rating");
            row.Refresh(store.Current);

            Assert.False(store.Current.ShowAgeRating);
            Assert.Equal(false, row.DefaultValue);
            ((ISettingsSource)store).Update(row, row.Activated());

            var reopened = new SettingsStore(FilePath, sharedPath: sharedPath);
            reopened.Load();
            Assert.True(reopened.Current.ShowAgeRating);
            reopened.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.False(reopened.Current.ShowAgeRating);
            reopened.SwitchTo(FilePath);
            Assert.True(reopened.Current.ShowAgeRating);

            ((ISettingsSource)reopened).Update(row, row.DefaultValue);
            store.Load();
            Assert.False(store.Current.ShowAgeRating);
        }

        [Fact]
        public void CapturesShortcutIsOptInAndSavedPerProfile()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"HideLibraryGameHeader\":true}");
            var store = NewStore();
            var library = SettingsCatalog.Build(new Palette[0]).Single(group => group.Name == "Library");
            var row = library.Rows.Single(setting => setting.Label == "Captures button");
            row.Refresh(store.Current);
            Assert.False(row.IsOn);
            Assert.Equal(false, row.DefaultValue);
            ((ISettingsSource)store).Update(row, row.Activated());
            Assert.True(store.Current.ShowLibraryCaptures);
            Assert.True(store.Current.HideLibraryGameHeader);
            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.False(store.Current.ShowLibraryCaptures);
            store.SwitchTo(FilePath);
            Assert.True(store.Current.ShowLibraryCaptures);
            ((ISettingsSource)store).Update(row, row.DefaultValue);
            Assert.False(NewStore().Current.ShowLibraryCaptures);
        }

        [Fact]
        public void HideLibraryGameHeaderDefaultsToOffAndIsSavedPerProfile()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"Corners\":12}");
            var store = new SettingsStore(FilePath, sharedPath: Path.Combine(folder, "shared.json"));
            store.Load();
            var library = SettingsCatalog.Build(new Palette[0]).Single(group => group.Name == "Library");
            var row = library.Rows.Single(setting => setting.Label == "Hide game header");
            row.Refresh(store.Current);

            Assert.False(store.Current.HideLibraryGameHeader);
            Assert.Equal(false, row.DefaultValue);
            ((ISettingsSource)store).Update(row, row.Stepped(1));
            Assert.True(store.Current.HideLibraryGameHeader);

            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.False(store.Current.HideLibraryGameHeader);
            store.SwitchTo(FilePath);
            Assert.True(store.Current.HideLibraryGameHeader);
        }

        [Fact]
        public void ButtonHintsDefaultToOnAndAreSavedPerProfile()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"Corners\":12}");
            var store = new SettingsStore(FilePath, sharedPath: Path.Combine(folder, "shared.json"));
            store.Load();
            var controls = SettingsCatalog.Build(new Palette[0]).Single(group => group.Key == "Controls");
            var row = controls.Rows.Single(setting => setting.Key == "Button hints");
            row.Refresh(store.Current);

            Assert.True(row.IsOn);
            Assert.Equal(true, row.DefaultValue);
            ((ISettingsSource)store).Update(row, row.Activated());
            Assert.False(store.Current.ShowButtonHints);

            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.True(store.Current.ShowButtonHints);
            store.SwitchTo(FilePath);
            Assert.False(store.Current.ShowButtonHints);
        }

        [Fact]
        public void IdleChoicesFollowTheProfileAndResetIndependently()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"Corners\":12}");
            var store = NewStore();
            var look = SettingsCatalog.Build(new Palette[0]).Single(group => group.Name == "Look");
            var after = look.Rows.Single(row => row.Label == "Idle screen after");
            var style = look.Rows.Single(row => row.Label == "Idle screen style");
            after.Refresh(store.Current);
            style.Refresh(store.Current);
            Assert.Equal(IdleDelay.Off, store.Current.IdleScreenAfter);
            Assert.Equal(IdleStyle.GameArtwork, store.Current.IdleScreenStyle);

            ((ISettingsSource)store).Update(after, after.Stepped(1));
            ((ISettingsSource)store).Update(style, style.Stepped(1));
            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.Equal(IdleDelay.Off, store.Current.IdleScreenAfter);
            Assert.Equal(IdleStyle.GameArtwork, store.Current.IdleScreenStyle);
            store.SwitchTo(FilePath);
            Assert.Equal(IdleDelay.FiveMinutes, store.Current.IdleScreenAfter);
            Assert.Equal(IdleStyle.ThemeWallpaper, store.Current.IdleScreenStyle);

            ((ISettingsSource)store).Update(after, after.DefaultValue);
            Assert.Equal(IdleDelay.Off, store.Current.IdleScreenAfter);
            Assert.Equal(IdleStyle.ThemeWallpaper, store.Current.IdleScreenStyle);
            ((ISettingsSource)store).Update(style, style.DefaultValue);
            Assert.Equal(IdleStyle.GameArtwork, store.Current.IdleScreenStyle);
        }

        [Fact]
        public void RepeatedLibraryTileChangesSurviveProfileSwitches()
        {
            var store = NewStore();
            var other = Path.Combine(folder, "other.json");
            for (var i = 0; i < 20; i++)
            {
                var square = i % 2 == 0;
                store.Update(settings => settings.LibrarySquareTiles = square);
                Assert.Empty(errors);
                store.SwitchTo(other);
                Assert.False(store.Current.LibrarySquareTiles);
                store.SwitchTo(FilePath);
                Assert.Empty(errors);
                Assert.Equal(square, store.Current.LibrarySquareTiles);
            }
        }

        [Fact]
        public void LibrarySquareTilesPersistAndResetIndependentlyOfHome()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"SquareTiles\":true}");
            var store = NewStore();
            var groups = SettingsCatalog.Build(new Palette[0]);
            var library = groups.Single(group => group.Name == "Library");
            var row = library.Rows.Single(item => item.Label == "Square tiles");
            Assert.Equal(new[] { "Cover size", "Square tiles", "Hide game header", "Captures button", "Default sort", "Manage games" }, library.Rows.Select(item => item.Label));
            row.Refresh(store.Current);
            Assert.False(row.IsOn);
            Assert.True(store.Current.SquareTiles);

            ((ISettingsSource)store).Update(row, row.Activated());
            row.Refresh(store.Current);
            Assert.Equal(SettingsCatalog.SquareTilesNeedAKey, row.Description);
            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.False(store.Current.LibrarySquareTiles);
            store.SwitchTo(FilePath);
            Assert.True(store.Current.LibrarySquareTiles);

            ((ISettingsSource)store).Update(row, row.DefaultValue);
            Assert.Empty(errors);
            Assert.False(NewStore().Current.LibrarySquareTiles);
            Assert.True(store.Current.SquareTiles);
        }

        [Fact]
        public void SessionSummaryEndsInGameAndIsSavedPerProfile()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"Corners\":12}");
            var store = NewStore();
            var inGame = SettingsCatalog.Build(new Palette[0]).Single(group => group.Name == "In game");
            var row = inGame.Rows.Last();

            Assert.Equal("Session summary", row.Label);
            Assert.True(store.Current.SessionSummary);
            Assert.Equal(true, row.DefaultValue);
            row.Refresh(store.Current);
            ((ISettingsSource)store).Update(row, row.Activated());

            Assert.False(NewStore().Current.SessionSummary);
            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.True(store.Current.SessionSummary);
        }

        [Fact]
        public void ASavedFileFromBeforeTheTimelineReadsItAsOn()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, "{\"Corners\":12,\"PlayersOnline\":false}");

            var current = NewStore().Current;

            Assert.Equal(12, current.Corners);
            Assert.True(current.Timeline);
        }

        [Fact]
        public void HomeLayoutAppliesPerProfileAndResetsToTheBottomShelf()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{\"HomeLayout\":\"Unknown\"}");
            var store = NewStore();
            var row = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Home").Rows.Single(item => item.Label == "Layout");
            row.Refresh(store.Current);
            Assert.Equal("Bottom shelf", row.ValueText);
            ((ISettingsSource)store).Update(row, row.Stepped(1));
            row.Refresh(store.Current);
            Assert.Equal("Top shelf", row.ValueText);
            ((ISettingsSource)store).Update(row, row.Stepped(1));
            Assert.Equal(HomeLayout.VerticalGrid, NewStore().Current.HomeLayout);
            store.SwitchTo(Path.Combine(folder, "other.json"));
            Assert.Equal(HomeLayout.BottomShelf, store.Current.HomeLayout);
            store.SwitchTo(FilePath);
            row.Refresh(store.Current);
            Assert.Equal("Vertical grid", row.ValueText);
            ((ISettingsSource)store).Update(row, row.Stepped(1));
            row.Refresh(store.Current);
            Assert.Equal("Vertical list", row.ValueText);
            Assert.Equal(HomeLayout.LeftShelf, NewStore().Current.HomeLayout);
            ((ISettingsSource)store).Update(row, row.DefaultValue);
            Assert.Equal(HomeLayout.BottomShelf, NewStore().Current.HomeLayout);
        }

        [Fact]
        public void AFavoritesDefaultShelfStartsOnRecent()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, "{\"DefaultShelf\":\" Favorites \"}");
            var current = NewStore().Current;
            var shelf = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Home").Rows[3];

            Assert.Equal("JumpBackIn", current.DefaultShelf);
            shelf.Refresh(current);
            Assert.Equal("Recent", shelf.ValueText);
        }

        [Fact]
        public void AnOlderDefaultShelfValueKeepsItsKeyAndShowsTheNewLabel()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, "{\"DefaultShelf\":\"NeverPlayed\"}");
            var current = NewStore().Current;
            var home = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Home");

            Assert.Equal(TabSource.Nagi, current.TabSource);
            Assert.Equal(SectionLabels.Text, current.PresetLabels);
            Assert.Equal("NeverPlayed", current.DefaultShelf);
            Assert.Equal(new[] { "Layout", "Tabs", "Preset labels", "Default shelf", "Square tiles", "Manage collections" }, home.Rows.Select(r => r.Label));
            home.Rows[1].Refresh(current);
            home.Rows[3].Refresh(current);
            Assert.Equal("Nagi’s", home.Rows[1].ValueText);
            Assert.Equal("Unplayed", home.Rows[3].ValueText);

            var tabs = home.Rows[1];
            tabs.Write(current, tabs.Stepped(1));
            tabs.Refresh(current);
            Assert.Equal("Playnite’s presets", tabs.ValueText);
            tabs.Write(current, tabs.DefaultValue);
            Assert.Equal(TabSource.Nagi, current.TabSource);
        }

        [Fact]
        public void MissingFileGivesDefaultsAndWritesNothing()
        {
            var store = NewStore();

            Assert.Equal(18, store.Current.Corners);
            Assert.False(File.Exists(FilePath));
            Assert.Empty(errors);
        }

        [Fact]
        public void ChangesAreSavedAtOnceAndSurviveARestart()
        {
            var store = NewStore();
            var changed = 0;
            store.Changed += (s, e) => changed++;

            store.Update(s =>
            {
                s.Palette = "tokyo-night";
                s.Accent = "#FFB4BEFE";
                s.Corners = 6;
                s.Motion = MotionStyle.Snappy;
                s.PerformanceMode = true;
                s.Clock = false;
                s.TabSource = TabSource.Playnite;
                s.PresetLabels = SectionLabels.Icon;
                s.DefaultShelf = "Installed";
                s.CoverSize = CoverSize.Large;
                s.DefaultSort = LibrarySort.HowLongToBeat;
                s.HltbTimes = HltbTimes.Off;
                s.ButtonStyle = ButtonStyle.PlayStation;
                s.InterfaceSounds = false;
                s.StartupSound = false;
            });

            Assert.Equal(1, changed);
            Assert.Contains("\"Motion\": \"Snappy\"", File.ReadAllText(FilePath));

            var restarted = NewStore().Current;
            Assert.Equal("tokyo-night", restarted.Palette);
            Assert.Equal("#FFB4BEFE", restarted.Accent);
            Assert.Equal(6, restarted.Corners);
            Assert.Equal(MotionStyle.Snappy, restarted.Motion);
            Assert.True(restarted.PerformanceMode);
            Assert.False(restarted.Clock);
            Assert.Equal(TabSource.Playnite, restarted.TabSource);
            Assert.Equal(SectionLabels.Icon, restarted.PresetLabels);
            Assert.Equal("Installed", restarted.DefaultShelf);
            Assert.Equal(CoverSize.Large, restarted.CoverSize);
            Assert.Equal(LibrarySort.HowLongToBeat, restarted.DefaultSort);
            Assert.Equal(HltbTimes.Off, restarted.HltbTimes);
            Assert.Equal(ButtonStyle.PlayStation, restarted.ButtonStyle);
            Assert.False(restarted.InterfaceSounds);
            Assert.False(restarted.StartupSound);
            Assert.Empty(errors);
        }

        [Fact]
        public void AnUpdateThatChangesNothingDoesNotSave()
        {
            var store = NewStore();
            var changed = 0;
            store.Changed += (s, e) => changed++;

            store.Update(s => s.Corners = 18);

            Assert.Equal(0, changed);
            Assert.False(File.Exists(FilePath));
        }

        [Theory]
        [InlineData(-4, 0)]
        [InlineData(40, 28)]
        public void CornersStayInRange(int requested, int expected)
        {
            var store = NewStore();

            store.Update(s => s.Corners = requested);

            Assert.Equal(expected, store.Current.Corners);
        }

        [Fact]
        public void InvalidValuesFallBackToTheirDefaultsOnly()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{ \"Motion\": \"Warp\", \"Corners\": \"round\", \"Clock\": false, \"ButtonStyle\": \"nintendo\", \"Future\": 1 }");

            var settings = NewStore().Current;

            Assert.Equal(MotionStyle.Fluid, settings.Motion);
            Assert.Equal(18, settings.Corners);
            Assert.False(settings.Clock);
            Assert.Equal(ButtonStyle.Nintendo, settings.ButtonStyle);
            Assert.Equal(2, errors.Count);
        }

        [Fact]
        public void UnreadableFileGivesDefaults()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{ not json");

            var settings = NewStore().Current;

            Assert.Equal(18, settings.Corners);
            Assert.Single(errors);
        }

        [Fact]
        public void ReloadPicksUpAnOutsideEditOnce()
        {
            var store = NewStore();
            store.Update(s => s.Corners = 10);
            var changed = 0;
            store.Changed += (s, e) => changed++;

            File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("\"nagi\"", "\"nord\""));

            Assert.True(store.Reload());
            Assert.False(store.Reload());
            Assert.Equal("nord", store.Current.Palette);
            Assert.Equal(10, store.Current.Corners);
            Assert.Equal(1, changed);
        }

        [Fact]
        public void EachProfileKeepsItsSettingsButSharesTheKey()
        {
            var shared = Path.Combine(folder, "settings.json");
            var keven = Path.Combine(folder, "profiles", "keven", "settings.json");
            var mia = Path.Combine(folder, "profiles", "mia", "settings.json");
            var store = new SettingsStore(keven, (message, error) => errors.Add(message), shared);
            store.Load();
            store.Update(s =>
            {
                s.Corners = 0;
                s.SteamGridDbKey = "sealed-key";
                s.GgDealsKey = "sealed-gg";
                s.IsThereAnyDealKey = "sealed-itad";
                s.KeyshopPrices = false;
            });
            var changed = 0;
            store.Changed += (s, e) => changed++;

            store.SwitchTo(mia);

            Assert.Equal(18, store.Current.Corners);
            Assert.Equal("sealed-key", store.Current.SteamGridDbKey);
            Assert.Equal(1, changed);
            Assert.DoesNotContain("SteamGridDbKey", File.ReadAllText(keven));
            Assert.Equal("sealed-gg", store.Current.GgDealsKey);
            Assert.Equal("sealed-itad", store.Current.IsThereAnyDealKey);
            Assert.True(store.Current.KeyshopPrices);
            Assert.DoesNotContain("GgDealsKey", File.ReadAllText(keven));
            Assert.DoesNotContain("IsThereAnyDealKey", File.ReadAllText(keven));
            Assert.DoesNotContain("KeyshopPrices", File.ReadAllText(shared));
            Assert.DoesNotContain("Corners", File.ReadAllText(shared));

            store.SwitchTo(keven);

            Assert.Equal(0, store.Current.Corners);
            Assert.Equal("sealed-key", store.Current.SteamGridDbKey);
            Assert.Empty(errors);
        }

        [Fact]
        public void TheSharedFileKeepsAKeyFromBeforeProfiles()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, "{ \"Corners\": 4, \"SteamGridDbKey\": \"old\" }");
            var store = new SettingsStore(Path.Combine(folder, "profiles", "keven", "settings.json"), null, FilePath);
            store.Load();

            Assert.Equal("old", store.Current.SteamGridDbKey);
            Assert.Equal(18, store.Current.Corners);
        }
    }
}
