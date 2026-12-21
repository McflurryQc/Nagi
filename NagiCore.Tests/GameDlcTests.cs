using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Nagi.Core.Tests
{
    public class GameDlcTests
    {
        private static readonly Guid Game = Guid.NewGuid();

        private static Task<List<StoreGame>> Describe(IList<int> ids) =>
            Task.FromResult(ids.Select(id => new StoreGame { AppId = id, Name = "DLC " + id }).ToList());

        [Fact]
        public async Task AnAnswerIsKeptForTwentyFourHours()
        {
            var clock = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
            var asked = 0;
            var dlc = new GameDlc((id, country) => { asked++; return Task.FromResult<IReadOnlyList<int>>(new[] { 1, 2 }); },
                (ids, country) => Describe(ids), name => Task.FromResult<int?>(null), () => true, () => clock);

            Assert.Equal(2, (await dlc.For(Game, 10, false, "Game", "CA")).Items.Count);
            clock = clock.AddHours(23);
            Assert.True(dlc.TryGet(Game, 10, "CA", out var kept));
            Assert.Equal(2, kept.Items.Count);
            await dlc.For(Game, 10, false, "Game", "CA");
            Assert.Equal(1, asked);

            Assert.False(dlc.TryGet(Game, 10, "FR", out _));
            clock = clock.AddHours(1);
            Assert.False(dlc.TryGet(Game, 10, "CA", out _));
            await dlc.For(Game, 10, false, "Game", "CA");
            Assert.Equal(2, asked);
        }

        [Fact]
        public async Task NoRequestWithoutAnAppIdOrWhileOffline()
        {
            var asked = 0;
            var searched = 0;
            Func<int, string, Task<IReadOnlyList<int>>> ids = (id, country) => { asked++; return Task.FromResult<IReadOnlyList<int>>(new[] { 1 }); };
            Func<string, Task<int?>> search = name => { searched++; return Task.FromResult<int?>(1); };

            var console = new GameDlc(ids, (list, country) => Describe(list), search, () => true);
            Assert.Empty((await console.For(Game, null, false, "Zelda", "CA")).Items);

            var offline = new GameDlc(ids, (list, country) => Describe(list), search, () => false);
            Assert.Empty((await offline.For(Game, 10, false, "Game", "CA")).Items);
            Assert.Empty((await offline.For(Game, null, true, "Game", "CA")).Items);

            Assert.Equal(0, asked);
            Assert.Equal(0, searched);
        }

        [Fact]
        public async Task AGameFoundByNameIsKeptUnderItsAppId()
        {
            int? listed = null;
            var dlc = new GameDlc((id, country) => { listed = id; return Task.FromResult<IReadOnlyList<int>>(new[] { 5 }); },
                (ids, country) => Describe(ids), name => Task.FromResult<int?>(1172470), () => true);

            Assert.Single((await dlc.For(Game, null, true, "Apex Legends", "CA")).Items);
            Assert.Equal(1172470, listed);
            Assert.True(dlc.TryGet(Game, null, "CA", out _));
        }

        [Fact]
        public async Task AFailedAnswerIsAskedAgainAndAnEmptyOneIsKept()
        {
            var asked = 0;
            var failing = new GameDlc((id, country) => { asked++; return Task.FromResult<IReadOnlyList<int>>(null); },
                (ids, country) => Describe(ids), name => Task.FromResult<int?>(null), () => true);
            Assert.Empty((await failing.For(Game, 10, false, "Game", "CA")).Items);
            await failing.For(Game, 10, false, "Game", "CA");
            Assert.Equal(2, asked);

            var none = new GameDlc((id, country) => { asked++; return Task.FromResult<IReadOnlyList<int>>(new int[0]); },
                (ids, country) => Describe(ids), name => Task.FromResult<int?>(null), () => true);
            await none.For(Game, 10, false, "Game", "CA");
            await none.For(Game, 10, false, "Game", "CA");
            Assert.Equal(3, asked);
        }

        [Fact]
        public async Task ANewSessionKeepsDlcUntilThatGamesCatalogNeedsRefreshing()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nagi-dlc-" + Guid.NewGuid().ToString("N"));
            try
            {
                var path = Path.Combine(folder, "catalog.json");
                var now = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
                var count = 0;
                var online = true;
                var canDescribe = true;
                var nextId = 91;
                Func<int, string, Task<IReadOnlyList<int>>> list = (id, country) =>
                {
                    count++;
                    var result = id == 9 ? new[] { nextId } : Array.Empty<int>();
                    return Task.FromResult<IReadOnlyList<int>>(canDescribe ? result : null);
                };

                GameDlc NewSession() => new GameDlc(list, (ids, country) => Task.FromResult(ids.Select(id => new StoreGame
                {
                    AppId = id, Name = "Expansion", Price = "C$ 7.49", SaleEnds = now.AddDays(2)
                }).ToList()), name => throw new InvalidOperationException("The saved name match should be used"), () => online,
                    () => now, path, name => 9);

                var first = NewSession();
                Assert.Single((await first.For(Game, null, true, "PC game", "CA")).Items);
                Assert.Empty((await first.For(Game, 88, false, "No DLC", "CA")).Items);
                Assert.Equal(2, count);

                now = now.AddHours(23);
                var restarted = NewSession();
                Assert.True(restarted.TryGet(Game, 9, "CA", out var kept));
                Assert.Equal("C$ 7.49", Assert.Single(kept.Items).Price);
                Assert.Equal(91, Assert.Single((await restarted.For(Game, null, true, "PC game", "CA")).Items).AppId);
                Assert.Empty((await restarted.For(Game, 88, false, "No DLC", "CA")).Items);
                Assert.Equal(2, count);
                Assert.False(restarted.TryGet(Game, 9, "FR", out _));

                now = now.AddHours(1);
                online = false;
                Assert.Equal(91, Assert.Single((await restarted.For(Game, 9, false, "PC game", "CA")).Items).AppId);
                Assert.Equal(2, count);

                online = true;
                canDescribe = false;
                Assert.Equal(91, Assert.Single((await restarted.For(Game, 9, false, "PC game", "CA")).Items).AppId);
                canDescribe = true;
                nextId = 92;
                Assert.Equal(92, Assert.Single((await restarted.For(Game, 9, false, "PC game", "CA")).Items).AppId);
                Assert.Equal(4, count);
                Assert.True(NewSession().TryGet(Game, 9, "CA", out var refreshed));
                Assert.Equal(92, Assert.Single(refreshed.Items).AppId);
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task TwoOpensOfAnUncachedGameShareItsRefresh()
        {
            var pending = new TaskCompletionSource<IReadOnlyList<int>>();
            var calls = 0;
            var dlc = new GameDlc((id, country) => { calls++; return pending.Task; },
                (ids, country) => Describe(ids), name => Task.FromResult<int?>(null), () => true);
            var first = dlc.For(Game, 10, false, "Game", "CA");
            var second = dlc.For(Game, 10, false, "Game", "CA");
            pending.SetResult(new[] { 91 });

            Assert.Same(await first, await second);
            Assert.Equal(1, calls);
        }

        [Fact]
        public void SteamDlcIsOnByDefault()
        {
            Assert.True(new NagiSettings().SteamDlc);
        }

        [Fact]
        public async Task TheFirstThirtyAreDescribedInSteamsOrderWithTheTotalKept()
        {
            IList<int> described = null;
            var listed = Enumerable.Range(1, 109).Reverse().ToList();
            var dlc = new GameDlc((id, country) => Task.FromResult<IReadOnlyList<int>>(listed),
                (ids, country) => { described = ids; return Describe(ids); }, name => Task.FromResult<int?>(null), () => true);

            var read = await dlc.For(Game, 227300, false, "Euro Truck Simulator 2", "CA");

            Assert.Equal(listed.Take(30), described);
            Assert.Equal(listed.Take(30), read.Items.Select(i => i.AppId));
            Assert.Equal(109, read.Total);
        }
    }
}
