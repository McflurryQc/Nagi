using System.Linq;
using System;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class CapturesTabTests
    {
        [Theory]
        [InlineData(0, NagiAction.MoveRight, 1)]
        [InlineData(3, NagiAction.MoveRight, 3)]
        [InlineData(4, NagiAction.MoveLeft, 4)]
        [InlineData(5, NagiAction.MoveLeft, 4)]
        [InlineData(1, NagiAction.MoveDown, 5)]
        [InlineData(6, NagiAction.MoveDown, 8)]
        [InlineData(8, NagiAction.MoveDown, 8)]
        [InlineData(8, NagiAction.MoveRight, 8)]
        [InlineData(5, NagiAction.MoveUp, 1)]
        public void MovesInAGridOfNine(int from, NagiAction action, int to) => Assert.Equal(to, CaptureGrid.Move(from, 9, 4, action));

        [Fact]
        public void UpFromTheFirstRowLeaves()
        {
            Assert.Null(CaptureGrid.Move(2, 9, 4, NagiAction.MoveUp));
            Assert.Null(CaptureGrid.Move(0, 0, 4, NagiAction.MoveDown));
        }

        [Fact]
        public void ViewerBrowsesWithoutWrapping()
        {
            var today = new DateTime(2026, 12, 10);
            var items = new[]
            {
                new CaptureItem(new Capture("a.png", CaptureKind.Screenshot, today), today),
                new CaptureItem(new Capture("b.mp4", CaptureKind.Clip, today), today)
            };
            var viewer = new CaptureViewerModel();
            viewer.Open(items, 0, "Game");

            Assert.Equal("1 / 2", viewer.CountText);
            Assert.False(viewer.Step(-1));
            Assert.True(viewer.Step(1));
            Assert.Equal("2 / 2", viewer.CountText);
            Assert.True(viewer.Shown.IsClip);
            Assert.False(viewer.Step(1));
        }

        [Fact]
        public void ClipLengthsReadLikeAClock()
        {
            Assert.Equal("0:42", CaptureText.Length(TimeSpan.FromSeconds(42)));
            Assert.Equal("12:05", CaptureText.Length(TimeSpan.FromSeconds(725)));
            Assert.Equal("1:02:03", CaptureText.Length(new TimeSpan(1, 2, 3)));
        }

        [Fact]
        public void HintsFollowWhatIsShown()
        {
            Assert.Contains(HintSets.For(HintPlace.CaptureViewerClip, ButtonStyle.Xbox), hint => hint.Label == "Play");
            Assert.DoesNotContain(HintSets.For(HintPlace.CaptureViewer, ButtonStyle.Xbox), hint => hint.Label == "Play");
            Assert.Contains(HintSets.For(HintPlace.GamePageCapture, ButtonStyle.Xbox), hint => hint.Label == "Open");
        }
    }
}

namespace Nagi.Core.Tests
{
    public sealed class TimelineCaptureTests
    {
        private static readonly DateTime Today = new DateTime(2026, 12, 5);

        [Fact]
        public void ADayWithACaptureAppearsEvenWhenShort()
        {
            var sessions = new[] { new PlaySession(Today.AddDays(-3).AddHours(20), 600), new PlaySession(Today.AddDays(-10).AddHours(20), 7200) };
            var captures = new[] { new Capture("a.png", CaptureKind.Screenshot, Today.AddDays(-3).AddHours(20).AddMinutes(5)) };

            var without = GameTimeline.Build(sessions, null, 7800, null);
            var with = GameTimeline.Build(sessions, null, 7800, null, captures);

            Assert.DoesNotContain(without.Days, d => d.Date == Today.AddDays(-3));
            var day = Assert.Single(with.Days, d => d.Date == Today.AddDays(-3));
            Assert.Single(day.Captures);
            Assert.Equal("1 capture", GameTimeline.CapturedText(day));
        }

        [Fact]
        public void ADayOfCapturesOnlyAppears()
        {
            var captures = new[]
            {
                new Capture("b.mp4", CaptureKind.Clip, Today.AddHours(15)),
                new Capture("a.png", CaptureKind.Screenshot, Today.AddHours(9))
            };

            var day = Assert.Single(GameTimeline.Build(null, null, 0, null, captures).Days);

            Assert.Null(GameTimeline.PlayedText(day));
            Assert.Equal("2 captures", GameTimeline.CapturedText(day));
            Assert.Equal("a.png", day.Captures[0].Path);
        }

        [Fact]
        public void TheRowGoesFromTrophiesOntoCaptures()
        {
            var trophy = new Trophy { Name = "t", Unlocked = true, UnlockedAt = Today.AddHours(8).ToUniversalTime() };
            var day = GameTimeline.Build(null, new[] { trophy }, 0, null, new[]
            {
                new Capture("a.png", CaptureKind.Screenshot, Today.AddHours(9)),
                new Capture("b.png", CaptureKind.Screenshot, Today.AddHours(10))
            }).Days.Single();
            var view = new TimelineDayView(day, Today) { IsFocused = true };

            Assert.NotNull(view.Focused);
            view.At = 1;
            Assert.Null(view.Focused);
            Assert.Equal("a.png", view.FocusedCapture.Capture.Path);
            Assert.True(view.Captures[0].IsFocused);
            view.At = 5;
            Assert.Equal("b.png", view.FocusedCapture.Capture.Path);
        }
    }
}

namespace Nagi.Core.Tests
{
    public sealed class SessionCaptureTests
    {
        private static readonly DateTime Ended = new DateTime(2026, 12, 10, 22, 0, 0);

        [Fact]
        public void CountsCapturesTakenWhileTheGameRan()
        {
            var captures = new[]
            {
                new Capture("before.png", CaptureKind.Screenshot, Ended.AddHours(-3)),
                new Capture("start.png", CaptureKind.Screenshot, Ended.AddMinutes(-60).AddSeconds(-30)),
                new Capture("middle.png", CaptureKind.Screenshot, Ended.AddMinutes(-20)),
                new Capture("clip.mp4", CaptureKind.Clip, Ended.AddSeconds(90)),
                new Capture("after.png", CaptureKind.Screenshot, Ended.AddMinutes(10))
            };

            var taken = SessionCaptures.During(captures, Ended, 3600);

            Assert.Equal(new[] { "clip.mp4", "middle.png", "start.png" }, taken.Select(c => c.Path));
        }

        [Fact]
        public void FocusSkipsViewCapturesWithoutCaptures()
        {
            var card = new SessionCardModel(new GameSession(Guid.NewGuid(), "Game", SessionOrigin.Home, null), 0);
            card.Step(1);
            Assert.True(card.AgainFocused);
            card.Step(-1);
            Assert.True(card.MainFocused);

            card.Captures = new[] { new Capture("a.png", CaptureKind.Screenshot, Ended) };
            card.Step(1);
            Assert.True(card.CapturesFocused);
            Assert.Equal("View captures (1)", card.CapturesLabel);
            card.Step(1);
            card.Step(1);
            Assert.True(card.AgainFocused);
        }
    }
}
