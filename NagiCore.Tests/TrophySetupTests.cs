using System;
using Xunit;

namespace Nagi.Core.Tests
{
    public class TrophySetupTests
    {
        private static readonly Guid First = new Guid("11111111-1111-1111-1111-111111111111");
        private static readonly Guid Second = new Guid("22222222-2222-2222-2222-222222222222");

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
