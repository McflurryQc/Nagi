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
            LabelKey = name;
            Tag = tag;
        }

        public string Name => Words.English(LabelKey);
        internal string LabelKey { get; }

        public int Tag { get; }
    }

    public sealed class StoreRow
    {
        public string Key { get; set; }
        public string Title { get; set; }
        public StoreRowKind Kind { get; set; }
        public string Query { get; set; }
        public Func<StoreGame, bool> Keep { get; set; }
        // A title that needs the row's games, such as a price written the way Steam writes this currency.
        public Func<IReadOnlyList<StoreGame>, string> TitleFromGames { get; set; }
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
        public const string TopAndNew = "Top & new";
        public const string Wishlist = "Wishlist";

        public static readonly string[] All = { Featured, "Deals", TopAndNew, "Genres", "Free", Wishlist };

        // Steam's tag ids (store.steampowered.com/tagdata/populartags).
        public static readonly StoreGenre[] Genres =
        {
            new StoreGenre("NagiCoreTextAction", 19), new StoreGenre("NagiCoreTextAdventure", 21), new StoreGenre("NagiCoreTextRPG", 122), new StoreGenre("NagiCoreTextStrategy", 9),
            new StoreGenre("NagiCoreTextSimulation", 599), new StoreGenre("NagiCoreTextShooter", 1774), new StoreGenre("NagiCoreTextOpenWorld", 1695), new StoreGenre("NagiCoreTextSurvival", 1662),
            new StoreGenre("NagiCoreTextHorror", 1667), new StoreGenre("NagiCoreTextStoryRich", 1742), new StoreGenre("NagiCoreTextCoOp", 1685), new StoreGenre("NagiCoreTextRoguelike", 1716),
            new StoreGenre("NagiCoreTextSoulsLike", 29482), new StoreGenre("NagiCoreTextMetroidvania", 1628), new StoreGenre("NagiCoreTextPlatformer", 1625), new StoreGenre("NagiCoreTextPuzzle", 1664),
            new StoreGenre("NagiCoreTextRacing", 699), new StoreGenre("NagiCoreTextSports", 701), new StoreGenre("NagiCoreTextFighting", 1743), new StoreGenre("NagiCoreTextCityBuilder", 4328),
            new StoreGenre("NagiCoreTextCozy", 97376), new StoreGenre("NagiCoreTextIndie", 492)
        };

        public static string Label(string tab)
        {
            switch (tab)
            {
                case Featured: return Words.Say("NagiCoreTextFeatured");
                case "Deals": return Words.Say("NagiCoreTextDeals");
                case TopAndNew: return Words.Say("NagiCoreTextTopNew");
                case "Genres": return Words.Say("NagiCoreTextGenres");
                case "Free": return Words.Say("NagiCoreTextFree");
                case Wishlist: return Words.Say("NagiCoreTextWishlist");
                default: return tab;
            }
        }

        public static IReadOnlyList<string> Offered(bool signedIn) => signedIn ? All : All.Where(t => t != Wishlist).ToArray();

        public static List<StoreRow> Rows(string tab, IReadOnlyList<StoreGenre> forYou, StoreCurrency currency)
        {
            switch (tab)
            {
                case Featured:
                    var featured = new List<StoreRow> { Special("featured", "NagiCoreTextDailyDealSpecials", StoreRowKind.Featured), OnSale() };
                    featured.AddRange((forYou ?? new StoreGenre[0]).Take(3).Select(g => Genre(g, Words.Say("NagiCoreTextForYou0", Words.Say(g.LabelKey)), "foryou:")));
                    featured.AddRange(new[] { TopSellers(), NewReleases() });
                    return featured;
                case "Deals":
                    return new List<StoreRow>
                    {
                        OnSale(),
                        Search("deep", "NagiCoreTextDeepDiscounts", "specials=1", g => g.Discount >= 75),
                        Search("salereviews", "NagiCoreTextBestReviewedOnSale", "specials=1", g => g.ReviewPercent >= 90 && g.Reviews >= 2000),
                        Cheap(currency)
                    };
                case TopAndNew:
                    return new List<StoreRow> { TopSellers(), MostPlayed(), TopRated(), NewReleases(), Upcoming() };
                case "Genres":
                    return Genres.Select(g => Genre(g, Words.Say(g.LabelKey), "tag:")).ToList();
                case "Free":
                    return new List<StoreRow> { Special("freekeep", "NagiCoreTextFreeToKeep", StoreRowKind.FreeToKeep), FreeToPlay() };
                case Wishlist:
                    return new List<StoreRow> { Special("wishsale", "NagiCoreTextYourWishlistOnSale", StoreRowKind.WishlistSale), Special("wish", "NagiCoreTextYourWishlist", StoreRowKind.Wishlist) };
                default:
                    return new List<StoreRow>();
            }
        }

        // "Under C$ 13": the amount takes the symbol and marks of a price Steam gave this row, else "13 CAD".
        private static StoreRow Cheap(StoreCurrency currency)
        {
            var row = Search("cheap", Words.Say("NagiCoreTextUnder0", currency.Cheap), "specials=1",
                g => g.PriceCents > 0 && g.PriceCents <= currency.CheapCents, false);
            row.TitleFromGames = games => Words.Say("NagiCoreTextUnder0",
                currency.CheapLike(games.FirstOrDefault(g => g.PriceCents > 0 && !string.IsNullOrEmpty(g.Price))?.Price));
            return row;
        }

        private static StoreRow OnSale() => Search("sale", "NagiCoreTextOnSale", "specials=1");
        private static StoreRow TopSellers() => Search("top", "NagiCoreTextTopSellers", "filter=topsellers");
        private static StoreRow TopRated() => Search("toprated", "NagiCoreTextTopRated", "filter=topsellers", g => g.ReviewPercent >= 90 && g.Reviews >= 5000);
        private static StoreRow NewReleases() => Search("new", "NagiCoreTextNewReleases", "filter=popularnew&sort_by=Released_DESC");
        private static StoreRow Upcoming() => Search("soon", "NagiCoreTextPopularUpcoming", "filter=popularcomingsoon");
        private static StoreRow FreeToPlay() => Search("f2p", "NagiCoreTextFreeToPlay", "tags=113");
        private static StoreRow MostPlayed() => Special("mostplayed", "NagiCoreTextMostPlayed", StoreRowKind.MostPlayed);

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
        internal int[] Tracked { get; set; } = new int[0];

        internal static List<int> DisplayIds(List<int> ids, int[] tracked)
        {
            if (ids == null) return null;
            var extra = new HashSet<int>(tracked);
            return ids.Where((id, index) => index < 300 || extra.Contains(id)).Distinct().ToList();
        }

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
                    games = (await ById(DisplayIds(ids, Tracked)).ConfigureAwait(false))?.Where(g => !owned(g)).ToList();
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
            countryNameKey = countryName;
            Code = code;
            currencyNameKey = currencyName;
            CheapCents = cheapCents;
        }

        public string Country { get; }
        private readonly string countryNameKey;
        private readonly string currencyNameKey;

        public string CountryName => Words.English(countryNameKey);
        public string Code { get; }
        public string CurrencyName => Words.English(currencyNameKey);
        public long CheapCents { get; }

        public string Label => Words.Say(countryNameKey) + " · " + Words.Say(currencyNameKey);

        public string Cheap => (CheapCents / 100m).ToString("0.##", Words.Culture) + " " + Code;

        public string CheapLike(string steamPrice) =>
            (steamPrice == null ? null : StorePriceView.LikeSteamWhole(CheapCents / 100m, steamPrice)) ?? Cheap;
    }

    // Steam's price regions. "Under a price" is about ten US dollars in each currency.
    public static class StoreCurrencies
    {
        public static readonly StoreCurrency[] All =
        {
            C("US", "NagiCoreTextUnitedStates", "USD", "NagiCoreTextUSDollar", 1000), C("CA", "NagiCoreTextCanada", "CAD", "NagiCoreTextCanadianDollar", 1300),
            C("GB", "NagiCoreTextUnitedKingdom", "GBP", "NagiCoreTextBritishPound", 900), C("FR", "NagiCoreTextFrance", "EUR", "NagiCoreTextEuro", 1000), C("DE", "NagiCoreTextGermany", "EUR", "NagiCoreTextEuro", 1000),
            C("ES", "NagiCoreTextSpain", "EUR", "NagiCoreTextEuro", 1000), C("IT", "NagiCoreTextItaly", "EUR", "NagiCoreTextEuro", 1000), C("NL", "NagiCoreTextNetherlands", "EUR", "NagiCoreTextEuro", 1000),
            C("BE", "NagiCoreTextBelgium", "EUR", "NagiCoreTextEuro", 1000), C("AT", "NagiCoreTextAustria", "EUR", "NagiCoreTextEuro", 1000), C("PT", "NagiCoreTextPortugal", "EUR", "NagiCoreTextEuro", 1000),
            C("IE", "NagiCoreTextIreland", "EUR", "NagiCoreTextEuro", 1000), C("FI", "NagiCoreTextFinland", "EUR", "NagiCoreTextEuro", 1000), C("PL", "NagiCoreTextPoland", "PLN", "NagiCoreTextPolishZOty", 4000),
            C("CH", "NagiCoreTextSwitzerland", "CHF", "NagiCoreTextSwissFranc", 900), C("NO", "NagiCoreTextNorway", "NOK", "NagiCoreTextNorwegianKrone", 11000),
            C("UA", "NagiCoreTextUkraine", "UAH", "NagiCoreTextUkrainianHryvnia", 40000), C("KZ", "NagiCoreTextKazakhstan", "KZT", "NagiCoreTextKazakhstaniTenge", 500000),
            C("AU", "NagiCoreTextAustralia", "AUD", "NagiCoreTextAustralianDollar", 1500), C("NZ", "NagiCoreTextNewZealand", "NZD", "NagiCoreTextNewZealandDollar", 1600),
            C("JP", "NagiCoreTextJapan", "JPY", "NagiCoreTextJapaneseYen", 150000), C("KR", "NagiCoreTextSouthKorea", "KRW", "NagiCoreTextSouthKoreanWon", 1300000),
            C("CN", "NagiCoreTextChina", "CNY", "NagiCoreTextChineseYuan", 7000), C("HK", "NagiCoreTextHongKong", "HKD", "NagiCoreTextHongKongDollar", 7800),
            C("TW", "NagiCoreTextTaiwan", "TWD", "NagiCoreTextNewTaiwanDollar", 32000), C("SG", "NagiCoreTextSingapore", "SGD", "NagiCoreTextSingaporeDollar", 1300),
            C("MY", "NagiCoreTextMalaysia", "MYR", "NagiCoreTextMalaysianRinggit", 4500), C("TH", "NagiCoreTextThailand", "THB", "NagiCoreTextThaiBaht", 35000),
            C("ID", "NagiCoreTextIndonesia", "IDR", "NagiCoreTextIndonesianRupiah", 15000000), C("PH", "NagiCoreTextPhilippines", "PHP", "NagiCoreTextPhilippinePeso", 50000),
            C("VN", "NagiCoreTextVietnam", "VND", "NagiCoreTextVietnameseDong", 25000000), C("IN", "NagiCoreTextIndia", "INR", "NagiCoreTextIndianRupee", 80000),
            C("SA", "NagiCoreTextSaudiArabia", "SAR", "NagiCoreTextSaudiRiyal", 3700), C("AE", "NagiCoreTextUnitedArabEmirates", "AED", "NagiCoreTextUAEDirham", 3700),
            C("QA", "NagiCoreTextQatar", "QAR", "NagiCoreTextQatariRiyal", 3600), C("KW", "NagiCoreTextKuwait", "KWD", "NagiCoreTextKuwaitiDinar", 300),
            C("IL", "NagiCoreTextIsrael", "ILS", "NagiCoreTextIsraeliShekel", 3700), C("ZA", "NagiCoreTextSouthAfrica", "ZAR", "NagiCoreTextSouthAfricanRand", 18000),
            C("BR", "NagiCoreTextBrazil", "BRL", "NagiCoreTextBrazilianReal", 5000), C("MX", "NagiCoreTextMexico", "MXN", "NagiCoreTextMexicanPeso", 18000),
            C("CL", "NagiCoreTextChile", "CLP", "NagiCoreTextChileanPeso", 950000), C("CO", "NagiCoreTextColombia", "COP", "NagiCoreTextColombianPeso", 4000000),
            C("PE", "NagiCoreTextPeru", "PEN", "NagiCoreTextPeruvianSol", 3700)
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

        internal bool HasSteamId(int id) => bySteamId.ContainsKey(id);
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
