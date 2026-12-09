using System;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using Xunit;

namespace Nagi.Core.Tests
{
    [Collection("Words")]
    public class TimelineTabTests
    {
        private static readonly DateTime Today = new DateTime(2026, 12, 5);

        private static NagiInput Press(NagiAction action) => new NagiInput(PadButton.A, action, InputKind.Press, InputSource.Controller);

        private static Trophy Unlock(DateTime local, string name) =>
            new Trophy { Name = name, Unlocked = true, UnlockedAt = local.ToUniversalTime(), Icon = "icon-" + name };

        // Newest first: today with 14 unlocks, then one play-only day every 40 days, then the library line.
        private static TimelineRead History(int days = 6)
        {
            var sessions = Enumerable.Range(1, days - 1).Select(i => new PlaySession(Today.AddDays(-40 * i).AddHours(20), 7200)).ToList();
            var trophies = Enumerable.Range(0, 14).Select(i => Unlock(Today.AddHours(9).AddMinutes(i), "t" + i)).ToList();
            var history = GameTimeline.Build(sessions, trophies, (ulong)(sessions.Count * 7200), Today.AddDays(-40 * days - 10));
            return new TimelineRead(history, true, true);
        }

        private static TimelineTab Open(TimelineRead read, out int reads)
        {
            var tab = new TimelineTab(new TrophyPictures(path => null), () => Today.AddHours(12));
            tab.Use(Dispatcher.CurrentDispatcher);
            tab.Start();
            var count = 0;
            tab.Show(() =>
            {
                Interlocked.Increment(ref count);
                return read;
            });
            tab.Show(() =>
            {
                Interlocked.Increment(ref count);
                return read;
            });
            Pump(() => tab.Model.State != TimelineState.Reading, 3000);
            reads = count;
            return tab;
        }

        [Fact]
        public void NothingIsReadUntilTheTabIsShownThenOnlyOnce()
        {
            OnSta(() =>
            {
                var tab = new TimelineTab();
                tab.Start();
                Assert.Equal(TimelineState.Waiting, tab.Model.State);
                Assert.Empty(tab.Model.Days);

                Open(History(), out var reads);
                Assert.Equal(1, reads);
            });
        }

        [Theory]
        [InlineData(true, true, TimelineState.Days)]
        [InlineData(false, true, TimelineState.Days)]
        [InlineData(true, false, TimelineState.Days)]
        [InlineData(false, false, TimelineState.NoAddons)]
        public void TheTabSaysWhatItCouldRead(bool sessions, bool trophies, TimelineState expected)
        {
            OnSta(() =>
            {
                var history = History().History;
                var tab = Open(new TimelineRead(sessions || trophies ? history : new GameHistory(new TimelineDay[0], null), sessions, trophies), out _);

                Assert.Equal(expected, tab.Model.State);
                if (expected == TimelineState.NoAddons) Assert.Contains("GameActivity", tab.Model.Note);
                else Assert.Null(tab.Model.Note);
            });
        }

        [Fact]
        public void NeverPlayedSaysSoAndDownStaysOnTheActions()
        {
            OnSta(() =>
            {
                var tab = Open(new TimelineRead(new GameHistory(new TimelineDay[0], null), true, true), out _);

                Assert.Equal(TimelineState.Empty, tab.Model.State);
                Assert.Equal("Nothing here yet: play the game to start its timeline", tab.Model.Note);
                Assert.True(tab.Handle(Press(NagiAction.MoveDown)));
                Assert.False(tab.InDays);
            });
        }

        [Fact]
        public void ALateReadForAnotherPageDoesNothing()
        {
            OnSta(() =>
            {
                var tab = new TimelineTab(new TrophyPictures(path => null), () => Today);
                tab.Use(Dispatcher.CurrentDispatcher);
                tab.Start();
                var gate = new ManualResetEventSlim();
                tab.Show(() =>
                {
                    gate.Wait(2000);
                    return History();
                });
                tab.Start();
                gate.Set();
                Pump(() => false, 200);

                Assert.Equal(TimelineState.Waiting, tab.Model.State);
                Assert.Empty(tab.Model.Days);
            });
        }

        [Fact]
        public void DaysShowTitlesSummariesGapsAndTheEndLine()
        {
            OnSta(() =>
            {
                var tab = Open(History(), out _);
                var first = tab.Model.Days[0];

                Assert.Equal("Today", first.Title);
                Assert.Equal("Unlocked 14 achievements", first.UnlockedText);
                Assert.Equal("First achievement", first.Milestone);
                Assert.Equal("5 weeks later", first.GapText);
                Assert.Equal("Played 2 h", tab.Model.Days[1].PlayedText);
                Assert.Equal("First played", tab.Model.Days.Last().Milestone);
                Assert.StartsWith("Added to your library · ", tab.Model.EndText);
            });
        }

        [Fact]
        public void DownEntersTheDaysUpOnTheFirstLeavesDownOnTheLastStays()
        {
            OnSta(() =>
            {
                var tab = Open(History(), out _);
                var left = 0;
                tab.LeftDays += () => left++;

                Assert.False(tab.Handle(Press(NagiAction.MoveUp)));
                Assert.True(tab.Handle(Press(NagiAction.MoveDown)));
                Assert.True(tab.InDays);
                Assert.Equal(0, tab.Focus);
                Assert.True(tab.Model.Days[0].IsFocused);

                tab.Handle(Press(NagiAction.MoveDown));
                Assert.Equal(1, tab.Focus);
                Assert.False(tab.Model.Days[0].IsFocused);

                for (var i = 0; i < 10; i++) tab.Handle(Press(NagiAction.MoveDown));
                Assert.Equal(5, tab.Focus);

                for (var i = 0; i < 5; i++) tab.Handle(Press(NagiAction.MoveUp));
                Assert.Equal(0, tab.Focus);
                Assert.True(tab.Handle(Press(NagiAction.MoveUp)));
                Assert.False(tab.InDays);
                Assert.Equal(1, left);
            });
        }

        [Fact]
        public void TabsFromADayLeaveTheDaysAndLetThePageChangeTab()
        {
            OnSta(() =>
            {
                var tab = Open(History(), out _);
                tab.Handle(Press(NagiAction.MoveDown));

                Assert.False(tab.Handle(Press(NagiAction.NextTab)));
                Assert.False(tab.InDays);
            });
        }

        [Fact]
        public void LeftAndRightGoAlongTheIconsAndEachDayKeepsItsOwn()
        {
            OnSta(() =>
            {
                var tab = Open(History(), out _);
                var day = tab.Model.Days[0];
                tab.Handle(Press(NagiAction.MoveDown));
                Assert.Equal("t0", day.Focused.Name);
                Assert.Equal(HintPlace.GamePageTimelineTrophies, tab.HintPlace);

                tab.Handle(Press(NagiAction.MoveLeft));
                Assert.Equal(0, day.At);
                for (var i = 0; i < 4; i++) tab.Handle(Press(NagiAction.MoveRight));
                Assert.Equal("t4", day.Focused.Name);
                Assert.True(day.Icons[4].IsFocused);
                Assert.Equal(Today.AddHours(9).AddMinutes(4).ToString("t", Words.Culture), day.FocusedTime);

                tab.Handle(Press(NagiAction.MoveDown));
                Assert.False(day.Icons[4].IsFocused);
                Assert.Equal(HintPlace.GamePageTimeline, tab.HintPlace);
                Assert.True(tab.Handle(Press(NagiAction.MoveRight)));
                Assert.Equal(0, tab.Model.Days[1].At);

                tab.Handle(Press(NagiAction.MoveUp));
                Assert.Equal("t4", day.Focused.Name);
                Assert.True(day.Icons[4].IsFocused);

                for (var i = 0; i < 20; i++) tab.Handle(Press(NagiAction.MoveRight));
                Assert.Equal(13, day.At);
            });
        }

        [Fact]
        public void TheRowSlidesToKeepTheFocusedIconInView()
        {
            OnSta(() =>
            {
                var day = Open(History(), out _).Model.Days[0];
                day.RowWidth = 600;

                Assert.Equal(0, day.RowShift);
                day.At = 13;
                Assert.Equal(-(14 * TimelineDayView.IconPitch - 600), day.RowShift);
                day.At = 7;
                Assert.Equal(-(7 * TimelineDayView.IconPitch - 250), day.RowShift);
            });
        }

        [Fact]
        public void AShowsTheTrophyLargeAndBReturnsToTheSameIcon()
        {
            OnSta(() =>
            {
                var tab = Open(History(), out _);
                tab.Handle(Press(NagiAction.MoveDown));
                tab.Handle(Press(NagiAction.MoveRight));

                Assert.True(tab.Handle(Press(NagiAction.Confirm)));
                Assert.Equal("t1", tab.Model.Detail.Name);
                Assert.Equal(HintPlace.TrophyDetail, tab.HintPlace);
                Assert.True(tab.Handle(Press(NagiAction.MoveDown)));
                Assert.True(tab.Handle(Press(NagiAction.NextTab)));
                Assert.Equal(0, tab.Focus);

                Assert.True(tab.Handle(Press(NagiAction.Back)));
                Assert.Null(tab.Model.Detail);
                Assert.Equal(1, tab.Model.Days[0].At);
                Assert.True(tab.InDays);
            });
        }

        [Fact]
        public void APlayOnlyDayHasNothingToShowLarge()
        {
            OnSta(() =>
            {
                var tab = Open(History(), out _);
                tab.Handle(Press(NagiAction.MoveDown));
                tab.Handle(Press(NagiAction.MoveDown));

                Assert.True(tab.Handle(Press(NagiAction.Confirm)));
                Assert.Null(tab.Model.Detail);
            });
        }

        [Fact]
        public void IconsLoadOnlyForTheDaysNearTheFocus()
        {
            OnSta(() =>
            {
                var sessions = Enumerable.Range(0, 30).Select(i => new PlaySession(Today.AddDays(-i).AddHours(20), 600)).ToList();
                var trophies = Enumerable.Range(0, 30).Select(i => Unlock(Today.AddDays(-i).AddHours(21), "d" + i)).ToList();
                var tab = Open(new TimelineRead(GameTimeline.Build(sessions, trophies, 30 * 600, null), true, true), out _);

                Assert.Equal(new[] { 0, 1, 2 }, Requested(tab));
                tab.Handle(Press(NagiAction.MoveDown));
                for (var i = 0; i < 10; i++) tab.Handle(Press(NagiAction.MoveDown));

                Assert.Equal(Enumerable.Range(0, 13), Requested(tab));
            });
        }

        private static int[] Requested(TimelineTab tab) =>
            tab.Model.Days.Select((d, i) => d.IconsRequested ? i : -1).Where(i => i >= 0).ToArray();

        private static void Pump(Func<bool> done, int milliseconds)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (!done() && DateTime.UtcNow < deadline)
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(5);
            }
        }

        private static void OnSta(Action body)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    Words.Use("en");
                    body();
                }
                catch (Exception error)
                {
                    failure = error;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null) throw new Exception(failure.Message, failure);
        }
    }
}
