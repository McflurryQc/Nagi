using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace Nagi.Core
{
    // The price check's data: GG.deals with the player's own key (official stores, keyshops, historical lows, in the
    // region of the Store's currency), CheapShark without one or while GG.deals refuses the key or is paused (official
    // stores only, US dollars). Kept an hour per game and currency. The key is never logged: it travels in GG.deals'
    // query string, so neither the address nor a failure's message is written anywhere.
    public sealed class StorePrices
    {
        private const string GgApi = "https://api.gg.deals/v1/prices/by-steam-app-id/";
        private const string CheapShark = "https://www.cheapshark.com/api/1.0/";
        private const int Batch = 100;

        private readonly Func<WebAsk, Task<WebAnswer>> web;
        private readonly Func<string> key;
        private readonly Func<DateTime> now;
        private readonly PriceCache<PriceCheck> cache;
        private readonly Dictionary<string, Task<PriceCheck>> asking = new Dictionary<string, Task<PriceCheck>>();
        private readonly HashSet<string> logged = new HashSet<string>();
        private string refusedKey;

        public StorePrices(Func<WebAsk, Task<WebAnswer>> web, Func<string> key, Func<DateTime> now = null)
        {
            this.web = web;
            this.key = key;
            this.now = now ?? (() => DateTime.UtcNow);
            cache = new PriceCache<PriceCheck>(this.now);
            Budget = new PriceBudget(this.now);
        }

        public event Action KeyRefusedChanged;

        public PriceBudget Budget { get; }

        public bool HasKey => !string.IsNullOrEmpty(key());

        public bool KeyRefused
        {
            get
            {
                var current = key();
                return !string.IsNullOrEmpty(current) && current == refusedKey;
            }
        }

        public void Forget()
        {
            cache.Clear();
            lock (asking) asking.Clear();
        }

        internal PriceCheck Cached(int id, StoreCurrency currency, out DateTime until)
        {
            var gg = "gg|" + id + "|" + currency.Country;
            if (cache.TryGet(gg, out var result, out until)) return result;
            cache.TryGet("cs|" + id + "|USD", out result, out until);
            return result;
        }

        // The page's check: null when no source knows the game or none can be reached.
        public Task<PriceCheck> Check(int appId, StoreCurrency currency)
        {
            var useGg = HasKey && !KeyRefused && !Budget.Paused;
            var name = (useGg ? "gg|" : "cs|") + appId + "|" + (useGg ? currency.Country : "USD");
            if (cache.TryGet(name, out var kept)) return Task.FromResult(kept);
            lock (asking)
            {
                if (asking.TryGetValue(name, out var running)) return running;
                var task = Ask(appId, currency, useGg);
                if (task.IsCompleted) return task;
                asking[name] = task;
                task.ContinueWith(_ =>
                {
                    lock (asking) asking.Remove(name);
                }, TaskContinuationOptions.ExecuteSynchronously);
                return task;
            }
        }

        // Wishlist marks: GG.deals only, in batches, and only while the budget leaves room for pages.
        public async Task<Dictionary<int, PriceCheck>> Badges(IList<int> appIds, StoreCurrency currency)
        {
            var found = new Dictionary<int, PriceCheck>();
            if (!HasKey || KeyRefused) return found;
            var missing = new List<int>();
            foreach (var id in appIds.Distinct())
            {
                if (cache.TryGet("gg|" + id + "|" + currency.Country, out var kept)) found[id] = kept;
                else missing.Add(id);
            }

            for (var start = 0; start < missing.Count; start += Batch)
            {
                var ids = missing.Skip(start).Take(Batch).ToList();
                var pending = new Dictionary<int, TaskCompletionSource<PriceCheck>>();
                var shared = new Dictionary<int, Task<PriceCheck>>();
                string Name(int id) => "gg|" + id + "|" + currency.Country;
                lock (asking)
                {
                    if (!Budget.Allows(PricePriority.Badge, ids.Count)) break;
                    foreach (var id in ids)
                    {
                        if (cache.TryGet(Name(id), out var kept)) found[id] = kept;
                        else if (asking.TryGetValue(Name(id), out var request)) shared[id] = request;
                        else
                        {
                            pending[id] = new TaskCompletionSource<PriceCheck>(TaskCreationOptions.RunContinuationsAsynchronously);
                            asking[Name(id)] = pending[id].Task;
                        }
                    }
                }
                try
                {
                    if (pending.Count > 0)
                    {
                        var answer = await AskGg(pending.Keys.ToList(), currency).ConfigureAwait(false);
                        if (answer == null) break;
                        foreach (var id in pending.Keys)
                        {
                            answer.TryGetValue(id, out var check);
                            cache.Put(Name(id), check);
                            found[id] = check;
                        }
                    }
                }
                finally
                {
                    lock (asking)
                        foreach (var pair in pending)
                        {
                            var name = Name(pair.Key);
                            if (asking.TryGetValue(name, out var active) && active == pair.Value.Task) asking.Remove(name);
                            found.TryGetValue(pair.Key, out var result);
                            pair.Value.SetResult(result);
                        }
                }
                foreach (var pair in shared) found[pair.Key] = await pair.Value.ConfigureAwait(false);
            }

            return found;
        }

        public async Task<KeyCheck> CheckKey(string candidate, string country)
        {
            try
            {
                Budget.Spend(1);
                var answer = await web(new WebAsk { Url = GgAddress(new[] { 730 }, candidate, country) }).ConfigureAwait(false);
                Budget.Read(answer);
                if (Refuses(answer) || answer.Status == 400) return KeyCheck.Refused;
                return answer.Ok && Equals(SteamWeb.At(SteamWeb.Parse(answer.Body), "success"), true) ? KeyCheck.Accepted : KeyCheck.Unreachable;
            }
            catch (Exception error)
            {
                Log("Store prices: GG.deals key check failed (" + error.GetType().Name + ")");
                return KeyCheck.Unreachable;
            }
        }

        private async Task<PriceCheck> Ask(int appId, StoreCurrency currency, bool useGg)
        {
            if (useGg && Budget.Allows(PricePriority.Page, 1))
            {
                var answer = await AskGg(new[] { appId }, currency).ConfigureAwait(false);
                if (answer != null)
                {
                    answer.TryGetValue(appId, out var check);
                    cache.Put("gg|" + appId + "|" + currency.Country, check);
                    return check;
                }
            }

            var cheap = await AskCheapShark(appId).ConfigureAwait(false);
            if (cheap.Key) cache.Put("cs|" + appId + "|USD", cheap.Value);
            return cheap.Value;
        }

        // Null when GG.deals can't answer for now (unreachable, refused, paused): the caller falls back to CheapShark.
        private async Task<Dictionary<int, PriceCheck>> AskGg(IList<int> appIds, StoreCurrency currency)
        {
            var used = key();
            WebAnswer answer;
            try
            {
                Budget.Spend(appIds.Count);
                answer = await web(new WebAsk { Url = GgAddress(appIds, used, currency.Country) }).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                Log("Store prices: GG.deals unreachable (" + error.GetType().Name + ")");
                return null;
            }

            Budget.Read(answer);
            var root = SteamWeb.Parse(answer.Body);
            var status = answer.Ok ? Convert.ToString(SteamWeb.At(root, "data", "status"), CultureInfo.InvariantCulture) : answer.Status.ToString(CultureInfo.InvariantCulture);
            if (answer.Status == 429 || status == "429")
            {
                Budget.Pause(answer);
                Log("Store prices: GG.deals limit reached, paused until " + Budget.PausedUntil.ToString("HH:mm", CultureInfo.InvariantCulture) + " UTC");
                return null;
            }

            if (Refuses(answer))
            {
                refusedKey = used;
                NagiLog.Info("Store prices: GG.deals did not accept the key");
                KeyRefusedChanged?.Invoke();
                return null;
            }

            if (!answer.Ok || !Equals(SteamWeb.At(root, "success"), true))
            {
                Log("Store prices: GG.deals answered " + (answer.Ok ? "without success" : answer.Status.ToString(CultureInfo.InvariantCulture)));
                return null;
            }

            return ReadGg(root);
        }

        public static Dictionary<int, PriceCheck> ReadGg(object root)
        {
            var found = new Dictionary<int, PriceCheck>();
            if (!(SteamWeb.At(root, "data") is Dictionary<string, object> games)) return found;
            foreach (var pair in games)
            {
                var prices = SteamWeb.At(pair.Value, "prices");
                if (prices == null || !int.TryParse(pair.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
                var check = new PriceCheck
                {
                    Source = PriceSource.GgDeals,
                    Currency = Convert.ToString(SteamWeb.At(prices, "currency"), CultureInfo.InvariantCulture),
                    BestRetail = PriceVerdicts.Amount(SteamWeb.At(prices, "currentRetail")),
                    LowRetail = PriceVerdicts.Amount(SteamWeb.At(prices, "historicalRetail")),
                    BestKeyshop = PriceVerdicts.Amount(SteamWeb.At(prices, "currentKeyshops")),
                    LowKeyshop = PriceVerdicts.Amount(SteamWeb.At(prices, "historicalKeyshops")),
                    Url = Convert.ToString(SteamWeb.At(pair.Value, "url"), CultureInfo.InvariantCulture)
                };
                if (check.HasPrices) found[id] = check;
            }

            return found;
        }

        // Key: whether CheapShark answered (an unknown game is an answer). Steam's own deal is not "elsewhere".
        private async Task<KeyValuePair<bool, PriceCheck>> AskCheapShark(int appId)
        {
            try
            {
                var lookup = await web(new WebAsk { Url = CheapShark + "games?steamAppID=" + appId }).ConfigureAwait(false);
                if (!lookup.Ok) return Failed("CheapShark answered " + lookup.Status);
                var first = (SteamWeb.Parse(lookup.Body) as IEnumerable)?.Cast<object>().FirstOrDefault();
                var gameId = Convert.ToString(SteamWeb.At(first, "gameID"), CultureInfo.InvariantCulture);
                if (string.IsNullOrEmpty(gameId)) return new KeyValuePair<bool, PriceCheck>(true, null);
                var info = await web(new WebAsk { Url = CheapShark + "games?id=" + Uri.EscapeDataString(gameId) }).ConfigureAwait(false);
                if (!info.Ok) return Failed("CheapShark answered " + info.Status);
                var check = ReadCheapShark(SteamWeb.Parse(info.Body));
                return new KeyValuePair<bool, PriceCheck>(true, check);
            }
            catch (Exception error)
            {
                return Failed("CheapShark unreachable (" + error.GetType().Name + ")");
            }
        }

        public static PriceCheck ReadCheapShark(object info)
        {
            var best = ((SteamWeb.At(info, "deals") as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>())
                .Where(d => Convert.ToString(SteamWeb.At(d, "storeID"), CultureInfo.InvariantCulture) != "1")
                .Select(d => new { Deal = Convert.ToString(SteamWeb.At(d, "dealID"), CultureInfo.InvariantCulture), Price = PriceVerdicts.Amount(SteamWeb.At(d, "price")) })
                .Where(d => d.Price.HasValue)
                .OrderBy(d => d.Price.Value)
                .FirstOrDefault();
            var check = new PriceCheck
            {
                Source = PriceSource.CheapShark,
                Currency = "USD",
                BestRetail = best?.Price,
                LowRetail = PriceVerdicts.Amount(SteamWeb.At(info, "cheapestPriceEver", "price")),
                Url = string.IsNullOrEmpty(best?.Deal) ? null : "https://www.cheapshark.com/redirect?dealID=" + Uri.EscapeDataString(WebUtility.UrlDecode(best.Deal))
            };
            return check.HasPrices ? check : null;
        }

        private KeyValuePair<bool, PriceCheck> Failed(string message)
        {
            Log("Store prices: " + message);
            return new KeyValuePair<bool, PriceCheck>(false, null);
        }

        private static bool Refuses(WebAnswer answer)
        {
            if (answer.Status == 401 || answer.Status == 403) return true;
            var status = Convert.ToString(SteamWeb.At(SteamWeb.Parse(answer.Body), "data", "status"), CultureInfo.InvariantCulture);
            return status == "401" || status == "403";
        }

        private static string GgAddress(IEnumerable<int> appIds, string ggKey, string country) =>
            GgApi + "?ids=" + string.Join(",", appIds.Select(i => i.ToString(CultureInfo.InvariantCulture))) + "&key=" + Uri.EscapeDataString(ggKey ?? "") +
            "&region=" + PriceVerdicts.GgDealsRegion(country);

        private void Log(string message)
        {
            bool first;
            lock (logged) first = logged.Add(message);
            if (first) NagiLog.Info(message);
        }
    }
}
