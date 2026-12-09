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

        [Theory]
        [InlineData(HintPlace.Library, "A Open", "X Game settings", "Y Search", "LB RB Filters", "≡ Sort", "⧉ Home")]
        [InlineData(HintPlace.LibraryEmpty, "LB RB Filters", "≡ Sort", "⧉ Home")]
        [InlineData(HintPlace.Friends, "A Open", "X Message", "⧉ Home")]
        [InlineData(HintPlace.Trophies, "A Open", "≡ Sort", "⧉ Home")]
        [InlineData(HintPlace.AchievementsPage, "A Details", "X Game page", "≡ Show", "B Back")]
        [InlineData(HintPlace.AchievementsPageHidden, "A Details", "X Game page", "Y Reveal", "≡ Show", "B Back")]
        [InlineData(HintPlace.Store, "A Open", "X Steam store", "Y Search", "LB RB Tabs", "⧉ Home")]
        [InlineData(HintPlace.Activity, "A Open", "⧉ Home")]
        [InlineData(HintPlace.ActivityEmpty, "⧉ Home")]
        public void SectionHintsFollowTheLayout(HintPlace place, params string[] expected)
        {
            Assert.Equal(expected, HintSets.For(place, ButtonStyle.Xbox)
                .Select(h => (h.Key + " " + h.SecondKey).Trim() + " " + h.Label));
        }

        [Theory]
        [InlineData(true, false, "A Play", "X Details", "LB RB Shelves", "⧉ Library")]
        [InlineData(true, true, "A Resume", "X Details", "LB RB Shelves", "⧉ Library")]
        [InlineData(false, false, "A Install", "X Details", "LB RB Shelves", "⧉ Library")]
        public void HomeShelfHintsFollowTheSelectedGame(bool installed, bool running, params string[] expected)
        {
            var game = new HomeGame(new Playnite.SDK.Models.Game { IsInstalled = installed, IsRunning = running }, _ => null);
            var hints = HintSets.For(HintPlace.HomeShelf, ButtonStyle.Xbox, action: game.MainActionEnglish);

            Assert.Equal(expected, hints.Select(h => (h.Key + " " + h.SecondKey).Trim() + " " + h.Label));
        }

        [Fact]
        public void EmptyHomeShelfOffersShelvesAndLibrary()
        {
            var hints = HintSets.For(HintPlace.HomeShelf, ButtonStyle.Xbox);

            Assert.Equal(new[] { "LB RB Shelves", "⧉ Library" }, hints.Select(h => (h.Key + " " + h.SecondKey).Trim() + " " + h.Label));
        }

        [Fact]
        public void EmptyLibraryHintsUseTheChosenButtonStyle()
        {
            var filter = HintSets.For(HintPlace.LibraryEmpty, ButtonStyle.PlayStation)[0];
            Assert.Equal("L1", filter.Key);
            Assert.Equal("R1", filter.SecondKey);
        }

        [Fact]
        public void NoHintsAppearOutsideNagiPlaces() => Assert.Empty(HintSets.For(HintPlace.None, ButtonStyle.Xbox));
    }
}
