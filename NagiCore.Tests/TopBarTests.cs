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
            Assert.Equal(new[] { NagiScreen.Home, NagiScreen.Library, NagiScreen.Friends, NagiScreen.Trophies, NagiScreen.Store, NagiScreen.Activity },
                TopBar.VisibleOrder(new NagiSettings()));
        }

        [Fact]
        public void SectionStepsSkipHiddenSectionsInBothDirections()
        {
            var order = TopBar.VisibleOrder(new NagiSettings { ShowFriendsSection = false, ShowStoreSection = false });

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
            var order = TopBar.VisibleOrder(new NagiSettings(), missing);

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
                TopBar.VisibleOrder(new NagiSettings { ShowActivitySection = false }, CompanionAddons.SectionsWithoutAddon(checks)));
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
