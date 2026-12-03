using System;
using Nagi.Core;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class LaunchTests
    {
        private static readonly Guid SteamId = Guid.NewGuid();
        private static readonly Guid RetroArchId = Guid.NewGuid();

        private static string Source(GameAction action, Guid pluginId) =>
            LaunchText.Source(action, id => id == RetroArchId ? "RetroArch" : null, pluginId, id => id == SteamId ? "Steam" : null);

        [Fact]
        public void StatusNamesTheSource()
        {
            Assert.Equal("Starting through Steam…", LaunchText.Status(true, "Steam"));
            Assert.Equal("Starting…", LaunchText.Status(true, null));
            Assert.Equal("Starting…", LaunchText.Status(true, " "));
            Assert.Equal("Running", LaunchText.Status(false, "Steam"));
        }

        [Fact]
        public void SteamGameGoesThroughSteam()
        {
            Assert.Equal("Steam", Source(null, SteamId));
        }

        [Fact]
        public void EmulatedGameGoesThroughItsEmulator()
        {
            var action = new GameAction { Type = GameActionType.Emulator, EmulatorId = RetroArchId };

            Assert.Equal("RetroArch", Source(action, Guid.Empty));
        }

        [Fact]
        public void GameAddedByHandGoesThroughNothing()
        {
            var action = new GameAction { Type = GameActionType.File, Path = @"C:\Apps\Plex\Plex.exe" };

            Assert.Null(Source(action, Guid.Empty));
        }

        [Fact]
        public void LibraryWithoutItsAddOnIsNotNamed()
        {
            Assert.Null(Source(null, Guid.NewGuid()));
        }

        [Fact]
        public void FolderMatchesOnlyItsOwnFiles()
        {
            var folder = LaunchFolder.Normalize(@"C:\Games\Foo\");

            Assert.Equal(@"C:\Games\Foo\", folder);
            Assert.True(LaunchFolder.Contains(folder, @"C:\Games\Foo\Bin\foo.exe"));
            Assert.True(LaunchFolder.Contains(folder, @"c:\games\foo\foo.exe"));
            Assert.False(LaunchFolder.Contains(folder, @"C:\Games\FooBar\foobar.exe"));
            Assert.False(LaunchFolder.Contains(folder, null));
        }

        [Fact]
        public void FolderWithoutTrailingSeparatorIsTheSame()
        {
            Assert.Equal(@"C:\Games\Foo\", LaunchFolder.Normalize(@"C:\Games\Foo"));
        }

        private static readonly DateTime Play = new DateTime(2026, 12, 3, 16, 0, 0);

        private static SeenWindow Seen(int handle, double secondsAfterPlay, bool fromGame = false) =>
            new SeenWindow(new IntPtr(handle), Play.AddSeconds(secondsAfterPlay), fromGame);

        [Fact]
        public void TheGamesWindowComesInFrontAtOnce()
        {
            var popup = Seen(1, 0.1);
            var game = Seen(2, 2, fromGame: true);

            Assert.Same(game, LaunchWindows.InFrontNow(new[] { popup, game }, Play.AddSeconds(2.1)));
        }

        [Fact]
        public void AShortPopUpStaysUnder()
        {
            Assert.Null(LaunchWindows.InFrontNow(new[] { Seen(1, 0.1) }, Play.AddSeconds(4)));
        }

        [Fact]
        public void AWindowLeftWaitingComesInFrontAfterTenSeconds()
        {
            var dialog = Seen(1, 3);

            Assert.Null(LaunchWindows.InFrontNow(new[] { dialog }, Play.AddSeconds(12.9)));
            Assert.Same(dialog, LaunchWindows.InFrontNow(new[] { dialog }, Play.AddSeconds(13)));
        }

        [Fact]
        public void NothingShownNothingInFront()
        {
            Assert.Null(LaunchWindows.InFrontNow(new SeenWindow[0], Play.AddSeconds(30)));
        }

        [Fact]
        public void NoFolderMatchesNothing()
        {
            Assert.Null(LaunchFolder.Normalize(""));
            Assert.Null(LaunchFolder.Normalize(null));
            Assert.False(LaunchFolder.Contains(null, @"C:\Games\Foo\foo.exe"));
        }
    }
}
