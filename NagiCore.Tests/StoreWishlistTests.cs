using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace Nagi.Core.Tests
{
    public class StoreWishlistTests
    {
        private sealed class FakeLink : IStoreWishlistLink
        {
            public bool SignedIn { get; set; } = true;
            public ulong SteamId { get; set; } = 76561190000000001;
            public string List = "{\"response\":{\"items\":[]}}";
            public int Result = 1;
            public readonly List<string> Posted = new List<string>();

            public Task<SteamWebAnswer> WebGetAsync(Func<string, string> urlFor, string what) => Task.FromResult(SteamWebAnswer.Ok(List));

            public Task<SteamWebAnswer> WebPostAsync(string url, IDictionary<string, string> fields, string what)
            {
                Posted.Add(url.Substring(url.LastIndexOf("Service/", StringComparison.Ordinal) + 8) + " " + fields["appid"]);
                return Task.FromResult(SteamWebAnswer.Ok("{\"response\":{}}", Result));
            }
        }

        [Fact]
        public void TheWishlistKeepsThePlayersOrder()
        {
            var json = "{\"response\":{\"items\":[{\"appid\":10,\"priority\":0},{\"appid\":20,\"priority\":2},{\"appid\":30,\"priority\":1},{\"appid\":40,\"priority\":0}]}}";
            Assert.Equal(new[] { 30, 20, 10, 40 }, StoreWishlist.Parse(json));
        }

        [Fact]
        public async Task AGameIsAddedThenRemoved()
        {
            var link = new FakeLink();
            var wishlist = new StoreWishlist(link);
            await wishlist.Read();
            Assert.False(wishlist.Has(5));
            Assert.True(await wishlist.Toggle(5));
            Assert.True(wishlist.Has(5));
            Assert.False(await wishlist.Toggle(5));
            Assert.Equal(new[] { "AddToWishlist/v1/ 5", "RemoveFromWishlist/v1/ 5" }, link.Posted);
        }

        [Fact]
        public async Task ARefusedChangeLeavesTheWishlistAsItWas()
        {
            var link = new FakeLink { Result = 15 };
            var wishlist = new StoreWishlist(link);
            await wishlist.Read();
            Assert.Null(await wishlist.Toggle(5));
            Assert.False(wishlist.Has(5));
        }

        [Fact]
        public async Task SignedOutThereIsNoWishlist()
        {
            var wishlist = new StoreWishlist(new FakeLink { SignedIn = false });
            Assert.Null(await wishlist.Read());
            Assert.Null(await wishlist.Toggle(5));
        }
    }
}
