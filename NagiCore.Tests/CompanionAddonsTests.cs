using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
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
        public void ChecklistListsCompanionsInOrderWithMissingDisabledAndReadyTogether()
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
                },
                discord =>
                {
                    Assert.Equal("DiscordBridge", discord.Name);
                    Assert.False(discord.IsReady);
                    Assert.Equal("playnite://playnite/installaddon/DiscordBridge", discord.InstallUri);
                });
            Assert.Equal(1, CompanionAddons.ReadyCount(checks));
        }

        [Fact]
        public void AllFiveCanBeReady()
        {
            var checks = CompanionAddons.Check(Array.Empty<string>(), Array.Empty<string>(),
                new[] { MetadataId, HltbReader.AddonId, PlaySessions.AddonId, CompanionAddons.PlayniteAchievementsId,
                    Guid.Parse("7f3c2a1e-5b7d-4c0e-9a2f-1d2e3f4a5b6c") });

            Assert.All(checks, row => Assert.True(row.IsReady));
            Assert.Equal(5, CompanionAddons.ReadyCount(checks));
            Assert.True(new CompanionAddonsCard(new LiveState(), checks).AllReady);
            Assert.True(CompanionAddons.IsReady(checks, CompanionAddons.HowLongToBeat));
        }

        [Theory]
        [InlineData(false, "NagiCoreTextContinue")]
        [InlineData(true, "NagiCoreTextClose")]
        public void SetupAndAboutOfferDiscordWhenTheOtherCompanionsAreReady(bool fromSettings, string doneKey)
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var checks = CompanionAddons.Check(Array.Empty<string>(), Array.Empty<string>(),
                    new[] { MetadataId, HltbReader.AddonId, PlaySessions.AddonId, CompanionAddons.PlayniteAchievementsId });
                var host = new Window { Name = CompanionAddonsCard.HostName };
                var card = new CompanionAddonsCard(new LiveState(), checks);
                card.Attach(host);
                Assert.False(card.AllReady);
                Assert.True(card.Open(fromSettings));
                var model = Assert.IsType<CompanionAddonsModel>(host.Content);
                Assert.True(model.DoneFocused);
                Assert.Equal(Words.Say(doneKey), model.DoneLabel);
                var discord = Assert.Single(model.Addons, row => row.CanInstall);
                Assert.Equal("DiscordBridge", discord.Name);
                Assert.NotNull(discord.Install);
                card.Handle(new NagiInput(PadButton.Up, NagiAction.MoveUp, InputKind.Press, InputSource.Controller));
                Assert.True(discord.IsFocused);
                card.Handle(new NagiInput(PadButton.Down, NagiAction.MoveDown, InputKind.Press, InputSource.Controller));
                Assert.True(model.DoneFocused);
                card.Handle(fromSettings
                    ? new NagiInput(PadButton.B, NagiAction.Back, InputKind.Press, InputSource.Controller)
                    : new NagiInput(PadButton.A, NagiAction.Confirm, InputKind.Press, InputSource.Controller));
                Assert.False(card.IsOpen);
                host.Close();
                return Task.CompletedTask;
            });
        }

        [Theory]
        [InlineData(HintPlace.CompanionAddons, "NagiCoreTextContinue", "A Continue|B Close")]
        [InlineData(HintPlace.CompanionAddons, "NagiCoreTextInstall", "A Install|B Close")]
        [InlineData(HintPlace.CompanionAddonsFromSettings, "NagiCoreTextClose", "A Select|B Close")]
        [InlineData(HintPlace.CompanionAddonsFromSettings, "NagiCoreTextInstall", "A Install|B Close")]
        public void HintsAlwaysShowTheCloseShortcut(HintPlace place, string action, string expected)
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
            Assert.Equal(4, checks.Count(row => !row.IsReady));
        }
    }
}
