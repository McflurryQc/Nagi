using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Nagi.Core
{
    public enum StoreRowKind { Search, Featured, MostPlayed, FreeToKeep, Wishlist, WishlistSale }

    public sealed class StoreGenre
    {
        public StoreGenre(string name, int tag)
        {
            Name = name;
            Tag = tag;
        }

        public string Name { get; }

        public int Tag { get; }
    }

    public sealed class StoreRow
    {
        public string Key { get; set; }
        public string Title { get; set; }
        public StoreRowKind Kind { get; set; }
        public string Query { get; set; }
        public Func<StoreGame, bool> Keep { get; set; }
        public bool IsGenre { get; set; }
        public List<StoreGame> Games { get; } = new List<StoreGame>();
        public int NextPage { get; set; }
        public bool More { get; set; }
        public bool Loaded { get; set; }
        public bool Failed { get; set; }
        internal DateTime? OfflineSince { get; set; }

        public bool Pages => Kind == StoreRowKind.Search || Kind == StoreRowKind.MostPlayed;
    }

    public static class StoreTabs
    {
        public const string Featured = "Featured";
        public const string Wishlist = "Wishlist";

        public static readonly string[] All = { Featured, "Deals", "Top", "New & upcoming", "Genres", "Free", Wishlist };

        // Steam's tag ids (store.steampowered.com/tagdata/populartags).
        public static readonly StoreGenre[] Genres =
        {
            new StoreGenre("Action", 19), new StoreGenre("Adventure", 21), new StoreGenre("RPG", 122), new StoreGenre("Strategy", 9),
            new StoreGenre("Simulation", 599), new StoreGenre("Shooter", 1774), new StoreGenre("Open world", 1695), new StoreGenre("Survival", 1662),
            new StoreGenre("Horror", 1667), new StoreGenre("Story rich", 1742), new StoreGenre("Co-op", 1685), new StoreGenre("Roguelike", 1716),
            new StoreGenre("Souls-like", 29482), new StoreGenre("Metroidvania", 1628), new StoreGenre("Platformer", 1625), new StoreGenre("Puzzle", 1664),
            new StoreGenre("Racing", 699), new StoreGenre("Sports", 701), new StoreGenre("Fighting", 1743), new StoreGenre("City builder", 4328),
            new StoreGenre("Cozy", 97376), new StoreGenre("Indie", 492)
        };

        public static IReadOnlyList<string> Offered(bool signedIn) => signedIn ? All : All.Where(t => t != Wishlist).ToArray();

        public static List<StoreRow> Rows(string tab, IReadOnlyList<StoreGenre> forYou, StoreCurrency currency)
        {
            switch (tab)
            {
                case Featured:
                    var featured = new List<StoreRow> { Special("featured", "Daily deal & specials", StoreRowKind.Featured), OnSale(), TopSellers(), NewReleases() };
                    featured.AddRange((forYou ?? new StoreGenre[0]).Take(3).Select(g => Genre(g, Words.Say("For you: {0}", Words.Say(g.Name)), "foryou:")));
                    featured.AddRange(new[] { MostPlayed(), TopRated(), Upcoming(), FreeToPlay() });
                    return featured;
                case "Deals":
                    return new List<StoreRow>
                    {
                        OnSale(),
                        Search("deep", "Deep discounts", "specials=1", g => g.Discount >= 75),
                        Search("salereviews", "Best reviewed on sale", "specials=1", g => g.ReviewPercent >= 90 && g.Reviews >= 2000),
                        Search("cheap", Words.Say("Under {0}", currency.Cheap), "specials=1", g => g.PriceCents > 0 && g.PriceCents <= currency.CheapCents, false)
                    };
                case "Top":
                    return new List<StoreRow> { TopSellers(), MostPlayed(), TopRated() };
                case "New & upcoming":
                    return new List<StoreRow> { NewReleases(), Upcoming() };
                case "Genres":
                    return Genres.Select(g => Genre(g, Words.Say(g.Name), "tag:")).ToList();
                case "Free":
                    return new List<StoreRow> { Special("freekeep", "Free to keep", StoreRowKind.FreeToKeep), FreeToPlay() };
                case Wishlist:
                    return new List<StoreRow> { Special("wishsale", "Your wishlist on sale", StoreRowKind.WishlistSale), Special("wish", "Your wishlist", StoreRowKind.Wishlist) };
                default:
                    return new List<StoreRow>();
            }
        }

        private static StoreRow OnSale() => Search("sale", "On sale", "specials=1");
        private static StoreRow TopSellers() => Search("top", "Top sellers", "filter=topsellers");
        private static StoreRow TopRated() => Search("toprated", "Top rated", "filter=topsellers", g => g.ReviewPercent >= 90 && g.Reviews >= 5000);
        private static StoreRow NewReleases() => Search("new", "New releases", "filter=popularnew&sort_by=Released_DESC");
        private static StoreRow Upcoming() => Search("soon", "Popular upcoming", "filter=popularcomingsoon");
        private static StoreRow FreeToPlay() => Search("f2p", "Free to play", "tags=113");
        private static StoreRow MostPlayed() => Special("mostplayed", "Most played", StoreRowKind.MostPlayed);

        private static StoreRow Genre(StoreGenre genre, string title, string prefix) =>
            new StoreRow { Key = prefix + genre.Tag, Title = title, Kind = StoreRowKind.Search, Query = "filter=topsellers&tags=" + genre.Tag, IsGenre = true };

        private static StoreRow Search(string key, string title, string query, Func<StoreGame, bool> keep = null, bool translate = true) =>
            new StoreRow { Key = key, Title = translate ? Words.Say(title) : title, Kind = StoreRowKind.Search, Query = query, Keep = keep };

        private static StoreRow Special(string key, string title, StoreRowKind kind) => new StoreRow { Key = key, Title = Words.Say(title), Kind = kind };
    }

    // The genres the player plays most, worked out on the PC: each game adds its playtime in hours plus one to each of
    // its genres Steam has a tag for. Indie and Casual say too little about a player to suggest from.
    public static class StoreForYou
    {
        private static readonly string[][] GenreWords =
        {
            new[] { "role-playing", "RPG" }, new[] { "rpg", "RPG" }, new[] { "souls", "Souls-like" }, new[] { "metroidvania", "Metroidvania" },
            new[] { "roguelike", "Roguelike" }, new[] { "roguelite", "Roguelike" }, new[] { "shooter", "Shooter" }, new[] { "fps", "Shooter" },
            new[] { "strateg", "Strategy" }, new[] { "tactic", "Strategy" }, new[] { "simulat", "Simulation" }, new[] { "racing", "Racing" },
            new[] { "driving", "Racing" }, new[] { "sport", "Sports" }, new[] { "puzzle", "Puzzle" }, new[] { "platform", "Platformer" },
            new[] { "fighting", "Fighting" }, new[] { "beat 'em up", "Fighting" }, new[] { "horror", "Horror" }, new[] { "survival", "Survival" },
            new[] { "open world", "Open world" }, new[] { "city", "City builder" }, new[] { "adventure", "Adventure" }, new[] { "action", "Action" }
        };

        public static StoreGenre Match(string genre)
        {
            var name = (genre ?? "").ToLowerInvariant();
            var hit = GenreWords.FirstOrDefault(w => name.Contains(w[0]));
            return hit == null ? null : StoreTabs.Genres.First(g => g.Name == hit[1]);
        }

        public static List<StoreGenre> Pick(IEnumerable<KeyValuePair<IEnumerable<string>, ulong>> games, int count = 3)
        {
            var score = new Dictionary<StoreGenre, double>();
            foreach (var game in games)
            {
                foreach (var genre in (game.Key ?? Enumerable.Empty<string>()).Select(Match).Where(g => g != null).Distinct())
                {
                    score.TryGetValue(genre, out var total);
                    score[genre] = total + game.Value / 3600.0 + 1;
                }
            }

            return score.OrderByDescending(p => p.Value).ThenBy(p => Array.IndexOf(StoreTabs.Genres, p.Key)).Select(p => p.Key).Take(count).ToList();
        }
    }

    public sealed class StoreCatalog
    {
        private const int Enough = 10;
        private const int MostPages = 4;

        private readonly StoreClient client;
        private readonly Func<string> country;
        private readonly Func<StoreGame, bool> owned;
        private readonly Func<Task<List<int>>> wishlist;

        public StoreCatalog(StoreClient client, Func<string> country, Func<StoreGame, bool> owned, Func<Task<List<int>>> wishlist)
        {
            this.client = client;
            this.country = country;
            this.owned = owned;
            this.wishlist = wishlist;
        }

        public async Task<bool> Load(StoreRow row)
        {
            row.Games.Clear();
            row.NextPage = 0;
            row.More = false;
            row.Failed = false;
            List<StoreGame> games;
            switch (row.Kind)
            {
                case StoreRowKind.Search:
                case StoreRowKind.MostPlayed:
                    var added = await More(row).ConfigureAwait(false);
                    row.Loaded = added >= 0;
                    row.Failed = added < 0;
                    return row.Loaded;
                case StoreRowKind.Featured:
                    games = await ById(await client.FeaturedIds(country()).ConfigureAwait(false)).ConfigureAwait(false);
                    break;
                case StoreRowKind.FreeToKeep:
                    games = (await ById(await client.FreeToKeepIds().ConfigureAwait(false)).ConfigureAwait(false))?.Where(g => g.FreeToKeep).ToList();
                    break;
                default:
                    var ids = wishlist == null ? null : await wishlist().ConfigureAwait(false);
                    games = (await ById(ids?.Take(300).ToList()).ConfigureAwait(false))?.Where(g => !owned(g)).ToList();
                    if (games != null && row.Kind == StoreRowKind.WishlistSale) games = games.Where(g => g.Discount > 0).OrderByDescending(g => g.Discount).ToList();
                    break;
            }

            row.Failed = games == null;
            row.Loaded = !row.Failed;
            if (games != null) row.Games.AddRange(games);
            return row.Loaded;
        }

        // The row's next games at its end (filtered rows read on until they have some), or -1 when Steam can't be
        // reached.
        public async Task<int> More(StoreRow row)
        {
            if (row.NextPage > 0 && !row.More) return 0;
            var added = 0;
            var pages = 0;
            do
            {
                StorePageResult page;
                if (row.Kind == StoreRowKind.MostPlayed) page = await MostPlayedPage(row.NextPage).ConfigureAwait(false);
                else page = await client.Search(row.Query, row.NextPage, country()).ConfigureAwait(false);
                if (page == null) return added > 0 ? added : -1;
                row.NextPage++;
                row.More = page.More;
                var seen = new HashSet<int>(row.Games.Select(g => g.AppId));
                var fresh = page.Games.Where(g => seen.Add(g.AppId) && (row.Keep == null || row.Keep(g))).ToList();
                row.Games.AddRange(fresh);
                added += fresh.Count;
                pages++;
            } while (row.Keep != null && row.More && added < Enough && pages < MostPages);

            return added;
        }

        private List<int> mostPlayed;

        private async Task<StorePageResult> MostPlayedPage(int page)
        {
            if (page == 0 || mostPlayed == null) mostPlayed = await client.MostPlayedIds().ConfigureAwait(false);
            if (mostPlayed == null) return null;
            var ids = mostPlayed.Skip(page * StoreClient.PageSize).Take(StoreClient.PageSize).ToList();
            var games = ids.Count == 0 ? new List<StoreGame>() : await client.Items(ids, country()).ConfigureAwait(false);
            return games == null ? null : new StorePageResult(games, (page + 1) * StoreClient.PageSize < mostPlayed.Count);
        }

        private async Task<List<StoreGame>> ById(List<int> ids)
        {
            if (ids == null) return null;
            return ids.Count == 0 ? new List<StoreGame>() : await client.Items(ids, country()).ConfigureAwait(false);
        }
    }

    public sealed class StoreCurrency
    {
        public StoreCurrency(string country, string countryName, string code, string currencyName, long cheapCents)
        {
            Country = country;
            CountryName = countryName;
            Code = code;
            CurrencyName = currencyName;
            CheapCents = cheapCents;
        }

        public string Country { get; }
        public string CountryName { get; }
        public string Code { get; }
        public string CurrencyName { get; }
        public long CheapCents { get; }

        public string Label => Words.Say(CountryName) + " · " + Words.Say(CurrencyName);

        public string Cheap => (CheapCents / 100m).ToString("0.##", Words.Culture) + " " + Code;
    }

    // Steam's price regions. "Under a price" is about ten US dollars in each currency.
    public static class StoreCurrencies
    {
        public static readonly StoreCurrency[] All =
        {
            C("US", "United States", "USD", "US dollar", 1000), C("CA", "Canada", "CAD", "Canadian dollar", 1300),
            C("GB", "United Kingdom", "GBP", "British pound", 900), C("FR", "France", "EUR", "Euro", 1000), C("DE", "Germany", "EUR", "Euro", 1000),
            C("ES", "Spain", "EUR", "Euro", 1000), C("IT", "Italy", "EUR", "Euro", 1000), C("NL", "Netherlands", "EUR", "Euro", 1000),
            C("BE", "Belgium", "EUR", "Euro", 1000), C("AT", "Austria", "EUR", "Euro", 1000), C("PT", "Portugal", "EUR", "Euro", 1000),
            C("IE", "Ireland", "EUR", "Euro", 1000), C("FI", "Finland", "EUR", "Euro", 1000), C("PL", "Poland", "PLN", "Polish złoty", 4000),
            C("CH", "Switzerland", "CHF", "Swiss franc", 900), C("NO", "Norway", "NOK", "Norwegian krone", 11000),
            C("UA", "Ukraine", "UAH", "Ukrainian hryvnia", 40000), C("KZ", "Kazakhstan", "KZT", "Kazakhstani tenge", 500000),
            C("AU", "Australia", "AUD", "Australian dollar", 1500), C("NZ", "New Zealand", "NZD", "New Zealand dollar", 1600),
            C("JP", "Japan", "JPY", "Japanese yen", 150000), C("KR", "South Korea", "KRW", "South Korean won", 1300000),
            C("CN", "China", "CNY", "Chinese yuan", 7000), C("HK", "Hong Kong", "HKD", "Hong Kong dollar", 7800),
            C("TW", "Taiwan", "TWD", "New Taiwan dollar", 32000), C("SG", "Singapore", "SGD", "Singapore dollar", 1300),
            C("MY", "Malaysia", "MYR", "Malaysian ringgit", 4500), C("TH", "Thailand", "THB", "Thai baht", 35000),
            C("ID", "Indonesia", "IDR", "Indonesian rupiah", 15000000), C("PH", "Philippines", "PHP", "Philippine peso", 50000),
            C("VN", "Vietnam", "VND", "Vietnamese dong", 25000000), C("IN", "India", "INR", "Indian rupee", 80000),
            C("SA", "Saudi Arabia", "SAR", "Saudi riyal", 3700), C("AE", "United Arab Emirates", "AED", "UAE dirham", 3700),
            C("QA", "Qatar", "QAR", "Qatari riyal", 3600), C("KW", "Kuwait", "KWD", "Kuwaiti dinar", 300),
            C("IL", "Israel", "ILS", "Israeli shekel", 3700), C("ZA", "South Africa", "ZAR", "South African rand", 18000),
            C("BR", "Brazil", "BRL", "Brazilian real", 5000), C("MX", "Mexico", "MXN", "Mexican peso", 18000),
            C("CL", "Chile", "CLP", "Chilean peso", 950000), C("CO", "Colombia", "COP", "Colombian peso", 4000000),
            C("PE", "Peru", "PEN", "Peruvian sol", 3700)
        };

        public static StoreCurrency For(string chosen, string region)
        {
            return Find(chosen) ?? Find(region) ?? All[0];
        }

        public static string WindowsRegion()
        {
            try
            {
                return RegionInfo.CurrentRegion.TwoLetterISORegionName;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static StoreCurrency Find(string country) =>
            string.IsNullOrEmpty(country) ? null : All.FirstOrDefault(c => string.Equals(c.Country, country, StringComparison.OrdinalIgnoreCase));

        private static StoreCurrency C(string country, string countryName, string code, string currencyName, long cheapCents) =>
            new StoreCurrency(country, countryName, code, currencyName, cheapCents);
    }

    // Which store games are already in the Playnite library: a Steam game by its app id, any game by its name.
    public sealed class StoreOwned
    {
        private readonly Dictionary<int, Guid> bySteamId = new Dictionary<int, Guid>();
        private readonly Dictionary<string, Guid> byName = new Dictionary<string, Guid>();

        public void Add(Guid id, int steamAppId, string name)
        {
            if (steamAppId > 0 && !bySteamId.ContainsKey(steamAppId)) bySteamId[steamAppId] = id;
            var key = Key(name);
            if (key.Length > 0 && !byName.ContainsKey(key)) byName[key] = id;
        }

        public Guid? Find(StoreGame game)
        {
            if (game == null) return null;
            if (bySteamId.TryGetValue(game.AppId, out var id)) return id;
            return byName.TryGetValue(Key(game.Name), out id) ? id : (Guid?)null;
        }

        public bool Has(StoreGame game) => Find(game) != null;

        public static string Key(string name)
        {
            var key = new StringBuilder();
            foreach (var c in (name ?? "").ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(c)) key.Append(c);
            }

            return key.ToString();
        }
    }
}
