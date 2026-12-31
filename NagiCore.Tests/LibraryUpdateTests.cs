using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Input;
using Xunit;

namespace Nagi.Core.Tests
{
    public class LibraryUpdateTests
    {
        [Fact]
        public void PersonalResultsRefocusTheGameAfterSortingOrFallBackAfterRemoval()
        {
            var one = System.Guid.NewGuid();
            var two = System.Guid.NewGuid();
            Assert.Equal(two, LibraryFocus.Pick(new[] { one, two }, two));
            Assert.Equal(two, LibraryFocus.Pick(new[] { two, one }, two));
            Assert.Equal(one, LibraryFocus.Pick(new[] { one }, two));
            Assert.Null(LibraryFocus.Pick(new object[0], two));
        }

        private sealed class Settings
        {
            public bool DownloadMetadataOnImport { get; set; }
        }

        private sealed class FullscreenModel
        {
            public Settings AppSettings { get; } = new Settings();
            public bool ProgressActive { get; set; }
            public List<bool[]> Calls { get; } = new List<bool[]>();
            public TaskCompletionSource<bool> Done = new TaskCompletionSource<bool>();

            public Task UpdateLibrary(bool metadata, bool integrations, bool emulators)
            {
                Calls.Add(new[] { metadata, integrations, emulators });
                return Done.Task;
            }

            public void UpdateLibrary(string plugin) => throw new System.InvalidOperationException();
        }

        [Fact]
        public async Task FullscreenUpdateUsesCurrentImportSettingsAndIgnoresDuplicateRequests()
        {
            var main = new FullscreenModel();
            var update = LibraryUpdate.Find(main);
            main.ProgressActive = true;
            await update.Start();
            Assert.Empty(main.Calls);
            main.ProgressActive = false;
            main.AppSettings.DownloadMetadataOnImport = true;
            var first = update.Start();
            Assert.True(update.Updating);
            Assert.Equal("Updating…", update.Detail);
            await update.Start();
            Assert.Equal(new[] { true, true, true }, Assert.Single(main.Calls));
            main.Done.SetResult(true);
            await first;
            Assert.False(update.Updating);
            Assert.Equal("Scan for changes", update.Detail);
            main.AppSettings.DownloadMetadataOnImport = false;
            await update.Start();
            Assert.Equal(new[] { false, true, true }, main.Calls[1]);
        }

        private sealed class CommandModel
        {
            public bool DatabaseUpdateRunning { get; set; }
            public int Runs;
            public ICommand UpdateGamesCommand => new ActionCommand(() => { Runs++; DatabaseUpdateRunning = true; });
        }

        [Fact]
        public async Task CommandUpdateTracksExternalAndLocalProgress()
        {
            var main = new CommandModel();
            var update = LibraryUpdate.Find(main);
            await update.Start();
            Assert.True(update.Updating);
            Assert.Equal("Updating…", update.Detail);
            await update.Start();
            Assert.Equal(1, main.Runs);
            main.DatabaseUpdateRunning = false;
            Assert.False(update.Updating);
            Assert.Equal("Scan for changes", update.Detail);
        }

        [Fact]
        public void MissingOrUnrelatedActionHasNoTile() => Assert.Null(LibraryUpdate.Find(new object()));
    }
}
