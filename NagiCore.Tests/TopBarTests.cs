using System;
using System.Globalization;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class TopBarTests
    {
        private static readonly NagiScreen[] Order = { NagiScreen.Home, NagiScreen.Library };

        [Theory]
        [InlineData(NagiScreen.Home, 1, NagiScreen.Library)]
        [InlineData(NagiScreen.Library, -1, NagiScreen.Home)]
        [InlineData(NagiScreen.Home, -1, NagiScreen.Home)]
        [InlineData(NagiScreen.Library, 1, NagiScreen.Library)]
        public void SectionsStepInOrderWithoutWrapping(NagiScreen from, int by, NagiScreen expected)
        {
            Assert.Equal(expected, TopBar.StepIn(Order, from, by));
        }

        [Theory]
        [InlineData("keven", "K")]
        [InlineData("  émilie", "É")]
        [InlineData("", "?")]
        [InlineData(null, "?")]
        public void TheAvatarShowsTheFirstLetterOfTheUserName(string userName, string initial)
        {
            Assert.Equal(initial, TopBar.InitialOf(userName));
        }

        [Fact]
        public void TheClockFollowsTheCulturesTimeFormat()
        {
            var afternoon = new DateTime(2026, 12, 2, 13, 5, 0);

            Assert.Equal("13:05", TopBar.ClockText(afternoon, new CultureInfo("fr-FR", false)));
            Assert.Equal("1:05 PM", TopBar.ClockText(afternoon, new CultureInfo("en-US", false)));
        }
    }
}
