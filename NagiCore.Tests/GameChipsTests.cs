using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class GameChipsTests
    {
        [Fact]
        public void ACoopGameWithACountReadsLikeTheSpec()
        {
            Assert.Equal("1–4 · Online co-op", PlayersText.For(new[] { "Online Co-Op", "Local Multiplayer (up to 4 players)" }));
        }

        [Theory]
        [InlineData("Single-player", "Single Player")]
        [InlineData("Co-op", "Co-Operative", "Multiplayer", "Single Player")]
        [InlineData("Online co-op", "Single Player", "Online Co-Op", "Shared/Split Screen Co-Op")]
        [InlineData("Local co-op", "Shared/Split Screen Co-Op", "Online PvP")]
        [InlineData("Split screen", "Shared/Split Screen", "Multiplayer", "Single Player")]
        [InlineData("Online", "Online PvP", "PvP", "Cross-Platform Multiplayer")]
        [InlineData("MMO", "Massively Multiplayer Online (MMO)", "Multiplayer")]
        [InlineData("Multiplayer", "Battle Royale", "Multiplayer")]
        [InlineData("2–8 · Multiplayer", "Multiplayer", "2-8 players")]
        public void TheMostSocialWayToPlayWins(string expected, params string[] features)
        {
            Assert.Equal(expected, PlayersText.For(features));
        }

        [Fact]
        public void NoPlayFeaturesMeansNoChip()
        {
            Assert.Null(PlayersText.For(new[] { "Achievements", "Cloud Saves", "Full Controller Support" }));
            Assert.Null(PlayersText.For(null));
        }

        [Fact]
        public void ASinglePlayerGameShowsNoCount()
        {
            Assert.Equal("Single-player", PlayersText.For(new[] { "Single Player", "1 player" }));
        }

        [Theory]
        [InlineData("NagiPlatformSteam", "Steam", "pc_windows")]
        [InlineData("NagiPlatformSteam", "Steam Family Sharing", "pc_windows")]
        [InlineData("NagiPlatformUbisoft", "Ubisoft Connect", "pc_windows")]
        [InlineData("NagiPlatformEa", "EA app", "pc_windows")]
        [InlineData("NagiPlatformEpicGames", "Epic", null)]
        [InlineData("NagiIconMonitor", null, "pc_windows")]
        [InlineData("NagiIconMonitor", "Amazon Games", "pc_windows")]
        [InlineData(null, "Xbox", "pc_windows")]
        [InlineData("NagiPlatformPlaystation", null, "sony_playstation5")]
        [InlineData("NagiPlatformSega", "Steam", "sega_genesis")]
        [InlineData(null, null, "nintendo_switch")]
        [InlineData(null, null, "xbox_series")]
        [InlineData(null, null, null)]
        public void TheBadgeShowsTheConsoleOrTheStore(string expected, string source, string platform)
        {
            Assert.Equal(expected, PlatformBadge.KeyFor(platform == null ? new string[0] : new[] { platform }, source));
        }

        [Fact]
        public void AnUnknownPlatformGivesWayToAKnownOne()
        {
            Assert.Equal("NagiPlatformPlaystation", PlatformBadge.KeyFor(new[] { "nintendo_switch", "sony_playstation4" }, null));
        }
    }
}
