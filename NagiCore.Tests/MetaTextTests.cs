using System;
using Nagi.Core;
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
