using System;
using System.Globalization;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class TopBarTests
    {
        [Fact]
        public void AllSectionsAreVisibleInTheirDefaultOrder()
        {
            Assert.Equal(new[] { NagiScreen.Hub, NagiScreen.Home, NagiScreen.Library, NagiScreen.Friends, NagiScreen.Trophies, NagiScreen.Store, NagiScreen.Activity },
                TopBar.VisibleOrder(new NagiSettings()));
        }

        [Theory]
        [InlineData(SectionLabels.Text, 900, 1000, false, SectionLabels.Text)]
        [InlineData(SectionLabels.Text, 1100, 1000, false, SectionLabels.Compact)]
        [InlineData(SectionLabels.TextAndIcon, 1001, 1000, false, SectionLabels.Compact)]
        [InlineData(SectionLabels.TextAndIcon, 1000, 1000, false, SectionLabels.TextAndIcon)]
        // Back from Compact only with the slack to spare.
        [InlineData(SectionLabels.TextAndIcon, 990, 1000, true, SectionLabels.Compact)]
        [InlineData(SectionLabels.TextAndIcon, 976, 1000, true, SectionLabels.TextAndIcon)]
        [InlineData(SectionLabels.Icon, 5000, 1000, false, SectionLabels.Icon)]
        [InlineData(SectionLabels.Compact, 100, 1000, false, SectionLabels.Compact)]
        // Nothing measured yet keeps what is shown.
        [InlineData(SectionLabels.Text, double.NaN, 1000, true, SectionLabels.Compact)]
        [InlineData(SectionLabels.Text, 1100, 0, false, SectionLabels.Text)]
        public void LabelsThatDoNotFitShowCompact(SectionLabels chosen, double fullWidth, double available, bool compactNow, SectionLabels shown) =>
            Assert.Equal(shown, TopBarFit.Shown(chosen, fullWidth, available, compactNow));

        [Fact]
        public void SectionStepsSkipHiddenSectionsInBothDirections()
        {
            var order = TopBar.VisibleOrder(new NagiSettings { ShowHubSection = false, ShowFriendsSection = false, ShowStoreSection = false });

            Assert.Equal(new[] { NagiScreen.Home, NagiScreen.Library, NagiScreen.Trophies, NagiScreen.Activity }, order);
            Assert.Equal(NagiScreen.Trophies, TopBar.StepIn(order, NagiScreen.Library, 1));
            Assert.Equal(NagiScreen.Activity, TopBar.StepIn(order, NagiScreen.Trophies, 1));
            Assert.Equal(NagiScreen.Trophies, TopBar.StepIn(order, NagiScreen.Activity, -1));
            Assert.Equal(NagiScreen.Library, TopBar.StepIn(order, NagiScreen.Trophies, -1));
        }

        [Fact]
        public void SectionsWithoutTheirAddonStayHiddenEvenWhenSwitchedOn()
        {
            var checks = CompanionAddons.Check(new string[0], new string[0], new[] { HltbReader.AddonId });
            var missing = CompanionAddons.SectionsWithoutAddon(checks);
            var order = TopBar.VisibleOrder(new NagiSettings { ShowHubSection = false }, missing);

            Assert.Equal(new[] { NagiScreen.Home, NagiScreen.Library, NagiScreen.Friends, NagiScreen.Store }, order);
            Assert.Equal(NagiScreen.Store, TopBar.StepIn(order, NagiScreen.Friends, 1));
            Assert.Equal(NagiScreen.Store, TopBar.StepIn(order, NagiScreen.Store, 1));
        }

        [Fact]
        public void SectionsWithTheirAddonFollowTheirSwitches()
        {
            var checks = CompanionAddons.Check(new string[0], new string[0], new[] { PlaySessions.AddonId, CompanionAddons.PlayniteAchievementsId });

            Assert.Empty(CompanionAddons.SectionsWithoutAddon(checks));
            Assert.Equal(new[] { NagiScreen.Home, NagiScreen.Library, NagiScreen.Friends, NagiScreen.Trophies, NagiScreen.Store },
                TopBar.VisibleOrder(new NagiSettings { ShowHubSection = false, ShowActivitySection = false }, CompanionAddons.SectionsWithoutAddon(checks)));
        }

        [Theory]
        [InlineData(NagiScreen.Home, 1, NagiScreen.Library)]
        [InlineData(NagiScreen.Library, -1, NagiScreen.Home)]
        [InlineData(NagiScreen.Home, -1, NagiScreen.Home)]
        [InlineData(NagiScreen.Library, 1, NagiScreen.Library)]
        public void SectionsStepInOrderWithoutWrapping(NagiScreen from, int by, NagiScreen expected)
        {
            var order = TopBar.VisibleOrder(new NagiSettings
            {
                ShowHubSection = false,
                ShowFriendsSection = false,
                ShowAchievementsSection = false,
                ShowStoreSection = false,
                ShowActivitySection = false
            });

            Assert.Equal(new[] { NagiScreen.Home, NagiScreen.Library }, order);
            Assert.Equal(expected, TopBar.StepIn(order, from, by));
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
