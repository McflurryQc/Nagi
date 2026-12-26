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

        [Theory]
        [InlineData(null, "connection check unavailable")]
        [InlineData(0, null)]
        [InlineData(42, "game has an active internet connection")]
        [InlineData(43, "child process has an active internet connection")]
        public void OnlyACompletedCheckWithoutInternetAllowsPause(int? owner, string reason) =>
            Assert.Equal(reason, GamePauser.ConnectionBlock(42, owner));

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

        private sealed class Sound : ISimpleAudioVolume
        {
            public bool Muted;
            public int ReadResult;
            public int Writes;
            public int GetMute(out bool mute) { mute = Muted; return ReadResult; }
            public int SetMute(bool mute, ref Guid context) { Writes++; Muted = mute; return 0; }
            public int GetMasterVolume(out float level) => throw new InvalidOperationException();
            public int SetMasterVolume(float level, ref Guid context) => throw new InvalidOperationException();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void GuideRestoresOnlyTheSoundItMutedEvenOnInterruptedEntry(bool interrupted)
        {
            var playing = new Sound();
            var muted = new Sound { Muted = true };
            var unknown = new Sound { ReadResult = -1 };
            var audio = new AppMute((family, visit) =>
            {
                Assert.Contains(4, family);
                visit(playing);
                visit(muted);
                visit(unknown);
            });
            var pauser = new GamePauser(new RunningGames(), null, () => true, audio);
            var lease = new PauseLease();
            pauser.Changed += () =>
            {
                if (!pauser.GuideOwnsPause) return;
                Assert.True(playing.Muted);
                Assert.True(muted.Muted);
                if (interrupted) throw new InvalidOperationException();
            };
            Func<bool> enter = () => pauser.TryEnterGuide(Settled(), new[] { 4 }, 0, false, () => lease);
            if (interrupted) Assert.Throws<InvalidOperationException>(() => enter());
            else Assert.True(enter());
            pauser.LeaveGuide(false);
            pauser.Stop();
            Assert.False(playing.Muted);
            Assert.True(muted.Muted);
            Assert.Equal(2, playing.Writes);
            Assert.Equal(0, muted.Writes);
            Assert.Equal(0, unknown.Writes);
            Assert.Equal(1, lease.Releases);
            Assert.Equal(PauseState.None, pauser.State);
        }

        private sealed class PauseLease : IDisposable
        {
            public int Releases;
            public void Dispose() => Releases++;
        }

        private static GuideTarget Settled() => new GuideTarget
        {
            Game = Guid.NewGuid(), Window = new IntPtr(1), ProcessId = 4, Profile = "profile",
            Borderless = true, InputIsolated = true, Elapsed = TimeSpan.FromSeconds(10)
        };

        [Theory]
        [InlineData(true, false, false, 0, true, false)]
        [InlineData(true, false, false, 4, true, true)]
        [InlineData(true, false, false, 5, true, true)]
        [InlineData(true, true, false, 0, true, true)]
        [InlineData(false, false, false, 0, true, true)]
        [InlineData(false, false, false, 4, true, true)]
        [InlineData(true, false, true, 0, false, false)]
        [InlineData(true, false, true, 4, false, false)]
        [InlineData(false, true, true, 4, false, false)]
        [InlineData(true, false, false, null, false, false)]
        [InlineData(false, false, false, null, false, false)]
        public void GuideChoosesPauseLiveOrHome(bool enabled, bool neverPause, bool protectedGame, int? owner,
            bool allowed, bool live)
        {
            var game = Settled();
            game.InputIsolated = false;
            var pauser = new GamePauser(new RunningGames(), null, () => enabled, new AppMute((_, visit) => { }));
            pauser.NeverPause = id => neverPause && id == game.Game;
            Assert.Equal(allowed, pauser.PrepareGuide(game, protectedGame, owner));
            Assert.Equal(live, game.Live);
            int calls = 0;
            Assert.Equal(allowed, pauser.TryEnterGuide(game, Array.Empty<int>(), owner, protectedGame, () =>
            {
                calls++;
                return new PauseLease();
            }));
            var paused = allowed && !live;
            Assert.Equal(paused ? 1 : 0, calls);
            Assert.Equal(paused, game.InputIsolated);
            Assert.Equal(paused ? PauseState.Paused : PauseState.None, pauser.State);
            pauser.Stop();
        }

        [Fact]
        public void GuideRejectsEarlyLaunchAndUnconfirmedPause()
        {
            var pauser = new GamePauser(new RunningGames(), null, () => true, new AppMute((_, visit) => { }));
            var target = Settled();
            target.Launching = true;
            Assert.False(pauser.TryEnterGuide(target, Array.Empty<int>(), 0, false, () => throw new InvalidOperationException()));
            Assert.False(pauser.TryEnterGuide(Settled(), Array.Empty<int>(), 0, false, () => null));
            Assert.False(pauser.GuideOwnsPause);
        }

        [Theory]
        [InlineData("stop")]
        [InlineData("leave")]
        [InlineData("shutdown")]
        [InlineData("setting")]
        public void CooperativePauseReleasesExactlyOnce(string reason)
        {
            var pauser = new GamePauser(new RunningGames(), null, () => true, new AppMute((_, visit) => { }));
            var lease = new PauseLease();
            var target = Settled();
            Assert.True(pauser.TryEnterGuide(target, Array.Empty<int>(), 0, false, () => lease));
            Assert.False(pauser.TryEnterGuide(target, Array.Empty<int>(), 0, false, () => lease));
            pauser.Stopped(Guid.NewGuid());
            Assert.True(pauser.GuideOwnsPause);
            if (reason == "stop") pauser.Stopped(target.Game);
            if (reason == "leave") pauser.LeaveGuide(true);
            if (reason == "shutdown") pauser.Stop();
            if (reason == "setting") pauser.Resume("disabled");
            Assert.Equal(1, lease.Releases);
            pauser.LeaveGuide(false);
            pauser.Stop();
            Assert.Equal(1, lease.Releases);
            Assert.Equal(PauseState.None, pauser.State);
        }

        [Fact]
        public void PausedGuideRequiresThePauseBeforeInputAndKeepsItOnHome()
        {
            var game = Settled();
            game.InputIsolated = false;
            var pauser = new GamePauser(new RunningGames(), null, () => true, new AppMute((_, visit) => { }));
            Assert.True(game.CanPresent(game.Window));
            Assert.Equal(GuideRoute.Home, game.Route(true, true, true, game.Window));
            Assert.False(pauser.TryEnterGuide(game, Array.Empty<int>(), 0, false, () => null));
            Assert.False(game.InputIsolated);
            pauser.NeverPause = id => id == game.Game;
            Assert.False(pauser.TryEnterGuide(game, Array.Empty<int>(), 0, false, () => throw new InvalidOperationException()));
            pauser.NeverPause = null;
            var lease = new PauseLease();
            Assert.True(pauser.TryEnterGuide(game, Array.Empty<int>(), 0, false, () => lease));
            Assert.Equal(GuideRoute.Overlay, game.Route(true, true, true, game.Window));
            pauser.TransferGuideToHome();
            pauser.LeaveGuide(true);
            Assert.False(pauser.GuideOwnsPause);
            Assert.Equal(0, lease.Releases);
            pauser.Resume("return from Home");
            pauser.Stop();
            Assert.Equal(1, lease.Releases);
        }

        [Theory]
        [InlineData(4, true, false)]
        [InlineData(5, true, false)]
        [InlineData(0, false, false)]
        [InlineData(0, true, true)]
        public void LiveGuideAndHomeLeaveAudioAndTheProcessAlone(int owner, bool pauseEnabled, bool neverPause)
        {
            var game = Settled();
            game.InputIsolated = false;
            var running = new RunningGames();
            running.Started(game.Game, game.ProcessId);
            var mute = new AppMute((_, visit) => throw new InvalidOperationException("Unexpected mute"));
            var pauser = new GamePauser(running, null, () => pauseEnabled, mute);
            pauser.NeverPause = id => neverPause && id == game.Game;
            pauser.GuideEnabled = () => true;
            Assert.True(pauser.PrepareGuide(game, false, owner));
            Assert.True(pauser.TryEnterGuide(game, new[] { game.ProcessId }, owner, false,
                () => throw new InvalidOperationException("Unexpected suspension")));
            Assert.False(game.InputIsolated);
            Assert.True(pauser.CanControlGuide(game));
            Assert.False(pauser.GuideOwnsPause);
            pauser.TransferGuideToHome();
            pauser.LeaveGuide(true);
            pauser.Pause();
            Assert.Equal(PauseState.None, pauser.State);
            pauser.Stop();
        }

        [Fact]
        public void OnlineHistorySurvivesReconnectsButDoesNotFollowAnotherGameOrRelaunch()
        {
            var game = Settled();
            var other = Settled();
            var pauser = new GamePauser(new RunningGames(), null, () => true);
            Assert.True(pauser.PrepareGuide(game, false, 5));
            Assert.True(game.Live);
            Assert.True(pauser.PrepareGuide(other, false, 0));
            Assert.False(other.Live);
            pauser.Stopped(other.Game);
            Assert.False(pauser.PrepareGuide(game, true, 0));
            Assert.False(pauser.PrepareGuide(game, false, null));
            var reopened = Settled();
            reopened.Game = game.Game;
            Assert.True(pauser.PrepareGuide(reopened, false, 0));
            Assert.True(reopened.Live);
            pauser.Stopped(game.Game);
            Assert.True(pauser.PrepareGuide(reopened, false, 0));
            Assert.False(reopened.Live);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(4)]
        public void AConnectionChangeDuringFocusHandoffCannotFreezeTheGame(int? owner)
        {
            var game = Settled();
            var pauser = new GamePauser(new RunningGames(), null, () => true);
            Assert.True(pauser.PrepareGuide(game, false, 0));
            Assert.False(pauser.TryEnterGuide(game, Array.Empty<int>(), owner, false,
                () => throw new InvalidOperationException("Unexpected suspension")));
            Assert.True(pauser.PrepareGuide(game, false, 0));
            Assert.Equal(owner.HasValue, game.Live);
        }

        [Fact]
        public void GuideOnlyTargetsTheReportedGameOrItsInstallFolder()
        {
            var games = new RunningGames { InstallFolder = _ => @"D:\Games\Title" };
            var id = Guid.NewGuid();
            games.Started(id, 44555);
            Assert.True(games.IsGuideProcess(id, 44555, @"D:\Other\Game.exe"));
            Assert.True(games.IsGuideProcess(id, 44556, @"D:\Games\Title\bin\Game.exe"));
            Assert.False(games.IsGuideProcess(id, 44555, @"D:\Games\Title\steam.exe"));
            Assert.False(games.IsGuideProcess(id, 44556, @"D:\Games\Other\Game.exe"));
            Assert.False(games.IsGuideProcess(id, 44555, null));
        }

        [Fact]
        public void PausingIsOnByDefault() => Assert.True(new NagiSettings().PauseOnGuide);
    }
}
