using System;
using System.IO;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class PlayerCountDataTests
    {
        [Fact]
        public void SteamsAnswerGivesTheCountOrNothing()
        {
            Assert.Equal(48702, PlayerCountClient.ParseCount("{\"response\":{\"player_count\":48702,\"result\":1}}"));
            Assert.Null(PlayerCountClient.ParseCount("{\"response\":{\"result\":42}}"));
            Assert.Null(PlayerCountClient.ParseCount("{\"response\":{\"player_count\":0,\"result\":1}}"));
        }

        [Fact]
        public void TheStoreSearchListsApps()
        {
            var results = PlayerCountClient.ParseSearch("{\"total\":1,\"items\":[{\"type\":\"app\",\"name\":\"Hollow Knight\",\"id\":367520}]}");

            Assert.Equal(367520, StoreMatch.Pick("Hollow Knight", results));
        }

        [Fact]
        public void ACountIsKeptForFiveMinutes()
        {
            var now = new DateTime(2026, 12, 4, 2, 0, 0);
            var cache = new PlayerCountCache(() => now);
            cache.Put(1, 300);
            cache.Put(2, null);

            now = now.AddMinutes(4);
            Assert.True(cache.TryGet(1, out var count));
            Assert.Equal(300, count);
            Assert.True(cache.TryGet(2, out var none));
            Assert.Null(none);

            now = now.AddMinutes(1);
            Assert.False(cache.TryGet(1, out _));
        }

        [Fact]
        public void SearchesAreRememberedAcrossSessions()
        {
            var path = Path.Combine(Path.GetTempPath(), "nagi-search-" + Guid.NewGuid() + ".json");
            try
            {
                var memory = new SteamSearchMemory(path);
                memory.Remember("Hollow Knight", 367520);
                memory.Remember("Not On Steam", null);

                var again = new SteamSearchMemory(path);
                Assert.True(again.TryGet("hollow knight", out var id));
                Assert.Equal(367520, id);
                Assert.True(again.TryGet("Not On Steam", out var miss));
                Assert.Null(miss);
                Assert.False(again.TryGet("Celeste", out _));
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
