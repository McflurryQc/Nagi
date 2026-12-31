using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class WishlistAlertTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        private readonly StoreCurrency ca = StoreCurrencies.For("CA", null);
        private DateTime now = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);

        public void Dispose()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        private PriceTarget Target(decimal amount = 39.99m) => new PriceTarget { AppId = 7 }.Edit(ca, amount);
        private StoreGame Game(long cents = 3499) => new StoreGame { AppId = 7, Name = "Game", PriceCents = cents, FreshUntil = now.AddMinutes(30) };

        [Theory]
        [InlineData("39,99", "CAD", true)]
        [InlineData("39.99", "CAD", true)]
        [InlineData("100", "JPY", true)]
        [InlineData("100.1", "JPY", false)]
        [InlineData("1.001", "CAD", false)]
        [InlineData("-5", "CAD", false)]
        [InlineData("0", "CAD", false)]
        [InlineData("1,3.3", "CAD", false)]
        [InlineData("1e3", "CAD", false)]
        public void ExactPrices(string text, string code, bool valid) =>
            Assert.Equal(valid, AlertMoney.Read(text, code, out _));

        [Fact]
        public void ProfileAndAccountIsolationAndFailedReplacement()
        {
            var first = new PriceTargetFile(folder, 1);
            first.Save(new[] { Target(), Target(-1), new PriceTarget() });
            var other = new PriceTargetFile(folder, 2);
            other.Save(new[] { Target(12) });
            Assert.Equal(12, other.Load()[7].Amount);
            Assert.Empty(new PriceTargetFile(Path.Combine(folder, "other"), 1).Load());
            Directory.CreateDirectory(Path.Combine(folder, "wishlist-price-alerts.json.tmp"));
            Assert.ThrowsAny<Exception>(() => first.Save(new[] { Target(1) }));
            Assert.Equal(39.99m, Assert.Single(first.Load()).Value.Amount);
        }

        [Theory]
        [InlineData("{not json")]
        [InlineData("{\"Version\":9,\"Accounts\":{}}")]
        [InlineData("[]")]
        public void AnUnreadableFileIsKeptAsideAndAlertsStartOver(string text)
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "wishlist-price-alerts.json");
            File.WriteAllText(path, text);
            var file = new PriceTargetFile(folder, 1);
            Assert.Empty(file.Load());
            Assert.Equal(text, File.ReadAllText(path + ".bad"));
            file.Save(new[] { Target() });
            Assert.Equal(39.99m, Assert.Single(file.Load()).Value.Amount);
        }

        [Fact]
        public void CurrentSourcesTieBreakExpiryPreferencesAndFree()
        {
            var target = Target();
            var game = Game(3999);
            var check = new PriceCheck { Currency = "CAD", BestRetail = 39.99m, LowRetail = 1, BestKeyshop = 39.99m };
            var shops = new ShopList();
            shops.Offers.Add(new ShopOffer { Shop = "Ended", Price = 1, Currency = "CAD", Ends = now });
            shops.Offers.Add(new ShopOffer { Shop = "Other", Price = 1, Currency = "USD" });
            PriceOffer Match(bool keys = true) => target.Observe(AlertChecks.Collect(game, ca, check, now.AddHours(1),
                shops, now.AddHours(1)), ca, keys, now);
            Assert.Equal("Steam", Match().Source);
            game.SaleEnds = now;
            Assert.Equal(AlertShop.Official, Match().Kind);
            check.BestRetail = 45;
            Assert.Null(Match(false));
            Assert.Contains("GG.deals", Match().Label);
            check.Currency = "USD";
            Assert.Null(Match());
            game.SaleEnds = null;
            game.PriceCents = 0;
            Assert.Null(Match());
            game.IsFree = true;
            Assert.Equal(0m, Match().Amount);
            game.FreshUntil = now;
            Assert.Null(Match());
            Assert.False(target.Matches(StoreCurrencies.For("JP", null)));
            var missing = StoreItems.Parse(@"{""response"":{""store_items"":[{""appid"":7,""name"":""Game"",""type"":0,""best_purchase_option"":{}}]}}");
            Assert.False(Assert.Single(missing).IsFree);
        }

        [Fact]
        public void OnlyReliableRecoveryRearmsADeliveredTarget()
        {
            var target = Target();
            var offers = AlertChecks.Collect(Game(), ca, null, default, null, default);
            target.Observe(offers, ca, true, now);
            Assert.True(target.Pending);
            target.Pending = false;
            var file = new PriceTargetFile(folder, 1);
            file.Save(new[] { target });
            target = file.Load()[7].Edit(ca, target.Amount);
            var steam = offers.Single();
            steam.Amount = 10;
            target.Observe(offers, ca, true, now);
            Assert.False(target.Pending);
            target.Observe(new[] { new PriceOffer { Source = "Other", Amount = 60, Currency = "CAD",
                Country = "CA", Until = now.AddDays(1) } }, ca, true, now);
            target.Observe(offers, ca, true, now);
            Assert.False(target.Pending);
            steam.Amount = 50;
            target.Observe(offers, ca, true, now);
            steam.Amount = 39.99m;
            target.Observe(offers, ca, true, now);
            Assert.True(target.Pending);
            Assert.Null(target.Edit(ca, 40).MatchedSource);
        }

        [Fact]
        public void RotationBoundsRetriesAndKeepsLastWishlistItems()
        {
            var rotation = new AlertRotation();
            var ids = Enumerable.Range(1, 23).ToList();
            Assert.Empty(rotation.Take(new int[0], now));
            Assert.Equal(ids.Take(10), rotation.Take(ids, now));
            Assert.Empty(rotation.Take(ids, now.AddSeconds(59)));
            Assert.Equal(ids.Skip(10).Take(10), rotation.Take(ids, now.AddMinutes(1)));
            Assert.Equal(ids.Skip(20), rotation.Take(ids, now.AddMinutes(2)));
            Assert.Empty(rotation.Take(ids, now.AddMinutes(3)));
            Assert.Equal(ids.Take(10), rotation.Take(ids, now.AddMinutes(5)));
            var displayed = StoreCatalog.DisplayIds(Enumerable.Range(1, 400).ToList(), new[] { 1, 377, 401 });
            Assert.Equal(301, displayed.Count);
            Assert.Equal(377, displayed.Last());
        }

        [Fact]
        public void StableRowsPreserveSteamSalesAndExcludeOwnedAndDuplicates()
        {
            var tiles = Enumerable.Range(1, 10).Select(id => new StoreTile(new StoreGame { AppId = id, Discount = id % 3 == 0 ? 10 : 0 }, id == 10)
                { AlertText = id <= 6 ? "Target" : null, Reached = id == 3 || id == 5 }).ToList();
            tiles.Add(tiles[0]);
            var shelves = StoreScreen.Shelves(tiles, true);
            Assert.Equal(new[] { 3, 5, 1, 2, 4, 6 }, shelves[0].Select(t => t.Game.AppId));
            Assert.Equal(new[] { 7, 8, 9 }, shelves[1].Select(t => t.Game.AppId));
            Assert.Empty(StoreScreen.Shelves(tiles.Take(6).ToList(), true)[1]);
            var ordinary = StoreScreen.Shelves(tiles, false);
            Assert.Equal(3, ordinary[0].Count);
            Assert.Equal(6, ordinary[1].Count);
        }

        [Fact]
        public void EditorRepeatsAndSafeNestedBack()
        {
            var closed = false;
            decimal? saved = 0;
            var editor = new AlertEditor(new StoreTile(Game(), false), ca, Target(), true, _ => "29,99",
                value => { saved = value; return Task.FromResult(true); }, () => closed = true, () => { });
            void Send(NagiAction action, InputKind kind = InputKind.Press) =>
                editor.Handle(new NagiInput(PadButton.None, action, kind, InputSource.Keyboard));
            Send(NagiAction.MoveLeft);
            Send(NagiAction.NextTab, InputKind.Repeat);
            Assert.Equal(39, editor.Amount);
            Send(NagiAction.Confirm);
            Assert.Equal(29.99m, editor.Amount);
            Send(NagiAction.MoveDown);
            Assert.True(editor.OnSave);
            Send(NagiAction.MoveRight);
            Send(NagiAction.MoveRight);
            Send(NagiAction.Confirm);
            Assert.True(editor.Confirming && editor.OnCancel);
            Send(NagiAction.Confirm, InputKind.Repeat);
            Send(NagiAction.Back);
            Assert.False(editor.Confirming || closed);
            Send(NagiAction.Confirm);
            Send(NagiAction.MoveRight);
            Send(NagiAction.Confirm);
            Assert.True(closed);
            Assert.Null(saved);
        }

        private sealed class Link : IStoreWishlistLink
        {
            public bool SignedIn { get; set; } = true;
            public ulong SteamId { get; set; } = 1;
            internal string Response = @"{""response"":{""items"":[{""appid"":7}]}}";
            internal int Reads;
            public Task<SteamWebAnswer> WebGetAsync(Func<string, string> url, string what)
            {
                Reads++;
                return Task.FromResult(SteamWebAnswer.Ok(Response));
            }
            public Task<SteamWebAnswer> WebPostAsync(string url, IDictionary<string, string> fields, string what) => throw new InvalidOperationException();
        }

        [Theory]
        [InlineData(@"""more_items"":1")]
        [InlineData(@"""more_items"":""true""")]
        [InlineData(@"""total_count"":""unknown""")]
        [InlineData(@"""total_count"":3")]
        public async Task IncompleteMembershipCannotReplaceTheLastKnownWishlist(string metadata)
        {
            var link = new Link();
            var wishlist = new StoreWishlist(link, () => now);
            Assert.Equal(7, Assert.Single(await wishlist.Read()));
            now += StoreWishlist.Fresh;
            link.Response = @"{""response"":{""items"":[]," + metadata + "}}";
            Assert.Null(await wishlist.Read());
            Assert.Null(wishlist.Current);
            Assert.True(wishlist.Has(7));
        }

        [Fact]
        public async Task SharedSteamRequestsKeepTheirAgeAndStaleAccountResponsesAreIgnored()
        {
            var result = new TaskCompletionSource<string>();
            var requested = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            var client = new StoreClient(url => { calls++; requested.TrySetResult(true); return result.Task; }, () => now);
            var link = new Link();
            var wishlist = new StoreWishlist(link, () => now);
            new PriceTargetFile(folder, 1).Save(new[] { Target() });
            var monitor = new WishlistAlerts(wishlist, new AlertChecks(client, new StorePrices(null, () => ""), new StoreShops(null, () => "")),
                () => folder, () => ca, () => false, () => false, () => true, _ => false, () => now);
            await monitor.Tick();
            var pending = monitor.Tick();
            await requested.Task;
            var shared = client.Items(new[] { 7 }, "CA");
            link.SteamId++;
            await monitor.Tick();
            result.SetResult(@"{""response"":{""store_items"":[{""appid"":7,""name"":""Game"",""type"":0,""is_free"":true}]}}");
            await pending;
            var until = (await shared).Single().FreshUntil;
            Assert.Equal(now.AddMinutes(30), until);
            now = now.AddMinutes(10);
            Assert.Equal(until, (await client.Items(new[] { 7 }, "CA")).Single().FreshUntil);
            Assert.Equal(1, calls);
            Assert.Empty(monitor.Ids);
            Assert.Null(monitor.Match(7));
            Assert.Null(new PriceTargetFile(folder, 1).Load()[7].MatchedSource);
        }

        [Fact]
        public async Task ExpiredWhileBlockedDoesNotDeliverAndAnEmptyListRetiresTheTarget()
        {
            var link = new Link();
            var wishlist = new StoreWishlist(link, () => now);
            var blocked = true;
            var monitor = new WishlistAlerts(wishlist, new AlertChecks(new StoreClient(url => Task.FromResult("{}")),
                new StorePrices(null, () => ""), new StoreShops(null, () => "")), () => folder, () => ca,
                () => false, () => false, () => !blocked, _ => false, () => now);
            var cards = 0;
            monitor.Notice += (item, offer, target) => cards++;
            await monitor.Tick();
            await wishlist.Read();
            var game = Game();
            game.SaleEnds = now.AddSeconds(2);
            Assert.True(await monitor.Edit(game, 39.99m));
            await monitor.Tick();
            Assert.True(monitor.Target(7).Pending);
            now = now.AddSeconds(3);
            blocked = false;
            await monitor.Tick();
            Assert.Equal(0, cards);
            Assert.Null(monitor.Match(7));
            link.Response = @"{""response"":{""items"":[]}}";
            wishlist.Forget();
            await monitor.Tick();
            await monitor.Tick();
            Assert.Empty(monitor.Ids);
        }

        [Fact]
        public async Task ANoticeShowsOnceEvenWhenItCannotBeSaved()
        {
            var link = new Link();
            var wishlist = new StoreWishlist(link, () => now);
            var blocked = true;
            var monitor = new WishlistAlerts(wishlist, new AlertChecks(new StoreClient(url => Task.FromResult("{}"), () => now),
                new StorePrices(null, () => "", () => now), new StoreShops(null, () => "", () => now)), () => folder, () => ca,
                () => false, () => false, () => !blocked, _ => false, () => now);
            var cards = new List<StoreGame>();
            monitor.Notice += (game, offer, target) => cards.Add(game);
            await monitor.Tick();
            await wishlist.Read();
            Assert.True(await monitor.Edit(Game(), 39.99m));
            await monitor.Tick();
            Directory.CreateDirectory(Path.Combine(folder, "wishlist-price-alerts.json.tmp"));
            blocked = false;
            await monitor.Tick();
            Assert.Single(cards);
            for (var minute = 0; minute < 3; minute++)
            {
                now = now.AddMinutes(1);
                await monitor.Tick();
            }
            Assert.Single(cards, c => c != null);
            Assert.False(monitor.Target(7).Pending);
        }

        [Fact]
        public async Task DefersRevalidatesAndRetiresOnlyWithReliableEvidence()
        {
            var link = new Link();
            var wishlist = new StoreWishlist(link, () => now);
            var client = new StoreClient(url => Task.FromResult("{}"), () => now);
            var prices = new StorePrices(null, () => "", () => now);
            var shops = new StoreShops(null, () => "", () => now);
            bool blocked = true, playing = false, owned = false;
            var monitor = new WishlistAlerts(wishlist, new AlertChecks(client, prices, shops), () => folder, () => ca,
                () => false, () => playing, () => !blocked, _ => owned, () => now);
            var cards = new List<StoreGame>();
            monitor.Notice += (game, offer, target) => cards.Add(game);
            await monitor.Tick();
            Assert.Equal(0, link.Reads);
            await wishlist.Read();
            Assert.True(await monitor.Edit(Game(), 39.99m));
            Assert.Equal(34.99m, monitor.Match(7).Amount);
            await monitor.Tick();
            Assert.Empty(cards);
            blocked = false;
            playing = true;
            await monitor.Tick();
            Assert.Empty(cards);
            playing = false;
            await monitor.Tick();
            Assert.Single(cards);
            now = now.AddSeconds(7);
            await monitor.Tick();
            Assert.Equal(2, cards.Count);
            Assert.Null(cards.Last());
            Assert.False(monitor.Target(7).Pending);
            link.SignedIn = false;
            await monitor.Tick();
            Assert.Empty(monitor.Ids);
            link.SignedIn = true;
            link.SteamId = 2;
            await monitor.Tick();
            Assert.Empty(monitor.Ids);
            link.SteamId = 1;
            link.Response = @"{""response"":{""items"":[{}]}}";
            await monitor.Tick();
            Assert.Single(monitor.Ids);
            Assert.Null(wishlist.Current);
            link.Response = @"{""response"":{""items"":[{""appid"":7}]}}";
            now = now.AddMinutes(6);
            await monitor.Tick();
            owned = true;
            await monitor.Tick();
            Assert.Empty(monitor.Ids);
            Assert.Empty(new PriceTargetFile(folder, 1).Load());
        }
    }
}
