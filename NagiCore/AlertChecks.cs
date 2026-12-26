using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Nagi.Core
{
    internal sealed class AlertRotation
    {
        private readonly Dictionary<int, DateTime> due = new Dictionary<int, DateTime>();
        private DateTime next;

        internal List<int> Take(IEnumerable<int> ids, DateTime now)
        {
            if (now < next) return new List<int>();
            var batch = ids.Where(id => !due.ContainsKey(id) || due[id] <= now)
                .OrderBy(id => due.TryGetValue(id, out var time) ? time : DateTime.MinValue).Take(10).ToList();
            if (batch.Count > 0) next = now.AddMinutes(1);
            foreach (var id in batch) due[id] = now.AddMinutes(5);
            return batch;
        }

        internal void Set(int id, DateTime until) => due[id] = until;
        internal void Reset() => due.Clear();
    }

    internal sealed class AlertChecks
    {
        private readonly StoreClient client;
        private readonly StorePrices prices;
        private readonly StoreShops shops;

        internal AlertChecks(StoreClient client, StorePrices prices, StoreShops shops)
        {
            this.client = client;
            this.prices = prices;
            this.shops = shops;
        }

        internal async Task<List<StoreGame>> Fetch(List<int> ids, StoreCurrency region, Func<bool> cancelled)
        {
            var games = await client.Items(ids, region.Country).ConfigureAwait(false);
            if (cancelled()) return null;
            if (prices.HasKey && !prices.KeyRefused && !prices.Budget.Paused)
                await prices.Badges(ids, region).ConfigureAwait(false);
            else if (region.Code == "USD")
                foreach (var id in ids)
                {
                    if (cancelled()) return null;
                    await prices.Check(id, region).ConfigureAwait(false);
                }
            return games;
        }

        internal List<PriceOffer> Offers(StoreGame game, StoreCurrency region)
        {
            var check = prices.Cached(game.AppId, region, out var until);
            var list = shops.Cached(game.AppId, region.Country, out var shopUntil);
            return Collect(game, region, check, until, list, shopUntil);
        }

        internal static List<PriceOffer> Collect(StoreGame game, StoreCurrency region, PriceCheck check,
            DateTime until, ShopList shops, DateTime shopUntil)
        {
            var offers = new List<PriceOffer>();
            void Add(AlertShop kind, string source, decimal? amount, DateTime expiry, DateTime? end = null)
            {
                if (amount == null) return;
                offers.Add(new PriceOffer
                {
                    Kind = kind, Source = source, Amount = amount.Value, Currency = region.Code, Country = region.Country,
                    Until = end < expiry ? end.Value : expiry, Free = kind == AlertShop.Steam && game.IsFree
                });
            }

            Add(AlertShop.Steam, "Steam", game.IsFree ? 0 : game.PriceCents / 100m, game.FreshUntil, game.SaleEnds?.ToUniversalTime());
            if (shops != null)
                foreach (var shop in shops.Offers.Where(s => s.Currency == region.Code))
                    Add(AlertShop.Official, shop.Shop, shop.Price, shopUntil, shop.Ends);
            if (check?.SameCurrency(region) == true)
            {
                var source = check.Source == PriceSource.GgDeals ? "GG.deals" : "CheapShark";
                Add(AlertShop.Official, source, check.BestRetail, until);
                Add(AlertShop.Keyshop, "key:" + source, check.BestKeyshop, until);
            }
            return offers;
        }
    }
}
