using Nagi.Core;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class GameChipsTests
    {
        [Theory]
        [InlineData("NagiPlatformSteam", "Steam", "Steam", "pc_windows", "PC (Windows)")]
        [InlineData("NagiPlatformSteam", "Steam Family Sharing", "Steam Family Sharing", "pc_windows", "PC (Windows)")]
        [InlineData("NagiPlatformUbisoft", "Ubisoft Connect", "Ubisoft Connect", "pc_windows", null)]
        [InlineData("NagiPlatformEa", "EA app", "EA app", "pc_windows", null)]
        [InlineData("NagiPlatformEpicGames", "Epic", "Epic", null, null)]
        [InlineData("NagiIconMonitor", "PC (Windows)", null, "pc_windows", "PC (Windows)")]
        [InlineData("NagiIconMonitor", "PC", "Amazon Games", "pc_windows", null)]
        [InlineData(null, null, "Xbox", "pc_windows", "PC (Windows)")]
        [InlineData("NagiPlatformPlaystation", "PlayStation 5", null, "sony_playstation5", "PlayStation 5")]
        [InlineData("NagiPlatformSega", "Sega", "Steam", "sega_genesis", null)]
        [InlineData("NagiPlatformSwitch", "Nintendo Switch", "Steam", "nintendo_switch", null)]
        [InlineData("NagiPlatformSwitch", "Nintendo Switch 2", null, "nintendo_switch2", null)]
        [InlineData("NagiPlatformSwitch", "Nintendo Switch 2", null, "nintendo_switch_2", null)]
        [InlineData("NagiPlatformSwitch", "Nintendo Switch", null, null, "Nintendo Switch")]
        [InlineData("NagiPlatformSwitch", "Nintendo Switch 2", null, "custom", "Switch 2")]
        [InlineData(null, null, "Steam", "nintendo_64", "Nintendo 64")]
        [InlineData(null, null, null, "xbox_series", null)]
        [InlineData(null, null, null, null, null)]
        public void TheBadgeShowsTheConsoleOrTheStore(
            string expectedKey, string expectedName, string source, string id, string platformName)
        {
            var platforms = id == null && platformName == null
                ? null
                : new[] { new Platform { SpecificationId = id, Name = platformName } };
            Assert.Equal(expectedKey, PlatformBadge.KeyFor(platforms, source, out var name));
            Assert.Equal(expectedName, name);
        }

        [Fact]
        public void AnUnknownPlatformGivesWayToAKnownOne()
        {
            var platforms = new[]
            {
                new Platform { SpecificationId = "nintendo_64", Name = "Nintendo 64" },
                new Platform { SpecificationId = "sony_playstation4", Name = "PlayStation 4" }
            };
            Assert.Equal("NagiPlatformPlaystation", PlatformBadge.KeyFor(platforms, null, out var name));
            Assert.Equal("PlayStation 4", name);
        }
    }
}
