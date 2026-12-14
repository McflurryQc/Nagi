using System;
using Xunit;

namespace Nagi.Core.Tests
{
    public class RequiredAddonsTests
    {
        [Theory]
        [InlineData(false, false, false, "Missing")]
        [InlineData(false, true, false, "Missing")]
        [InlineData(true, true, false, "Disabled")]
        [InlineData(true, false, false, "NotLoaded")]
        [InlineData(true, false, true, "Ready")]
        [InlineData(false, false, true, "Ready")]
        public void StartupChecksTheLoadedPluginAndItsInstallState(bool installed, bool disabled, bool loaded, string expected)
        {
            Assert.Equal(expected, RequiredAddons.Status(installed, disabled, loaded).ToString());
        }

        [Fact]
        public void ChecklistIncludesLoadedMissingAndDisabledAddonsTogether()
        {
            var checks = RequiredAddons.Check(
                new[] { "ExtraMetadataLoader_705fdbca-e1fc-4004-b839-1d040b8b4429", "playnite-gameactivity-plugin" },
                new[] { "PLAYNITE-GAMEACTIVITY-PLUGIN" },
                new[] { Guid.Parse("705fdbca-e1fc-4004-b839-1d040b8b4429") });

            Assert.Collection(checks,
                metadata =>
                {
                    Assert.Equal("Extra Metadata Loader", metadata.Name);
                    Assert.True(metadata.IsReady);
                    Assert.Null(metadata.InstallUri);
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
                    Assert.Null(activity.InstallUri);
                });
        }

        [Fact]
        public void AllThreeRequirementsCanPassAndMissingGameActivityHasAnInstallLink()
        {
            var metadataId = Guid.Parse("705fdbca-e1fc-4004-b839-1d040b8b4429");
            var loaded = RequiredAddons.Check(Array.Empty<string>(), Array.Empty<string>(),
                new[] { metadataId, HltbReader.AddonId, PlaySessions.AddonId });
            Assert.All(loaded, row => Assert.True(row.IsReady));

            var missing = RequiredAddons.Check(Array.Empty<string>(), Array.Empty<string>(),
                new[] { metadataId, HltbReader.AddonId });
            Assert.Equal("playnite://playnite/installaddon/playnite-gameactivity-plugin", Assert.Single(missing, row => !row.IsReady).InstallUri);
        }
    }
}
