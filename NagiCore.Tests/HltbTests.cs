using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class HltbTests
    {
        private const long Hour = 3600;

        private static string Sample(long mainClassic, long mainAverage = 0, long extras = 45 * Hour, long completionist = 70 * Hour) =>
            "{\"Items\":[{\"Name\":\"Sample\",\"Id\":\"1\",\"GameHltbData\":{\"GameType\":0,\"MainStoryClassic\":" + mainClassic +
            ",\"MainStoryAverage\":" + mainAverage + ",\"MainExtraClassic\":" + extras + ",\"MainExtraAverage\":0,\"CompletionistClassic\":" +
            completionist + ",\"CompletionistAverage\":0,\"SoloClassic\":0},\"IsVndb\":false}],\"GameExist\":true,\"Id\":\"x\",\"Name\":\"Sample\"}";

        [Fact]
        public void ReadsTheMatchedGamesTimes()
        {
            var times = HltbFile.Parse(Sample(30 * Hour), "Classic");

            Assert.Equal(30 * Hour, times.MainStory);
            Assert.Equal(45 * Hour, times.MainExtras);
            Assert.Equal(70 * Hour, times.Completionist);
        }

        [Fact]
        public void UsesTheAddOnsChosenFigureAndFallsBackToClassic()
        {
            var times = HltbFile.Parse(Sample(30 * Hour, mainAverage: 28 * Hour), "Average");

            Assert.Equal(28 * Hour, times.MainStory);
            Assert.Equal(45 * Hour, times.MainExtras);
        }

        [Theory]
        [InlineData("{\"Items\":[],\"GameExist\":false}")]
        [InlineData("{\"GameExist\":true}")]
        public void AGameWithoutAMatchHasNoTimes(string json)
        {
            Assert.Null(HltbFile.Parse(json, "Classic"));
        }

        [Fact]
        public void AMatchWithNoTimesHasNoTimes()
        {
            Assert.Null(HltbFile.Parse(Sample(0, extras: 0, completionist: 0), "Classic"));
        }

        [Theory]
        [InlineData("{\"UseHtltbClassic\":false,\"UseHtltbMedian\":true}", "Median")]
        [InlineData("{\"UseHtltbClassic\":true}", "Classic")]
        [InlineData("not json", "Classic")]
        public void TheFigureFollowsTheAddOnsSettings(string json, string kind)
        {
            Assert.Equal(kind, HltbFile.KindFromSettings(json));
        }

        private static readonly BeatTimes Thirty = new BeatTimes(30 * Hour, 45 * Hour, 70 * Hour);

        [Theory]
        [InlineData(HltbTimes.MainStory, "30 h", "main story")]
        [InlineData(HltbTimes.MainExtras, "30 · 45 h", "main · extras")]
        [InlineData(HltbTimes.MainExtrasCompletionist, "30 · 45 · 70 h", "main · extras · 100%")]
        [InlineData(HltbTimes.Completionist, "70 h", "completionist")]
        public void TheGlanceItemShowsTheChosenTimes(HltbTimes mode, string value, string label)
        {
            var shown = HltbText.For(Thirty, mode, 0);

            Assert.Equal(value, shown.Value);
            Assert.Equal(label, shown.Label);
        }

        [Fact]
        public void TheLineIsHalfFullHalfwayThroughTheMainStory()
        {
            Assert.Equal(0.5, HltbText.For(Thirty, HltbTimes.MainStory, 15 * Hour).Fraction, 3);
        }

        [Fact]
        public void TheLineMeasuresAgainstTheLargestTimeShown()
        {
            Assert.Equal(0.5, HltbText.For(Thirty, HltbTimes.MainExtras, (ulong)(22.5 * Hour)).Fraction, 3);
        }

        [Fact]
        public void OffOrNoTimesShowsNothing()
        {
            Assert.Null(HltbText.For(Thirty, HltbTimes.Off, 0));
            Assert.Null(HltbText.For(null, HltbTimes.MainStory, 0));
            Assert.Null(HltbText.Pill(Thirty, HltbTimes.Off));
        }

        [Fact]
        public void AMissingTimeIsLeftOut()
        {
            var shown = HltbText.For(new BeatTimes(30 * Hour, 0, 70 * Hour), HltbTimes.MainExtrasCompletionist, 0);

            Assert.Equal("30 · 70 h", shown.Value);
            Assert.Equal("main · 100%", shown.Label);
        }

        [Theory]
        [InlineData(HltbTimes.MainStory, "30 h")]
        [InlineData(HltbTimes.MainExtras, "30 h")]
        [InlineData(HltbTimes.Completionist, "70 h")]
        public void ThePillShowsTheMainStoryOrTheCompletionistTime(HltbTimes mode, string pill)
        {
            Assert.Equal(pill, HltbText.Pill(Thirty, mode));
        }

        [Fact]
        public void TheCoverBarIsHalfFullHalfwayThroughTheMainStory()
        {
            Assert.Equal(0.5, HltbText.Progress(Thirty, 15 * Hour).Value, 3);
            Assert.Equal(1.0, HltbText.Progress(Thirty, 90 * Hour).Value, 3);
            Assert.Null(HltbText.Progress(new BeatTimes(0, 45 * Hour, 0), 3 * Hour));
        }

        [Theory]
        [InlineData(28 * Hour, "28")]
        [InlineData(10 * Hour + 1800, "11")]
        [InlineData(6 * Hour + 1800, "6½")]
        [InlineData(6 * Hour + 600, "6")]
        [InlineData(600, "½")]
        public void HoursAreWholeFromTenAndHalvesBelow(long seconds, string text)
        {
            Assert.Equal(text, HltbText.Number(seconds));
        }
    }
}
