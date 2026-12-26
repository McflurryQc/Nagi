using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Nagi.Core.Tests
{
    [Collection("Words")]
    public class StorePricesTests
    {
        private const string Key = "secretkey1234";
        private const string GgHades =
            "{\"success\":true,\"data\":{\"1145360\":{\"title\":\"Hades\",\"url\":\"https://gg.deals/game/hades/\",\"prices\":{\"currentRetail\":\"24.99\"," +
            "\"currentKeyshops\":\"12.50\",\"historicalRetail\":\"9.99\",\"historicalKeyshops\":\"7.00\",\"currency\":\"CAD\"}}}}";
        private const string GgUnknown = "{\"success\":true,\"data\":{\"1145360\":null}}";
        private const string GgRefused = "{\"success\":false,\"data\":{\"name\":\"Unauthorized\",\"message\":\"Invalid API key\",\"status\":401}}";
        private const string CheapLookup = "[{\"gameID\":\"612\",\"steamAppID\":\"1145360\",\"cheapest\":\"9.99\"}]";
        private const string CheapInfo =
            "{\"info\":{\"title\":\"Hades\"},\"cheapestPriceEver\":{\"price\":\"8.99\",\"date\":1600000000},\"deals\":[" +
            "{\"storeID\":\"1\",\"dealID\":\"steam\",\"price\":\"5.00\"},{\"storeID\":\"7\",\"dealID\":\"gog%3D\",\"price\":\"19.99\"},{\"storeID\":\"25\",\"dealID\":\"epic\",\"price\":\"21.99\"}]}";

        private static readonly StoreCurrency Canada = StoreCurrencies.For("CA", null);

        private DateTime clock = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
        private readonly List<WebAsk> asked = new List<WebAsk>();

        private StorePrices Prices(string key, Func<WebAsk, WebAnswer> answer) =>
            new StorePrices(ask =>
            {
                asked.Add(ask);
                return Task.FromResult(answer(ask));
            }, () => key, () => clock);

        private static WebAnswer Web(WebAsk ask, string gg, int ggStatus = 200, IDictionary<string, string> headers = null)
        {
            if (ask.Url.Contains("gg.deals")) return new WebAnswer(ggStatus, gg, headers);
            return new WebAnswer(200, ask.Url.Contains("steamAppID") ? CheapLookup : CheapInfo);
        }

        [Fact]
        public async Task WithAKeyGgDealsGivesOfficialAndKeyshopPrices()
        {
            var prices = Prices(Key, a => Web(a, GgHades));

            var check = await prices.Check(1145360, Canada);

            Assert.Equal(PriceSource.GgDeals, check.Source);
            Assert.Equal("CAD", check.Currency);
            Assert.Equal(24.99m, check.BestRetail);
            Assert.Equal(12.50m, check.BestKeyshop);
            Assert.Equal(9.99m, check.LowRetail);
            Assert.Equal(7.00m, check.LowKeyshop);
            Assert.Equal("https://gg.deals/game/hades/", check.Url);
            Assert.Contains("region=ca", asked.Single().Url);
        }

        [Fact]
        public async Task AGameGgDealsDoesNotKnowHasNoCheck()
        {
            var prices = Prices(Key, a => Web(a, GgUnknown));

            Assert.Null(await prices.Check(1145360, Canada));
            Assert.Single(asked);
        }

        [Fact]
        public async Task ARefusedKeyFallsBackToCheapSharkAndIsNotAskedAgain()
        {
            var prices = Prices(Key, a => Web(a, GgRefused, 401));

            var check = await prices.Check(1145360, Canada);
            var again = await prices.Check(42, Canada);

            Assert.Equal(PriceSource.CheapShark, check.Source);
            Assert.True(prices.KeyRefused);
            Assert.Single(asked, a => a.Url.Contains("gg.deals"));
            Assert.Equal(PriceSource.CheapShark, again.Source);
        }

        [Fact]
        public async Task WithoutAKeyCheapSharkGivesDollarsWithoutSteamsOwnDeal()
        {
            var prices = Prices("", a => Web(a, GgHades));

            var check = await prices.Check(1145360, Canada);

            Assert.Equal(PriceSource.CheapShark, check.Source);
            Assert.Equal("USD", check.Currency);
            Assert.Equal(19.99m, check.BestRetail);
            Assert.Equal(8.99m, check.LowRetail);
            Assert.Null(check.BestKeyshop);
            Assert.Equal("https://www.cheapshark.com/redirect?dealID=gog%3D", check.Url);
            Assert.DoesNotContain(asked, a => a.Url.Contains("gg.deals"));
        }

        [Fact]
        public async Task AGameCheapSharkDoesNotKnowHasNoCheck()
        {
            var prices = Prices("", a => new WebAnswer(200, "[]"));

            Assert.Null(await prices.Check(1145360, Canada));
            Assert.Null(await prices.Check(1145360, Canada));
            Assert.Single(asked);
        }

        [Fact]
        public async Task AFailedGgDealsCallLogsNeitherTheKeyNorTheAddress()
        {
            var lines = new List<string>();
            Action<string> listen = lines.Add;
            NagiLog.Written += listen;
            try
            {
                var prices = new StorePrices(ask =>
                {
                    if (ask.Url.Contains("gg.deals")) throw new System.Net.Http.HttpRequestException("failed " + ask.Url);
                    return Task.FromResult(new WebAnswer(500, ""));
                }, () => Key, () => clock);

                Assert.Null(await prices.Check(1145360, Canada));
                Assert.Equal(KeyCheck.Unreachable, await prices.CheckKey(Key, "CA"));
            }
            finally
            {
                NagiLog.Written -= listen;
            }

            Assert.NotEmpty(lines);
            Assert.DoesNotContain(lines, l => l.Contains(Key) || l.Contains("api.gg.deals"));
        }

        [Fact]
        public async Task KeyCheckTellsAcceptedFromRefused()
        {
            Assert.Equal(KeyCheck.Accepted, await Prices(null, a => Web(a, GgHades)).CheckKey(Key, "CA"));
            Assert.Equal(KeyCheck.Refused, await Prices(null, a => Web(a, GgRefused, 401)).CheckKey(Key, "CA"));
            Assert.Equal(KeyCheck.Refused, await Prices(null, a => Web(a, "{}", 400)).CheckKey(Key, "CA"));
        }

        [Fact]
        public async Task AnAnswerIsKeptAnHour()
        {
            var prices = Prices(Key, a => Web(a, GgHades));

            await prices.Check(1145360, Canada);
            clock = clock.AddMinutes(59);
            await prices.Check(1145360, Canada);
            Assert.Single(asked);

            clock = clock.AddMinutes(2);
            await prices.Check(1145360, Canada);
            Assert.Equal(2, asked.Count);
        }

        [Fact]
        public async Task TooManyRequestsPausesGgDealsUntilItsReset()
        {
            var reset = new DateTimeOffset(clock.AddMinutes(5)).ToUnixTimeSeconds().ToString();
            var limited = true;
            var prices = Prices(Key, a => limited
                ? Web(a, "", 429, new Dictionary<string, string> { { "x-ratelimit-reset", reset } })
                : Web(a, GgHades));

            var first = await prices.Check(1145360, Canada);
            limited = false;
            clock = clock.AddMinutes(4);
            var second = await prices.Check(570, Canada);

            Assert.Equal(PriceSource.CheapShark, first.Source);
            Assert.Equal(PriceSource.CheapShark, second.Source);
            Assert.Single(asked, a => a.Url.Contains("gg.deals"));

            clock = clock.AddMinutes(2);
            var third = await prices.Check(1145360, Canada);
            Assert.Equal(PriceSource.GgDeals, third.Source);
        }

        [Fact]
        public async Task BadgesGoInOneRequestAndHoldBackNearTheLimit()
        {
            var prices = Prices(Key, a => Web(a, GgHades));
            var ids = Enumerable.Range(1, 30).Concat(new[] { 1145360 }).ToList();

            var found = await prices.Badges(ids, Canada);

            Assert.Single(asked);
            Assert.Contains("1145360", asked[0].Url);
            Assert.Equal(24.99m, found[1145360].BestRetail);
            Assert.Null(found[1]);

            prices.Budget.Spend(50);
            Assert.Empty(await prices.Badges(Enumerable.Range(100, 10).ToList(), Canada));
            Assert.True(prices.Budget.Allows(PricePriority.Page, 1));
            Assert.Single(asked);
        }

        [Fact]
        public async Task BackgroundBatchSharesThePageRequestAndPreservesOriginalExpiry()
        {
            var answer = new TaskCompletionSource<WebAnswer>();
            var count = 0;
            var prices = new StorePrices(ask => { count++; return answer.Task; }, () => Key, () => clock);
            var first = prices.Badges(new[] { 1145360 }, Canada);
            var page = prices.Check(1145360, Canada);
            var second = prices.Badges(new[] { 1145360 }, Canada);
            answer.SetResult(new WebAnswer(200, GgHades));
            var saved = (await first)[1145360];
            Assert.Same(saved, await page);
            Assert.Same(saved, (await second)[1145360]);
            var until = clock.AddHours(1);
            clock = clock.AddMinutes(45);
            Assert.Same(saved, prices.Cached(1145360, Canada, out var expiry));
            Assert.Equal(until, expiry);
            Assert.Equal(1, count);
        }

        [Fact]
        public void BudgetCountsTheMinuteAndTheHour()
        {
            var budget = new PriceBudget(() => clock);
            budget.Spend(80);
            Assert.True(budget.Allows(PricePriority.Page, 20));
            Assert.False(budget.Allows(PricePriority.Page, 21));
            Assert.False(budget.Allows(PricePriority.Badge, 1));

            clock = clock.AddMinutes(1);
            Assert.True(budget.Allows(PricePriority.Badge, 50));
            for (var i = 0; i < 9; i++)
            {
                budget.Spend(100);
                clock = clock.AddMinutes(1);
            }

            Assert.False(budget.Allows(PricePriority.Page, 50));
        }

        [Fact]
        public void HeadersLowerWhatIsLeft()
        {
            var budget = new PriceBudget(() => clock);
            budget.Read(new WebAnswer(200, "", new Dictionary<string, string> { { "x-ratelimit-remaining", "3" }, { "x-ratelimit-reset", "30" } }));
            Assert.True(budget.Allows(PricePriority.Page, 3));
            Assert.False(budget.Allows(PricePriority.Page, 4));
            clock = clock.AddSeconds(31);
            Assert.True(budget.Allows(PricePriority.Page, 50));
        }
    }
}
