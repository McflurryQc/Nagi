using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    [Collection("Words")]
    public class ReplayTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Local);
        private readonly Game game = new Game { Id = Guid.NewGuid(), Name = "Bravo" };

        private ReplayHistory History(params PlaySession[] sessions)
        {
            PlaySessionFileState Read(Guid id, out IReadOnlyList<PlaySession> items)
            {
                items = sessions;
                return PlaySessionFileState.Readable;
            }
            return ReplayHistory.Read(Read, ActivityGame.Capture(new[] { game }), Now, default);
        }

        [Fact]
        public void VisibleLibraryOnlyAndPartialRead()
        {
            var path = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())).FullName;
            try
            {
                var hidden = new Game { Id = Guid.NewGuid(), Hidden = true };
                var broken = new Game { Id = Guid.NewGuid() };
                foreach (var id in new[] { game.Id, hidden.Id, Guid.NewGuid() })
                    File.WriteAllText(Path.Combine(path, id + ".json"), "{\"Items\":[{\"DateSession\":\"2020-02-12T12:00:00Z\",\"ElapsedSeconds\":61}]}");
                File.WriteAllText(Path.Combine(path, broken.Id + ".json"), "{");
                var history = ReplayHistory.Read(new PlaySessions(path).Read, ActivityGame.Capture(new[] { game, hidden, broken }), Now, default);
                Assert.True(history.Incomplete);
                Assert.Equal(game.Id, Assert.Single(history.Sessions).GameId);
                Assert.Equal(2020, history.Periods().First().Year);
                Assert.Equal(2, history.Periods().ElementAt(1).Month);
            }
            finally { Directory.Delete(path, true); }
        }

        [Fact]
        public void LocalStartAndCoverage()
        {
            var start = new DateTime(2025, 12, 31, 23, 30, 0);
            var h = History(new PlaySession(start, 7200), new PlaySession(start, 60),
                new PlaySession(start, 59), new PlaySession(Now.AddMinutes(1), 60), new PlaySession(Now, 90));
            var dec = new ReplayStats(h, new ReplayPeriod(2025, 12), DayOfWeek.Sunday);
            Assert.Equal(7260UL, dec.Total.Seconds);
            Assert.Equal(2, dec.Total.Sessions);
            Assert.Equal(-1, dec.Levels[0]);
            Assert.Equal(0, new ReplayStats(h, new ReplayPeriod(2026, 1), DayOfWeek.Sunday).Total.Sessions);
            var current = new ReplayStats(h, new ReplayPeriod(2026, 12), DayOfWeek.Sunday);
            Assert.Equal(0, current.Levels[0]);
            Assert.Equal(-2, current.Levels[27]);
            Assert.Equal(90UL, current.Total.Seconds);
        }

        [Fact]
        public void LeapYearCalendarAndLocalStreak()
        {
            var h = History(new PlaySession(new DateTime(2000, 2, 29), 3599),
                new PlaySession(new DateTime(2000, 4, 1), 3600), new PlaySession(new DateTime(2000, 4, 2), 7200),
                new PlaySession(new DateTime(2000, 4, 3), 10800));
            var s = new ReplayStats(h, new ReplayPeriod(2000), DayOfWeek.Sunday);
            Assert.Equal(54, s.Columns);
            Assert.Equal(53, new ReplayStats(h, s.Period, DayOfWeek.Monday).Columns);
            Assert.Equal(366, s.Levels.Length);
            Assert.Equal(new[] { 1, 2, 3, 4 }, s.Levels.Where(l => l > 0));
            Assert.Equal(3, s.Streak);
            Assert.Equal(3, s.PeakBar);
            Assert.Equal(10800UL, s.Longest);
            Assert.Equal(100, s.Share);
            Assert.Equal(6299UL, s.Average);
            Assert.Equal(s.Total.Seconds, s.Bars.Aggregate(0UL, (a, b) => a + b));
        }

        [Fact]
        public void TiesAndSaturatingSums()
        {
            var h = History(new PlaySession(Now, 3600));
            var other = ActivityGame.Capture(new[] { new Game { Id = Guid.NewGuid(), Name = "Alpha" } })[0];
            h.Sessions.Add(new ActivitySession(other, new PlaySession(Now.Date.AddDays(-1), 3600), 0));
            var stats = new ReplayStats(h, new ReplayPeriod(2026), DayOfWeek.Monday);
            Assert.Equal(other.Id, stats.Top[0].Game.Id);
            Assert.Equal(0, stats.Block);
            Assert.Equal(Now.Date.AddDays(-1), stats.Peak);
            Assert.Equal(50, stats.Share);
            Assert.Equal(ulong.MaxValue, new ReplayTotal(History(new PlaySession(Now, ulong.MaxValue), new PlaySession(Now, 60)).Sessions).Seconds);
        }

        [Fact]
        public void OptionalEventsHaveIndependentDates()
        {
            var h = History(new PlaySession(Now.AddYears(-1), 90));
            var period = new ReplayPeriod(2026);
            var e = new ReplayExtras();
            e.Count(h, period, null);
            Assert.Null(e.Unlocks);
            e.Count(h, period, Array.Empty<TrophySet>());
            Assert.Equal(0, e.Unlocks);
            var trophies = new[] { Now, Now.AddDays(1), Now.AddYears(-1) }.Select(t => new Trophy { Unlocked = true, UnlockedAt = t })
                .Concat(new[] { new Trophy { Unlocked = true } });
            e.Count(h, period, new[] { new TrophySet(game.Id, "", trophies), new TrophySet(Guid.NewGuid(), "", trophies) });
            Assert.Equal(1, e.Unlocks);
            Assert.Equal(1, e.Highest);
            int decoded = 0;
            var files = Enumerable.Range(-1, 8).Select(i => new GalleryFile(CaptureGame.Of(game),
                new Capture(i.ToString(), CaptureKind.Clip, Now.AddDays(-i)), false));
            e.Preview(h, period, files, c => ++decoded == 1 ? null : new DrawingImage(), default);
            Assert.Equal(4, decoded);
            Assert.Equal(3, e.Pictures.Count);
        }

        [Fact]
        public void OneReadPerGameAcrossPeriodsAndCancellation()
        {
            int reads = 0;
            var stop = new CancellationTokenSource();
            PlaySessionFileState Read(Guid id, out IReadOnlyList<PlaySession> items)
            {
                reads++;
                items = new[] { new PlaySession(Now.AddYears(-1), 60) };
                if (reads == 501) stop.Cancel();
                return PlaySessionFileState.Readable;
            }
            var games = ActivityGame.Capture(Enumerable.Range(0, 500).Select(i => new Game { Id = Guid.NewGuid() }));
            var h = ReplayHistory.Read(Read, games, Now, stop.Token);
            foreach (var p in h.Periods()) Assert.NotNull(new ReplayStats(h, p, DayOfWeek.Sunday));
            Assert.Equal(500, reads);
            Assert.Null(ReplayHistory.Read(Read, games, Now, stop.Token));
            Assert.Equal(501, reads);
        }

        [Fact]
        public void PickerAndNavigation()
        {
            var n = new ReplayNavigation();
            n.Load(History(new PlaySession(Now.AddYears(-1), 90)), null);
            n.Ready(true, true, true);
            Assert.Equal(2026, n.Period.Year);
            n.Move(0, -1);
            n.Confirm();
            n.Year(-1);
            n.Back();
            Assert.Equal(2026, n.Period.Year);
            n.Confirm();
            n.Year(-1);
            n.Move(0, 1);
            n.Confirm();
            Assert.Equal(12, n.Period.Month);
            n.Step(-1);
            n.Step(-1);
            Assert.Equal(0, n.Selected);
            n.Focus = ReplayFocus.Unlocks;
            n.Ready(true, false, false);
            Assert.Equal(ReplayFocus.Streak, n.Focus);
            n.Confirm();
            Assert.Equal(ReplayPart.Habits, n.Chapters[n.Chapter]);
            n.Back();
            Assert.Equal(ReplayFocus.Streak, n.Focus);
        }

        [Theory]
        [InlineData(false, false, 7)]
        [InlineData(true, false, 8)]
        [InlineData(false, true, 8)]
        [InlineData(true, true, 9)]
        public void StableSequence(bool achievements, bool captures, int count)
        {
            var n = new ReplayNavigation();
            n.Ready(true, achievements, captures);
            n.Confirm();
            n.Ready(true, true, true);
            Assert.Equal(count, n.Chapters.Length);
            Assert.Equal(0, n.Chapter);
            while (!n.Last) n.Confirm();
            Assert.Equal(ReplayPart.Summary, n.Chapters[n.Chapter]);
            n.Confirm();
            Assert.Equal(ReplayView.Landing, n.View);
        }

        [Fact]
        public void ReplayScreenLoadsOnlyOnDemandAndReturnsThroughThePickerStatsAndStory()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())).FullName;
                var host = new Grid { Visibility = Visibility.Collapsed };
                var window = new Window { Content = host, Width = 1280, Height = 720, Left = -10000, Top = -10000,
                    ShowActivated = false, ShowInTaskbar = false, Resources = ThemeXamlTests.CollectionResources() };
                try
                {
                    var date = new DateTime(DateTime.Now.Year - 1, 12, 15, 12, 0, 0, DateTimeKind.Local);
                    var stamp = date.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture);
                    File.WriteAllText(Path.Combine(folder, game.Id + ".json"),
                        "{\"Items\":[{\"DateSession\":\"" + stamp + "\",\"ElapsedSeconds\":7200}]}");
                    var store = new TrophyStore(() => null, action => action());
                    var hints = new HintBar(window.Resources, new LiveState());
                    var reads = 0;
                    var restored = 0;
                    ReplayPeriod? requested = null;
                    window.Show();
                    using (var screen = new ReplayScreen(host, new PlaySessions(folder), store, hints, new MotionPublisher(window.Resources),
                        () => restored++, () => requested, () => { reads++; return ActivityGame.Capture(new[] { game }); },
                        token => () => new List<GalleryFile>(), id => null, id => null, () => true))
                    {
                        void Press(PadButton key) => screen.Handle(new NagiInput(key, ButtonGrammar.ActionFor(key), InputKind.Press, InputSource.Controller));
                        bool Shows(string text)
                        {
                            host.UpdateLayout();
                            return VisualTree.Descendants(host).OfType<TextBlock>().Any(t => t.Text.Contains(text));
                        }
                        async Task WaitFor(string text)
                        {
                            for (int i = 0; i < 150 && !Shows(text); i++) await Task.Delay(10);
                            Assert.True(Shows(text), text);
                        }
                        Assert.Equal(0, reads);
                        Press(PadButton.X);
                        Press(PadButton.B);
                        Assert.False(screen.Open);
                        screen.Start();
                        await WaitFor(Words.Say("NagiCoreTextReplayEmpty"));
                        Press(PadButton.LB);
                        await WaitFor(game.Name);
                        Press(PadButton.A);
                        Assert.True(Shows(Words.Say("NagiCoreTextReplayChoose")));
                        Press(PadButton.B);
                        Press(PadButton.Down);
                        Press(PadButton.Right);
                        Press(PadButton.A);
                        Assert.True(Shows(Words.Say("NagiCoreTextReplayByDay")));
                        Press(PadButton.LB);
                        await WaitFor(Words.Say("NagiCoreTextReplayByMonth"));
                        Press(PadButton.B);
                        Press(PadButton.Left);
                        Press(PadButton.A);
                        for (int i = 1; i <= 7; i++)
                        {
                            Assert.True(Shows(i + " / 7"));
                            Press(PadButton.A);
                        }
                        Assert.True(Shows(Words.Say("NagiCoreTextReplayPlay")));
                        Assert.Equal(2, reads);
                        screen.Refresh();
                        Press(PadButton.B);
                        await Task.Delay(40);
                        Assert.False(screen.Open);
                        Assert.Empty(host.Children);
                        Assert.Equal(2, restored);
                        requested = new ReplayPeriod(date.Year, 12);
                        Press(PadButton.X);
                        await WaitFor(game.Name);
                        Assert.True(Shows(new ReplayPeriod(date.Year, 12).ToString()));
                        Press(PadButton.B);
                        Assert.False(screen.Open);
                        // Opened from the Hub, B goes back there instead of to Activity.
                        var restoredBefore = restored;
                        var left = 0;
                        screen.Start(new ReplayPeriod(date.Year, 12), () => left++, "Hub");
                        await WaitFor(game.Name);
                        Assert.Contains(VisualTree.Descendants(host).OfType<Button>(), b => Equals(b.Content, "Hub"));
                        Press(PadButton.B);
                        Assert.False(screen.Open);
                        Assert.Equal(1, left);
                        Assert.Equal(restoredBefore, restored);
                        screen.Start();
                        Press(PadButton.B);
                        Assert.Equal(1, left);
                    }
                }
                finally { window.Close(); Directory.Delete(folder, true); }
            });
        }

        [Fact]
        public void ReplayOwnsInputOnlyInActivity()
        {
            Assert.True(ReplayNavigation.Routes(true, false, NagiAction.GameMenu));
            Assert.False(ReplayNavigation.Routes(false, false, NagiAction.GameMenu));
            Assert.False(ReplayNavigation.Routes(true, false, NagiAction.PreviousTab));
            Assert.True(ReplayNavigation.Routes(true, true, NagiAction.NextTab));
            Assert.True(ReplayNavigation.Routes(true, true, NagiAction.Back));
        }
    }
}
