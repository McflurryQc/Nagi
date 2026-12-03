using System.Linq;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class HintTests
    {
        [Fact]
        public void PlayStationShowsItsShapesForTheFaceButtons()
        {
            var faces = new[] { PadButton.A, PadButton.B, PadButton.X, PadButton.Y };

            Assert.Equal(new[] { "✕", "◯", "▢", "△" }, faces.Select(b => ButtonLabels.For(b, ButtonStyle.PlayStation)));
            Assert.Equal(new[] { "A", "B", "X", "Y" }, faces.Select(b => ButtonLabels.For(b, ButtonStyle.Xbox)));
        }

        [Theory]
        [InlineData(PadButton.LB, "LB", "L1", "L")]
        [InlineData(PadButton.RT, "RT", "R2", "ZR")]
        [InlineData(PadButton.View, "⧉", "⧉", "−")]
        [InlineData(PadButton.Start, "≡", "≡", "+")]
        [InlineData(PadButton.A, "A", "✕", "A")]
        [InlineData(PadButton.R3, "RS", "R3", "RS")]
        public void EachStyleNamesItsButtons(PadButton button, string xbox, string playStation, string nintendo)
        {
            Assert.Equal(xbox, ButtonLabels.For(button, ButtonStyle.Xbox));
            Assert.Equal(playStation, ButtonLabels.For(button, ButtonStyle.PlayStation));
            Assert.Equal(nintendo, ButtonLabels.For(button, ButtonStyle.Nintendo));
        }

        [Fact]
        public void EveryPublishedButtonHasALabelInEveryStyle()
        {
            foreach (var style in new[] { ButtonStyle.Xbox, ButtonStyle.PlayStation, ButtonStyle.Nintendo })
            {
                Assert.All(ButtonLabels.Published, b => Assert.False(string.IsNullOrEmpty(ButtonLabels.For(b, style))));
            }
        }

        [Fact]
        public void PlaynitesPromptKeysNameEveryPublishedButton()
        {
            Assert.Equal("ButtonPromptA", ButtonLabels.PlaynitePromptKey(PadButton.A));
            Assert.Equal("ButtonPromptBack", ButtonLabels.PlaynitePromptKey(PadButton.View));
            Assert.Equal("ButtonPromptStart", ButtonLabels.PlaynitePromptKey(PadButton.Start));
            Assert.Equal("ButtonPromptLS", ButtonLabels.PlaynitePromptKey(PadButton.L3));
            Assert.Equal("ButtonPromptRS", ButtonLabels.PlaynitePromptKey(PadButton.R3));
        }

        [Fact]
        public void TheTopBarHintsSelectAndBackInTheChosenStyle()
        {
            var hints = HintSets.For(HintPlace.TopBar, ButtonStyle.PlayStation);

            Assert.Equal(new[] { "✕ Select", "◯ Back" }, hints.Select(h => h.Key + " " + h.Label));
        }

        [Fact]
        public void HintsFollowTheScreen()
        {
            Assert.Equal(new[] { "LB RB Shelf", "⧉ Library" },
                HintSets.For(HintPlace.HomeShelf, ButtonStyle.Xbox).Select(h => (h.Key + " " + h.SecondKey).Trim() + " " + h.Label));
            Assert.Equal(new[] { "A Details", "X Game settings", "Y Search", "LB RB Filter", "≡ Sort", "RS Letters", "⧉ Home" },
                HintSets.For(HintPlace.Library, ButtonStyle.Xbox).Select(h => (h.Key + " " + h.SecondKey).Trim() + " " + h.Label));
            Assert.Equal(new[] { "L1", "R1" }, new[] { HintSets.For(HintPlace.LibraryEmpty, ButtonStyle.PlayStation)[0] }
                .SelectMany(h => new[] { h.Key, h.SecondKey }));
            Assert.Empty(HintSets.For(HintPlace.None, ButtonStyle.Xbox));
        }
    }
}
