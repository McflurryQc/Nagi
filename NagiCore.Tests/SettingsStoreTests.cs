using System;
using System.Collections.Generic;
using System.IO;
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
        public void DefaultsMatchTheSpecs()
        {
            var settings = new NagiSettings();

            Assert.Equal("nagi", settings.Palette);
            Assert.Equal("", settings.Accent);
            Assert.Equal(18, settings.Corners);
            Assert.Equal(MotionStyle.Fluid, settings.Motion);
            Assert.False(settings.PerformanceMode);
            Assert.True(settings.Clock);
            Assert.Equal("JumpBackIn", settings.DefaultShelf);
            Assert.Equal(CoverSize.Medium, settings.CoverSize);
            Assert.Equal(LibrarySort.LastPlayed, settings.DefaultSort);
            Assert.Equal(HltbTimes.MainStory, settings.HltbTimes);
            Assert.Equal(ButtonStyle.Xbox, settings.ButtonStyle);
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
                s.DefaultShelf = "Installed";
                s.CoverSize = CoverSize.Large;
                s.DefaultSort = LibrarySort.HowLongToBeat;
                s.HltbTimes = HltbTimes.Off;
                s.ButtonStyle = ButtonStyle.PlayStation;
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
            Assert.Equal("Installed", restarted.DefaultShelf);
            Assert.Equal(CoverSize.Large, restarted.CoverSize);
            Assert.Equal(LibrarySort.HowLongToBeat, restarted.DefaultSort);
            Assert.Equal(HltbTimes.Off, restarted.HltbTimes);
            Assert.Equal(ButtonStyle.PlayStation, restarted.ButtonStyle);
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
    }
}
