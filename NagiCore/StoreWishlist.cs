using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Nagi.Core
{
    public interface IStoreWishlistLink
    {
        bool SignedIn { get; }
        ulong SteamId { get; }
        Task<SteamWebAnswer> WebGetAsync(Func<string, string> urlFor, string what);
        Task<SteamWebAnswer> WebPostAsync(string url, IDictionary<string, string> fields, string what);
    }

    // The player's Steam wishlist through Nagi's Steam sign-in: read in the player's order and kept 10 minutes, and a
    // game added or removed. Only counts and success are logged.
    public sealed class StoreWishlist
    {
        public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);
        private const string Service = SteamWeb.Api + "IWishlistService/";

        private readonly IStoreWishlistLink link;
        private readonly Func<DateTime> now;
        private readonly object gate = new object();
        private List<int> ids;
        private ulong owner;
        private DateTime readAt;
        private Task<List<int>> reading;
        private int generation;

        public StoreWishlist(IStoreWishlistLink link, Func<DateTime> now = null)
        {
            this.link = link;
            this.now = now ?? (() => DateTime.UtcNow);
        }

        internal ulong Account => SignedIn ? link.SteamId : 0;
        internal DateTime? LastRead { get { lock (gate) return ids == null ? (DateTime?)null : readAt; } }
        internal List<int> Current
        {
            get { lock (gate) return owner == Account && ids != null && now() - readAt < Fresh ? ids.ToList() : null; }
        }

        public bool SignedIn => link.SignedIn && link.SteamId != 0;

        // Null while it isn't known.
        public bool? Has(int appId)
        {
            lock (gate) return owner == Account ? ids?.Contains(appId) : null;
        }

        public Task<List<int>> Read()
        {
            lock (gate)
            {
                if (!SignedIn) return Task.FromResult<List<int>>(null);
                if (owner != Account)
                {
                    Forget();
                    owner = Account;
                }
                if (ids != null && now() - readAt < Fresh) return Task.FromResult(ids.ToList());
                if (reading != null) return reading;
                var task = Fetch(generation);
                if (!task.IsCompleted) reading = task;
                return task;
            }
        }

        private async Task<List<int>> Fetch(int startedAt)
        {
            try
            {
                if (!SignedIn) return null;
                var steamId = link.SteamId;
                var answer = await link.WebGetAsync(token => Service + "GetWishlist/v1/?access_token=" + Uri.EscapeDataString(token) + "&steamid=" + steamId,
                    "wishlist").ConfigureAwait(false);
                if (!answer.Done) return null;
                var response = SteamWeb.At(SteamWeb.Parse(answer.Text), "response");
                if (!(SteamWeb.At(response, "items") is IList items) || Account != steamId) return null;
                var read = Ordered(items.Cast<object>());
                var total = SteamWeb.At(response, "total_count");
                var more = SteamWeb.At(response, "more_items");
                if (items.Count != read.Count ||
                    total != null && (!int.TryParse(total.ToString(), out var count) || count != read.Count) ||
                    more != null && !Equals(more, false) && more.ToString() != "0") return null;
                lock (gate)
                {
                    if (startedAt != generation) return null;
                    ids = read;
                    readAt = now();
                }

                NagiLog.Info("Store: wishlist read, " + read.Count + " games");
                return read.ToList();
            }
            finally
            {
                lock (gate)
                {
                    if (startedAt == generation) reading = null;
                }
            }
        }

        // Steam's order: the player's priorities first (1, 2, …), then the games without one (0) as Steam lists them.
        public static List<int> Parse(string json)
        {
            var items = (SteamWeb.At(SteamWeb.Parse(json), "response", "items") as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>();
            return Ordered(items);
        }

        private static List<int> Ordered(IEnumerable<object> items)
        {
            return items.Select((item, at) => new { Id = (int)SteamWeb.Number(SteamWeb.At(item, "appid")), Priority = SteamWeb.Number(SteamWeb.At(item, "priority")), At = at })
                .Where(i => i.Id > 0)
                .OrderBy(i => i.Priority == 0 ? 1 : 0).ThenBy(i => i.Priority).ThenBy(i => i.At)
                .Select(i => i.Id).Distinct().ToList();
        }

        // Adds the game, or removes it when it is there. The answer: on the wishlist now, or null when Steam refused.
        public async Task<bool?> Toggle(int appId)
        {
            if (!SignedIn) return null;
            var account = Account;
            var add = Has(appId) != true;
            var answer = await link.WebPostAsync(Service + (add ? "AddToWishlist" : "RemoveFromWishlist") + "/v1/",
                new Dictionary<string, string> { { "appid", appId.ToString(System.Globalization.CultureInfo.InvariantCulture) } }, "wishlist change").ConfigureAwait(false);
            if (!answer.Done || account != Account)
            {
                NagiLog.Info("Store: wishlist change refused (HTTP " + answer.Status + ", result " + answer.Result + ")");
                return null;
            }

            lock (gate)
            {
                if (ids != null)
                {
                    generation++;
                    reading = null;
                    ids.Remove(appId);
                    if (add) ids.Add(appId);
                }
            }

            NagiLog.Info("Store: wishlist " + (add ? "added" : "removed") + " a game");
            return add;
        }

        public void Forget()
        {
            lock (gate)
            {
                generation++;
                ids = null;
                reading = null;
            }
        }
    }
}
