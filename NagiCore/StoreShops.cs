using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace Nagi.Core
{
    public enum ShopSource { IsThereAnyDeal, CheapShark }

    public sealed class ShopOffer
    {
        public string Shop { get; set; }
        public decimal Price { get; set; }
        public string Currency { get; set; }
        public decimal? Regular { get; set; }
        public int Cut { get; set; }
        public string Voucher { get; set; }
        public string Url { get; set; }
        public DateTime? Ends { get; set; }
        public bool HistoricalLow { get; set; }
        public bool ShopLow { get; set; }
        public List<string> Drm { get; } = new List<string>();
        public List<string> Platforms { get; } = new List<string>();
    }

    public sealed class ShopList
    {
        public ShopSource Source { get; set; }
        public List<ShopOffer> Offers { get; set; } = new List<ShopOffer>();
    }

    // Every official shop's price for the All prices screen: IsThereAnyDeal with the player's own key (in the Store's
    // country, with DRM, platforms, vouchers and end dates), CheapShark without one or while IsThereAnyDeal refuses the key
    // or is paused. Asked only when the screen opens, kept an hour. The key goes in a header, never in an address.
    public sealed class StoreShops
    {
        private const string Itad = "https://api.isthereanydeal.com/";
        private const string CheapShark = "https://www.cheapshark.com/api/1.0/";

        private readonly Func<WebAsk, Task<WebAnswer>> web;
        private readonly Func<string> key;
        private readonly Func<DateTime> now;
        private readonly PriceCache<ShopList> cache;
        private Dictionary<string, string> shopNames;
        private string refusedKey;
        private DateTime pausedUntil;

        public StoreShops(Func<WebAsk, Task<WebAnswer>> web, Func<string> key, Func<DateTime> now = null)
        {
            this.web = web;
            this.key = key;
            this.now = now ?? (() => DateTime.UtcNow);
            cache = new PriceCache<ShopList>(this.now);
        }

        public event Action KeyRefusedChanged;

        public bool HasKey => !string.IsNullOrEmpty(key());

        public bool KeyRefused
        {
            get
            {
                var current = key();
                return !string.IsNullOrEmpty(current) && current == refusedKey;
            }
        }

        public void Forget() => cache.Clear();

        internal ShopList Cached(int id, string country, out DateTime until)
        {
            if (cache.TryGet("itad|" + country + "|" + id, out var list, out until)) return list;
            cache.TryGet("cs|" + id, out list, out until);
            return list;
        }

        // Null when no shop list can be found.
        public async Task<ShopList> Shops(int appId, string country)
        {
            var useItad = HasKey && !KeyRefused && now() >= pausedUntil;
            var name = (useItad ? "itad|" + country : "cs") + "|" + appId;
            if (cache.TryGet(name, out var kept)) return kept;
            if (useItad)
            {
                var answer = await AskItad(appId, country).ConfigureAwait(false);
                if (answer.Key)
                {
                    cache.Put(name, answer.Value);
                    return answer.Value;
                }
            }

            var cheap = await AskCheapShark(appId).ConfigureAwait(false);
            if (cheap.Key) cache.Put("cs|" + appId, cheap.Value);
            return cheap.Value;
        }

        public async Task<KeyCheck> CheckKey(string candidate)
        {
            try
            {
                var answer = await web(new WebAsk { Url = Itad + "games/lookup/v1?appid=730", ApiKey = candidate }).ConfigureAwait(false);
                if (answer.Status == 400 || answer.Status == 401 || answer.Status == 403) return KeyCheck.Refused;
                return answer.Ok ? KeyCheck.Accepted : KeyCheck.Unreachable;
            }
            catch (Exception error)
            {
                NagiLog.Info("Store shops: IsThereAnyDeal key check failed (" + error.GetType().Name + ")");
                return KeyCheck.Unreachable;
            }
        }

        // Key: whether IsThereAnyDeal answered for the game (not knowing it is an answer).
        private async Task<KeyValuePair<bool, ShopList>> AskItad(int appId, string country)
        {
            var used = key();
            try
            {
                var lookup = await web(new WebAsk { Url = Itad + "games/lookup/v1?appid=" + appId, ApiKey = used }).ConfigureAwait(false);
                if (!Usable(lookup, used)) return new KeyValuePair<bool, ShopList>(false, null);
                var found = SteamWeb.Parse(lookup.Body);
                var id = Convert.ToString(SteamWeb.At(found, "game", "id"), CultureInfo.InvariantCulture);
                if (!Equals(SteamWeb.At(found, "found"), true) || string.IsNullOrEmpty(id)) return new KeyValuePair<bool, ShopList>(true, null);
                var prices = await web(new WebAsk
                {
                    Method = "POST",
                    Url = Itad + "games/prices/v3?country=" + Uri.EscapeDataString((country ?? "US").ToUpperInvariant()) + "&vouchers=true",
                    Body = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new[] { id }),
                    ApiKey = used
                }).ConfigureAwait(false);
                if (!Usable(prices, used)) return new KeyValuePair<bool, ShopList>(false, null);
                var list = ReadItad(SteamWeb.Parse(prices.Body));
                NagiLog.Info("Store shops: IsThereAnyDeal answered, " + (list == null ? "no shops" : list.Offers.Count + " shops"));
                return new KeyValuePair<bool, ShopList>(true, list);
            }
            catch (Exception error)
            {
                NagiLog.Info("Store shops: IsThereAnyDeal unreachable (" + error.GetType().Name + "); CheapShark instead");
                return new KeyValuePair<bool, ShopList>(false, null);
            }
        }

        private bool Usable(WebAnswer answer, string used)
        {
            if (answer.Ok) return true;
            if (answer.Status == 401 || answer.Status == 403)
            {
                refusedKey = used;
                NagiLog.Info("Store shops: IsThereAnyDeal did not accept the key; CheapShark instead");
                KeyRefusedChanged?.Invoke();
            }
            else if (answer.Status == 429)
            {
                var at = now();
                var until = PriceWeb.ResetTime(answer, at, "Retry-After") ?? at.AddMinutes(5);
                pausedUntil = until > at.AddHours(1) ? at.AddHours(1) : until;
                NagiLog.Info("Store shops: IsThereAnyDeal limit reached; CheapShark until " + pausedUntil.ToString("HH:mm", CultureInfo.InvariantCulture) + " UTC");
            }
            else
            {
                NagiLog.Info("Store shops: IsThereAnyDeal answered " + answer.Status + "; CheapShark instead");
            }

            return false;
        }

        public static ShopList ReadItad(object answer)
        {
            var game = (answer as IEnumerable)?.Cast<object>().FirstOrDefault();
            if (game == null) return null;
            var list = new ShopList { Source = ShopSource.IsThereAnyDeal };
            foreach (var deal in Items(SteamWeb.At(game, "deals")))
            {
                var price = PriceVerdicts.Amount(SteamWeb.At(deal, "price", "amount"));
                if (!price.HasValue) continue;
                var offer = new ShopOffer
                {
                    Shop = Text(SteamWeb.At(deal, "shop", "name")),
                    Price = price.Value,
                    Currency = Text(SteamWeb.At(deal, "price", "currency")),
                    Regular = PriceVerdicts.Amount(SteamWeb.At(deal, "regular", "amount")),
                    Cut = (int)(PriceVerdicts.Amount(SteamWeb.At(deal, "cut")) ?? 0),
                    Voucher = SteamWeb.At(deal, "voucher") as string,
                    Url = Text(SteamWeb.At(deal, "url"))
                };
                var flag = SteamWeb.At(deal, "flag") as string;
                offer.HistoricalLow = flag == "H" || flag == "N";
                offer.ShopLow = flag == "S";
                offer.Drm.AddRange(Items(SteamWeb.At(deal, "drm")).Select(d => SteamWeb.At(d, "name") as string).Where(n => !string.IsNullOrEmpty(n)));
                offer.Platforms.AddRange(Items(SteamWeb.At(deal, "platforms")).Select(d => SteamWeb.At(d, "name") as string).Where(n => !string.IsNullOrEmpty(n)));
                if (DateTime.TryParse(SteamWeb.At(deal, "expiry") as string, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var ends)) offer.Ends = ends;
                list.Offers.Add(offer);
            }

            list.Offers = list.Offers.OrderBy(o => o.Price).ToList();
            return list;
        }

        private async Task<KeyValuePair<bool, ShopList>> AskCheapShark(int appId)
        {
            try
            {
                var lookup = await web(new WebAsk { Url = CheapShark + "games?steamAppID=" + appId }).ConfigureAwait(false);
                if (!lookup.Ok) return Failed("CheapShark answered " + lookup.Status);
                var gameId = Text(SteamWeb.At(Items(SteamWeb.Parse(lookup.Body)).FirstOrDefault(), "gameID"));
                if (string.IsNullOrEmpty(gameId)) return new KeyValuePair<bool, ShopList>(true, new ShopList { Source = ShopSource.CheapShark });
                var info = await web(new WebAsk { Url = CheapShark + "games?id=" + Uri.EscapeDataString(gameId) }).ConfigureAwait(false);
                if (!info.Ok) return Failed("CheapShark answered " + info.Status);
                if (shopNames == null)
                {
                    var stores = await web(new WebAsk { Url = CheapShark + "stores" }).ConfigureAwait(false);
                    if (stores.Ok) shopNames = Items(SteamWeb.Parse(stores.Body)).ToDictionary(s => Text(SteamWeb.At(s, "storeID")), s => Text(SteamWeb.At(s, "storeName")));
                }

                return new KeyValuePair<bool, ShopList>(true, ReadCheapShark(SteamWeb.Parse(info.Body), shopNames));
            }
            catch (Exception error)
            {
                return Failed("CheapShark unreachable (" + error.GetType().Name + ")");
            }
        }

        public static ShopList ReadCheapShark(object info, IDictionary<string, string> names)
        {
            var low = PriceVerdicts.Amount(SteamWeb.At(info, "cheapestPriceEver", "price"));
            var list = new ShopList { Source = ShopSource.CheapShark };
            foreach (var deal in Items(SteamWeb.At(info, "deals")))
            {
                var price = PriceVerdicts.Amount(SteamWeb.At(deal, "price"));
                if (!price.HasValue) continue;
                var storeId = Text(SteamWeb.At(deal, "storeID"));
                var dealId = Text(SteamWeb.At(deal, "dealID"));
                list.Offers.Add(new ShopOffer
                {
                    Shop = names != null && names.TryGetValue(storeId, out var shop) ? shop : "Store " + storeId,
                    Price = price.Value,
                    Currency = "USD",
                    Regular = PriceVerdicts.Amount(SteamWeb.At(deal, "retailPrice")),
                    Cut = (int)Math.Round(PriceVerdicts.Amount(SteamWeb.At(deal, "savings")) ?? 0, MidpointRounding.AwayFromZero),
                    Url = string.IsNullOrEmpty(dealId) ? null : "https://www.cheapshark.com/redirect?dealID=" + Uri.EscapeDataString(WebUtility.UrlDecode(dealId)),
                    HistoricalLow = low.HasValue && price.Value <= low.Value
                });
            }

            if (list.Offers.Count == 0) return null;
            list.Offers = list.Offers.OrderBy(o => o.Price).ToList();
            return list;
        }

        private static KeyValuePair<bool, ShopList> Failed(string message)
        {
            NagiLog.Info("Store shops: " + message);
            return new KeyValuePair<bool, ShopList>(false, null);
        }

        private static IEnumerable<object> Items(object node) => (node as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>();

        private static string Text(object value) => Convert.ToString(value, CultureInfo.InvariantCulture);
    }
}
