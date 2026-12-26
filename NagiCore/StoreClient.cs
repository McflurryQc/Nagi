using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace Nagi.Core
{
    public sealed class StoreBusyException : Exception
    {
        public StoreBusyException() : base("Steam is busy (429)")
        {
        }
    }

    public sealed class StorePageResult
    {
        public StorePageResult(List<StoreGame> games, bool more)
        {
            Games = games;
            More = more;
        }

        public List<StoreGame> Games { get; }

        public bool More { get; }
    }

    // Steam's public store, no account or key. Every call is off the UI thread and returns null when Steam can't be
    // reached or answers something unreadable; a repeated address within 30 minutes is answered from memory, so rows
    // built on the same search (On sale, Deep discounts, Best reviewed on sale) cost one request.
    public sealed class StoreClient
    {
        public const int PageSize = 25;
        public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(30);

        // Steam answers 429 when a tab asks too much at once and lets Nagi in again after a short wait.
        private static readonly TimeSpan[] BusyWaits = { TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30) };

        private readonly Func<string, Task<string>> get;
        private readonly Func<DateTime> now;
        private readonly Func<TimeSpan, Task> wait;
        private readonly Dictionary<string, Tuple<DateTime, string>> answers = new Dictionary<string, Tuple<DateTime, string>>();
        private readonly Dictionary<string, Task<string>> itemRequests = new Dictionary<string, Task<string>>();
        private readonly Dictionary<int, string> pictures = new Dictionary<int, string>();
        private readonly HashSet<string> logged = new HashSet<string>();

        public StoreClient(Func<string, Task<string>> get, Func<DateTime> now = null, Func<TimeSpan, Task> wait = null)
        {
            this.get = get;
            this.now = now ?? (() => DateTime.UtcNow);
            this.wait = wait ?? Task.Delay;
        }

        public static StoreClient Web(string version)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Nagi/" + version);
            return new StoreClient(async url =>
            {
                using (var answer = await http.GetAsync(url).ConfigureAwait(false))
                {
                    if ((int)answer.StatusCode == 429) throw new StoreBusyException();
                    answer.EnsureSuccessStatusCode();
                    return await answer.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            });
        }

        public async Task<StorePageResult> Search(string query, int page, string country, string what = null)
        {
            var json = await Get("https://store.steampowered.com/search/results/?query&infinite=1&category1=998&l=english&cc=" + country +
                                 "&count=" + PageSize + "&start=" + page * PageSize + "&" + query, what ?? "search " + query).ConfigureAwait(false);
            if (json == null) return null;
            var games = SteamSearchPage.Parse(json, out var more);
            await AddPictures(games, country).ConfigureAwait(false);
            return new StorePageResult(games, more);
        }

        public async Task<List<StoreGame>> Items(IList<int> ids, string country, bool reviews = false, IReadOnlyCollection<int> kinds = null)
        {
            var games = new List<StoreGame>();
            for (var at = 0; at < ids.Count; at += 50)
            {
                var batch = ids.Skip(at).Take(50).ToList();
                var input = "{\"ids\":[" + string.Join(",", batch.Select(id => "{\"appid\":" + id + "}")) + "],\"context\":{\"language\":\"english\",\"country_code\":\"" +
                            country + "\"},\"data_request\":{\"include_assets\":true,\"include_release\":true,\"include_all_purchase_options\":true" +
                            (reviews ? ",\"include_reviews\":true" : "") + "}}";
                var url = "https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json=" + Uri.EscapeDataString(input);
                var json = await SharedItems(url).ConfigureAwait(false);
                if (json == null) return at == 0 ? null : games;
                var parsed = StoreItems.Read(json, kinds);
                if (parsed == null)
                {
                    if (kinds == null) continue;
                    DropAnswer(url, json);
                    return at == 0 ? null : games;
                }

                lock (answers)
                    if (answers.TryGetValue(url, out var stamp) && ReferenceEquals(stamp.Item2, json))
                        foreach (var item in parsed) item.FreshUntil = stamp.Item1 + Fresh;
                var byId = parsed.ToDictionary(g => g.AppId);
                foreach (var id in batch)
                {
                    if (!byId.TryGetValue(id, out var game)) continue;
                    games.Add(game);
                    lock (pictures) pictures[id] = game.Picture;
                }
            }

            return games;
        }

        public async Task<List<int>> FeaturedIds(string country)
        {
            var root = SteamWeb.Parse(await Get("https://store.steampowered.com/api/featuredcategories?l=english&cc=" + country, "featured").ConfigureAwait(false));
            if (root == null) return null;
            var ids = new List<int>();
            if (root is Dictionary<string, object> categories)
            {
                foreach (var category in categories.Values.Where(c => SteamWeb.At(c, "id") as string == "cat_dailydeal")) AddIds(ids, SteamWeb.At(category, "items"));
            }

            AddIds(ids, SteamWeb.At(root, "specials", "items"));
            return ids;
        }

        public async Task<List<int>> MostPlayedIds()
        {
            var ranks = SteamWeb.At(SteamWeb.Parse(await Get(SteamWeb.Api + "ISteamChartsService/GetMostPlayedGames/v1/", "most played").ConfigureAwait(false)), "response", "ranks");
            return (ranks as IEnumerable)?.Cast<object>().Select(r => (int)SteamWeb.Number(SteamWeb.At(r, "appid"))).Where(id => id > 0).Distinct().ToList();
        }

        // Steam's search can't find games free to keep for a while; CheapShark lists Steam's deals at 0, and Steam prices
        // them again.
        public async Task<List<int>> FreeToKeepIds()
        {
            var deals = SteamWeb.Parse(await Get("https://www.cheapshark.com/api/1.0/deals?storeID=1&upperPrice=0&pageSize=30", "free to keep").ConfigureAwait(false));
            return (deals as IEnumerable)?.Cast<object>()
                .Where(d => decimal.TryParse(SteamWeb.At(d, "normalPrice") as string, NumberStyles.Number, CultureInfo.InvariantCulture, out var normal) && normal > 0)
                .Select(d => int.TryParse(SteamWeb.At(d, "steamAppID") as string, out var id) ? id : 0).Where(id => id > 0).Distinct().ToList();
        }

        public Task<StoreDetails> Details(int appId, string country) => Details(appId, country, refresh: false);

        internal async Task<StoreDetails> Details(int appId, string country, bool refresh)
        {
            var json = await Get(DetailsUrl(appId, country), "details", refresh).ConfigureAwait(false);
            return json == null ? null : StoreDetails.Parse(json, appId);
        }

        // From the same answer as Details, so the game's Store page reuses it.
        public async Task<IReadOnlyList<int>> DlcIds(int appId, string country)
        {
            var url = DetailsUrl(appId, country);
            var json = await Get(url, "details").ConfigureAwait(false);
            if (json == null) return null;
            var listed = StoreDetails.ParseDlc(json, appId);
            if (listed == null) DropAnswer(url, json);
            return listed;
        }

        private static string DetailsUrl(int appId, string country) =>
            "https://store.steampowered.com/api/appdetails?l=english&cc=" + country + "&appids=" + appId;

        private async Task AddPictures(List<StoreGame> games, string country)
        {
            var missing = new List<int>();
            lock (pictures)
            {
                foreach (var game in games)
                {
                    if (pictures.TryGetValue(game.AppId, out var picture)) game.Picture = picture;
                    else missing.Add(game.AppId);
                }
            }

            if (missing.Count == 0) return;
            var items = await Items(missing, country).ConfigureAwait(false);
            if (items == null) return;
            var byId = items.ToDictionary(g => g.AppId);
            foreach (var game in games.Where(g => g.Picture == null && byId.ContainsKey(g.AppId)))
            {
                var item = byId[game.AppId];
                game.Picture = item.Picture;
                if (game.SaleEnds == null) game.SaleEnds = item.SaleEnds;
            }
        }

        private static void AddIds(List<int> ids, object items)
        {
            if (!(items is IEnumerable list)) return;
            foreach (var item in list)
            {
                var id = (int)SteamWeb.Number(SteamWeb.At(item, "id"));
                if (id > 0 && SteamWeb.Number(SteamWeb.At(item, "type")) == 0 && !ids.Contains(id)) ids.Add(id);
            }
        }

        private Task<string> SharedItems(string url)
        {
            lock (itemRequests)
            {
                if (itemRequests.TryGetValue(url, out var current)) return current;
                var request = Get(url, "items");
                if (request.IsCompleted) return request;
                itemRequests[url] = request;
                request.ContinueWith(_ =>
                {
                    lock (itemRequests) itemRequests.Remove(url);
                }, TaskContinuationOptions.ExecuteSynchronously);
                return request;
            }
        }

        private async Task<string> Get(string url, string what, bool refresh = false)
        {
            lock (answers)
            {
                if (!refresh && answers.TryGetValue(url, out var kept) && now() - kept.Item1 < Fresh) return kept.Item2;
            }

            try
            {
                string text;
                for (var attempt = 0; ; attempt++)
                {
                    try
                    {
                        text = await get(url).ConfigureAwait(false);
                        break;
                    }
                    catch (StoreBusyException) when (attempt < BusyWaits.Length)
                    {
                    }

                    await wait(BusyWaits[attempt]).ConfigureAwait(false);
                }

                lock (answers) answers[url] = Tuple.Create(now(), text);
                return text;
            }
            catch (Exception error)
            {
                var message = "Store: " + what + " failed: " + error.GetBaseException().Message;
                bool first;
                lock (logged) first = logged.Add(message);
                if (first) NagiLog.Info(message);
                return null;
            }
        }

        private void DropAnswer(string url, string json)
        {
            lock (answers)
                if (answers.TryGetValue(url, out var kept) && ReferenceEquals(kept.Item2, json)) answers.Remove(url);
        }

        public void Forget()
        {
            lock (answers) answers.Clear();
        }
    }
}
