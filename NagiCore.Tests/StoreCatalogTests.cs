using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Nagi.Core.Tests
{
    public class StoreCatalogTests
    {
        private static string Row(int id, int discount = 0, int review = 0, int reviews = 0) =>
            "<a href=\\\"x\\\" data-ds-appid=\\\"" + id + "\\\"><span class=\\\"title\\\">Game " + id + "</span>" +
            (review > 0 ? "<span data-tooltip-html=\\\"Very Positive&lt;br&gt;" + review + "% of the " + reviews + " user reviews\\\"></span>" : "") +
            "<div class=\\\"discount_block\\\" data-price-final=\\\"" + (1000 + id) + "\\\" data-discount=\\\"" + discount + "\\\"><div class=\\\"discount_final_price\\\">$" + id + "</div></div></a>";

        private static string Page(int start, int total, IEnumerable<string> rows) =>
            "{\"success\":1,\"results_html\":\"" + string.Concat(rows) + "\",\"total_count\":" + total + ",\"start\":" + start + "}";

        private static string Items(IEnumerable<int> ids) =>
            "{\"response\":{\"store_items\":[" + string.Join(",", ids.Select(id =>
                "{\"appid\":" + id + ",\"success\":1,\"type\":0,\"name\":\"Game " + id + "\",\"assets\":{\"asset_url_format\":\"steam/apps/" + id + "/${FILENAME}\",\"main_capsule\":\"c.jpg\"}," +
                "\"best_purchase_option\":{\"final_price_in_cents\":\"" + (id == 7 ? 0 : 999) + "\",\"original_price_in_cents\":\"999\",\"formatted_final_price\":\"$9.99\"}}")) + "]}}";

        private sealed class FakeSteam
        {
            public readonly List<string> Asked = new List<string>();
            public Func<string, string> Answer;
            public bool Down;

            public Task<string> Get(string url)
            {
                Asked.Add(url);
                if (Down) throw new System.Net.Http.HttpRequestException("offline");
                return Task.FromResult(Answer(url));
            }
        }

        private static IEnumerable<int> IdsIn(string url)
        {
            var input = Uri.UnescapeDataString(url.Substring(url.IndexOf("input_json=", StringComparison.Ordinal) + 11));
            return System.Text.RegularExpressions.Regex.Matches(input, "\"appid\":(\\d+)").Cast<System.Text.RegularExpressions.Match>().Select(m => int.Parse(m.Groups[1].Value));
        }

        private static FakeSteam Steam(Func<int, IEnumerable<string>> page, int total)
        {
            var steam = new FakeSteam();
            steam.Answer = url =>
            {
                if (url.Contains("GetItems")) return Items(IdsIn(url));
                var start = int.Parse(System.Text.RegularExpressions.Regex.Match(url, "start=(\\d+)").Groups[1].Value);
                return Page(start, total, page(start / StoreClient.PageSize));
            };
            return steam;
        }

        private static StoreCatalog Catalog(FakeSteam steam, Func<StoreGame, bool> owned = null, Func<Task<List<int>>> wishlist = null) =>
            new StoreCatalog(new StoreClient(steam.Get), () => "CA", owned ?? (g => false), wishlist);

        [Fact]
        public void TabsAndRowsFollowTheSpec()
        {
            Assert.Equal(new[] { "Featured", "Deals", "Top & new", "Genres", "Free", "Wishlist" }, StoreTabs.All);
            Assert.Equal(StoreTabs.All.Take(5), StoreTabs.Offered(false));
            var currency = StoreCurrencies.For("CA", null);
            var forYou = new[] { StoreTabs.Genres[2], StoreTabs.Genres[0], StoreTabs.Genres[3], StoreTabs.Genres[1] };

            var featured = StoreTabs.Rows("Featured", forYou, currency);
            Assert.Equal(new[] { "Daily deal & specials", "On sale", "For you: RPG", "For you: Action", "For you: Strategy", "Top sellers", "New releases" },
                featured.Select(r => r.Title));
            Assert.Equal(new[] { "featured", "sale", "foryou:122", "foryou:19", "foryou:9", "top", "new" }, featured.Select(r => r.Key));
            var deals = StoreTabs.Rows("Deals", null, currency);
            Assert.Equal(new[] { "On sale", "Deep discounts", "Best reviewed on sale", "Under 13 CAD" }, deals.Select(r => r.Title));
            Assert.Equal(new[] { "sale", "deep", "salereviews", "cheap" }, deals.Select(r => r.Key));
            var top = StoreTabs.Rows("Top & new", null, currency);
            Assert.Equal(new[] { "Top sellers", "Most played", "Top rated", "New releases", "Popular upcoming" }, top.Select(r => r.Title));
            Assert.Equal(new[] { "top", "mostplayed", "toprated", "new", "soon" }, top.Select(r => r.Key));
            var genres = StoreTabs.Rows("Genres", null, currency);
            Assert.Equal(new[] { "Action", "Adventure", "RPG", "Strategy", "Simulation", "Shooter", "Open world", "Survival", "Horror", "Story rich",
                "Co-op", "Roguelike", "Souls-like", "Metroidvania", "Platformer", "Puzzle", "Racing", "Sports", "Fighting", "City builder", "Cozy", "Indie" },
                genres.Select(r => r.Title));
            Assert.All(genres, r => Assert.True(r.IsGenre));
            var free = StoreTabs.Rows("Free", null, currency);
            Assert.Equal(new[] { "Free to keep", "Free to play" }, free.Select(r => r.Title));
            Assert.Equal(new[] { "freekeep", "f2p" }, free.Select(r => r.Key));
            var wishlist = StoreTabs.Rows("Wishlist", null, currency);
            Assert.Equal(new[] { "Your wishlist on sale", "Your wishlist" }, wishlist.Select(r => r.Title));
            Assert.Equal(new[] { "wishsale", "wish" }, wishlist.Select(r => r.Key));
        }

        [Fact]
        public void UnderAPriceIsWrittenLikeSteamOnceTheRowHasPrices()
        {
            var cheap = StoreTabs.Rows("Deals", null, StoreCurrencies.For("CA", null)).Single(r => r.Key == "cheap");
            Assert.Equal("Under 13 CAD", new StoreRowView(cheap).Title);

            cheap.Games.Add(new StoreGame { Price = "C$ 4.39", PriceCents = 439 });
            Assert.Equal("Under C$ 13", new StoreRowView(cheap).Title);
            Assert.Equal("10€", StorePriceView.LikeSteamWhole(10m, "4,39€"));
            Assert.Equal("$10.50", StorePriceView.LikeSteamWhole(10.5m, "$4.39"));
        }

        [Fact]
        public void ForYouTakesTheThreeMostPlayedGenresPlusAnHourAGame()
        {
            var hours = 3600UL;
            var games = new[]
            {
                new KeyValuePair<IEnumerable<string>, ulong>(new[] { "Role-playing (RPG)", "Indie" }, 40 * hours),
                new KeyValuePair<IEnumerable<string>, ulong>(new[] { "Action", "Casual" }, 10 * hours),
                new KeyValuePair<IEnumerable<string>, ulong>(new[] { "Strategy" }, 5 * hours),
                new KeyValuePair<IEnumerable<string>, ulong>(new[] { "Racing" }, 0),
                new KeyValuePair<IEnumerable<string>, ulong>(new[] { "Racing" }, 0),
                new KeyValuePair<IEnumerable<string>, ulong>(new[] { "Indie" }, 900 * hours)
            };

            Assert.Equal(new[] { "RPG", "Action", "Strategy" }, StoreForYou.Pick(games).Select(g => g.Name));
            Assert.Empty(StoreForYou.Pick(new KeyValuePair<IEnumerable<string>, ulong>[0]));
            Assert.Empty(StoreForYou.Pick(new[] { new KeyValuePair<IEnumerable<string>, ulong>(new[] { "Indie", "Casual" }, 10 * hours) }));
        }

        [Fact]
        public async Task ARowLoadsItsFirstPageWithPicturesThenMore()
        {
            var steam = Steam(page => Enumerable.Range(page * 25 + 1, Math.Min(25, 60 - page * 25)).Select(id => Row(id)), 60);
            var row = StoreTabs.Rows(StoreTabs.TopAndNew, null, StoreCurrencies.All[0])[0];
            var catalog = Catalog(steam);

            Assert.True(await catalog.Load(row));
            Assert.Equal(25, row.Games.Count);
            Assert.True(row.More);
            Assert.Equal("https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/1/c.jpg", row.Games[0].Picture);
            Assert.Contains(steam.Asked, u => u.Contains("cc=CA") && u.Contains("filter=topsellers") && u.Contains("start=0"));

            Assert.Equal(25, await catalog.More(row));
            Assert.Equal(10, await catalog.More(row));
            Assert.False(row.More);
            Assert.Equal(0, await catalog.More(row));
            Assert.Equal(60, row.Games.Select(g => g.AppId).Distinct().Count());
        }

        [Fact]
        public async Task AFilteredRowReadsOnUntilItHasEnough()
        {
            var steam = Steam(page => Enumerable.Range(page * 25 + 1, 25).Select(id => Row(id, id % 10 == 0 ? 80 : 20)), 200);
            var row = StoreTabs.Rows("Deals", null, StoreCurrencies.All[0])[1];

            Assert.True(await Catalog(steam).Load(row));
            Assert.All(row.Games, g => Assert.True(g.Discount >= 75));
            Assert.Equal(10, row.Games.Count);
            Assert.Equal(4, row.NextPage);
        }

        [Fact]
        public async Task RowsOnTheSameSearchAskSteamOnce()
        {
            var steam = Steam(page => Enumerable.Range(1, 25).Select(id => Row(id, 80, 95, 3000)), 25);
            var catalog = Catalog(steam);
            var deals = StoreTabs.Rows("Deals", null, StoreCurrencies.All[0]);

            await catalog.Load(deals[0]);
            await catalog.Load(deals[1]);
            await catalog.Load(deals[2]);

            Assert.Single(steam.Asked, u => u.Contains("search/results"));
        }

        [Fact]
        public async Task ARowFailsWhenSteamCantBeReached()
        {
            var steam = Steam(page => new string[0], 0);
            steam.Down = true;
            var row = StoreTabs.Rows(StoreTabs.TopAndNew, null, StoreCurrencies.All[0])[0];

            Assert.False(await Catalog(steam).Load(row));
            Assert.True(row.Failed);
        }

        [Fact]
        public async Task WishlistRowsLeaveOutOwnedGamesAndSortTheSale()
        {
            var steam = new FakeSteam
            {
                Answer = url => "{\"response\":{\"store_items\":[" +
                                "{\"appid\":1,\"success\":1,\"type\":0,\"name\":\"Owned\",\"best_purchase_option\":{\"final_price_in_cents\":\"500\",\"original_price_in_cents\":\"1000\",\"discount_pct\":50}}," +
                                "{\"appid\":2,\"success\":1,\"type\":0,\"name\":\"Small sale\",\"best_purchase_option\":{\"final_price_in_cents\":\"900\",\"original_price_in_cents\":\"1000\",\"discount_pct\":10}}," +
                                "{\"appid\":3,\"success\":1,\"type\":0,\"name\":\"Full\",\"best_purchase_option\":{\"final_price_in_cents\":\"1000\"}}," +
                                "{\"appid\":4,\"success\":1,\"type\":0,\"name\":\"Big sale\",\"best_purchase_option\":{\"final_price_in_cents\":\"300\",\"original_price_in_cents\":\"1000\",\"discount_pct\":70}}]}}"
            };
            var catalog = Catalog(steam, g => g.AppId == 1, () => Task.FromResult(new List<int> { 1, 2, 3, 4 }));
            var rows = StoreTabs.Rows("Wishlist", null, StoreCurrencies.All[0]);

            await catalog.Load(rows[0]);
            await catalog.Load(rows[1]);

            Assert.Equal(new[] { 4, 2 }, rows[0].Games.Select(g => g.AppId));
            Assert.Equal(new[] { 2, 3, 4 }, rows[1].Games.Select(g => g.AppId));
        }

        [Fact]
        public async Task MostPlayedPagesThroughSteamsHundred()
        {
            var steam = new FakeSteam();
            steam.Answer = url => url.Contains("GetMostPlayedGames")
                ? "{\"response\":{\"ranks\":[" + string.Join(",", Enumerable.Range(1, 100).Select(id => "{\"rank\":" + id + ",\"appid\":" + id + "}")) + "]}}"
                : Items(IdsIn(url));
            var row = StoreTabs.Rows(StoreTabs.TopAndNew, null, StoreCurrencies.All[0])[1];
            var catalog = Catalog(steam);

            await catalog.Load(row);
            Assert.Equal(Enumerable.Range(1, 25), row.Games.Select(g => g.AppId));
            while (row.More) await catalog.More(row);
            Assert.Equal(100, row.Games.Count);
        }

        [Fact]
        public void CurrencyComesFromTheChoiceThenWindowsRegionThenTheUnitedStates()
        {
            Assert.Equal("JP", StoreCurrencies.For("JP", "FR").Country);
            Assert.Equal("FR", StoreCurrencies.For("", "FR").Country);
            Assert.Equal("EUR", StoreCurrencies.For(null, "fr").Code);
            Assert.Equal("US", StoreCurrencies.For(null, "AQ").Country);
            Assert.Equal("Canada · Canadian dollar", StoreCurrencies.For("CA", null).Label);
        }

        [Fact]
        public void OwnedGamesAreFoundBySteamIdThenByName()
        {
            var owned = new StoreOwned();
            var steamGame = Guid.NewGuid();
            var other = Guid.NewGuid();
            owned.Add(steamGame, 620, "Portal 2");
            owned.Add(other, 0, "Hades II");

            Assert.Equal(steamGame, owned.Find(new StoreGame { AppId = 620, Name = "Something else" }));
            Assert.Equal(other, owned.Find(new StoreGame { AppId = 1145350, Name = "HADES II" }));
            Assert.Null(owned.Find(new StoreGame { AppId = 1, Name = "Hades" }));
        }
    }
}
