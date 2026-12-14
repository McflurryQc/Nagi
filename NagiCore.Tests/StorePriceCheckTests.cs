using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Xunit;

namespace Nagi.Core.Tests
{
    [Collection("Words")]
    public class StorePriceCheckTests
    {
        private static readonly StoreCurrency Canada = StoreCurrencies.For("CA", null);
        private static readonly StoreGame Hades = new StoreGame { AppId = 1145360, Name = "Hades", Price = "C$ 32.09", PriceCents = 3209 };

        [Fact]
        public void OnlyAPaidReleasedUnownedGameIsChecked()
        {
            Assert.True(StorePage.NeedsCheck(Hades, StoreMainButton.BuyInSteam));
            Assert.False(StorePage.NeedsCheck(Hades, StoreMainButton.Play));
            Assert.False(StorePage.NeedsCheck(new StoreGame { IsFree = true }, StoreMainButton.GetItFree));
            Assert.False(StorePage.NeedsCheck(new StoreGame { Release = "Coming soon" }, StoreMainButton.ViewInSteam));
        }

        [Fact]
        public void TheViewShowsTheVerdictTilesAndCredit()
        {
            var check = new PriceCheck { Source = PriceSource.GgDeals, Currency = "CAD", BestRetail = 32.09m, BestKeyshop = 23.26m, LowRetail = 19.99m, LowKeyshop = 15m, Url = "https://gg.deals/game/hades/" };

            var view = StorePriceView.Build(check, Hades, Canada, true);

            Assert.Equal(PriceVerdict.WaitForSale, view.Verdict);
            Assert.Equal("Wait for a sale", view.VerdictText);
            Assert.Equal("Lowest C$ 19.99", view.VerdictDetail);
            Assert.Equal(new[] { "Other shops", "Keyshops", "Lowest ever" }, view.Tiles.Select(t => t.Label));
            Assert.Null(view.Tiles[0].Percent);
            Assert.Equal("C$ 23.26", view.Tiles[1].Price);
            Assert.Equal("-28%", view.Tiles[1].Percent);
            Assert.Equal("Keyshops C$ 15.00", view.Tiles[2].Note);
            Assert.Equal("Prices from GG.deals", view.Credit);
            Assert.Equal("https://gg.deals/game/hades/", view.GgDealsUrl);
        }

        [Fact]
        public void KeyshopPricesOffHidesEveryKeyshopPart()
        {
            var check = new PriceCheck { Source = PriceSource.GgDeals, Currency = "CAD", BestRetail = 30m, BestKeyshop = 20m, LowRetail = 19.99m, LowKeyshop = 15m };

            var view = StorePriceView.Build(check, Hades, Canada, false);

            Assert.Equal(new[] { "Other shops", "Lowest ever" }, view.Tiles.Select(t => t.Label));
            Assert.All(view.Tiles, t => Assert.Null(t.Note));
        }

        [Fact]
        public void AnotherCurrencyCarriesItsCodeWithoutVerdictOrMarks()
        {
            var check = new PriceCheck { Source = PriceSource.CheapShark, Currency = "USD", BestRetail = 19.99m, LowRetail = 9.99m };

            var view = StorePriceView.Build(check, Hades, Canada, true);

            Assert.False(view.HasVerdict);
            Assert.Equal("19.99 USD", view.Tiles[0].Price);
            Assert.All(view.Tiles, t => Assert.Null(t.Percent));
            Assert.Equal("Prices from CheapShark", view.Credit);
            Assert.Null(view.GgDealsUrl);
        }

        [Theory]
        [InlineData(23.26, "C$ 32.09", "C$ 23.26")]
        [InlineData(8.5, "8,77€", "8,50€")]
        [InlineData(1234.5, "¥ 1,700", "¥ 1,235")]
        [InlineData(1299, "1 299,00 ₸", "1 299,00 ₸")]
        [InlineData(49.9, "R$ 59,90", "R$ 49,90")]
        public void PricesAreWrittenTheWaySteamWritesThem(double amount, string steam, string expected)
        {
            Assert.Equal(expected, StorePriceView.LikeSteam((decimal)amount, steam));
        }

        [Fact]
        public void TheAllPricesButtonComesAfterWishlistOnlyWithData()
        {
            var model = new StorePageModel(new StoreTile(Hades, false)) { ShowWishlist = true };
            Assert.Equal(new[] { StorePageButton.Main, StorePageButton.Wishlist }, model.Buttons);

            model.ShowAllPrices = true;
            model.ButtonIndex = 2;
            Assert.Equal(new[] { StorePageButton.Main, StorePageButton.Wishlist, StorePageButton.AllPrices }, model.Buttons);
            Assert.True(model.AllPricesFocused);
            Assert.False(model.MainFocused);
        }

        [Fact]
        public void BackPillFollowsTheStorePageAndAllPrices()
        {
            OnSta(() =>
            {
                var live = new LiveState();
                var client = new StoreClient(url => Task.FromResult("{}"));
                var pictures = new StorePictures(Path.GetTempPath(), url => Task.FromException<byte[]>(new IOException()));
                var store = new StoreScreen(null, live, client, null, pictures, () => "CA", () => false, null, null, null);
                var page = store.Page;
                NagiInput Press(NagiAction action) => new NagiInput(PadButton.A, action, InputKind.Press, InputSource.Controller);

                page.Open(new StoreTile(Hades, false), "CA");
                Assert.Equal("Store", live.BackLabel);
                Assert.Equal(Visibility.Collapsed, live.SectionsVisibility);
                page.Model.Check = new PriceCheck { Source = PriceSource.GgDeals, Currency = "CAD", LowRetail = 10m };
                page.ShowPrices();
                store.Handle(Press(NagiAction.MoveRight));
                store.Handle(Press(NagiAction.Confirm));
                Assert.Equal("Hades", live.BackLabel);
                Assert.Equal("Prices from GG.deals", store.AllPrices.Model.Credit);

                store.Handle(Press(NagiAction.Back));
                Assert.Equal("Store", live.BackLabel);
                Assert.True(page.Model.AllPricesFocused);
                store.Handle(Press(NagiAction.Back));
                Assert.Null(live.BackLabel);
                Assert.Equal(Visibility.Visible, live.SectionsVisibility);
            });
        }

        [Fact]
        public void ALateCheckForAClosedPageIsDropped()
        {
            OnSta(() =>
            {
                var answers = new Dictionary<string, TaskCompletionSource<WebAnswer>>();
                var prices = new StorePrices(ask =>
                {
                    lock (answers)
                    {
                        if (!answers.TryGetValue(ask.Url, out var pending)) answers[ask.Url] = pending = new TaskCompletionSource<WebAnswer>();
                        return pending.Task;
                    }
                }, () => "");
                var page = NewPage(prices);
                var hades = new StoreTile(Hades, false);
                var other = new StoreTile(new StoreGame { AppId = 570, Name = "Other", Price = "C$ 9.99", PriceCents = 999 }, false);

                page.Open(hades, "CA");
                page.Close();
                page.Open(other, "CA");
                Answer(answers, "steamAppID=1145360", "[{\"gameID\":\"1\"}]");
                Answer(answers, "games?id=1", "{\"cheapestPriceEver\":{\"price\":\"9.99\"},\"deals\":[{\"storeID\":\"7\",\"dealID\":\"x\",\"price\":\"20\"}]}");
                Pump(() => false, 300);
                Assert.Null(page.Model.Prices);

                Answer(answers, "steamAppID=570", "[{\"gameID\":\"2\"}]");
                Answer(answers, "games?id=2", "{\"cheapestPriceEver\":{\"price\":\"4.99\"},\"deals\":[{\"storeID\":\"7\",\"dealID\":\"y\",\"price\":\"8\"}]}");
                Pump(() => page.Model.Prices != null, 3000);
                Assert.True(page.Model.ShowAllPrices);
                Assert.Equal("8.00 USD", page.Model.Prices.Tiles[0].Price);
            });
        }

        [Fact]
        public void NoLookupForAnOwnedGame()
        {
            OnSta(() =>
            {
                var asked = 0;
                var prices = new StorePrices(ask =>
                {
                    Interlocked.Increment(ref asked);
                    return Task.FromResult(new WebAnswer(200, "[]"));
                }, () => "");
                var page = NewPage(prices, owned: true);

                page.Open(new StoreTile(Hades, true), "CA");
                Pump(() => false, 200);

                Assert.Equal(0, asked);
                Assert.False(page.Model.ShowAllPrices);
            });
        }

        private static StorePage NewPage(StorePrices prices, bool owned = false)
        {
            var client = new StoreClient(url => Task.FromResult("{}"));
            var pictures = new StorePictures(Path.Combine(Path.GetTempPath(), "nagi-test-pictures"), url => Task.FromResult<byte[]>(null));
            return new StorePage(new LiveState(), client, pictures, null,
                game => owned ? Guid.NewGuid() : (Guid?)null, Dispatcher.CurrentDispatcher, null, () => false, prices);
        }

        [Fact]
        public void TheTrailerLeadsTheMediaRowAndItsButtonStaysFocused()
        {
            OnSta(() =>
            {
                var page = NewPage(null);
                page.Open(new StoreTile(Hades, false), "CA");
                var model = page.Model;
                model.Trailer = new Uri("https://video.akamai.steamstatic.com/test.m3u8");
                model.Shots.Add(new StoreShot("https://shared.akamai.steamstatic.com/shot.jpg"));
                var requests = new List<Uri>();
                page.TrailerRequested += (uri, name) => requests.Add(uri);

                void Press(NagiAction action) => page.Handle(new NagiInput(PadButton.A, action, InputKind.Press, InputSource.Controller));

                Press(NagiAction.MoveDown);
                Assert.True(model.TrailerFocused);
                Assert.Equal("Trailer", page.HintAction);
                Press(NagiAction.Confirm);
                Assert.Equal(model.Trailer, Assert.Single(requests));
                Assert.Same(model, page.Model);
                Assert.True(model.TrailerFocused);

                Press(NagiAction.MoveRight);
                Assert.False(model.TrailerFocused);
                Assert.True(model.Shots[0].IsFocused);
                Press(NagiAction.Confirm);
                Assert.Equal(StorePageZone.Viewer, model.Zone);
                Press(NagiAction.MoveLeft);
                Assert.Equal(0, page.ShotIndex);
                Press(NagiAction.Back);
                Press(NagiAction.MoveLeft);
                Assert.True(model.TrailerFocused);
                Assert.Single(requests);
            });
        }

        private static void Answer(Dictionary<string, TaskCompletionSource<WebAnswer>> answers, string part, string body)
        {
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < deadline)
            {
                TaskCompletionSource<WebAnswer> pending;
                lock (answers) pending = answers.FirstOrDefault(a => a.Key.Contains(part)).Value;
                if (pending != null)
                {
                    pending.TrySetResult(new WebAnswer(200, body));
                    return;
                }

                Pump(() => false, 20);
            }

            throw new TimeoutException("No request for " + part);
        }

        private static void Pump(Func<bool> done, int milliseconds)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (!done() && DateTime.UtcNow < deadline)
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(5);
            }
        }

        private static void OnSta(Action body)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    body();
                }
                catch (Exception error)
                {
                    failure = error;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null) throw new Exception(failure.Message, failure);
        }
    }
}
