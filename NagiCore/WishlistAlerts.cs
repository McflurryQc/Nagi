using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed class WishlistAlerts
    {
        private readonly StoreWishlist wishlist;
        private readonly Func<string> folder;
        private readonly Func<StoreCurrency> currency;
        private readonly Func<bool> keyshops;
        private readonly Func<bool> playing;
        private readonly Func<bool> canShow;
        private readonly Func<StoreGame, bool> owned;
        private readonly AlertChecks checks;
        private readonly AlertRotation rotation = new AlertRotation();
        private readonly Func<DateTime> clock;
        private readonly DispatcherTimer timer;
        private readonly Dictionary<int, StoreGame> games = new Dictionary<int, StoreGame>();
        private readonly Dictionary<int, PriceOffer> reached = new Dictionary<int, PriceOffer>();
        private readonly HashSet<int> available = new HashSet<int>();
        private Dictionary<int, PriceTarget> targets = new Dictionary<int, PriceTarget>();
        private PriceTargetFile file;
        private string path;
        private ulong account;
        private StoreCurrency region;
        private bool keys, ready, writing, fetching, stopped;
        private volatile int generation;
        private DateTime retry, noticeEnd;
        private int showing;
        internal event Action Changed;
        internal event Action<StoreGame, string, string> Notice;
        internal StoreLists Lists { get; private set; }
        internal int[] Ids => targets.Keys.ToArray();
        internal bool Ready => ready && Current;
        internal bool Offline { get; private set; }
        private bool Current => !stopped && account != 0 && wishlist.Account == account && path == folder()
            && region.Country == currency().Country && keys == keyshops();
        internal PriceTarget Target(int id) => targets.TryGetValue(id, out var t) ? t : null;
        internal PriceOffer Match(int id) => reached.TryGetValue(id, out var o) ? o : null;
        internal bool Available(int id) => available.Contains(id);

        internal WishlistAlerts(StoreWishlist wishlist, AlertChecks checks, Func<string> folder, Func<StoreCurrency> currency,
            Func<bool> keyshops, Func<bool> playing, Func<bool> canShow, Func<StoreGame, bool> owned, Func<DateTime> clock = null)
        {
            this.wishlist = wishlist;
            this.checks = checks;
            this.folder = folder;
            this.currency = currency;
            this.keyshops = keyshops;
            this.playing = playing;
            this.canShow = canShow;
            this.owned = owned;
            this.clock = clock ?? (() => DateTime.UtcNow);
            if (clock != null) return;
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += async (s, e) => await Tick();
            timer.Start();
        }

        internal void Stop()
        {
            stopped = true;
            generation++;
            timer?.Stop();
            Hide();
        }

        internal StoreGame Latest(StoreGame original) =>
            games.TryGetValue(original.AppId, out var game) && game.FreshUntil > original.FreshUntil ? game : original;

        internal void Reset()
        {
            generation++;
            if (region != null && (account != wishlist.Account || path != folder())) wishlist.Forget();
            account = wishlist.Account;
            path = folder();
            region = currency();
            keys = keyshops();
            ready = false;
            Offline = false;
            retry = default;
            Lists = account == 0 ? null : new StoreLists(System.IO.Path.Combine(path, "wishlist-" + account));
            file = account == 0 ? null : new PriceTargetFile(path, account);
            targets = new Dictionary<int, PriceTarget>();
            games.Clear();
            reached.Clear();
            available.Clear();
            rotation.Reset();
            Hide();
            Changed?.Invoke();
        }

        private void Hide()
        {
            if (showing == 0) return;
            showing = 0;
            Notice?.Invoke(null, null, null);
        }

        internal async Task<bool> Edit(StoreGame game, decimal? amount)
        {
            if (!Ready || writing || owned(game) || wishlist.Has(game.AppId) != true
                || amount.HasValue && !AlertMoney.Valid(amount.Value, region.Code)) return false;
            var id = game.AppId;
            var next = new Dictionary<int, PriceTarget>(targets);
            PriceOffer match = null;
            var priced = false;
            if (amount == null) next.Remove(id);
            else
            {
                game = Latest(game);
                var target = next[id] = (Target(id) ?? new PriceTarget { AppId = id }).Edit(region, amount.Value);
                if (wishlist.Current?.Contains(id) == true)
                {
                    var offers = checks.Offers(game, region);
                    var now = clock();
                    match = target.Observe(offers, region, keys, now);
                    priced = offers.Any(o => o.Eligible(region, keys, now));
                }
            }
            generation++;
            if (!await Save(next)) return false;
            if (amount == null) games.Remove(id);
            else games[id] = game;
            if (match == null) reached.Remove(id);
            else reached[id] = match;
            if (priced) available.Add(id);
            else available.Remove(id);
            rotation.Set(id, DateTime.MinValue);
            if (id == showing) Hide();
            Changed?.Invoke();
            return true;
        }

        private async Task<bool> Save(Dictionary<int, PriceTarget> next)
        {
            var destination = file;
            writing = true;
            try
            {
                await Task.Run(() => destination.Save(next.Values));
                if (destination != file || !Current) return false;
                targets = next;
                return true;
            }
            catch (Exception ex)
            {
                NagiLog.Error("Wishlist alert save failed", ex);
                retry = clock().AddMinutes(1);
                return false;
            }
            finally { writing = false; }
        }

        internal async Task Tick()
        {
            try
            {
                var now = clock();
                if (stopped) return;
                if (region == null || account != wishlist.Account || path != folder() || account != 0 && !Current) Reset();
                if (showing != 0 && (now >= noticeEnd || playing() || !canShow()
                    || Match(showing)?.Until <= now || wishlist.Has(showing) != true)) Hide();
                if (file == null || writing || playing()) return;
                if (now < retry || fetching)
                {
                    if (reached.Values.Any(o => o.Until <= now) || wishlist.Current == null && reached.Count > 0)
                    {
                        reached.Clear();
                        available.Clear();
                        Changed?.Invoke();
                    }
                    return;
                }
                var stamp = generation;
                if (!ready)
                {
                    var source = file;
                    writing = true;
                    try
                    {
                        var read = await Task.Run(source.Load);
                        if (stamp != generation || !Current) return;
                        targets = read;
                        ready = true;
                        Changed?.Invoke();
                    }
                    finally { writing = false; }
                }
                if (targets.Count == 0) return;

                var ids = wishlist.Current;
                if (ids == null)
                {
                    if (reached.Count + available.Count > 0)
                    {
                        reached.Clear();
                        available.Clear();
                        Changed?.Invoke();
                    }
                    Hide();
                    fetching = true;
                    try
                    {
                        var fresh = await Task.Run(wishlist.Read);
                        if (stamp != generation || !Current) return;
                        Offline = fresh == null;
                        if (Offline) retry = now.AddMinutes(5);
                        Changed?.Invoke();
                    }
                    finally { fetching = false; }
                    return;
                }

                if (Offline)
                {
                    Offline = false;
                    Changed?.Invoke();
                }
                var members = new HashSet<int>(ids);
                var next = new Dictionary<int, PriceTarget>();
                var dirty = false;
                var redraw = false;
                foreach (var pair in targets)
                {
                    var id = pair.Key;
                    games.TryGetValue(id, out var game);
                    if (!members.Contains(id) || owned(game ?? new StoreGame { AppId = id }))
                    {
                        dirty = redraw = true;
                        reached.Remove(id);
                        available.Remove(id);
                        games.Remove(id);
                        if (id == showing) Hide();
                        continue;
                    }
                    var old = pair.Value;
                    var target = next[id] = old.Copy();
                    if (game == null || !target.Matches(region)) continue;
                    var offers = checks.Offers(game, region);
                    var best = target.Observe(offers, region, keys, now);
                    dirty |= old.Pending != target.Pending || old.MatchedSource != target.MatchedSource;
                    var previous = Match(id);
                    redraw |= previous?.Source != best?.Source || previous?.Amount != best?.Amount;
                    if (best == null) reached.Remove(id);
                    else reached[id] = best;
                    redraw |= offers.Any(o => o.Eligible(region, keys, now)) ? available.Add(id) : available.Remove(id);
                }
                if (dirty && !await Save(next)) return;
                if (redraw) Changed?.Invoke();
                if (!Current || playing()) return;
                if (showing == 0 && targets.Values.Any(t => t.Pending) && canShow())
                {
                    var pending = targets.Values.FirstOrDefault(t => t.Pending && Match(t.AppId)?.Until > clock());
                    if (pending != null && wishlist.Current?.Contains(pending.AppId) == true)
                    {
                        showing = pending.AppId;
                        var offer = Match(showing);
                        noticeEnd = clock().AddSeconds(7);
                        Notice?.Invoke(games[showing],
                            Words.Say("NagiCoreTextAlertOffer", AlertMoney.Format(offer.Amount, region.Code), offer.Label),
                            Words.Say("NagiCoreTextAlertTarget", AlertMoney.Format(pending.Amount, region.Code)));
                        var delivered = new Dictionary<int, PriceTarget>(targets);
                        delivered[showing] = pending.Copy();
                        delivered[showing].Pending = false;
                        // A failed write must not bring the same notice back; the next save stores it.
                        var destination = file;
                        if (!await Save(delivered) && destination == file && Current) targets = delivered;
                        return;
                    }
                }
                var batch = rotation.Take(targets.Values.Where(t => t.Matches(region)).Select(t => t.AppId), now);
                if (batch.Count == 0) return;
                var market = region;
                fetching = true;
                try
                {
                    var result = await Task.Run(() => checks.Fetch(batch, market, () => generation != stamp));
                    if (result == null || stamp != generation || !Current || playing()) return;
                    var changed = false;
                    foreach (var game in result)
                    {
                        changed |= !games.TryGetValue(game.AppId, out var previous) || previous.PriceCents != game.PriceCents
                            || previous.IsFree != game.IsFree || previous.Discount != game.Discount;
                        games[game.AppId] = game;
                        var expiry = checks.Offers(game, market).Where(o => o.Eligible(market, keys, now))
                            .Select(o => o.Until).DefaultIfEmpty(now.AddMinutes(5)).Min();
                        rotation.Set(game.AppId, expiry < game.FreshUntil ? expiry : game.FreshUntil);
                    }
                    if (changed) Changed?.Invoke();
                }
                finally { fetching = false; }
            }
            catch (Exception ex)
            {
                retry = clock().AddMinutes(5);
                NagiLog.Error("Wishlist alert check failed", ex);
            }
        }
    }
}
