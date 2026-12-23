using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using Xunit;

namespace Nagi.Core.Tests
{
    public class PlayniteSettingsTests
    {
        private enum Frequency { Manually = 5, OnceADay = 8, NewFrequency = 12, OnceAWeek = 15 }
        private enum OnClose { None, Restore, RestoreOnlyFromUI, Exit }

        private sealed class Fullscreen
        {
            public bool UsePrimaryDisplay { get; set; } = true;
            public int Monitor { get; set; }
            public bool HideMouserCursor { get; set; }
            public bool MinimizeAfterGameStartup { get; set; }
            public float InterfaceVolume { get; set; } = 0.5f;
            public double BackgroundVolume { get; set; } = 0.3;
            public bool MuteInBackground { get; set; }
            public bool GuideButtonFocus { get; set; }
            public bool GuideButtonFocusOnlyWhenNoGameRunning { get; set; }
            public int Saves { get; private set; }
            public void SaveSettings() => Saves++;
        }

        private sealed class Settings
        {
            public string Language { get; set; } = "english";
            public bool StartOnBoot { get; set; }
            public bool StartOnBootClosedToTray { get; set; }
            public bool StartInFullscreen { get; set; }
            public OnClose AfterGameClose { get; set; }
            public Frequency CheckForProgramUpdates { get; set; }
            public Frequency CheckForAddonUpdates { get; set; }
            public Frequency CheckForLibraryUpdates { get; set; } = Frequency.NewFrequency;
            public bool GuideControllerButtonSwitchesFullscreen { get; set; }
            public bool DownloadMetadataOnImport { get; set; }
            public bool ScanLibInstallSizeOnLibUpdate { get; set; }
            public bool AutoBackupEnabled { get; set; }
            public Frequency AutoBackupFrequency { get; set; }
            public Fullscreen Fullscreen { get; } = new Fullscreen();
            public int Saves { get; private set; }
            public void SaveSettings() => Saves++;
        }

        private sealed class PartialSettings
        {
            public bool StartInFullscreen { get; set; }
            public void SaveSettings() { }
        }

        private static class SystemIntegration
        {
            internal static Tuple<bool, bool> Last;
            internal static void SetBootupStateRegistration(bool enabled, bool tray) => Last = Tuple.Create(enabled, tray);
        }

        private readonly Settings settings = new Settings();
        private readonly List<string> log = new List<string>();
        private readonly PlayniteSettingsSource source;
        private readonly IReadOnlyList<SettingsGroup> groups;

        public PlayniteSettingsTests()
        {
            var register = PlayniteSettingsSource.FindRegistration(settings, new[] { typeof(SystemIntegration) }, log.Add);
            source = new PlayniteSettingsSource(settings, register, log.Add);
            groups = Catalog(source).Build().Groups;
        }

        private static PlayniteSettingsCatalog Catalog(PlayniteSettingsSource source) =>
            new PlayniteSettingsCatalog(source, new[] { "fr_FR.xaml", "de_DE.xaml", "???bad.xaml" }, 2);

        private SettingRow Row(string key)
        {
            var row = groups.SelectMany(g => g.Rows).Single(r => r.Key == key);
            row.Refresh(source);
            return row;
        }

        [Fact]
        public void GroupsAndRowsFollowTheScreenOrder()
        {
            Assert.Equal(new[] { "General", "Display", "Audio", "Controller", "Library" }, groups.Select(g => g.Key));
            Assert.Equal(new[]
            {
                "Language", "Start with Windows", "Open in fullscreen", "After a game closes", "Check for Playnite updates",
                "Check for add-on updates", "Check for library updates", "Screen", "Hide the mouse pointer", "Minimize when a game starts",
                "Interface sound volume", "Background music volume", "Quiet in the background", "Guide brings Playnite up", "Only when no game runs",
                "Guide opens fullscreen from desktop mode", "Download metadata on import", "Measure install sizes on update",
                "Automatic backups", "Backup frequency"
            }, groups.SelectMany(g => g.Rows).Select(r => r.Key));
            Assert.All(groups.SelectMany(g => g.Rows), row => Assert.False(string.IsNullOrWhiteSpace(row.Description)));
        }

        [Fact]
        public void VolumesPreserveLivePrecisionAndSaveInPlaynitesUnits()
        {
            var sounds = Row("Interface sound volume");
            Assert.Equal(new[] { "Off", "25%", "50%", "75%", "100%" }, sounds.Options.Select(o => o.Label));
            Assert.Equal("50%", sounds.ValueText);
            source.Update(sounds, sounds.Stepped(-1));
            Assert.Equal(0.25f, settings.Fullscreen.InterfaceVolume);
            Assert.Equal(1, settings.Saves);
            Assert.Equal(1, settings.Fullscreen.Saves);
            var music = Row("Background music volume");
            Assert.Equal("30%", music.ValueText);
            Assert.Equal(0.25, music.Stepped(-1));
            Assert.Equal(0.5, music.Stepped(1));
            Assert.Equal(0.3, music.DefaultValue);
        }

        [Fact]
        public void OptionsUseOnlyKnownRuntimeEnumNames()
        {
            var frequency = Row("Check for library updates");
            Assert.Equal("Other", frequency.ValueText);
            Assert.Equal(new[] { "Manually", "Once a day", "Once a week" }, frequency.Options.Select(o => o.Label));
            source.Update(frequency, "OnceAWeek");
            Assert.Equal(Frequency.OnceAWeek, settings.CheckForLibraryUpdates);
            Assert.Contains(log, line => line.Contains("NewFrequency") && line.Contains("CheckForLibraryUpdates"));
        }

        [Theory]
        [InlineData("Controller", "Guide brings Playnite up", "Only when no game runs")]
        [InlineData("Library", "Automatic backups", "Backup frequency")]
        public void DependentRowDimsWithItsSwitchAndIsIndented(string groupKey, string parent, string child)
        {
            var group = groups.Single(g => g.Key == groupKey);
            var row = group.Rows.Single(r => r.Key == child);
            Assert.True(row.IsChild);
            Assert.False(Row(parent).IsChild);
            source.Update(Row(parent), false);
            row.Refresh(source);
            Assert.False(row.IsEnabled);
            Assert.Contains(row, group.Rows);
            source.Update(Row(parent), true);
            row.Refresh(source);
            Assert.True(row.IsEnabled);
        }

        [Fact]
        public void MissingNamesLogOnceAndEmptyGroupsDisappear()
        {
            var partial = new PlayniteSettingsSource(new PartialSettings(), log: log.Add);
            var catalog = Catalog(partial);
            var group = Assert.Single(catalog.Build().Groups);
            Assert.Equal("Open in fullscreen", Assert.Single(group.Rows).Key);
            catalog.Build();
            Assert.Single(log, line => line.EndsWith("missing Fullscreen.InterfaceVolume"));
        }

        [Fact]
        public void BootUsesTheExistingTrayPreferenceAndRequiresRegistration()
        {
            settings.StartOnBootClosedToTray = true;
            source.Update(Row("Start with Windows"), true);
            Assert.True(settings.StartOnBoot);
            Assert.Equal(Tuple.Create(true, true), SystemIntegration.Last);
            settings.StartOnBootClosedToTray = false;
            source.Update(Row("Start with Windows"), false);
            Assert.Equal(Tuple.Create(false, false), SystemIntegration.Last);
            var noHelper = new PlayniteSettingsSource(settings, log: log.Add);
            Assert.DoesNotContain(Catalog(noHelper).Build().Groups[0].Rows, r => r.Key == "Start with Windows");
        }

        [Fact]
        public void FailedRegistrationRestoresTheLiveValueBeforeSaving()
        {
            var broken = new PlayniteSettingsSource(settings, _ => throw new InvalidOperationException(), log.Add);
            var row = Catalog(broken).Build().Groups[0].Rows.Single(r => r.Key == "Start with Windows");
            Assert.Throws<InvalidOperationException>(() => broken.Update(row, true));
            Assert.False(settings.StartOnBoot);
            Assert.Equal(0, settings.Saves);
        }

        [Fact]
        public void LanguageUsesNativeNamesAndOnlyThreeRowsRequestRestart()
        {
            var language = Row("Language");
            Assert.Equal("English", language.ValueText);
            Assert.Equal(3, language.Options.Count);
            Assert.StartsWith("Français", language.Options.Single(o => Equals(o.Value, "fr_FR")).Label);
            Assert.StartsWith("Deutsch", language.Options.Single(o => Equals(o.Value, "de_DE")).Label);
            Assert.Equal(new[] { "Language", "Open in fullscreen", "Screen" },
                groups.SelectMany(g => g.Rows).Where(r => r.RestartNeeded).Select(r => r.Key));
            source.Update(language, "fr_FR");
            Assert.True(Row("Language").ShowRestartNote);
            source.Update(language, language.DefaultValue);
            Assert.False(Row("Language").ShowRestartNote);
        }

        [Fact]
        public void PlayniteEnglishLocaleAliasMatchesTheEnglishChoice()
        {
            settings.Language = "en_US";
            var language = Catalog(source).Build().Groups.SelectMany(group => group.Rows).Single(row => row.Key == "Language");
            language.Refresh(source);
            Assert.Equal("English", language.ValueText);
            Assert.False(language.ShowRestartNote);

            source.Update(language, "fr_FR");
            language.Refresh(source);
            Assert.True(language.ShowRestartNote);
            source.Update(language, "english");
            language.Refresh(source);
            Assert.False(language.ShowRestartNote);
        }

        [Fact]
        public void EditImagesOpensAccountsAtTheKeyAndBackReturnsOnceWithoutAskingForIt()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var host = new Window { Name = SettingsScreen.HostName };
                var screen = new SettingsScreen(new LiveState(), new SettingsStore(null),
                    new MotionPublisher(host.Resources), Array.Empty<Palette>(), "");
                Assert.True(screen.Attach(host));
                var key = screen.Row("NagiCoreTextSteamGridDBKey");
                var asked = 0;
                var returned = 0;
                key.Open = () => asked++;
                var back = new NagiInput(PadButton.B, NagiAction.Back, InputKind.Press, InputSource.Controller);
                screen.OpenAt(key, () => returned++);
                Assert.Equal("Accounts", Assert.IsType<SettingsModel>(host.Content).Group.Key);
                Assert.True(key.IsFocused);
                Assert.Equal(HintPlace.SettingsEntry, screen.HintPlace);
                Assert.Equal(0, asked);
                screen.Handle(new NagiInput(PadButton.A, NagiAction.Confirm, InputKind.Press, InputSource.Controller));
                Assert.Equal(1, asked);
                screen.Handle(back);
                Assert.False(screen.IsOpen);
                Assert.Equal(1, returned);

                screen.OpenAt(key, () => returned++);
                screen.Close();
                screen.Open();
                Assert.False(key.IsFocused);
                Assert.Equal("Look", Assert.IsType<SettingsModel>(host.Content).Group.Key);
                screen.Handle(back);
                Assert.Equal(1, returned);
                host.Close();
                return System.Threading.Tasks.Task.CompletedTask;
            });
        }

        [Fact]
        public void SharedScreenRoutesEditsAndBackToTheActiveCatalog()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var host = new Window { Name = SettingsScreen.HostName };
                    var screen = new SettingsScreen(new LiveState(), new SettingsStore(null),
                        new MotionPublisher(new ResourceDictionary()), new Palette[0], "");
                    Assert.True(screen.Attach(host));
                    screen.Open(Catalog(source).Build(), source);
                    var model = (SettingsModel)host.Content;
                    Assert.Equal("Playnite settings", model.Title);
                    Assert.Equal("General", model.Group.Key);
                    var fullscreen = model.Group.Rows.Single(r => r.Key == "Open in fullscreen");
                    fullscreen.Pick.Execute(null);
                    Assert.True(settings.StartInFullscreen);
                    Assert.True(screen.RestartPending);
                    var back = new NagiInput(PadButton.B, NagiAction.Back, InputKind.Press, InputSource.Controller);
                    screen.Handle(back);
                    Assert.True(screen.IsOpen);
                    screen.Handle(back);
                    Assert.False(screen.IsOpen);
                    screen.Open();
                    Assert.False(screen.RestartPending);
                    Assert.Equal("Look", ((SettingsModel)host.Content).Group.Key);
                    screen.Handle(new NagiInput(PadButton.A, NagiAction.Confirm, InputKind.Press, InputSource.Controller));
                    screen.Handle(back);
                    Assert.True(screen.IsOpen);
                    screen.Handle(back);
                    Assert.False(screen.IsOpen);
                    host.Close();
                }
                catch (Exception e) { failure = e; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        [Fact]
        public void FrenchLocalizesTheCatalogAndKeepsInstalledLanguageNames()
        {
            Words.Use("fr");
            try
            {
                Assert.Equal("Paramètres Playnite", Catalog(source).Build().Title);
                Assert.Equal("Écran 2", Row("Screen").Options.Last().Label);
                Assert.Equal("50 %", Row("Interface sound volume").ValueText);
                Assert.Equal("Une fois par semaine", Row("Check for library updates").Options.Last().Label);
                Assert.Equal("English", Row("Language").ValueText);
            }
            finally { Words.Use("en"); }
        }

        [Fact]
        public void DisplayNumbersAreOneBasedAndMainDisplaySurvivesMonitorChanges()
        {
            var screen = Row("Screen");
            Assert.Equal("Main display", screen.ValueText);
            var two = screen.Options.Single(o => o.Label == "Display 2");
            source.Update(screen, two.Value);
            Assert.False(settings.Fullscreen.UsePrimaryDisplay);
            Assert.Equal(1, settings.Fullscreen.Monitor);
            Assert.True(Row("Screen").ShowRestartNote);
            source.Update(screen, screen.DefaultValue);
            Assert.True(settings.Fullscreen.UsePrimaryDisplay);
            Assert.False(Row("Screen").ShowRestartNote);
        }
    }
}
