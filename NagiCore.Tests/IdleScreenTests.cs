using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class IdleScreenTests
    {
        [Fact]
        public void InactivityStartsFreshAfterActivityOrAnIneligibleScreen()
        {
            var countdown = new IdleCountdown();
            var delay = TimeSpan.FromMinutes(5);
            Assert.False(countdown.IsDue(TimeSpan.Zero, delay, true));
            Assert.False(countdown.IsDue(TimeSpan.FromMinutes(4), delay, true));
            countdown.Reset();
            Assert.False(countdown.IsDue(TimeSpan.FromMinutes(4), delay, true));
            Assert.False(countdown.IsDue(TimeSpan.FromMinutes(7), delay, false));
            Assert.False(countdown.IsDue(TimeSpan.FromMinutes(15), delay, true));
            Assert.True(countdown.IsDue(TimeSpan.FromMinutes(20), delay, true));
        }

        [Fact]
        public void TurningOffOrSwitchingProfilesDiscardsTheCountdown()
        {
            var countdown = new IdleCountdown();
            var delay = TimeSpan.FromMinutes(5);
            Assert.False(countdown.IsDue(TimeSpan.Zero, delay, true));
            Assert.False(countdown.IsDue(TimeSpan.FromMinutes(5), TimeSpan.Zero, true));
            Assert.False(countdown.IsDue(TimeSpan.FromMinutes(5), delay, true));
            countdown.Reset();
            Assert.False(countdown.IsDue(TimeSpan.FromMinutes(15), delay, true));
            Assert.True(countdown.IsDue(TimeSpan.FromMinutes(20), delay, true));
        }

        [Theory]
        [InlineData(IdleDelay.FiveMinutes, 5)]
        [InlineData(IdleDelay.TenMinutes, 10)]
        [InlineData(IdleDelay.TwentyMinutes, 20)]
        public void IdleStartsAtTheConfiguredDelay(IdleDelay setting, int minutes)
        {
            var countdown = new IdleCountdown();
            var delay = TimeSpan.FromMinutes((int)setting);
            var expected = TimeSpan.FromMinutes(minutes);
            Assert.False(countdown.IsDue(TimeSpan.Zero, delay, true));
            Assert.False(countdown.IsDue(expected - TimeSpan.FromSeconds(1), delay, true));
            Assert.True(countdown.IsDue(expected, delay, true));
        }

        [Fact]
        public void RotationSkipsUnreadableArtAndKeepsTheTitleWithItsUniquePath()
        {
            var list = new IdleArtwork(new[]
            {
                Game("lake.png", "Lake", playedDaysAgo: 0, playtime: 100),
                Game("LAKE.png", "Duplicate", playedDaysAgo: 7),
                Game("gone.png", "Gone"),
                Game("city.png", "City")
            }, new Random(1));
            var read = new List<string>();
            Func<IdleArt, bool> canRead = art =>
            {
                read.Add(art.Path);
                return art.Path != "gone.png";
            };

            var first = list.Next(null, canRead, CancellationToken.None);
            var second = list.Next(first.Path, canRead, CancellationToken.None);
            Assert.NotEqual(first.Path, second.Path);
            Assert.Equal(new[] { "City", "Lake" }, new[] { first.Title, second.Title }.OrderBy(title => title));
            Assert.Equal(first, list.Next(second.Path, canRead, CancellationToken.None));
            Assert.Single(read.FindAll(path => path == "gone.png"));
        }

        [Fact]
        public void RotationMixesOnlyTheTopTwelveFromEachGroup()
        {
            var candidates = Enumerable.Range(0, 13).SelectMany(rank => new[]
            {
                Game($"recent{rank}.png", "Recent", playedDaysAgo: rank, addedDaysAgo: null),
                Game($"new{rank}.png", "New", addedDaysAgo: rank),
                Game($"most{rank}.png", "Most", addedDaysAgo: null, playtime: (ulong)(13 - rank))
            });
            var rotation = new IdleArtwork(candidates, new Random(1));
            Assert.Equal("Recent", rotation.Next(null, _ => true, CancellationToken.None).Title);
            Assert.Equal("New", rotation.Next(null, _ => true, CancellationToken.None).Title);
            Assert.Equal("Most", rotation.Next(null, _ => true, CancellationToken.None).Title);

            var fullPass = new HashSet<string>();
            for (var i = 0; i < 36; i++)
                Assert.True(fullPass.Add(rotation.Next(null, _ => true, CancellationToken.None).Path));

            Assert.DoesNotContain("recent12.png", fullPass);
            Assert.DoesNotContain("new12.png", fullPass);
            Assert.DoesNotContain("most12.png", fullPass);
        }

        [Fact]
        public void MissingActivityAndZeroPlaytimeDoNotFillTheShortlists()
        {
            var art = new IdleArt("older.png", "Older", null, null, 0);
            var rotation = new IdleArtwork(new[] { art }, new Random(1));
            Assert.Null(rotation.Next(null, _ => throw new InvalidOperationException(), CancellationToken.None));
        }

        private static IdleArt Game(string path, string title, int? playedDaysAgo = null, int? addedDaysAgo = 0, ulong playtime = 0)
        {
            var today = new DateTime(2026, 12, 14);
            return new IdleArt(path, title,
                playedDaysAgo.HasValue ? (DateTime?)today.AddDays(-playedDaysAgo.Value) : null,
                addedDaysAgo.HasValue ? (DateTime?)today.AddDays(-addedDaysAgo.Value) : null,
                playtime);
        }

        [Fact]
        public void RotationStopsAfterTheOnlyPictureOrWhenAllPicturesAreUnreadable()
        {
            var art = Game("lake.png", "Lake");
            var list = new IdleArtwork(new[] { art }, new Random(1));
            Assert.Same(art, list.Next(null, _ => true, CancellationToken.None));
            Assert.Null(list.Next(art.Path, _ => throw new InvalidOperationException(), CancellationToken.None));
            Assert.Null(list.Next(null, _ => false, CancellationToken.None));
            Assert.Null(list.Next(null, _ => throw new InvalidOperationException(), CancellationToken.None));
        }

        [Fact]
        public void CancellationStopsAnOldRotationBeforeItDecodesMoreArt()
        {
            var list = new IdleArtwork(new[] { Game("lake.png", "Lake") }, new Random(1));
            Assert.Null(list.Next(null, _ => throw new InvalidOperationException(), new CancellationToken(true)));
        }

        [Fact]
        public void OnlyTheWakeGestureAndItsHoldAreConsumed()
        {
            var gestures = new IdleWakeGesture<string>();
            Assert.True(gestures.Take("A", true, () => true));
            Assert.True(gestures.Take("A", true, () => throw new InvalidOperationException()));
            Assert.False(gestures.Take("B", true, () => false));
            Assert.True(gestures.Take("A", false, null));
            Assert.False(gestures.Take("A", true, () => false));
            Assert.False(gestures.Take("A", false, null));
        }

        [Fact]
        public void LosingFocusClearsAnUnreleasedWakeGesture()
        {
            var gestures = new IdleWakeGesture<string>();
            Assert.True(gestures.Take("Guide", true, () => true));
            gestures.Clear();
            Assert.False(gestures.Take("Guide", true, () => false));
        }
    }
}
