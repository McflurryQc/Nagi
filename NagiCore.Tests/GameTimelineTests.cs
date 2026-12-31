using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    [Collection("Words")]
    public class GameTimelineTests : IDisposable
    {
        private static readonly DateTime Today = new DateTime(2026, 12, 5);

        public void Dispose() => Words.Use("en");

        private static PlaySession Played(DateTime start, double hours) => new PlaySession(start, (ulong)(hours * 3600));

        private static Trophy Unlock(DateTime local, string name = "T", int order = 0) =>
            new Trophy { Name = name, Unlocked = true, UnlockedAt = local.ToUniversalTime(), Order = order };

        private static GameHistory Build(PlaySession[] sessions, Trophy[] trophies, double totalHours = 0, DateTime? added = null) =>
            GameTimeline.Build(sessions, trophies, (ulong)(totalHours * 3600), added);

        [Fact]
        public void AFileGivesLocalStartsOldestFirst()
        {
            var json = "{\"Items\":[{\"DateSession\":\"2026-12-03T02:13:00.84Z\",\"ElapsedSeconds\":3600,\"Details\":[]}," +
                       "{\"DateSession\":\"2026-11-19T18:19:41.22Z\",\"ElapsedSeconds\":32},{\"DateSession\":null,\"ElapsedSeconds\":5}]}";

            var sessions = PlaySessionFile.Parse(json);

            Assert.Equal(2, sessions.Count);
            Assert.Equal(new DateTime(2026, 11, 19, 18, 19, 41, 220, DateTimeKind.Utc).ToLocalTime(), sessions[0].Start);
            Assert.Equal(3600UL, sessions[1].Seconds);
            Assert.Equal(new DateTime(2026, 12, 3, 2, 13, 0, 840, DateTimeKind.Utc).ToLocalTime().Date, sessions[1].Start.Date);
        }

        [Fact]
        public void AMissingOrBrokenFileGivesNoSessionsAndLogsOnlyItsName()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nagi-sessions-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var broken = Guid.NewGuid();
                File.WriteAllText(Path.Combine(folder, broken + ".json"), "{\"Items\":[{\"DateSession\":\"2026-");
                var reader = new PlaySessions(folder);

                Assert.Empty(reader.For(Guid.NewGuid()));
                var lines = new System.Collections.Generic.List<string>();
                Action<string> listen = lines.Add;
                NagiLog.Written += listen;
                try { Assert.Empty(reader.For(broken)); }
                finally { NagiLog.Written -= listen; }
                var line = Assert.Single(lines);
                Assert.Contains(broken + ".json", line);
                Assert.DoesNotContain(folder, line);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void ADayWithPlayAndUnlocks()
        {
            var at = Today.AddHours(14);
            var days = Build(new[] { Played(at, 4) }, new[] { Unlock(at.AddHours(1), "a"), Unlock(at.AddHours(2), "b"), Unlock(at.AddHours(3), "c") }).Days;

            var day = Assert.Single(days);
            Assert.Equal("Today", GameTimeline.Title(day.Date, Today));
            Assert.Equal("Played 4 h", GameTimeline.PlayedText(day));
            Assert.Equal("Unlocked 3 achievements", GameTimeline.UnlockedText(day));
            Assert.Equal(new[] { "a", "b", "c" }, day.Unlocks.Select(t => t.Name));
        }

        [Fact]
        public void ADayWithUnlocksOnlyHasNoPlayTime()
        {
            var day = Assert.Single(Build(new PlaySession[0], Enumerable.Range(0, 7).Select(i => Unlock(Today.AddDays(-40).AddHours(10 + i))).ToArray()).Days);

            Assert.Null(day.PlayedSeconds);
            Assert.Null(GameTimeline.PlayedText(day));
            Assert.Equal("Unlocked 7 achievements", GameTimeline.UnlockedText(day));
        }

        [Fact]
        public void ADayWithPlayOnly()
        {
            var yesterday = Today.AddDays(-1).AddHours(20);
            var days = Build(new[] { Played(Today.AddDays(-30), 1), Played(yesterday, 2) }, null, 3).Days;

            Assert.Equal("Yesterday", GameTimeline.Title(days[0].Date, Today));
            Assert.Equal("Played 2 h", GameTimeline.PlayedText(days[0]));
            Assert.Null(GameTimeline.UnlockedText(days[0]));
        }

        [Fact]
        public void ShortLaunchesAndShortPlayOnlyDaysAreLeftOut()
        {
            var sessions = new[]
            {
                Played(Today.AddDays(-100), 3),
                new PlaySession(Today.AddDays(-50).AddHours(9), 59),
                Played(Today.AddDays(-20), 10 / 60.0),
                Played(Today.AddDays(-10), 10 / 60.0),
            };
            var days = Build(sessions, new[] { Unlock(Today.AddDays(-10).AddHours(12)) }, 3.4).Days;

            Assert.Equal(new[] { Today.AddDays(-10), Today.AddDays(-100) }, days.Select(d => d.Date));
            Assert.Equal(90, days[0].GapBelow);
        }

        [Fact]
        public void AShortFirstDayStays()
        {
            var days = Build(new[] { Played(Today.AddDays(-5), 10 / 60.0), Played(Today.AddDays(-1), 2) }, null, 2.2).Days;

            Assert.Equal(2, days.Count);
            Assert.True(days[1].FirstPlayed);
        }

        [Fact]
        public void ASessionPastMidnightCountsOnTheDayItStarted()
        {
            var day = Assert.Single(Build(new[] { Played(Today.AddDays(-3).AddHours(23), 3) }, null, 3).Days);

            Assert.Equal(Today.AddDays(-3), day.Date);
            Assert.Equal(3 * 3600UL, day.PlayedSeconds);
        }

        [Fact]
        public void FirstPlayedOnlyWhenTheSessionsAccountForThePlaytime()
        {
            var sessions = new[] { Played(Today.AddDays(-60), 5), Played(Today.AddDays(-2), 5) };

            Assert.True(Build(sessions, null, 10.9).Days.Last().FirstPlayed);
            Assert.False(Build(sessions, null, 12).Days.Last().FirstPlayed);
            Assert.True(Build(new[] { Played(Today.AddDays(-1), 1) }, null, 1 + 9 / 60.0).Days.Last().FirstPlayed);

            var trophyFirst = Build(sessions, new[] { Unlock(Today.AddDays(-90).AddHours(12)) }, 10).Days;
            Assert.DoesNotContain(trophyFirst, d => d.FirstPlayed);
        }

        [Fact]
        public void TheEarliestUnlockIsTheFirstTrophy()
        {
            var days = Build(new[] { Played(Today.AddDays(-9), 2) }, new[] { Unlock(Today.AddDays(-3).AddHours(9)), Unlock(Today.AddDays(-6).AddHours(9)) }, 2).Days;

            Assert.Equal(new[] { false, true, false }, days.Select(d => d.FirstTrophy));
            Assert.True(days[2].FirstPlayed);
        }

        [Fact]
        public void TheLibraryLineEndsTheListWhenItIsNoLaterThanTheOldestDay()
        {
            var oldest = new DateTime(2026, 6, 10);
            var sessions = new[] { Played(oldest.AddHours(12), 2) };

            var history = Build(sessions, null, 2, new DateTime(2025, 12, 1, 15, 0, 0));
            Assert.Equal(new DateTime(2025, 12, 1), history.Added);
            Assert.Equal((int)(oldest - new DateTime(2025, 12, 1)).TotalDays, history.Days.Last().GapBelow);
            Assert.Equal("6 months later", GameTimeline.GapText(oldest, history.Added.Value));

            Assert.Null(Build(sessions, null, 2, oldest.AddDays(3)).Added);
            Assert.Null(Build(sessions, null, 2, new DateTime(1970, 1, 1)).Added);
            Assert.Null(Build(new PlaySession[0], null, 0, new DateTime(2025, 1, 1)).Added);
            Assert.Null(Build(sessions, null, 2, oldest.AddDays(-10)).Days.Last().GapBelow);
        }

        [Fact]
        public void NeitherSourceGivesNoDays()
        {
            Assert.Empty(Build(null, null, 50).Days);
        }

        [Theory]
        [InlineData(30, null)]
        [InlineData(31, "4 weeks later")]
        [InlineData(59, "8 weeks later")]
        public void GapsInWeeksUnderSixtyDays(int days, string expected)
        {
            var history = Build(new[] { Played(Today.AddDays(-days), 1), Played(Today, 1) }, null, 2);
            Assert.Equal(expected == null ? (int?)null : days, history.Days[0].GapBelow);
            if (expected != null) Assert.Equal(expected, GameTimeline.GapText(Today, Today.AddDays(-days)));
        }

        [Fact]
        public void GapsInMonthsThenYears()
        {
            Assert.Equal("8 months later", GameTimeline.GapText(new DateTime(2026, 9, 20), new DateTime(2026, 1, 10)));
            Assert.Equal("2 months later", GameTimeline.GapText(new DateTime(2026, 4, 1), new DateTime(2026, 1, 31)));
            Assert.Equal("23 months later", GameTimeline.GapText(new DateTime(2026, 12, 4), new DateTime(2024, 12, 5)));
            Assert.Equal("2 years later", GameTimeline.GapText(new DateTime(2026, 12, 5), new DateTime(2024, 12, 5)));
            Assert.Equal("3 years later", GameTimeline.GapText(new DateTime(2026, 12, 5), new DateTime(2023, 1, 5)));
        }

        [Fact]
        public void SteamDatesAreRewrittenAndOtherTextIsKept()
        {
            var now = new DateTime(2026, 12, 16);
            Assert.Equal("October 26, 2018", Dates.Steam("Oct 26, 2018", now));
            Assert.Equal("October 22", Dates.Steam("22 Oct, 2026", now));
            Assert.Equal("Q1 2027", Dates.Steam("Q1 2027", now));
            Assert.Equal("December 10 · 10:31 AM", Dates.DayAndTime(new DateTime(2026, 12, 10, 10, 31, 0), now));

            Words.Use("fr");
            Assert.Equal("26 octobre 2018", Dates.Steam("Oct 26, 2018", now));
        }

        [Fact]
        public void TimesFollowTheWindowsClockWhenNagiCoreSetsIt()
        {
            var afternoon = new DateTime(2026, 12, 16, 13, 5, 0);
            try
            {
                Assert.Equal("1:05 PM", Dates.Time(afternoon));
                Dates.TimeCulture = () => new System.Globalization.CultureInfo("fr-FR", false);
                Assert.Equal("13:05", Dates.Time(afternoon));
                Assert.Equal("December 16 · 13:05", Dates.DayAndTime(afternoon, afternoon));
                Dates.TimeCulture = () => new System.Globalization.CultureInfo("en-US", false);
                Assert.Equal("1:05 PM", Dates.Time(afternoon));
            }
            finally
            {
                Dates.TimeCulture = null;
            }
        }

        [Fact]
        public void ManageGamesWritesLastPlayedLikeEveryOtherScreen()
        {
            var now = new DateTime(2026, 12, 16);
            Assert.Equal("May 12", StorageScreen.Played(new StorageGame { Played = new DateTime(2026, 5, 12, 12, 0, 0).ToUniversalTime() }, now));
            Assert.Equal("May 12, 2025", StorageScreen.Played(new StorageGame { Played = new DateTime(2025, 5, 12, 12, 0, 0).ToUniversalTime() }, now));
            Assert.Equal("Never", StorageScreen.Played(new StorageGame(), now));
        }

        [Fact]
        public void TitlesDropTheYearOnlyInTheCurrentYear()
        {
            Assert.Equal("March 14, 2025", GameTimeline.Title(new DateTime(2025, 3, 14), Today));
            Assert.Equal("March 14", GameTimeline.Title(new DateTime(2026, 3, 14), Today));

            Words.Use("fr");
            Assert.Equal("Aujourd’hui", GameTimeline.Title(Today, Today));
            Assert.Equal("14 mars 2025", GameTimeline.Title(new DateTime(2025, 3, 14), Today));
            Assert.Equal("8 mois plus tard", GameTimeline.GapText(new DateTime(2026, 9, 20), new DateTime(2026, 1, 10)));
            Assert.Equal("1 succès débloqué", GameTimeline.UnlockedText(Build(null, new[] { Unlock(Today.AddHours(9)) }).Days[0]));
        }

        [Fact]
        public void DurationsLikeNagisOtherPlayTimes()
        {
            Assert.Equal("1 min", MetaText.Duration(30));
            Assert.Equal("45 min", MetaText.Duration(45 * 60));
            Assert.Equal("4 h", MetaText.Duration(4 * 3600));
            Assert.Equal("1 h 20 min", MetaText.Duration(80 * 60));
            Assert.Equal("Unlocked 1 achievement", GameTimeline.UnlockedText(Build(null, new[] { Unlock(Today.AddHours(9)) }).Days[0]));
        }
    }
}
