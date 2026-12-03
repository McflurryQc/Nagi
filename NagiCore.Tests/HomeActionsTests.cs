using System.Linq;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class HomeActionsTests
    {
        [Theory]
        [InlineData(false, true, "Play")]
        [InlineData(false, false, "Install")]
        [InlineData(true, true, "Resume")]
        [InlineData(true, false, "Resume")]
        public void TheMainActionFollowsTheGamesState(bool running, bool installed, string expected)
        {
            Assert.Equal(expected, HomeActions.MainLabel(running, installed));
        }

        [Fact]
        public void TheMainActionComesFirstThenDetailsThenGameSettings()
        {
            Assert.Equal(new[] { HomeAction.Main, HomeAction.Details, HomeAction.GameMenu }, HomeActions.Order);
        }

        [Fact]
        public void TheActionsOfferSelectAndBack()
        {
            Assert.Equal(new[] { "A Select", "B Back" }, HintSets.For(HintPlace.HomeActions, ButtonStyle.Xbox).Select(h => h.Key + " " + h.Label));
        }
    }
}
