using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    [Collection("Words")]
    public class ActivityTests : IDisposable
    {
        private static readonly DateTime Today = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Local);
        private readonly string folder = Path.Combine(Path.GetTempPath(), "nagi-activity-tests-" + Guid.NewGuid());

        public ActivityTests() => Directory.CreateDirectory(folder);

        public void Dispose() => Directory.Delete(folder, true);

        [Fact]
        public void ReaderDistinguishesMissingReadableAndInvalidFilesWithoutChangingTimeline()
        {
            var game = new Game("Game") { Id = Guid.NewGuid() };
            var source = new PlaySessions(folder);

            Assert.Equal(PlaySessionFileState.Missing, source.Read(game.Id, out var missing));
            Assert.Empty(missing);
            Assert.Empty(source.For(game.Id));

            Write(game, new PlaySession(Today.AddHours(2), 120));
            Assert.Equal(PlaySessionFileState.Readable, source.Read(game.Id, out var readable));
            Assert.Equal(120UL, Assert.Single(readable).Seconds);
            Assert.Equal(Today.AddHours(2), Assert.Single(source.For(game.Id)).Start);

            foreach (var invalid in new[] { "{invalid", "{}" })
            {
                File.WriteAllText(PathFor(game), invalid);
                Assert.Equal(PlaySessionFileState.Unreadable, source.Read(game.Id, out var unreadable));
                Assert.Empty(unreadable);
                Assert.Empty(source.For(game.Id));
            }
        }

        [Fact]
        public void HistoryUsesLocalDatesAndIncludesEveryQualifyingSessionFromVisibleGames()
        {
            var first = new Game("First") { Id = Guid.NewGuid() };
            var second = new Game("Second") { Id = Guid.NewGuid() };
            var hidden = new Game("Hidden") { Id = Guid.NewGuid(), Hidden = true };
            var removed = new Game("Removed") { Id = Guid.NewGuid() };
            Write(first, new PlaySession(Today.AddHours(2), 60), new PlaySession(Today.AddHours(3), 59),
                new PlaySession(Today.AddDays(-7).AddHours(23), 7200), new PlaySession(Today.AddDays(-30), 5000),
                new PlaySession(Today.AddDays(-29), 240));
            Write(second, new PlaySession(Today.AddDays(-6), 120), new PlaySession(Today.AddDays(1), 5000));
            Write(hidden, new PlaySession(Today, 5000));
            Write(removed, new PlaySession(Today, 5000));

            var snapshot = ActivityHistory.Read(new PlaySessions(folder), ActivityGame.Capture(new[] { first, second, hidden }), Today);

            Assert.Equal(ActivityHistoryState.Ready, snapshot.State);
            Assert.Equal(new[] { first.Id, second.Id, first.Id, first.Id }, snapshot.Sessions.Select(s => s.GameId));
            Assert.Equal(new ulong[] { 60, 120, 7200, 240 }, snapshot.Sessions.Select(s => s.Seconds));
            Assert.Equal(180UL, snapshot.Week);
            Assert.Equal(7620UL, snapshot.Month);
            Assert.Equal(new[] { first.Id, second.Id }, snapshot.MostPlayed.Select(tile => tile.GameId));
            Assert.Equal(new ulong[] { 7500, 120 }, snapshot.MostPlayed.Select(tile => tile.Seconds));
            Assert.Equal(snapshot.Sessions.Select(session => session.GameId), snapshot.Recent.Select(tile => tile.GameId));
            Assert.Equal(snapshot.Sessions.Select(session => session.Seconds), snapshot.Recent.Select(tile => tile.Seconds));
            Assert.All(snapshot.Recent, tile => Assert.Null(tile.Cover));
        }

        [Fact]
        public void RealizedTilesReadCoversOnDemandAndReuseThemAcrossRefreshes()
        {
            var game = new Game("Game") { Id = Guid.NewGuid(), CoverImage = "cover.png" };
            Write(game, new PlaySession(Today, 120));
            var games = ActivityGame.Capture(new[] { game }, file => Path.Combine(folder, file));
            var source = new PlaySessions(folder);
            var history = ActivityHistory.Read(source, games, Today);
            Assert.Null(history.Recent[0].Cover);

            var encoder = new PngBitmapEncoder();
            var pixels = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
            encoder.Frames.Add(BitmapFrame.Create(pixels));
            using (var file = File.Create(Path.Combine(folder, game.CoverImage))) encoder.Save(file);

            var cover = history.Recent[0].Cover;
            Assert.NotNull(cover);
            Assert.True(cover.IsFrozen);
            Assert.Same(cover, history.MostPlayed[0].Cover);
            Assert.Same(cover, ActivityHistory.Read(source, games, Today).Longest[0].Cover);
        }

        [Fact]
        public void FocusLineFollowsTheFocusedShelf()
        {
            var game = new Game("Celeste") { Id = Guid.NewGuid() };
            Write(game, new PlaySession(Today, 3600));
            var model = new ActivityModel();
            model.Show(ActivityHistory.Read(new PlaySessions(folder), ActivityGame.Capture(new[] { game }), Today));

            foreach (var shelf in model.Shelves.Where(s => s.Tiles.Count > 0))
            {
                model.ShowFocus(shelf);
                Assert.Equal(game.Name, shelf.FocusName);
                Assert.Equal(shelf.Tiles[0].Detail, shelf.FocusDetail);
                Assert.All(model.Shelves.Where(s => s != shelf), other =>
                {
                    Assert.Null(other.FocusName);
                    Assert.Null(other.FocusDetail);
                });
            }

            model.ShowFocus(null);
            Assert.All(model.Shelves, shelf => Assert.Null(shelf.FocusName));
        }

        [Fact]
        public void LifetimeRanksSurviveMissingHistoryAndBreakTiesByName()
        {
            var games = ActivityGame.Capture(new[] {
                new Game("Z") { Playtime = 300 }, new Game("A") { Playtime = 300 }, new Game("Leader") { Playtime = 7200 },
                new Game("Hidden") { Hidden = true, Playtime = 10000 }, new Game("Unplayed")
            });
            var snapshot = ActivityHistory.Read(null, games, Today);
            Assert.Equal(new[] { "Leader", "A", "Z" }, snapshot.AllTime.Select(tile => tile.Name));
            Assert.Equal(7200UL, snapshot.AllTime[0].Seconds);
            Assert.Empty(snapshot.MostPlayed);
            var model = new ActivityModel();
            model.Show(snapshot);
            Assert.Equal(Visibility.Visible, model.SessionsVisibility);
            Assert.Equal(Visibility.Collapsed, model.TotalsVisibility);
        }

        [Fact]
        public void HistoryDistinguishesMissingEmptyUnreadableAndIncomplete()
        {
            var good = new Game("Good") { Id = Guid.NewGuid() };
            var bad = new Game("Bad") { Id = Guid.NewGuid() };
            var games = ActivityGame.Capture(new[] { good, bad });
            var source = new PlaySessions(folder);

            Assert.Equal(ActivityHistoryState.MissingAddon, ActivityHistory.Read(null, games, Today).State);
            var empty = ActivityHistory.Read(source, games, Today);
            Assert.Equal(ActivityHistoryState.Ready, empty.State);
            Assert.Empty(empty.Sessions);
            Assert.Equal(0UL, empty.Month);

            File.WriteAllText(PathFor(bad), "{}");
            Assert.Equal(ActivityHistoryState.Unreadable, ActivityHistory.Read(source, games, Today).State);

            Write(good, new PlaySession(Today, 90));
            var partial = ActivityHistory.Read(source, games, Today);
            Assert.Equal(ActivityHistoryState.Incomplete, partial.State);
            Assert.Equal(good.Id, Assert.Single(partial.Sessions).GameId);
            Assert.Equal(90UL, partial.Week);
        }

        [Fact]
        public void PickUpAgainUsesTheLatestSessionPerGameAndLongestSortsByDurationThenDate()
        {
            var current = new Game("Current") { Id = Guid.NewGuid() };
            var earlier = new Game("Earlier") { Id = Guid.NewGuid() };
            var oldest = new Game("Oldest") { Id = Guid.NewGuid() };
            var expired = new Game("Expired") { Id = Guid.NewGuid() };
            Write(current, new PlaySession(Today.AddDays(-6), 180), new PlaySession(Today.AddDays(-10), 600));
            Write(earlier, new PlaySession(Today.AddDays(-7), 600), new PlaySession(Today.AddDays(-8), 300));
            Write(oldest, new PlaySession(Today.AddDays(-29), 300));
            Write(expired, new PlaySession(Today.AddDays(-30), 900));

            var all = ActivityGame.Capture(new[] { current, earlier, oldest, expired });
            var source = new PlaySessions(folder);
            var snapshot = ActivityHistory.Read(source, all, Today);

            Assert.Equal(new[] { earlier.Id, oldest.Id }, snapshot.PickUpAgain.Select(tile => tile.GameId));
            Assert.Equal(new[] { earlier.Id, current.Id, earlier.Id, oldest.Id, current.Id }, snapshot.Longest.Select(tile => tile.GameId));
            Assert.Equal(new ulong[] { 600, 600, 300, 300, 180 }, snapshot.Longest.Select(tile => tile.Seconds));
            Assert.Empty(ActivityHistory.Read(source, ActivityGame.Capture(new[] { current }), Today).PickUpAgain);
        }

        [Fact]
        public void LoadingHidesTotalsAndAnOpenFailureKeepsTheSessionList()
        {
            var game = new Game("Game") { Id = Guid.NewGuid() };
            var other = new Game("Other") { Id = Guid.NewGuid() };
            Write(game, new PlaySession(Today, 90));
            File.WriteAllText(PathFor(other), "{}");
            var snapshot = ActivityHistory.Read(new PlaySessions(folder), ActivityGame.Capture(new[] { game, other }), Today);
            var model = new ActivityModel();

            model.Show(null);
            Assert.Equal(Visibility.Collapsed, model.TotalsVisibility);
            Assert.Equal(Words.Say("Reading session history…"), model.Note);
            Assert.Empty(model.Sessions);

            model.Show(snapshot);
            var expected = Assert.Single(model.Sessions);
            model.OpenFailed();
            Assert.Same(expected, Assert.Single(model.Sessions));
            Assert.Equal(Visibility.Visible, model.TotalsVisibility);
            Assert.Contains(Words.Say("Some session history could not be read."), model.Note);
            Assert.Contains(Words.Say("Could not open this game's page."), model.Note);
        }

        [Fact]
        public void RefreshFinishesOnlyTheCurrentVisitAndSerializesReads()
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            using (var started = new ManualResetEventSlim())
            using (var finish = new ManualResetEventSlim())
            {
                var published = new List<ActivityHistoryState>();
                using (var refresh = new ActivityRefresh(dispatcher, snapshot => published.Add(snapshot.State)))
                {
                    refresh.Request(() =>
                    {
                        started.Set();
                        Assert.True(finish.Wait(TimeSpan.FromSeconds(5)));
                        return ActivityHistory.Read(null, Array.Empty<ActivityGame>(), Today);
                    });
                    try
                    {
                        Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
                        refresh.Hide();
                        refresh.Request(() => ActivityHistory.Read(new PlaySessions(folder), Array.Empty<ActivityGame>(), Today));
                        Assert.Empty(published);
                    }
                    finally { finish.Set(); }

                    var frame = new DispatcherFrame();
                    var timeout = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
                    var deadline = DateTime.UtcNow.AddSeconds(5);
                    timeout.Tick += (sender, args) => frame.Continue = published.Count == 0 && DateTime.UtcNow < deadline;
                    timeout.Start();
                    try { Dispatcher.PushFrame(frame); }
                    finally { timeout.Stop(); }

                    Assert.Equal(new[] { ActivityHistoryState.Ready }, published);
                }
            }
        }

        private string PathFor(Game game) => Path.Combine(folder, game.Id + ".json");

        private void Write(Game game, params PlaySession[] sessions)
        {
            var items = sessions.Select(session => string.Format(CultureInfo.InvariantCulture,
                "{{\"DateSession\":\"{0:O}\",\"ElapsedSeconds\":{1}}}", session.Start.ToUniversalTime(), session.Seconds));
            File.WriteAllText(PathFor(game), "{\"Items\":[" + string.Join(",", items) + "]}");
        }
    }
}
