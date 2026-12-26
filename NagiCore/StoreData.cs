using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace Nagi.Core
{
    public sealed class StoreGame
    {
        public int AppId { get; set; }
        public string Name { get; set; }
        public string Picture { get; set; }
        public string Price { get; set; }
        public string OldPrice { get; set; }
        internal DateTime FreshUntil { get; set; }
        public long PriceCents { get; set; } = -1;
        public int Discount { get; set; }
        public bool IsFree { get; set; }
        public bool FreeToKeep { get; set; }
        public string Release { get; set; }
        public DateTime? ReleaseDate { get; set; }
        public int ReviewPercent { get; set; }
        public int Reviews { get; set; }
        public DateTime? SaleEnds { get; set; }

        public bool ComingSoon => Price == null && !IsFree;

        public StoreGame Copy() => (StoreGame)MemberwiseClone();
    }

    public static class SteamSearchPage
    {
        private static readonly Regex Review = new Regex(@"data-tooltip-html=""[^""]*?(\d+)% of the ([\d,.]+) user reviews", RegexOptions.Compiled);

        public static List<StoreGame> Parse(string json, out bool more)
        {
            var root = SteamWeb.Parse(json);
            var html = SteamWeb.At(root, "results_html") as string ?? "";
            var games = new List<StoreGame>();
            foreach (var block in html.Split(new[] { "<a href=" }, StringSplitOptions.None).Skip(1))
            {
                var id = Find(block, "data-ds-appid=\"([\\d,]+)\"");
                var name = Find(block, "<span class=\"title\">(.*?)</span>");
                if (id == null || name == null || id.Contains(",")) continue;
                var game = new StoreGame { AppId = int.Parse(id, CultureInfo.InvariantCulture), Name = WebUtility.HtmlDecode(name).Trim() };
                game.Discount = int.TryParse(Find(block, "data-discount=\"(\\d+)\""), out var discount) ? discount : 0;
                var final = Find(block, "class=\"discount_final_price\">([^<]*)<");
                if (block.Contains("discount_final_price free")) game.IsFree = true;
                else if (!string.IsNullOrWhiteSpace(final))
                {
                    game.Price = WebUtility.HtmlDecode(final).Trim();
                    if (long.TryParse(Find(block, "data-price-final=\"(\\d+)\""), out var cents)) game.PriceCents = cents;
                    var original = Find(block, "class=\"discount_original_price\">([^<]*)<");
                    if (game.Discount > 0 && original != null) game.OldPrice = WebUtility.HtmlDecode(original).Trim();
                }

                var review = Review.Match(block);
                if (review.Success)
                {
                    game.ReviewPercent = int.Parse(review.Groups[1].Value, CultureInfo.InvariantCulture);
                    game.Reviews = int.TryParse(Regex.Replace(review.Groups[2].Value, "[,.]", ""), out var count) ? count : 0;
                }

                if (game.Price == null && !game.IsFree)
                {
                    var released = Find(block, "class=\"search_released[^\"]*\">\\s*([^<]*?)\\s*<");
                    game.Release = string.IsNullOrWhiteSpace(released) ? null : Dates.Steam(WebUtility.HtmlDecode(released).Trim(), DateTime.Now);
                }

                games.Add(game);
            }

            var total = (int)SteamWeb.Number(SteamWeb.At(root, "total_count"));
            var start = (int)SteamWeb.Number(SteamWeb.At(root, "start"));
            more = games.Count > 0 && start + games.Count < total;
            return games;
        }

        private static string Find(string text, string pattern)
        {
            var match = Regex.Match(text, pattern, RegexOptions.Singleline);
            return match.Success ? match.Groups[1].Value : null;
        }
    }

    // Steam's store app types (EStoreAppType) the Store and the game page's DLC row keep.
    public static class StoreItemKinds
    {
        public static readonly IReadOnlyCollection<int> Games = new[] { 0 };
        public static readonly IReadOnlyCollection<int> Dlc = new[] { 4, 11 };
    }

    public static class StoreItems
    {
        public const string Assets = "https://shared.akamai.steamstatic.com/store_item_assets/";

        public static List<StoreGame> Parse(string json, IReadOnlyCollection<int> kinds = null) =>
            Read(json, kinds) ?? new List<StoreGame>();

        internal static List<StoreGame> Read(string json, IReadOnlyCollection<int> kinds)
        {
            if (!(SteamWeb.At(SteamWeb.Parse(json), "response", "store_items") is object[] items)) return null;
            kinds = kinds ?? StoreItemKinds.Games;
            var games = new List<StoreGame>();
            foreach (var item in items)
            {
                var name = SteamWeb.At(item, "name") as string;
                var success = SteamWeb.At(item, "success");
                if (string.IsNullOrEmpty(name) || (success != null && SteamWeb.Number(success) != 1)
                    || SteamWeb.At(item, "visible") is bool visible && !visible
                    || !kinds.Contains((int)SteamWeb.Number(SteamWeb.At(item, "type")))) continue;
                var game = new StoreGame { AppId = (int)SteamWeb.Number(SteamWeb.At(item, "appid")), Name = name, Picture = Picture(item) };
                var option = SteamWeb.At(item, "best_purchase_option");
                if (option != null && long.TryParse(SteamWeb.At(option, "final_price_in_cents")?.ToString(), out var final) && final >= 0)
                {
                    var original = SteamWeb.Number(SteamWeb.At(option, "original_price_in_cents"));
                    if (final == 0)
                    {
                        game.IsFree = true;
                        game.FreeToKeep = original > 0;
                        if (game.FreeToKeep) game.Discount = 100;
                    }
                    else
                    {
                        game.PriceCents = final;
                        game.Price = SteamWeb.At(option, "formatted_final_price") as string;
                        game.Discount = (int)SteamWeb.Number(SteamWeb.At(option, "discount_pct"));
                        if (original > final) game.OldPrice = SteamWeb.At(option, "formatted_original_price") as string;
                    }

                    var discounts = SteamWeb.At(option, "active_discounts") as IEnumerable;
                    var end = discounts?.Cast<object>().Select(d => SteamWeb.Number(SteamWeb.At(d, "discount_end_date"))).FirstOrDefault(e => e > 0) ?? 0;
                    if (end > 0 && game.Discount > 0) game.SaleEnds = DateTimeOffset.FromUnixTimeSeconds(end).LocalDateTime;
                }
                else if (SteamWeb.At(item, "is_free") is bool free && free) game.IsFree = true;
                var release = SteamWeb.At(item, "release");
                var seconds = SteamWeb.Number(SteamWeb.At(release, "steam_release_date"));
                if (seconds > 0 && seconds <= 253402300799 && string.IsNullOrWhiteSpace(SteamWeb.At(release, "custom_release_date_message") as string))
                    game.ReleaseDate = DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime;
                if (option == null && !game.IsFree) game.Release = ReleaseText(release);

                var reviews = SteamWeb.At(item, "reviews", "summary_filtered");
                if (reviews != null)
                {
                    game.ReviewPercent = (int)SteamWeb.Number(SteamWeb.At(reviews, "percent_positive"));
                    game.Reviews = (int)SteamWeb.Number(SteamWeb.At(reviews, "review_count"));
                }

                if (game.AppId > 0) games.Add(game);
            }

            return games;
        }

        public static string Picture(object item)
        {
            var format = SteamWeb.At(item, "assets", "asset_url_format") as string;
            var capsule = SteamWeb.At(item, "assets", "main_capsule") as string ?? SteamWeb.At(item, "assets", "header") as string;
            return format == null || capsule == null ? null : Assets + format.Replace("${FILENAME}", capsule);
        }

        private static string ReleaseText(object release)
        {
            var message = SteamWeb.At(release, "custom_release_date_message") as string;
            if (!string.IsNullOrWhiteSpace(message)) return message;
            var date = SteamWeb.Number(SteamWeb.At(release, "steam_release_date"));
            return date > 0 ? Dates.Day(DateTimeOffset.FromUnixTimeSeconds(date).LocalDateTime, DateTime.Now) : null;
        }
    }

    internal sealed class SteamTrailerOption
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public Uri Stream { get; set; }
        public Uri Thumbnail { get; set; }
    }

    public sealed class StoreDetails
    {
        public string Description { get; set; }
        public string Released { get; set; }
        public IReadOnlyList<string> Genres { get; set; } = new string[0];
        public string Developer { get; set; }
        public int? Metacritic { get; set; }
        public IReadOnlyList<string> Screenshots { get; set; } = new string[0];
        public string Background { get; set; }
        public Uri Trailer { get; set; }
        public Uri TrailerThumbnail { get; set; }
        internal IReadOnlyList<SteamTrailerOption> Trailers { get; private set; } = Array.Empty<SteamTrailerOption>();

        public static StoreDetails Parse(string json, int appId)
        {
            var data = SteamWeb.At(SteamWeb.Parse(json), appId.ToString(CultureInfo.InvariantCulture), "data");
            if (data == null) return null;
            var score = SteamWeb.Number(SteamWeb.At(data, "metacritic", "score"));
            var trailers = FindTrailers(SteamWeb.At(data, "movies")).ToArray();
            var trailer = trailers.FirstOrDefault();
            return new StoreDetails
            {
                Description = Clean(SteamWeb.At(data, "short_description") as string),
                Released = Dates.Steam(SteamWeb.At(data, "release_date", "date") as string, DateTime.Now),
                Genres = Strings(SteamWeb.At(data, "genres"), "description").Take(3).ToList(),
                Developer = (SteamWeb.At(data, "developers") as IEnumerable)?.OfType<string>().FirstOrDefault(),
                Metacritic = score > 0 ? (int)score : (int?)null,
                Screenshots = Strings(SteamWeb.At(data, "screenshots"), "path_full").Take(12).ToList(),
                Background = SteamWeb.At(data, "background_raw") as string,
                Trailer = trailer?.Stream,
                TrailerThumbnail = trailer?.Thumbnail,
                Trailers = trailers
            };
        }

        // The game's DLC app ids in Steam's order; null when Steam has nothing for the app.
        public static IReadOnlyList<int> ParseDlc(string json, int appId)
        {
            var data = SteamWeb.At(SteamWeb.Parse(json), appId.ToString(CultureInfo.InvariantCulture), "data") as Dictionary<string, object>;
            if (data == null) return null;
            if (!data.TryGetValue("dlc", out var listed)) return Array.Empty<int>();
            return (listed as object[])?.Select(SteamWeb.Number).Where(id => id > 0 && id <= int.MaxValue)
                .Select(id => (int)id).Distinct().ToList();
        }

        private static IEnumerable<SteamTrailerOption> FindTrailers(object movies)
        {
            var ordered = ((movies as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>())
                .OrderByDescending(movie => SteamWeb.At(movie, "highlight") is bool highlighted && highlighted);
            foreach (var movie in ordered)
            {
                var uri = SteamTrailerUri.Parse(SteamWeb.At(movie, "hls_h264") as string, ".m3u8")
                    ?? SteamTrailerUri.Parse(SteamWeb.At(movie, "mp4", "max") as string, ".mp4")
                    ?? SteamTrailerUri.Parse(SteamWeb.At(movie, "mp4", "480") as string, ".mp4");
                if (uri == null) continue;
                yield return new SteamTrailerOption
                {
                    Id = SteamWeb.Number(SteamWeb.At(movie, "id")),
                    Name = SteamWeb.At(movie, "name") as string,
                    Stream = uri,
                    Thumbnail = SteamTrailerUri.Parse(SteamWeb.At(movie, "thumbnail") as string, ".jpg", ".jpeg", ".png", ".webp")
                };
            }
        }

        private static IEnumerable<string> Strings(object list, string key) =>
            (list as IEnumerable)?.Cast<object>().Select(o => SteamWeb.At(o, key) as string).Where(s => !string.IsNullOrWhiteSpace(s)) ?? Enumerable.Empty<string>();

        private static string Clean(string text) =>
            string.IsNullOrWhiteSpace(text) ? null : WebUtility.HtmlDecode(Regex.Replace(text, "<[^>]+>", "")).Trim();
    }
}
