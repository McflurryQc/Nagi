using System;
using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public class CompanionAddonsTests
    {
        private static readonly Guid MetadataId = Guid.Parse("705fdbca-e1fc-4004-b839-1d040b8b4429");

        [Theory]
        [InlineData(false, false, false, false)]
        [InlineData(true, false, false, false)]
        [InlineData(true, true, true, false)]
        [InlineData(true, false, true, true)]
        public void YouTubeTrailersRequireExtraMetadataToBeReady(bool installed, bool disabled, bool loaded, bool expected)
        {
            var checks = CompanionAddons.Check(
                installed ? new[] { "ExtraMetadataLoader_705fdbca-e1fc-4004-b839-1d040b8b4429" } : Array.Empty<string>(),
                disabled ? new[] { "EXTRAMETADATALOADER_705FDBCA-E1FC-4004-B839-1D040B8B4429" } : Array.Empty<string>(),
                loaded ? new[] { MetadataId } : Array.Empty<Guid>());

            Assert.Equal(expected, CompanionAddons.IsReady(checks, CompanionAddons.ExtraMetadataLoader));
        }

        [Theory]
        [InlineData(false, false, false, "Missing")]
        [InlineData(false, true, false, "Missing")]
        [InlineData(true, true, false, "Disabled")]
        [InlineData(true, false, false, "NotLoaded")]
        [InlineData(true, false, true, "Ready")]
        [InlineData(false, false, true, "Ready")]
        public void StatusFollowsTheLoadedPluginAndItsInstallState(bool installed, bool disabled, bool loaded, string expected)
        {
            Assert.Equal(expected, CompanionAddons.Status(installed, disabled, loaded).ToString());
        }

        [Fact]
        public void ChecklistListsAllFourInOrderWithMissingDisabledAndReadyTogether()
        {
            var checks = CompanionAddons.Check(
                new[] { "ExtraMetadataLoader_705fdbca-e1fc-4004-b839-1d040b8b4429", "playnite-gameactivity-plugin" },
                new[] { "PLAYNITE-GAMEACTIVITY-PLUGIN" },
                new[] { MetadataId });

            Assert.Collection(checks,
                metadata =>
                {
                    Assert.Equal("Extra Metadata Loader", metadata.Name);
                    Assert.True(metadata.IsReady);
                    Assert.False(metadata.CanInstall);
                },
                howLong =>
                {
                    Assert.Equal("HowLongToBeat", howLong.Name);
                    Assert.False(howLong.IsReady);
                    Assert.Equal("playnite://playnite/installaddon/playnite-howlongtobeat-plugin", howLong.InstallUri);
                },
                activity =>
                {
                    Assert.Equal("GameActivity", activity.Name);
                    Assert.False(activity.IsReady);
                    Assert.False(activity.CanInstall);
                },
                achievements =>
                {
                    Assert.Equal("Playnite Achievements", achievements.Name);
                    Assert.False(achievements.IsReady);
                    Assert.Equal("playnite://playnite/installaddon/PlayniteAchievements", achievements.InstallUri);
                });
            Assert.Equal(1, CompanionAddons.ReadyCount(checks));
        }

        [Fact]
        public void AllFourCanBeReady()
        {
            var checks = CompanionAddons.Check(Array.Empty<string>(), Array.Empty<string>(),
                new[] { MetadataId, HltbReader.AddonId, PlaySessions.AddonId, CompanionAddons.PlayniteAchievementsId });

            Assert.All(checks, row => Assert.True(row.IsReady));
            Assert.Equal(4, CompanionAddons.ReadyCount(checks));
            Assert.True(CompanionAddons.IsReady(checks, CompanionAddons.HowLongToBeat));
        }

        [Theory]
        [InlineData(HintPlace.CompanionAddons, "NagiCoreTextContinue", "A Continue")]
        [InlineData(HintPlace.CompanionAddons, "NagiCoreTextInstall", "A Install|B Continue")]
        [InlineData(HintPlace.CompanionAddonsFromSettings, "NagiCoreTextClose", "A Close")]
        [InlineData(HintPlace.CompanionAddonsFromSettings, "NagiCoreTextInstall", "A Install|B Close")]
        public void HintsNameBOnlyWhenAnInstallButtonIsFocused(HintPlace place, string action, string expected)
        {
            var hints = HintSets.For(place, ButtonStyle.Xbox, false, action).Select(h => h.Key + " " + h.Label);
            Assert.Equal(expected, string.Join("|", hints));
        }

        [Fact]
        public void HowLongToBeatReadinessIsReadByName()
        {
            var checks = CompanionAddons.Check(new[] { "playnite-howlongtobeat-plugin" }, new[] { "playnite-howlongtobeat-plugin" },
                new[] { MetadataId });

            Assert.False(CompanionAddons.IsReady(checks, CompanionAddons.HowLongToBeat));
            Assert.Equal(3, checks.Count(row => !row.IsReady));
        }
    }
}
