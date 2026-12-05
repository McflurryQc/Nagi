using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Nagi.Core.Tests
{
    public class StoreShopsTests
    {
        private const string Key = "itad-key-9876";
        private const string Lookup = "{\"found\":true,\"game\":{\"id\":\"018d937f-0000\",\"slug\":\"hades\",\"title\":\"Hades\"}}";
        private const string Prices =
            "[{\"id\":\"018d937f-0000\",\"deals\":[" +
            "{\"shop\":{\"id\":61,\"name\":\"Steam\"},\"price\":{\"amount\":32.09,\"currency\":\"CAD\"},\"regular\":{\"amount\":32.09},\"cut\":0," +
            "\"voucher\":null,\"flag\":null,\"drm\":[{\"name\":\"Steam\"}],\"platforms\":[{\"name\":\"Windows\"}],\"expiry\":null,\"url\":\"https://itad.link/steam\"}," +
            "{\"shop\":{\"id\":35,\"name\":\"GOG\"},\"price\":{\"amount\":16.04,\"currency\":\"CAD\"},\"regular\":{\"amount\":32.09},\"cut\":50," +
            "\"voucher\":\"SAVE5\",\"flag\":\"H\",\"drm\":[],\"platforms\":[{\"name\":\"Windows\"},{\"name\":\"Mac\"}],\"expiry\":\"2026-12-20T17:00:00+00:00\",\"url\":\"https://itad.link/gog\"}]}]";
        private const string CheapLookup = "[{\"gameID\":\"612\"}]";
        private const string CheapInfo = "{\"cheapestPriceEver\":{\"price\":\"8.99\"},\"deals\":[{\"storeID\":\"1\",\"dealID\":\"a\",\"price\":\"24.99\",\"retailPrice\":\"24.99\",\"savings\":\"0\"}," +
            "{\"storeID\":\"7\",\"dealID\":\"b%3D\",\"price\":\"8.99\",\"retailPrice\":\"24.99\",\"savings\":\"64.0256\"}]}";
        private const string CheapStores = "[{\"storeID\":\"1\",\"storeName\":\"Steam\"},{\"storeID\":\"7\",\"storeName\":\"GOG\"}]";

        private DateTime clock = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
        private readonly List<WebAsk> asked = new List<WebAsk>();

        private StoreShops Shops(string key, Func<WebAsk, WebAnswer> itad) =>
            new StoreShops(ask =>
            {
                asked.Add(ask);
                if (ask.Url.Contains("isthereanydeal")) return Task.FromResult(itad(ask));
                var body = ask.Url.Contains("steamAppID") ? CheapLookup : ask.Url.EndsWith("stores") ? CheapStores : CheapInfo;
                return Task.FromResult(new WebAnswer(200, body));
            }, () => key, () => clock);

        private static WebAnswer Itad(WebAsk ask) => new WebAnswer(200, ask.Method == "POST" ? Prices : Lookup);

        [Fact]
        public async Task WithAKeyEveryShopComesInTheCountrysCurrency()
        {
            var list = await Shops(Key, Itad).Shops(1145360, "CA");

            Assert.Equal(ShopSource.IsThereAnyDeal, list.Source);
            var gog = list.Offers[0];
            Assert.Equal("GOG", gog.Shop);
            Assert.Equal(16.04m, gog.Price);
            Assert.Equal("CAD", gog.Currency);
            Assert.Equal(50, gog.Cut);
            Assert.Equal(32.09m, gog.Regular);
            Assert.Equal("SAVE5", gog.Voucher);
            Assert.True(gog.HistoricalLow);
            Assert.Equal(new[] { "Windows", "Mac" }, gog.Platforms);
            Assert.Equal(new DateTime(2026, 12, 20, 17, 0, 0, DateTimeKind.Utc), gog.Ends);
            Assert.Equal("https://itad.link/gog", gog.Url);
            Assert.Equal(new[] { "Steam" }, list.Offers[1].Drm);
            Assert.All(asked, a => Assert.Equal(Key, a.ApiKey));
            Assert.All(asked, a => Assert.DoesNotContain(Key, a.Url));
            Assert.Contains("country=CA", asked.Last().Url);
            Assert.Equal("[\"018d937f-0000\"]", asked.Last().Body);
        }

        [Fact]
        public async Task ARefusedKeyFallsBackToCheapSharkInDollars()
        {
            var shops = Shops(Key, a => new WebAnswer(401, ""));

            var list = await shops.Shops(1145360, "CA");

            Assert.True(shops.KeyRefused);
            Assert.Equal(ShopSource.CheapShark, list.Source);
            Assert.Equal("GOG", list.Offers[0].Shop);
            Assert.Equal("USD", list.Offers[0].Currency);
            Assert.Equal(64, list.Offers[0].Cut);
            Assert.True(list.Offers[0].HistoricalLow);
            Assert.Equal("https://www.cheapshark.com/redirect?dealID=b%3D", list.Offers[0].Url);
            Assert.All(asked.Where(a => a.Url.Contains("cheapshark")), a => Assert.Null(a.ApiKey));
        }

        [Fact]
        public async Task TooManyRequestsPausesIsThereAnyDealUntilRetryAfter()
        {
            var limited = true;
            var shops = Shops(Key, a => limited ? new WebAnswer(429, "", new Dictionary<string, string> { { "Retry-After", "120" } }) : Itad(a));

            Assert.Equal(ShopSource.CheapShark, (await shops.Shops(1, "CA")).Source);
            limited = false;
            clock = clock.AddSeconds(100);
            Assert.Equal(ShopSource.CheapShark, (await shops.Shops(2, "CA")).Source);
            Assert.Single(asked, a => a.Url.Contains("isthereanydeal"));

            clock = clock.AddSeconds(30);
            Assert.Equal(ShopSource.IsThereAnyDeal, (await shops.Shops(3, "CA")).Source);
        }

        [Fact]
        public async Task AListIsKeptAnHour()
        {
            var shops = Shops(Key, Itad);
            await shops.Shops(1145360, "CA");
            var count = asked.Count;

            clock = clock.AddMinutes(59);
            await shops.Shops(1145360, "CA");
            Assert.Equal(count, asked.Count);

            await shops.Shops(1145360, "FR");
            Assert.True(asked.Count > count);
        }

        [Fact]
        public async Task KeyCheckTellsAcceptedFromRefused()
        {
            Assert.Equal(KeyCheck.Accepted, await Shops(null, Itad).CheckKey(Key));
            Assert.Equal(KeyCheck.Refused, await Shops(null, a => new WebAnswer(403, "")).CheckKey(Key));
            Assert.Equal(KeyCheck.Unreachable, await Shops(null, a => new WebAnswer(503, "")).CheckKey(Key));
        }
    }
}
