using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class GamePauseTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "nagi-pause-" + Guid.NewGuid());

        public void Dispose()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        private string Game(params string[] files)
        {
            var bin = Path.Combine(root, "Game", "Binaries", "Win64");
            Directory.CreateDirectory(bin);
            foreach (var file in files) File.WriteAllText(Path.Combine(root, file), "x");
            return Path.Combine(bin, "Game.exe");
        }

        [Fact]
        public void FindsAntiCheatNearTheGame()
        {
            Assert.False(GamePause.HasAntiCheat(Game()));
            Directory.CreateDirectory(Path.Combine(root, "Game", "EasyAntiCheat"));
            Assert.True(GamePause.HasAntiCheat(Game()));
        }

        [Fact]
        public void FindsAntiCheatFilesUpToThreeFoldersAbove()
        {
            var exe = Game(Path.Combine("Game", "BEService_x64.exe"));
            Assert.True(GamePause.HasAntiCheat(exe));
        }

        [Theory]
        [InlineData(8, 8, true)]
        [InlineData(10, 0, false)]
        [InlineData(127, 0, false)]
        [InlineData(172, 20, false)]
        [InlineData(172, 40, true)]
        [InlineData(192, 168, false)]
        [InlineData(169, 254, false)]
        [InlineData(100, 100, false)]
        [InlineData(0, 0, false)]
        [InlineData(239, 1, false)]
        public void TellsTheInternetFromHome(byte a, byte b, bool internet) => Assert.Equal(internet, GamePause.IsInternet(a, b));

        [Theory]
        [InlineData(@"C:\Games\Hades\Hades.exe", @"C:\Games\Hades", true)]
        [InlineData(@"C:\Games\Hades\x64\Hades.exe", @"C:\Games\Hades\", true)]
        [InlineData(@"C:\Games\Hades2\Hades2.exe", @"C:\Games\Hades", false)]
        [InlineData(@"C:\Windows\explorer.exe", @"C:\Games\Hades", false)]
        [InlineData(null, @"C:\Games\Hades", false)]
        public void KnowsWhatIsInsideTheGamesFolder(string file, string folder, bool inside) => Assert.Equal(inside, GamePauser.IsInside(file, folder));

        [Theory]
        [InlineData(4999, false, false)]
        [InlineData(5000, false, true)]
        [InlineData(6400, true, false)]
        [InlineData(9000, true, false)]
        [InlineData(9000, false, true)]
        public void PauseWaitsForTheLaunchScreenAndTheStartupGracePeriod(int milliseconds, bool waiting, bool allowed)
        {
            Assert.Equal(allowed, GamePauser.CanPause(TimeSpan.FromMilliseconds(milliseconds), waiting));
        }

        [Fact]
        public void MissingStartTimeDoesNotAllowPause() => Assert.False(GamePauser.CanPause(null, false));

        [Fact]
        public void FreezesAndGivesBackAProcess()
        {
            using (var process = Process.Start(new ProcessStartInfo("ping", "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false }))
            {
                try
                {
                    Thread.Sleep(300);
                    Assert.Contains(process.Id, GamePause.WithChildren(process.Id));
                    Assert.True(GamePause.Suspend(process.Id));
                    Assert.True(Suspended(process));
                    Assert.True(GamePause.Resume(process.Id));
                    Assert.False(Suspended(process));
                    Assert.False(GamePause.IsOnline(new[] { process.Id }));
                }
                finally
                {
                    process.Kill();
                }
            }
        }

        private static bool Suspended(Process process)
        {
            process.Refresh();
            return process.Threads.Cast<ProcessThread>().All(t => t.ThreadState == System.Diagnostics.ThreadState.Wait && t.WaitReason == ThreadWaitReason.Suspended);
        }

        [Fact]
        public void PausingIsOnByDefault() => Assert.True(new NagiSettings().PauseOnGuide);
    }
}
