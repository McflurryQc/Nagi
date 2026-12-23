using System;
using System.Reflection;
using System.Windows.Threading;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class PlayerCountTests
    {
        [Theory]
        [InlineData(640, "640")]
        [InlineData(999, "999")]
        [InlineData(9800, "9.8K")]
        [InlineData(10000, "10K")]
        [InlineData(48702, "48.7K")]
        [InlineData(99999, "99.9K")]
        [InlineData(118402, "118K")]
        [InlineData(1234567, "1.2M")]
        public void CountsReadCompact(long count, string text)
        {
            Assert.Equal(text, PlayerCountText.Compact(count));
        }

        [Fact]
        public void SizingCoversTheWidestTextOnTheWay()
        {
            Assert.Equal("88.8K", PlayerCountText.Sizing(9800, 12000));
            Assert.Equal("88.8K", PlayerCountText.Sizing(120000, 300));
            Assert.Equal("888", PlayerCountText.Sizing(300, 640));
        }

        [Fact]
        public void ASteamLibraryGameUsesItsGameId()
        {
            Assert.Equal(1172470, SteamAppIds.Known(SteamAppIds.SteamLibrary, "1172470", null));
            Assert.Null(SteamAppIds.Known(Guid.NewGuid(), "1172470", null));
        }

        [Fact]
        public void AStoreLinkGivesTheAppId()
        {
            var links = new[] { "https://example.com", "https://store.steampowered.com/app/1172470/Apex_Legends/" };

            Assert.Equal(1172470, SteamAppIds.Known(Guid.NewGuid(), "abc", links));
        }

        [Fact]
        public void OnlyPcGamesAreSearchedByName()
        {
            Assert.True(SteamAppIds.MaySearch(new[] { "pc_windows" }, new[] { "PC (Windows)" }));
            Assert.True(SteamAppIds.MaySearch(null, null));
            Assert.False(SteamAppIds.MaySearch(new[] { "nintendo_switch" }, new[] { "Nintendo Switch" }));
        }

        [Fact]
        public void TheExactTitleOrAPlainEditionMatches()
        {
            Assert.Equal(1, StoreMatch.Pick("Hollow Knight", new[] { new StoreResult(1, "Hollow Knight", "app") }));
            Assert.Equal(2, StoreMatch.Pick("The Witcher 3: Wild Hunt", new[] { new StoreResult(2, "The Witcher® 3: Wild Hunt - Game of the Year Edition", "app") }));
            Assert.Equal(3, StoreMatch.Pick("Cyberpunk 2077 Ultimate Edition", new[] { new StoreResult(3, "Cyberpunk 2077", "app") }));
        }

        [Fact]
        public void TheShownGameAndTwoSteamGamesOnEachSideAreFetched()
        {
            int?[] ids = { 10, null, 20, 30, null, 40, 50, 60, null, 70 };

            Assert.Equal(new[] { 40, 30, 20, 50, 60 }, PlayerCountTargets.Pick(ids, 5, id => id));
            Assert.Equal(new[] { 20, 10, 30, 40 }, PlayerCountTargets.Pick(ids, 2, id => id));
            Assert.Equal(new[] { 60, 50, 40, 70 }, PlayerCountTargets.Pick(ids, 7, id => id));
            Assert.Empty(PlayerCountTargets.Pick(ids, 12, id => id));
        }

        [Fact]
        public void TheCountSlowsTowardItsEnd()
        {
            Assert.Equal(0, PlayerCountTargets.Eased(0));
            Assert.Equal(1, PlayerCountTargets.Eased(1.4));
            Assert.True(PlayerCountTargets.Eased(0.5) > 0.8);
        }

        [Fact]
        public void PlayersOnlineIsOnByDefault()
        {
            Assert.True(new NagiSettings().PlayersOnline);
        }

        [Fact]
        public void LibraryMovementOnlyReschedulesItsOwnPendingCount()
        {
            var counts = new PlayerCounts(null, null, Dispatcher.CurrentDispatcher, () => new NagiSettings());
            var game = new Playnite.SDK.Models.Game { PluginId = SteamAppIds.SteamLibrary, GameId = "10" };
            counts.Show(PlayerCounts.Library, new HomeGame(game, _ => null));

            var timer = (DispatcherTimer)typeof(PlayerCounts).GetField("rest", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(counts);
            timer.Stop();
            counts.Defer(PlayerCounts.Home);
            Assert.False(timer.IsEnabled);
            counts.Defer(PlayerCounts.Library);
            Assert.True(timer.IsEnabled);

            timer.Stop();
            counts.Leave(PlayerCounts.Library);
            counts.Defer(PlayerCounts.Library);
            Assert.False(timer.IsEnabled);
        }

        [Theory]
        [InlineData("defer")]
        [InlineData("leave")]
        [InlineData("replace")]
        [InlineData("disable")]
        public void ADelayedNetworkCheckCannotStartAnObsoleteCount(string action)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                var settings = new NagiSettings();
                var counts = new PlayerCounts(null, null, dispatcher, () => settings);
                var game = new Playnite.SDK.Models.Game { PluginId = SteamAppIds.SteamLibrary, GameId = "10" };
                counts.Show(PlayerCounts.Library, new HomeGame(game, _ => null));
                using (var release = new System.Threading.ManualResetEventSlim())
                {
                    var probe = counts.Rested(() =>
                    {
                        Assert.False(dispatcher.CheckAccess());
                        return release.Wait(TimeSpan.FromSeconds(3));
                    });
                    if (action == "defer") counts.Defer(PlayerCounts.Library);
                    if (action == "leave") counts.Leave(PlayerCounts.Library);
                    if (action == "replace") counts.Show(PlayerCounts.Home, new HomeGame(game, _ => null));
                    if (action == "disable") counts.Apply(new NagiSettings { PlayersOnline = false });
                    release.Set();
                    await probe;
                }

                var timer = (DispatcherTimer)typeof(PlayerCounts).GetField("rest", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(counts);
                Assert.Equal(action == "defer" || action == "replace", timer.IsEnabled);
                timer.Stop();
            });
        }

        [Fact]
        public void AStorePageUsesItsCachedCountAndFollowsPlayersOnline()
        {
            var settings = new NagiSettings { Motion = MotionStyle.Reduced };
            var cache = new PlayerCountCache();
            cache.Put(10, 48702);
            cache.Put(20, null);
            var counts = new PlayerCounts(null, null, Dispatcher.CurrentDispatcher, () => settings, cache);
            var game = new StorePageModel(new StoreTile(new StoreGame { AppId = 10 }, false));
            var noCount = new StorePageModel(new StoreTile(new StoreGame { AppId = 20 }, false));

            counts.ShowStore(game);
            Assert.True(game.PlayingNow.HasCount);
            Assert.Equal("48.7K", game.PlayingNow.Text);

            settings.PlayersOnline = false;
            counts.Apply(settings);
            Assert.Null(game.PlayingNow);

            settings.PlayersOnline = true;
            counts.Apply(settings);
            Assert.Equal("48.7K", game.PlayingNow.Text);

            counts.ShowStore(noCount);
            Assert.Null(noCount.PlayingNow);
            counts.ShowStore(null);
            settings.PlayersOnline = false;
            counts.Apply(settings);
            Assert.Equal("48.7K", game.PlayingNow.Text);
        }

        [Fact]
        public void SequelsDemosAndSoundtracksDoNotMatch()
        {
            Assert.Null(StoreMatch.Pick("Hades", new[] { new StoreResult(1, "Hades II", "app") }));
            Assert.Null(StoreMatch.Pick("Celeste", new[] { new StoreResult(2, "Celeste Demo", "app") }));
            Assert.Null(StoreMatch.Pick("Celeste", new[] { new StoreResult(3, "Celeste Original Soundtrack", "app") }));
            Assert.Null(StoreMatch.Pick("Celeste", new[] { new StoreResult(4, "Celeste", "dlc") }));
        }
    }
}
