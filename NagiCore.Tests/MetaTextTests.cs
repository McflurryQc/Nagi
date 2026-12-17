using System;
using System.Collections.Generic;
using Nagi.Core;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class MetaTextTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 2, 21, 0, 0);

        [Fact]
        public void ANeverPlayedGameAddedTodaySaysSo()
        {
            Assert.Equal("Never played · Added today", MetaText.For(0, null, Now.AddHours(-3), Now));
            Assert.Equal("Never played", MetaText.For(0, null, null, Now));
        }

        [Fact]
        public void APlayedGameGivesItsTimeAndWhen()
        {
            Assert.Equal("41 h played · Last played 2 h ago", MetaText.For(41 * 3600 + 1200, Now.AddHours(-2), Now.AddDays(-90), Now));
            Assert.Equal("25 min played · Last played yesterday", MetaText.For(25 * 60, Now.AddDays(-1), null, Now));
            Assert.Equal("Last played 5 min ago", MetaText.For(20, Now.AddMinutes(-5), null, Now));
            Assert.Equal("3 h played", MetaText.For(3 * 3600, null, null, Now));
        }

        [Theory]
        [InlineData(true, true, HltbTimes.MainStory, "41 h played · Last played 2 h ago · 28 h main story")]
        [InlineData(false, true, HltbTimes.MainStory, "Never played · Added today · 28 h main story")]
        [InlineData(true, false, HltbTimes.MainStory, "41 h played · Last played 2 h ago")]
        [InlineData(true, true, HltbTimes.Off, "41 h played · Last played 2 h ago")]
        [InlineData(true, true, HltbTimes.MainExtras, "41 h played · Last played 2 h ago · 28 · 45 h main · extras")]
        public void HomeHistoryAppendsOnlyTheChosenTimes(bool played, bool hasTimes, HltbTimes mode, string expected)
        {
            var seconds = played ? 41UL * 3600 : 0;
            var meta = MetaText.For(seconds, played ? Now.AddHours(-2) : (DateTime?)null, Now, Now);
            var times = hasTimes ? new BeatTimes(28 * 3600, 45 * 3600, 0) : null;
            Assert.Equal(expected, MetaText.Home(meta, HltbText.For(times, mode, seconds)));
        }

        [Theory]
        [InlineData(false, "Never played · Added today · Age rating: PEGI 16", "Never played · Added today · 28 h main story · Age rating: PEGI 16")]
        [InlineData(true, "Age rating: PEGI 16", "Age rating: PEGI 16")]
        public void AnAgeRatingUsesTheFirstUsableSavedNameAndFollowsTheOtherFacts(bool noHistory, string page, string history)
        {
            var names = new[] { null, "  ", " PEGI 16 ", "ESRB T" };
            var ids = Array.ConvertAll(names, _ => Guid.NewGuid());
            var game = new Game("Rated") { Added = Now, AgeRatingIds = new List<Guid>(ids) };
            var info = new HomeGame(game, _ => null);
            if (!noHistory)
            {
                info.RefreshMeta(Now);
                info.Beat = new BeatTimes(28 * 3600, 0, 0);
                info.ShowTimes(HltbTimes.MainStory);
            }

            info.ApplyAgeRating(true, id => names[Array.IndexOf(ids, id)]);

            Assert.Equal(page, info.MetaWithAgeRating);
            Assert.Equal(history, info.HistoryWithAgeRating);

            info.ApplyAgeRating(false, _ => throw new InvalidOperationException("Age ratings are off."));
            Assert.Equal(info.Meta, info.MetaWithAgeRating);
            Assert.Equal(info.History, info.HistoryWithAgeRating);
        }

        [Fact]
        public void AnUnratedGameOmitsTheEntryAndSeparator()
        {
            var game = new Game("Unrated") { AgeRatingIds = new List<Guid> { Guid.NewGuid() } };
            var info = new HomeGame(game, _ => null);
            info.RefreshMeta(Now);

            info.ApplyAgeRating(true, _ => " ");
            Assert.Equal("Never played", info.HistoryWithAgeRating);

            game.AgeRatingIds = null;
            info.ApplyAgeRating(true, _ => throw new InvalidOperationException("No ratings are saved."));
            Assert.Equal("Never played", info.MetaWithAgeRating);
        }

        [Theory]
        [InlineData(0, "today")]
        [InlineData(1, "yesterday")]
        [InlineData(3, "3 days ago")]
        [InlineData(9, "last week")]
        [InlineData(21, "3 weeks ago")]
        [InlineData(45, "last month")]
        [InlineData(200, "6 months ago")]
        [InlineData(400, "last year")]
        [InlineData(1100, "3 years ago")]
        public void DaysReadLikeSpeech(int days, string expected)
        {
            Assert.Equal(expected, MetaText.DaysAgo(Now.AddDays(-days), Now));
        }

        [Fact]
        public void LastNightIsYesterdayNotHoursAgo()
        {
            var morning = new DateTime(2026, 12, 2, 8, 0, 0);
            Assert.Equal("yesterday", MetaText.Ago(new DateTime(2026, 12, 1, 23, 0, 0), morning));
            Assert.Equal("just now", MetaText.Ago(morning.AddSeconds(-20), morning));
        }
    }
}
