using System;
using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public class StoreDataTests
    {
        private static string Row(string id, string title, string price, string released = "4 Dec, 2026", string review = null) =>
            "<a href=\"https://store.steampowered.com/app/" + id + "/x/\"\n data-ds-appid=\"" + id + "\" class=\"search_result_row\">" +
            "<div class=\"search_name ellipsis\"><span class=\"title\">" + title + "</span></div>" +
            "<div class=\"search_released responsive_secondrow\">\n   " + released + "   </div>" +
            "<div class=\"search_reviewscore responsive_secondrow\">" + (review == null ? "" : "<span class=\"search_review_summary positive\" data-tooltip-html=\"Very Positive&lt;br&gt;" + review + " user reviews for this game are positive.\"></span>") + "</div>" +
            price + "</a>";

        private const string Sale = "<div class=\"search_price_discount_combined\" data-price-final=\"2519\"><div class=\"discount_block search_discount_block\" data-price-final=\"2519\" data-bundlediscount=\"0\" data-discount=\"20\"><div class=\"discount_pct\">-20%</div><div class=\"discount_prices\"><div class=\"discount_original_price\">C$ 31.49</div><div class=\"discount_final_price\">C$ 25.19</div></div></div></div>";
        private const string Full = "<div class=\"search_price_discount_combined\" data-price-final=\"8299\"><div class=\"discount_block search_discount_block no_discount\" data-price-final=\"8299\" data-bundlediscount=\"0\" data-discount=\"0\"><div class=\"discount_prices\"><div class=\"discount_final_price\">C$ 82.99</div></div></div></div>";
        private const string Free = "<div class=\"search_price_discount_combined\" data-price-final=\"1349\"><div class=\"discount_block no_discount search_discount_block\"> <div class=\"discount_prices\"> <div class=\"discount_final_price free\">Free</div> </div></div></div>";
        private const string Soon = "<div class=\"search_price_discount_combined\" data-price-final=\"0\"><div class=\"search_discount_block discount_block\"></div></div>";

        private static string Page(int start, int total, params string[] rows) =>
            "{\"success\":1,\"results_html\":\"" + Escape("\n<!-- List Items -->\n" + string.Concat(rows)) + "\",\"total_count\":" + total + ",\"start\":" + start + "}";

        private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");

        [Fact]
        public void ASearchPageGivesPricesDiscountsAndReviews()
        {
            var games = SteamSearchPage.Parse(Page(0, 100, Row("11", "Mud Village", Sale, review: "95% of the 1,284"), Row("12", "Big &amp; Loud", Full)), out var more);

            Assert.True(more);
            Assert.Equal(2, games.Count);
            var sale = games[0];
            Assert.Equal(11, sale.AppId);
            Assert.Equal("Mud Village", sale.Name);
            Assert.Equal("C$ 25.19", sale.Price);
            Assert.Equal("C$ 31.49", sale.OldPrice);
            Assert.Equal(20, sale.Discount);
            Assert.Equal(2519, sale.PriceCents);
            Assert.Equal(95, sale.ReviewPercent);
            Assert.Equal(1284, sale.Reviews);
            Assert.Equal("Big & Loud", games[1].Name);
            Assert.Null(games[1].OldPrice);
        }

        [Fact]
        public void FreeGamesAndGamesNotOutYet()
        {
            var games = SteamSearchPage.Parse(Page(25, 27, Row("21", "Free One", Free), Row("22", "Soon One", Soon, "8 Dec, 2025")), out var more);

            Assert.False(more);
            Assert.True(games[0].IsFree);
            Assert.Null(games[0].Price);
            Assert.False(games[0].ComingSoon);
            Assert.True(games[1].ComingSoon);
            Assert.Equal("December 8, 2025", games[1].Release);
        }

        [Fact]
        public void BundlesAreSkipped()
        {
            var games = SteamSearchPage.Parse(Page(0, 2, Row("31,32", "A Bundle", Full), Row("33", "A Game", Full)), out _);

            Assert.Equal(new[] { 33 }, games.Select(g => g.AppId));
        }

        private const string Items = @"{""response"":{""store_items"":[
 {""id"":1,""success"":1,""name"":""Neon Drive"",""appid"":1,""type"":0,
  ""assets"":{""asset_url_format"":""steam/apps/1/${FILENAME}?t=5"",""main_capsule"":""ab/capsule_616x353.jpg"",""header"":""cd/header.jpg""},
  ""best_purchase_option"":{""final_price_in_cents"":""2399"",""original_price_in_cents"":""7999"",""formatted_final_price"":""C$ 23.99"",""formatted_original_price"":""C$ 79.99"",""discount_pct"":70,""active_discounts"":[{""discount_end_date"":1796950800}]},
  ""reviews"":{""summary_filtered"":{""review_count"":320578,""percent_positive"":94}}},
 {""id"":2,""success"":1,""name"":""Shoot Free"",""appid"":2,""type"":0,""is_free"":true,""assets"":{""asset_url_format"":""steam/apps/2/${FILENAME}"",""header"":""h.jpg""}},
 {""id"":3,""success"":1,""name"":""Keep Me"",""appid"":3,""type"":0,""best_purchase_option"":{""final_price_in_cents"":""0"",""original_price_in_cents"":""1999"",""discount_pct"":100}},
 {""id"":4,""success"":1,""name"":""Later"",""appid"":4,""type"":0,""release"":{""is_coming_soon"":true,""custom_release_date_message"":""Q2 2027""}},
 {""id"":5,""success"":1,""name"":""An Expansion"",""appid"":5,""type"":4,""is_free"":true},
 {""id"":6,""success"":2,""appid"":6},
 {""id"":7,""success"":1,""name"":""A Soundtrack"",""appid"":7,""type"":11,""best_purchase_option"":{""final_price_in_cents"":""374"",""original_price_in_cents"":""374"",""formatted_final_price"":""C$ 3.74""}},
 {""id"":8,""success"":1,""visible"":false,""name"":""Hidden Pack"",""appid"":8,""type"":4}
]}}";

        [Fact]
        public void DlcItemsKeepExpansionsAndSoundtracksButNotHiddenOnes()
        {
            var dlc = StoreItems.Parse(Items, StoreItemKinds.Dlc);

            Assert.Equal(new[] { 5, 7 }, dlc.Select(g => g.AppId));
            Assert.True(dlc[0].IsFree);
            Assert.Equal("C$ 3.74", dlc[1].Price);
        }

        [Fact]
        public void DetailsGiveTheDlcIdsInSteamsOrder()
        {
            const string json = @"{""1091500"":{""success"":true,""data"":{""type"":""game"",""name"":""Cyberpunk 2077"",""dlc"":[2138330,1495710,2060310]}}}";

            Assert.Equal(new[] { 2138330, 1495710, 2060310 }, StoreDetails.ParseDlc(json, 1091500));
            Assert.Empty(StoreDetails.ParseDlc(@"{""7"":{""success"":true,""data"":{""type"":""game""}}}", 7));
            Assert.Null(StoreDetails.ParseDlc(@"{""7"":{""success"":false}}", 7));
            Assert.Null(StoreDetails.ParseDlc("not json", 7));
        }

        [Fact]
        public void ItemsByIdAreGamesOnlyWithPricesAndPictures()
        {
            var games = StoreItems.Parse(Items);

            Assert.Equal(new[] { 1, 2, 3, 4 }, games.Select(g => g.AppId));
            var sale = games[0];
            Assert.Equal("https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/1/ab/capsule_616x353.jpg?t=5", sale.Picture);
            Assert.Equal("C$ 23.99", sale.Price);
            Assert.Equal("C$ 79.99", sale.OldPrice);
            Assert.Equal(70, sale.Discount);
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1796950800).LocalDateTime, sale.SaleEnds);
            Assert.Equal(94, sale.ReviewPercent);
            Assert.EndsWith("/steam/apps/2/h.jpg", games[1].Picture);
            Assert.True(games[1].IsFree);
            Assert.False(games[1].FreeToKeep);
            Assert.True(games[2].FreeToKeep);
            Assert.Equal(100, games[2].Discount);
            Assert.True(games[3].ComingSoon);
            Assert.Equal("Q2 2027", games[3].Release);
        }

        [Fact]
        public void DetailsGiveTheStorePagesFacts()
        {
            const string json = @"{""7"":{""success"":true,""data"":{""short_description"":""Climb &amp; <b>survive</b>."",""developers"":[""Team Seven""],
""genres"":[{""description"":""Action""},{""description"":""Adventure""},{""description"":""Indie""},{""description"":""Casual""}],
""release_date"":{""coming_soon"":false,""date"":""16 Jun, 2025""},""metacritic"":{""score"":88},
""screenshots"":[{""path_full"":""https://x/1.jpg""},{""path_full"":""https://x/2.jpg""}]}}}";

            var details = StoreDetails.Parse(json, 7);

            Assert.Equal("Climb & survive.", details.Description);
            Assert.Equal("Team Seven", details.Developer);
            Assert.Equal(new[] { "Action", "Adventure", "Indie" }, details.Genres);
            Assert.Equal("June 16, 2025", details.Released);
            Assert.Equal(88, details.Metacritic);
            Assert.Equal(2, details.Screenshots.Count);
            Assert.Null(StoreDetails.Parse(@"{""7"":{""success"":false}}", 7));
        }
    }
}
