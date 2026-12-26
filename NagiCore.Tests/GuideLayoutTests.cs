using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public class GuideLayoutTests
    {
        [Theory]
        [InlineData(GuidePreset.Compact, "Session Audio")]
        [InlineData(GuidePreset.Balanced, "Session Audio Achievements Discord")]
        [InlineData(GuidePreset.Expanded, "Session Audio Achievements Discord Performance")]
        [InlineData(GuidePreset.Custom, "Session Audio")]
        public void PresetsHaveIndependentDefaults(GuidePreset preset, string sections)
        {
            var layout = GuideLayout.Template(preset);
            Assert.Equal(sections, string.Join(" ", layout.Cards.Where(c => c.Enabled).Select(c => c.Id)));
            Assert.False(layout.Left);
            Assert.Equal(35, layout.Width);
            Assert.Equal(85, layout.Opacity);
            Assert.Equal(layout.Encode(), GuideLayout.Decode(layout.Encode()).Encode());
        }

        [Fact]
        public void DamagedSectionsKeepOneLockedSessionAndAppendNewCardsDisabled()
        {
            var layout = GuideLayout.Decode(@"{""Width"":63,""Opacity"":-2,""Cards"":[
                {""Id"":""Gone""},{""Id"":""Audio"",""Enabled"":true,""Size"":""Large""},
                {""Id"":""Audio""},{""Id"":""Session"",""Enabled"":false}]}");
            Assert.Equal(40, layout.Width);
            Assert.Equal(60, layout.Opacity);
            Assert.Equal(7, layout.Cards.Select(c => c.Id).Distinct().Count());
            Assert.Equal(GuideSection.Session, layout.Cards.First().Id);
            Assert.True(layout.Cards.First().Enabled);
            Assert.True(layout.Cards[1].Enabled);
            Assert.Equal(GuideSize.Medium, layout.Cards[1].Size);
            Assert.All(layout.Cards.Skip(2), c => Assert.False(c.Enabled));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("{")]
        [InlineData("[]")]
        [InlineData("{\"Cards\":[null]}")]
        [InlineData("{\"Width\":\"bad\"}")]
        public void MalformedSnapshotsDoNotReplaceDefaults(string json) => Assert.Null(GuideLayout.Decode(json));
    }
}
