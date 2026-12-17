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
        public void TheGamesWindowIsNotALauncherLeftWaiting()
        {
            var game = Seen(2, 2, fromGame: true);

            Assert.Null(LaunchWindows.InFrontNow(new[] { game }, Play.AddSeconds(30)));
        }

        [Fact]
        public void ALauncherWaitingNextToTheGameStillComesInFront()
        {
            var game = Seen(1, 1, fromGame: true);
            var dialog = Seen(2, 3);

            Assert.Same(dialog, LaunchWindows.InFrontNow(new[] { game, dialog }, Play.AddSeconds(13)));
        }

        private static LaunchSight Sight(double? started = null, double? windowUp = null, bool covers = false, double settled = 0,
            double sounding = 0) => new LaunchSight
            {
                SinceStarted = Seconds(started),
                WindowUp = Seconds(windowUp),
                CoversScreen = covers,
                Settled = TimeSpan.FromSeconds(settled),
                Sounding = TimeSpan.FromSeconds(sounding)
            };

        private static bool Ready(double? started = null, double? windowUp = null, bool covers = false, double settled = 0,
            double sounding = 0) => LaunchReady.HandOver(Sight(started, windowUp, covers, settled, sounding));

        private static TimeSpan? Seconds(double? value) => value == null ? (TimeSpan?)null : TimeSpan.FromSeconds(value.Value);

        [Fact]
        public void NothingYetKeepsTheArt()
        {
            Assert.False(Ready());
            Assert.False(Ready(started: 5));
        }

        [Fact]
        public void ASilentLoadingScreenKeepsTheArt()
        {
            Assert.False(Ready(started: 0.5, windowUp: 0, covers: true));
            Assert.False(Ready(started: 0.5, windowUp: 4, covers: true, settled: 4.9));
        }

        [Fact]
        public void TheGamesSoundOnAFullScreenWindowGetsTheHandOff()
        {
            Assert.False(Ready(started: 3, windowUp: 6, covers: true, settled: 1, sounding: 0.3));
            Assert.True(Ready(started: 3, windowUp: 6, covers: true, settled: 1, sounding: 0.4));
            Assert.Equal("the game is making sound", LaunchReady.Reason(Sight(3, 6, true, 1, 0.4)));
        }

        [Fact]
        public void ALauncherMakingSoundStillWaitsForItsEightSeconds()
        {
            Assert.False(Ready(started: 1, windowUp: 2, sounding: 2));
            Assert.True(Ready(started: 1, windowUp: 8));
            Assert.Equal("its window has been up 8 s", LaunchReady.Reason(Sight(1, 8)));
        }

        [Fact]
        public void ASilentGameSettledForFiveSecondsGetsTheHandOff()
        {
            Assert.True(Ready(started: 3, windowUp: 6, covers: true, settled: 5));
            Assert.Equal("its window held still 5 s without sound", LaunchReady.Reason(Sight(3, 6, true, 5)));
        }

        [Fact]
        public void AWindowSettledBeforePlayniteReportsTheStartGetsTheHandOff()
        {
            Assert.True(Ready(started: null, windowUp: 5, covers: true, settled: 5));
        }

        [Fact]
        public void AFullScreenWindowThatNeverSettlesGetsTheHandOffAfterFifteenSeconds()
        {
            Assert.False(Ready(started: 3, windowUp: 14.9, covers: true));
            Assert.True(Ready(started: 3, windowUp: 15, covers: true));
            Assert.Equal("its window has been up 15 s", LaunchReady.Reason(Sight(3, 15, true)));
        }

        [Fact]
        public void NoWindowFortyFiveSecondsAfterTheStartHandsOver()
        {
            Assert.False(Ready(started: 44.9));
            Assert.True(Ready(started: 45));
            Assert.Equal("no window of the game showed", LaunchReady.Reason(Sight(45)));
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
