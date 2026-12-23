using System;
using System.Threading.Tasks;
using System.Windows.Threading;
using Xunit;

namespace Nagi.Core.Tests
{
    public class TrophySetupTests
    {
        private static readonly Guid First = new Guid("11111111-1111-1111-1111-111111111111");
        private static readonly Guid Second = new Guid("22222222-2222-2222-2222-222222222222");

        [Theory]
        [InlineData(TrophyPass.Recent, false)]
        [InlineData(TrophyPass.Missing, true)]
        [InlineData(TrophyPass.Full, true)]
        public void OnlyTheRoutineRefreshStartsOffTheDispatcher(TrophyPass pass, bool onDispatcher)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var ui = Dispatcher.CurrentDispatcher;
                bool? startedOnUi = null;
                await TrophySetup.StartRefresh(pass, () =>
                {
                    startedOnUi = ui.CheckAccess();
                    return Task.CompletedTask;
                });

                Assert.Equal(onDispatcher, startedOnUi);
                Assert.True(ui.CheckAccess());
            });
        }

        [Theory]
        [InlineData(TrophyPass.Missing, 0, 0, false)]
        [InlineData(TrophyPass.Full, 0, 0, false)]
        [InlineData(TrophyPass.Recent, 0, 0, true)]
        [InlineData(TrophyPass.Recent, 1999, 59, true)]
        [InlineData(TrophyPass.Recent, 2000, 1, false)]
        [InlineData(TrophyPass.Recent, 0, 60, false)]
        public void OnlyRoutineChecksWaitForAPauseAndNeverIndefinitely(TrophyPass pass, int idleMs, int waited, bool expected)
        {
            Assert.Equal(expected, TrophySetup.WaitForNavigation(pass, TimeSpan.FromMilliseconds(idleMs), waited));
        }

        [Fact]
        public async Task AFailedBackgroundRefreshReportsItsError()
        {
            var error = new InvalidOperationException();
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                TrophySetup.StartRefresh(TrophyPass.Recent, () => throw error));
            Assert.Same(error, failure);
        }

        [Fact]
        public void AFreshStartChecksEveryGameTheAddonHoldsNothingFor()
        {
            var plan = TrophySetupNote.Plan(new string[0], "4.3.0", false, true);

            Assert.Equal(TrophyPass.Missing, plan.Pass);
            Assert.False(plan.Resuming);
            Assert.True(plan.MarksSetupDone);
        }

        [Fact]
        public void ACheckCutShortGoesOnWithTheGamesLeft()
        {
            var plan = TrophySetupNote.Plan(new[] { "started", "total 384", First.ToString(), Second.ToString() }, "4.3.0", false, true);

            Assert.Equal(TrophyPass.Missing, plan.Pass);
            Assert.True(plan.Resuming);
            Assert.Equal(384, plan.Total);
            Assert.Equal(new[] { First, Second }, plan.Checked);
        }

        [Fact]
        public void ACheckCutBeforeAnyGameStartsAgain()
        {
            var plan = TrophySetupNote.Plan(new[] { "started" }, "4.3.0", false, true);

            Assert.Equal(TrophyPass.Missing, plan.Pass);
            Assert.False(plan.Resuming);
        }

        [Fact]
        public void AfterADoneCheckEveryStartChecksTheGamesPlayedLast()
        {
            var plan = TrophySetupNote.Plan(new[] { "done 4.3.0 steam" }, "4.3.0", false, true);

            Assert.Equal(TrophyPass.Recent, plan.Pass);
            Assert.False(plan.MarksSetupDone);
        }

        [Fact]
        public void ANewAddonVersionChecksEveryGameAgain()
        {
            var plan = TrophySetupNote.Plan(new[] { "done 4.2.1 steam" }, "4.3.0", false, true);

            Assert.Equal(TrophyPass.Missing, plan.Pass);
            Assert.False(plan.Resuming);
        }

        [Fact]
        public void ADoneCheckWithoutASteamAccountIsDoneInFullOnceOneIsSet()
        {
            Assert.Equal(TrophyPass.Full, TrophySetupNote.Plan(new[] { "done 4.3.0" }, "4.3.0", false, true).Pass);
            Assert.Equal(TrophyPass.Recent, TrophySetupNote.Plan(new[] { "done 4.3.0" }, "4.3.0", false, false).Pass);
        }

        [Fact]
        public void GivingTheAddonASteamAccountChecksEveryGameInFull()
        {
            var plan = TrophySetupNote.Plan(new[] { "started", "total 10", First.ToString() }, "4.3.0", true, true);

            Assert.Equal(TrophyPass.Full, plan.Pass);
            Assert.False(plan.Resuming);
        }

        [Fact]
        public void TheFinishedNoteCarriesTheVersionAndTheSteamTag()
        {
            Assert.Equal("done 4.3.0 steam", TrophySetupNote.Finished("4.3.0", true));
            Assert.Equal("done 4.3.0", TrophySetupNote.Finished("4.3.0", false));
        }

        [Fact]
        public void SteamDesktopsMostRecentUserWins()
        {
            const string vdf = "\"users\"\n{\n\t\"76561198000000001\"\n\t{\n\t\t\"AccountName\"\t\t\"one\"\n\t\t\"MostRecent\"\t\t\"0\"\n\t}\n" +
                               "\t\"76561198000000002\"\n\t{\n\t\t\"AccountName\"\t\t\"two\"\n\t\t\"MostRecent\"\t\t\"1\"\n\t}\n}\n";

            Assert.Equal("76561198000000002", SteamDesktopUsers.MostRecent(vdf));
        }

        [Fact]
        public void WithoutAMostRecentUserTheFirstIsTaken()
        {
            const string vdf = "\"users\"\n{\n\t\"76561198000000001\"\n\t{\n\t\t\"AccountName\"\t\t\"one\"\n\t}\n}\n";

            Assert.Equal("76561198000000001", SteamDesktopUsers.MostRecent(vdf));
            Assert.Null(SteamDesktopUsers.MostRecent(""));
        }
    }
}
