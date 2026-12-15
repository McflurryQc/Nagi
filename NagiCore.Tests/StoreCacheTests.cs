using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class StoreCacheTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "nagi-store-tests-" + Guid.NewGuid().ToString("N"));

        public StoreCacheTests()
        {
            Directory.CreateDirectory(folder);
        }

        public void Dispose()
        {
            Directory.Delete(folder, true);
        }

        [Fact]
        public void KeptListsComeBackForTheSameCountryOnly()
        {
            var saved = new DateTime(2026, 12, 3, 20, 0, 0);
            new StoreLists(folder).Keep("CA", "sale", Enumerable.Range(1, 30).Select(id => new StoreGame { AppId = id, Name = "Game " + id, Price = "C$ 1", Discount = 20 }), saved);

            var read = new StoreLists(folder).Read("CA");

            Assert.Equal(saved, read.SavedAt);
            Assert.Equal(25, read.Rows["sale"].Count);
            Assert.Equal("Game 1", read.Rows["sale"][0].Name);
            Assert.Equal(20, read.Rows["sale"][0].Discount);
            Assert.Null(new StoreLists(folder).Read("JP"));
        }

        [Fact]
        public void KeepingAnotherCountryStartsTheFileOver()
        {
            var lists = new StoreLists(folder);
            lists.Keep("CA", "sale", new[] { new StoreGame { AppId = 1 } }, DateTime.Now);
            lists.Keep("JP", "top", new[] { new StoreGame { AppId = 2 } }, DateTime.Now);

            var read = new StoreLists(folder).Read("JP");
            Assert.Equal(new[] { "top" }, read.Rows.Keys);
        }

        [Fact]
        public async Task QueuedWritesKeepTheLatestCountryAndAllItsRows()
        {
            var lists = new StoreLists(folder);
            var now = DateTime.Now;
            var before = lists.KeepAsync("CA", "sale", new[] { new StoreGame { AppId = 1 } }, now);
            var first = lists.KeepAsync("JP", "top", new[] { new StoreGame { AppId = 2 } }, now);
            var second = lists.KeepAsync("JP", "new", new[] { new StoreGame { AppId = 3 } }, now);
            await Task.WhenAll(before, first, second);

            var disk = new StoreLists(folder);
            Assert.Null(disk.Read("CA"));
            Assert.Equal(new[] { 2, 3 }, disk.Read("JP").Rows.Values.SelectMany(row => row).Select(game => game.AppId).OrderBy(id => id));
        }

        [Fact]
        public async Task PicturesAreDownloadedOnceAndTheOldestGoPastTheCap()
        {
            var downloads = 0;
            var pictures = new StorePictures(folder, url => { downloads++; return Task.FromResult(new byte[400]); }, 1000);

            var first = await pictures.Get("https://cdn.example/a/one.jpg");
            File.SetLastAccessTimeUtc(first, DateTime.UtcNow.AddDays(-2));
            var second = await pictures.Get("https://cdn.example/b/two.jpg");
            File.SetLastAccessTimeUtc(second, DateTime.UtcNow.AddDays(-1));
            Assert.Equal(second, await pictures.Get("https://cdn.example/b/two.jpg"));
            Assert.Equal(2, downloads);

            await pictures.Get("https://cdn.example/c/three.png");

            Assert.False(File.Exists(first));
            Assert.True(File.Exists(second));
            Assert.EndsWith(".png", pictures.PathFor("https://cdn.example/c/three.png?t=4"));
            Assert.Null(await pictures.Get("not an address"));
        }
    }
}
