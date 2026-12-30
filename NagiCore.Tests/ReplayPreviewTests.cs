using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    [Collection("Words")]
    public class ReplayPreviewTests
    {
        private static readonly DateTime December27 = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Local);

        [Fact]
        public void ShelfShowsThisMonthLastMonthAndTheYear()
        {
            Assert.Equal(new[] { ReplayWhen.ThisMonth, ReplayWhen.LastMonth, ReplayWhen.ThisYear }, ReplayPreview.Shelf(December27));
            var january = new DateTime(2027, 1, 3);
            Assert.Equal(new[] { ReplayWhen.ThisMonth, ReplayWhen.LastMonth, ReplayWhen.LastYear }, ReplayPreview.Shelf(january));
            Assert.Equal(new ReplayPeriod(2026, 12), ReplayPreview.Of(ReplayWhen.LastMonth, january));
            Assert.Equal(new ReplayPeriod(2026), ReplayPreview.Of(ReplayWhen.LastYear, january));
            Assert.Equal(new ReplayPeriod(2027, 1), ReplayPreview.Of(ReplayWhen.ThisMonth, january));
            Assert.Equal(new ReplayPeriod(2026), ReplayPreview.Of(ReplayWhen.ThisYear, December27));
        }

        [Theory]
        [InlineData(2026, 12, 3, (int)ReplayWhen.LastMonth)]
        [InlineData(2026, 12, 1, (int)ReplayWhen.LastMonth)]
        [InlineData(2026, 12, 7, (int)ReplayWhen.LastMonth)]
        [InlineData(2026, 12, 8, (int)ReplayWhen.ThisMonth)]
        [InlineData(2026, 12, 27, (int)ReplayWhen.ThisMonth)]
        [InlineData(2027, 1, 1, (int)ReplayWhen.LastYear)]
        [InlineData(2027, 1, 7, (int)ReplayWhen.LastYear)]
        [InlineData(2027, 1, 8, (int)ReplayWhen.ThisMonth)]
        public void WidgetLooksBackDuringTheFirstWeek(int year, int month, int day, int expected) =>
            Assert.Equal((ReplayWhen)expected, ReplayPreview.Widget(new DateTime(year, month, day, 9, 0, 0)));

        [Fact]
        public void CardsMatchTheLandingPageAndSkipQuietPeriodsAndOldGames()
        {
            var recent = new Game { Id = Guid.NewGuid(), Name = "Recent", LastActivity = new DateTime(2026, 12, 20) };
            var november = new Game { Id = Guid.NewGuid(), Name = "November", LastActivity = new DateTime(2026, 11, 5) };
            var old = new Game { Id = Guid.NewGuid(), Name = "Old", LastActivity = new DateTime(2025, 6, 1) };
            var restored = new Game { Id = Guid.NewGuid(), Name = "Restored" };
            var sessions = new Dictionary<Guid, PlaySession[]>
            {
                [recent.Id] = new[] { new PlaySession(new DateTime(2026, 12, 20, 20, 0, 0), 5400), new PlaySession(new DateTime(2026, 3, 1), 600) },
                [november.Id] = new[] { new PlaySession(new DateTime(2026, 11, 5, 18, 0, 0), 1800) },
                [old.Id] = new[] { new PlaySession(new DateTime(2025, 6, 1), 3600) },
                [restored.Id] = new[] { new PlaySession(new DateTime(2026, 2, 2), 120) },
            };
            var read = new List<Guid>();
            PlaySessionFileState Read(Guid id, out IReadOnlyList<PlaySession> items)
            {
                read.Add(id);
                items = sessions[id];
                return PlaySessionFileState.Readable;
            }
            var games = ActivityGame.Capture(new[] { recent, november, old, restored });
            DateTime? Written(Guid id) => id == restored.Id ? new DateTime(2026, 2, 2) : id == old.Id ? new DateTime(2025, 6, 1) : (DateTime?)null;
            var cards = ReplayPreview.Read(Read, games, ReplayPreview.Shelf(December27), December27, default, Written);
            Assert.DoesNotContain(old.Id, read);
            Assert.Contains(restored.Id, read);
            Assert.Equal(new[] { ReplayWhen.ThisMonth, ReplayWhen.LastMonth, ReplayWhen.ThisYear }, cards.Select(c => c.When));
            Assert.Equal(5400UL, cards[0].Seconds);
            Assert.Equal(recent.Id, cards[0].Top.Id);
            Assert.Equal(november.Id, cards[1].Top.Id);

            var full = ReplayHistory.Read(Read, games.Where(g => g.Id != old.Id), December27, default);
            var year = new ReplayStats(full, new ReplayPeriod(2026), DayOfWeek.Sunday);
            Assert.Equal(year.Total.Seconds, cards[2].Seconds);
            Assert.Equal(year.Games, cards[2].Games);
            Assert.Equal(year.Top[0].Game.Id, cards[2].Top.Id);

            var quiet = ReplayPreview.Read(Read, games, new[] { ReplayPreview.Widget(new DateTime(2026, 10, 3)) }, new DateTime(2026, 10, 3), default);
            Assert.Empty(quiet);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(23)]
        public void CancellingWhileScanningMissingFilesStopsMetadataReads(int cancelAt)
        {
            using (var stop = new CancellationTokenSource())
            {
                var probes = 0;
                if (cancelAt == 0) stop.Cancel();
                DateTime? Written(Guid id)
                {
                    if (++probes == cancelAt) stop.Cancel();
                    return null;
                }

                var games = ActivityGame.Capture(Enumerable.Range(0, 10000).Select(_ => new Game { Id = Guid.NewGuid() }));
                Assert.Null(ReplayPreview.Read(null, games, ReplayPreview.Shelf(December27), December27, stop.Token, Written));
                Assert.Equal(cancelAt, probes);
            }
        }

        [Fact]
        public void MatchingAchievementTotalsStillRefreshWhenTheLeaderChanges()
        {
            var first = new ReplayExtras { Games = 2, Days = 1, Highest = 3, Unlocks = 4, HighestGame = Guid.NewGuid() };
            var second = new ReplayExtras { Games = 2, Days = 1, Highest = 3, Unlocks = 4, HighestGame = first.HighestGame };
            Assert.True(first.SameUnlocks(second));
            second.HighestGame = Guid.NewGuid();
            Assert.False(first.SameUnlocks(second));
        }

        [Fact]
        public void ReplayCardsKeepTheirSelectionByPeriod()
        {
            var game = new Game { Id = Guid.NewGuid(), Name = "Bravo", LastActivity = December27 };
            PlaySessionFileState Read(Guid id, out IReadOnlyList<PlaySession> items)
            {
                items = new[] { new PlaySession(December27.AddHours(-2), 3600) };
                return PlaySessionFileState.Readable;
            }
            var cards = ReplayPreview.Read(Read, ActivityGame.Capture(new[] { game }), ReplayPreview.Shelf(December27), December27, default)
                .Select(p => new ActivityTile(p)).ToArray();
            Assert.Equal(2, cards.Length);
            var model = new ActivityModel();
            model.ShowReplays(cards);
            Assert.Same(model.Replays, model.Rows[2]);
            Assert.Equal(Words.Say("NagiCoreTextReplayFavorite"), cards[0].Detail);
            Assert.True(cards[1].SameSelection(new ActivityTile(cards[1].Replay)));
            Assert.False(cards[0].SameSelection(cards[1]));
        }
    }
}
