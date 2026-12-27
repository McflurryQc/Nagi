using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public class WelcomeBackTests
    {
        private static readonly DateTime End = new DateTime(2025, 3, 9, 7, 30, 0, DateTimeKind.Utc);
        private static readonly PlaySession[] Played = { new PlaySession(End.AddHours(-1).ToLocalTime(), 3600) };

        [Fact]
        public void ThirtyFullDaysFromEndEvenAcrossClockChanges()
        {
            var now = End.AddDays(30);
            Assert.Null(WelcomeBack.From(now.AddTicks(-1), null, false, Played, null, null));
            var recap = WelcomeBack.From(now, null, false, Played, null, null);
            Assert.Equal(End, recap.EndUtc);
            Assert.True(recap.HasDetails);
            Assert.Equal(30, recap.DaysAway);
            Assert.False(recap.HasUnlocks);
            Assert.Null(recap.Preview);
            Assert.Null(WelcomeBack.From(now, End.AddSeconds(1), false, Played, null, null));
            Assert.Null(WelcomeBack.From(now, now.AddHours(1), false, Played, null, null));
            Assert.Null(WelcomeBack.From(now, End, true, Played, null, null));
            Assert.Null(WelcomeBack.From(now, null, false, new[] { new PlaySession(End, ulong.MaxValue),
                new PlaySession(End, 0), new PlaySession(default, 3600) }, null, null));
            Assert.Null(WelcomeBack.From(now, null, false, null, null, null));
        }

        [Fact]
        public void OnlyEventsWithinFinalSessionAcrossMidnight()
        {
            var start = new DateTime(2025, 2, 1, 23, 30, 0, DateTimeKind.Local);
            var sessions = new[] { new PlaySession(start, 3600), new PlaySession(start.AddHours(-3), 1800) };
            var trophies = new[] { -175, -1, 0, 35, 60, 61 }.Select(m =>
                new Trophy { Name = m.ToString(), Unlocked = true, UnlockedAt = start.AddMinutes(m).ToUniversalTime() });
            var shots = new[] { 5, 34, 62 }.Select(m => new Capture("shot.jpg", CaptureKind.Screenshot, start.AddMinutes(m)));
            var recap = WelcomeBack.From(start.AddDays(40), start, false, sessions, trophies, shots);
            Assert.Equal(3, recap.Unlocks.Length);
            Assert.Equal(new[] { "60", "35" }, recap.Names);
            Assert.Equal(start.AddMinutes(34), recap.Preview.Capture.Taken);
        }

        private static NewsPost Post(DateTime at, NewsKind kind = NewsKind.PatchNotes) =>
            new NewsPost("id", "title", "url", at, kind, null, null, null);

        [Fact]
        public void CachedPatchCanOutliveLatestNewsAndLaterActivityReplacesOldSession()
        {
            var now = End.AddDays(70);
            var last = End.AddDays(1);
            var recap = WelcomeBack.From(now, last, false, Played, null, null);
            Assert.False(recap.HasDetails);
            Assert.Null(recap.StartUtc);
            var valid = Post(last.AddDays(2));
            var posts = new[] { Post(default), Post(last.AddDays(-1)), Post(last), valid, Post(now, NewsKind.News), Post(now.AddMinutes(5)) };
            Assert.Null(GameNews.Latest(new[] { valid }, now));
            recap.UpdateNews(posts, now);
            Assert.Same(valid, recap.Patch);
            recap.UpdateNews(posts.Where(p => p != valid), now);
            Assert.Null(recap.Patch);
            recap.UpdateNews(null, now);
            Assert.False(recap.HasDetails);
        }

        private static GamePageModel Page(params GamePageTab[] tabs)
        {
            var game = new Playnite.SDK.Models.Game { Id = Guid.NewGuid(), Name = "Test game" };
            return new GamePageModel(new HomeGame(game, _ => null), "Home", new List<GameFact>(), new List<GameFact>(),
                false, _ => { }, tabs: tabs)
            {
                Tab = GamePageTab.Overview,
                Owner = new ProfileRecord { Id = Guid.NewGuid() },
                Highlight = GameHighlight.For(null, null, Played, End),
                Recap = WelcomeBack.From(End.AddDays(45), null, false, Played, null, null)
            };
        }

        [Fact]
        public void RecapReplacesOnlyTheFirstSlotForItsOwner()
        {
            var page = Page(GamePageTab.Overview);
            page.UpdateRecap(null, false);
            Assert.False(page.HasRecap);
            page.UpdateRecap(new ProfileRecord(), false);
            Assert.True(page.ShowsHighlight);
            page.UpdateRecap(page.Owner, false);
            Assert.True(page.OffersRecap);
            Assert.False(page.ShowsHighlight);
            Assert.False(OverviewCardRules.ShowsFriends(page.HasHighlight, true, true, true, true));
            page.Owner.Personal.RecapDismissals[page.Info.Game.Id.ToString()] = End.Ticks;
            page.UpdateRecap(page.Owner, true);
            Assert.True(page.ShowsHighlight);
            Assert.False(page.OffersRecap);
        }

        [Fact]
        public void LateNewsCanEnableRecapAndRefreshWaitsForClose()
        {
            var page = Page(GamePageTab.Overview);
            page.Recap = WelcomeBack.From(End.AddDays(45), End, false, null, null, null);
            page.News.Items.Add(new NewsItem(Post(End.AddDays(1)), End.AddDays(45)));
            page.UpdateRecap(page.Owner, false);
            Assert.False(page.OffersRecap);
            page.UpdateRecap(page.Owner, true);
            Assert.True(page.OffersRecap);
            page.OpenRecap();
            page.News.Items.Clear();
            page.UpdateRecap(page.Owner, true);
            Assert.True(page.Recap.HasPatch);
            page.CloseRecap();
            page.UpdateRecap(page.Owner, true);
            Assert.False(page.OffersRecap);
        }

        [Fact]
        public void RecapActionsSkipUnavailableTabsAndKeepDismissLast()
        {
            var page = Page(GamePageTab.Overview, GamePageTab.Captures);
            page.UpdateRecap(page.Owner, true);
            Assert.Equal(2, page.ActionAt(3));
            page.OpenRecap();
            Assert.Equal(GamePageModel.RecapMain, page.StepRecap(-1));
            page.RecapChoice = page.StepRecap(1);
            Assert.Equal(GamePageModel.RecapCaptures, page.RecapChoice);
            Assert.Equal(GamePageModel.RecapDismiss, page.StepRecap(1));
            page.CloseRecap(failed: true);
            Assert.True(page.RecapOpen && page.RecapFailed);
            page.CloseRecap();
            Assert.False(page.RecapOpen);
            Assert.True(page.OffersRecap);
            page.Tab = GamePageTab.Captures;
            Assert.Equal(1, page.ActionAt(2));
            Assert.False(page.OffersRecap);
        }

        [Fact]
        public void LastPlayAtMidnightLeavesSameDayPatchOutWithoutSession()
        {
            var date = End.ToLocalTime().Date;
            var recap = WelcomeBack.From(date.AddDays(40), date, false, null, null, null);
            recap.UpdateNews(new[] { Post(date.AddHours(3)) }, date.AddDays(40));
            Assert.False(recap.HasPatch);
        }

        [Fact]
        public void InvalidDismissalEntriesAreIgnored()
        {
            var values = new Dictionary<string, object> { ["RecapDismissals"] = new Dictionary<string, object>
                { ["bad"] = End.Ticks, [Guid.NewGuid().ToString()] = -1L, [Guid.NewGuid().ToString()] = "unknown" } };
            Assert.Empty(PersonalGames.Read(new Dictionary<string, object> { ["Personal"] = values }).RecapDismissals);
        }
    }
}
