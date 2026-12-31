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

        public void Dispose()
        {
            Words.Use("en");
            Directory.Delete(folder, true);
        }

        [Theory]
        [InlineData(0, 327, 654, 660, 0)]
        [InlineData(0, 654, 981, 660, 327)]
        [InlineData(327, 1017, 1089, 660, 654)]
        [InlineData(981, 1089, 1161, 144, 1017)]
        [InlineData(981, 1089, 1161, 660, 981)]
        [InlineData(1000, 1089, 1161, 660, 1000)]
        [InlineData(1089, 1017, 1089, 660, 1017)]
        [InlineData(1089, 327, 654, 660, 327)]
        public void PanelSnapsToMeasuredStarts(double offset, double top, double bottom, double visibleHeight, double expected)
        {
            var starts = new double[] { 0, 327, 654, 981, 1017, 1089 };
            Assert.Equal(expected, ActivityScreen.SnapOffset(starts, offset, top, bottom, visibleHeight));
        }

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
            Assert.Equal(2, snapshot.GamesPlayed);
            Assert.Equal(new[] { second.Id, first.Id }, snapshot.ThisWeek.Select(tile => tile.GameId));
            Assert.Equal(new ulong[] { 120, 60 }, snapshot.ThisWeek.Select(tile => tile.Seconds));
        }

        [Fact]
        public void HighlightCombinesOnlyEventsInsideOneSessionIncludingAcrossMidnight()
        {
            var start = Today.AddMinutes(-10);
            var sessions = new[] { new PlaySession(start, 1200) };
            var trophy = new Trophy { Name = "First steps", Unlocked = true, UnlockedAt = start.AddMinutes(2).ToUniversalTime() };
            var shot = new Capture("mine.jpg", CaptureKind.Screenshot, Today);
            var earlier = new Trophy { Name = "Earlier", Unlocked = true, UnlockedAt = start.ToUniversalTime() };
            var clip = new Capture("session.mp4", CaptureKind.Clip, start);
            var card = GameHighlight.For(new[] { trophy, earlier }, new[] { shot, clip }, sessions, Today);
            Assert.Same(trophy, card.Unlock.Trophy);
            Assert.Equal("Unlocked 2 achievements · 2 captures", card.Detail);
            Assert.Equal("Today", card.Date);
            Assert.Null(card.Preview);
            Assert.Equal("20 min this week", card.Week);

            var later = new Capture("clip.mp4", CaptureKind.Clip, Today.AddHours(1));
            card = GameHighlight.For(new[] { trophy }, new[] { shot, later }, sessions, Today);
            Assert.Null(card.Unlock);
            Assert.Equal("Your latest clip", card.Headline);
            Assert.Equal("1 capture", card.Detail);
            Assert.Same(later, card.Preview.Capture);
            trophy.UnlockedAt = later.Taken.AddMinutes(1).ToUniversalTime();
            card = GameHighlight.For(new[] { trophy }, new[] { later }, null, Today);
            Assert.Equal("Unlocked 1 achievement", card.Detail);
            Assert.Same(trophy, card.Unlock.Trophy);
        }

        [Fact]
        public void HighlightChartGroupsAllSessionsByLocalDayAndDistinguishesMissingHistory()
        {
            var sessions = new[] { new PlaySession(Today.AddDays(-7), 600), new PlaySession(Today.AddDays(-6), 120),
                new PlaySession(Today, 60), new PlaySession(Today, 540), new PlaySession(Today, 20) };
            var card = GameHighlight.For(new[] { new Trophy { Unlocked = true }, new Trophy { UnlockedAt = Today } }, null, sessions, Today);
            Assert.Equal(new ulong[] { 120, 0, 0, 0, 0, 0, 600 }, card.Days.Select(d => d.Seconds));
            Assert.Equal("12 min this week", card.Headline);
            Assert.Equal("2 sessions today", card.Detail);
            Assert.Equal(7, GameHighlight.For(null, null, Array.Empty<PlaySession>(), Today).Days.Count);
            Assert.Equal("Weekly activity unavailable", GameHighlight.For(null, null, null, Today).Headline);
        }

        [Fact]
        public void SnapshotResolvesCoversOnceAndRefreshesAfterPlayAndLibraryChanges()
        {
            var library = new ActivityLibrary();
            var game = new Game("Game") { Id = Guid.NewGuid(), CoverImage = "cover", BackgroundImage = "backdrop" };
            var resolved = new List<string>();
            ActivityGame[] Capture() => library.Capture(new[] { game }, key => { resolved.Add(key); return key; });

            var before = Capture();
            Assert.Same(before, Capture());
            Assert.Equal(new[] { "cover" }, resolved);
            Assert.Equal("backdrop", before[0].BackdropPath);
            var preloaded = library.Revision;
            game.Playtime = 700;
            game.LastActivity = Today;
            game.BackgroundImage = "changed";
            library.Invalidate();

            var played = Assert.Single(Capture());
            Assert.NotEqual(preloaded, library.Revision);
            Assert.Equal(700UL, played.Playtime);
            Assert.Equal(Today, played.LastPlayed);
            Assert.Equal("changed", played.BackdropPath);
            Assert.Null(before[0].LastPlayed);
            Assert.Equal("backdrop", before[0].BackdropPath);
            game.Hidden = true;
            library.Invalidate();
            Assert.Empty(Capture());
        }

        [Fact]
        public void PlayDatesTotalsAndArtworkInvalidatePreloadedHistory()
        {
            var game = new Game("Game");
            Assert.False(ActivityLibrary.Changed(game, new Game("Game")));
            Assert.True(ActivityLibrary.Changed(game, new Game("Game") { Playtime = 1200 }));
            Assert.True(ActivityLibrary.Changed(game, new Game("Game") { LastActivity = Today }));
            Assert.True(ActivityLibrary.Changed(game, new Game("Game") { BackgroundImage = "alternate" }));
            Assert.True(ActivityLibrary.Changed(game, new Game("Game") { Hidden = true }));
        }

        [Fact]
        public void AnUnchangedActivityRefreshCanKeepItsViewsUntilTheDataOrDateChanges()
        {
            var game = new Game("Game") { Id = Guid.NewGuid(), Playtime = 1800, CoverImage = "cover.png" };
            var source = new PlaySessions(folder);
            Write(game, new PlaySession(Today, 1020));
            ActivityHistory Read() => ActivityHistory.Read(source, ActivityGame.Capture(new[] { game }, file => file), Today);

            var model = new ActivityModel();
            model.Show(Read(), Today);
            Assert.True(model.AlreadyShowing(Read(), Today));
            Assert.False(model.AlreadyShowing(Read(), Today.AddDays(1)));

            game.CoverImage = "new-cover.png";
            Assert.False(model.AlreadyShowing(Read(), Today));
            game.CoverImage = "cover.png";
            model.Show(Read(), Today);
            game.LastActivity = Today.AddHours(-30);
            Assert.False(model.AlreadyShowing(Read(), Today));
            Write(game, new PlaySession(Today, 1200));
            Assert.False(model.AlreadyShowing(Read(), Today));
        }

        [Fact]
        public void RealizedTilesReadCoversOnDemandAndReuseThemAcrossRefreshes()
        {
            var game = new Game("Game") { Id = Guid.NewGuid(), CoverImage = "cover.png" };
            Write(game, new PlaySession(Today, 1020));
            var games = ActivityGame.Capture(new[] { game }, file => Path.Combine(folder, file));
            var source = new PlaySessions(folder);
            var history = ActivityHistory.Read(source, games, Today);
            var model = new ActivityModel();
            model.Show(history, Today);
            Assert.Null(model.Lists[0].Lines[0].Cover);

            var encoder = new PngBitmapEncoder();
            var pixels = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
            encoder.Frames.Add(BitmapFrame.Create(pixels));
            using (var file = File.Create(Path.Combine(folder, game.CoverImage))) encoder.Save(file);

            var cover = model.Lists[0].Lines[0].Cover;
            Assert.NotNull(cover);
            Assert.True(cover.IsFrozen);
            Assert.Same(history.ThisWeek[0].Cover, history.MostPlayed[0].Cover);
            model.Show(ActivityHistory.Read(source, games, Today), Today);
            Assert.Same(cover, model.Lists[1].Lines[0].Cover);
        }

        [Fact]
        public void FocusLineFollowsTheFocusedShelf()
        {
            var game = new Game("Celeste") { Id = Guid.NewGuid() };
            Write(game, new PlaySession(Today, 3600));
            var model = new ActivityModel();
            model.Show(ActivityHistory.Read(new PlaySessions(folder), ActivityGame.Capture(new[] { game }), Today));

            Assert.Equal("1 h this week", model.Rows[0].Tiles[0].Detail);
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
        public void ThisWeekRanksByCombinedTimeAndLongestSortsByDurationThenDate()
        {
            var current = new Game("Current") { Id = Guid.NewGuid() };
            var earlier = new Game("Earlier") { Id = Guid.NewGuid() };
            var oldest = new Game("Oldest") { Id = Guid.NewGuid() };
            var expired = new Game("Expired") { Id = Guid.NewGuid() };
            var other = new Game("Other") { Id = Guid.NewGuid() };
            Write(current, new PlaySession(Today, 1020), new PlaySession(Today.AddDays(-6), 1080), new PlaySession(Today.AddDays(-10), 1500));
            Write(other, new PlaySession(Today.AddHours(1), 1140));
            Write(earlier, new PlaySession(Today.AddDays(-7), 1500), new PlaySession(Today.AddDays(-8), 1200));
            Write(oldest, new PlaySession(Today.AddDays(-29), 1200));
            Write(expired, new PlaySession(Today.AddDays(-30), 1800));

            var all = ActivityGame.Capture(new[] { current, earlier, oldest, expired, other });
            var source = new PlaySessions(folder);
            var snapshot = ActivityHistory.Read(source, all, Today);

            Assert.Equal(new[] { current.Id, other.Id }, snapshot.ThisWeek.Select(tile => tile.GameId));
            Assert.Equal(new[] { "35 min", "19 min" }, snapshot.ThisWeek.Select(tile => tile.Caption));
            Assert.Equal(3240UL, snapshot.Week);
            Assert.Equal(4, snapshot.GamesPlayed);
            Assert.Equal(new[] { earlier.Id, current.Id, earlier.Id, oldest.Id, other.Id, current.Id, current.Id },
                snapshot.Longest.Select(session => session.GameId));
            Assert.Equal(new ulong[] { 1500, 1500, 1200, 1200, 1140, 1080, 1020 }, snapshot.Longest.Select(session => session.Seconds));
        }

        [Fact]
        public void SessionListsKeepTheTenNewestAndLongestOverFifteenMinutes()
        {
            var game = new Game("Long") { Id = Guid.NewGuid() };
            var sessions = Enumerable.Range(1, 12).Select(day => new PlaySession(Today.AddDays(-day), (ulong)(900 + day * 60))).ToList();
            sessions.Add(new PlaySession(Today, 900));
            sessions.Add(new PlaySession(Today.AddHours(1), 600));
            Write(game, sessions.ToArray());

            var snapshot = ActivityHistory.Read(new PlaySessions(folder), ActivityGame.Capture(new[] { game }), Today);

            Assert.Equal(Enumerable.Range(1, 10).Select(day => (ulong)(900 + day * 60)), snapshot.Recent.Select(s => s.Seconds));
            Assert.Equal(Enumerable.Range(3, 10).Reverse().Select(day => (ulong)(900 + day * 60)), snapshot.Longest.Select(s => s.Seconds));
            Assert.Equal(14, snapshot.Sessions.Count);
        }

        [Theory]
        [InlineData("en", "Today · 3:44 PM", "Yesterday · 4:35 PM", "November 18 · 6:59 PM", "November 18, 2025 · 6:59 PM")]
        [InlineData("fr", "Aujourd’hui · 15:44", "Hier · 16:35", "18 novembre · 18:59", "18 novembre 2025 · 18:59")]
        public void ShortSessionDatesFollowTheLanguage(string language, string today, string yesterday, string thisYear, string lastYear)
        {
            Words.Use(language);
            var game = Assert.Single(ActivityGame.Capture(new[] { new Game("Game") }));
            var starts = new[] { Today.AddMinutes(944), Today.AddDays(-1).AddMinutes(995),
                Today.AddDays(-19).AddMinutes(1139), Today.AddYears(-1).AddDays(-19).AddMinutes(1139) };
            Assert.Equal(new[] { today, yesterday, thisYear, lastYear },
                starts.Select(start => new ActivitySession(game, new PlaySession(start, 60), 0).When(Today)));
        }

        [Fact]
        public void ModelShowsCoverRowsAndSessionListsWithTheGamesPlayedSummary()
        {
            var game = new Game("Game") { Id = Guid.NewGuid(), Playtime = 900 };
            var other = new Game("Other") { Id = Guid.NewGuid() };
            var source = new PlaySessions(folder);
            var model = new ActivityModel();
            model.Show(ActivityHistory.Read(source, ActivityGame.Capture(new[] { other }), Today), Today);

            Assert.Null(model.Summary);
            Assert.Equal(Visibility.Collapsed, model.SummaryVisibility);
            Assert.All(model.Rows, row => Assert.Equal(Visibility.Collapsed, row.Visibility));
            Assert.Equal(Visibility.Collapsed, model.ListsVisibility);
            Assert.All(model.Lists, list => Assert.Equal(Visibility.Collapsed, list.Visibility));

            Write(game, new PlaySession(Today.AddHours(15).AddMinutes(44), 990), new PlaySession(Today.AddDays(-8), 1080));
            model.Show(ActivityHistory.Read(source, ActivityGame.Capture(new[] { game }), Today), Today);
            Assert.Equal("1 game played in the last 30 days", model.Summary);
            Assert.Equal(Visibility.Visible, model.SummaryVisibility);
            Assert.Equal(new[] { "This week", "Most played · Last 30 days", "Most played · All time" }, model.Shelves.Select(row => row.Title));
            Assert.All(model.Shelves, row => Assert.Equal(Visibility.Visible, row.Visibility));
            Assert.Equal(Visibility.Collapsed, model.Milestones.Visibility);
            Assert.Equal(new[] { "Recent sessions", "Longest sessions" }, model.Lists.Select(list => list.Title));
            Assert.Equal(Visibility.Visible, model.ListsVisibility);
            Assert.All(model.Lists, list => Assert.Equal(Visibility.Visible, list.Visibility));

            var recent = model.Lists[0].Lines;
            Assert.Equal(new ulong[] { 990, 1080 }, recent.Select(line => line.Session.Seconds));
            Assert.Equal(new ulong[] { 1080, 990 }, model.Lists[1].Lines.Select(line => line.Session.Seconds));
            Assert.Equal("Game", recent[0].Name);
            Assert.Equal("Today · 3:44 PM", recent[0].When);
            Assert.Equal("16 min", recent[0].Duration);
            Assert.Null(recent[0].Cover);

            Write(other, new PlaySession(Today.AddDays(-9), 240));
            model.Show(ActivityHistory.Read(source, ActivityGame.Capture(new[] { game, other }), Today), Today);
            Assert.Equal("2 games played in the last 30 days", model.Summary);
        }

        [Fact]
        public void SessionsReadAfterMilestonesTakeTheFirstFocusUntilThePlayerMoves()
        {
            var game = new Game("Game") { Id = Guid.NewGuid(), Playtime = 900 };
            Write(game, new PlaySession(Today.AddHours(2), 990), new PlaySession(Today.AddHours(1), 1020));
            var games = ActivityGame.Capture(new[] { game });
            var earned = new Trophy { Name = "Rare", Unlocked = true, UnlockedAt = Today, Rarity = 5 };
            var milestones = ActivityMilestone.Select(TrophyAvailability.Ready,
                new[] { new TrophySet(game.Id, game.Name, new[] { earned, new Trophy() }) }, games.ToDictionary(g => g.Id));
            var history = ActivityHistory.Read(new PlaySessions(folder), games, Today);

            var model = new ActivityModel();
            model.ShowMilestones(milestones);
            Assert.Same(model.Milestones, model.FocusedRow);
            model.Select(model.Milestones, model.FocusedIndex);
            model.Show(history, Today);
            Assert.Same(model.Rows[0], model.FocusedRow);

            Assert.True(model.Move(NagiAction.MoveDown));
            var chosen = model.FocusedRow;
            model.ShowMilestones(milestones.Concat(milestones).ToArray());
            model.Show(history, Today);
            Assert.Same(chosen, model.FocusedRow);
        }

        [Fact]
        public void NavigationEntersListsClampsAcrossAndReturnsToTheCovers()
        {
            var game = new Game("Game") { Id = Guid.NewGuid(), Playtime = 900 };
            Write(game, new PlaySession(Today.AddHours(2), 990), new PlaySession(Today.AddHours(1), 1020), new PlaySession(Today, 1080));
            var history = ActivityHistory.Read(new PlaySessions(folder), ActivityGame.Capture(new[] { game }), Today);
            var model = new ActivityModel();
            model.Show(history, Today);

            Assert.Same(model.Rows[0], model.FocusedRow);
            Assert.True(model.Move(NagiAction.MoveDown));
            Assert.True(model.Move(NagiAction.MoveDown));
            Assert.Same(model.Shelves[2], model.FocusedRow);
            Assert.True(model.Move(NagiAction.MoveDown));
            Assert.Same(model.Lists[0], model.FocusedList);
            Assert.Equal(0, model.FocusedIndex);
            Assert.True(model.Move(NagiAction.MoveDown));
            Assert.True(model.Move(NagiAction.MoveDown));

            model.Lists[1].Update(history.Longest.Take(2).ToArray(), Today);
            Assert.False(model.Move(NagiAction.MoveLeft));
            Assert.Same(model.Lists[0], model.FocusedList);
            Assert.True(model.Move(NagiAction.MoveRight));
            Assert.Same(model.Lists[1], model.FocusedList);
            Assert.Equal(1, model.FocusedIndex);
            Assert.False(model.Move(NagiAction.MoveRight));
            Assert.True(model.Move(NagiAction.MoveLeft));
            Assert.Same(model.Lists[0], model.FocusedList);
            Assert.Equal(1, model.FocusedIndex);
            Assert.True(model.Move(NagiAction.MoveRight));
            Assert.True(model.Move(NagiAction.MoveUp));
            Assert.True(model.Move(NagiAction.MoveUp));
            Assert.Same(model.Shelves[2], model.FocusedRow);
            Assert.Equal(0, model.FocusedIndex);

            Assert.True(model.Move(NagiAction.MoveDown));
            model.Lists[1].Update(Array.Empty<ActivitySession>(), Today);
            Assert.False(model.Move(NagiAction.MoveRight));
            Assert.Same(model.Lists[0], model.FocusedList);
            Assert.Equal(0, model.FocusedIndex);
        }

        [Fact]
        public void RefreshRestoresTheSessionInsteadOfAnotherLineFromTheSameGame()
        {
            var game = new Game("Game") { Id = Guid.NewGuid() };
            var first = new PlaySession(Today.AddDays(-8), 990);
            var second = new PlaySession(Today.AddDays(-9), 1020);
            var games = ActivityGame.Capture(new[] { game });
            var source = new PlaySessions(folder);
            var model = new ActivityModel();
            Write(game, first, second);
            model.Show(ActivityHistory.Read(source, games, Today), Today);
            Assert.Same(model.Rows[1], model.FocusedRow);
            Assert.True(model.Move(NagiAction.MoveDown));
            Assert.True(model.Move(NagiAction.MoveDown));
            Assert.Same(model.Lists[0], model.FocusedList);
            Assert.Equal(1, model.FocusedIndex);
            Assert.Equal(second.Start, model.FocusedList.Lines[model.FocusedIndex].Session.Start);

            model.Show(ActivityHistory.Read(source, games, Today), Today);
            Assert.Same(model.Lists[0], model.FocusedList);
            Assert.Equal(1, model.FocusedIndex);
            Assert.Equal(second.Start, model.FocusedList.Lines[model.FocusedIndex].Session.Start);

            Write(game, new PlaySession(Today.AddDays(-7), 1080), first, second);
            model.Show(ActivityHistory.Read(source, games, Today), Today);
            Assert.Equal(2, model.FocusedIndex);
            Assert.Equal(second.Start, model.FocusedList.Lines[model.FocusedIndex].Session.Start);

            Write(game, first);
            model.Show(ActivityHistory.Read(source, games, Today), Today);
            Assert.Same(model.Lists[0], model.FocusedList);
            Assert.Equal(0, model.FocusedIndex);
            Assert.Equal(first.Start, model.FocusedList.Lines[0].Session.Start);

            model.Show(ActivityHistory.Read(source, Array.Empty<ActivityGame>(), Today), Today);
            Assert.Null(model.FocusedList);
            Assert.Null(model.FocusedRow);
            Assert.Equal(-1, model.FocusedIndex);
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
            Assert.Contains(Words.Say("Could not open this game’s page."), model.Note);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void RefreshPublishesOnlyTheLatestRead(bool leaveSection)
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            using (var started = new ManualResetEventSlim())
            using (var finish = new ManualResetEventSlim())
            {
                var published = new List<ActivityHistoryState>();
                using (var refresh = new ActivityRefresh<ActivityHistory>(dispatcher, snapshot => published.Add(snapshot.State), null))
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
                        if (leaveSection) refresh.Hide();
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
