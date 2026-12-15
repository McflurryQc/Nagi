using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Xunit;

namespace Nagi.Core.Tests
{
    [Collection("Words")]
    public class StoreAllPricesTests
    {
        private const string Lookup = "{\"found\":true,\"game\":{\"id\":\"g1\"}}";
        private const string Prices = "[{\"id\":\"g1\",\"deals\":[" +
            "{\"shop\":{\"name\":\"GOG\"},\"price\":{\"amount\":10,\"currency\":\"CAD\"},\"regular\":{\"amount\":20},\"cut\":50,\"url\":\"https://itad.link/gog\"}," +
            "{\"shop\":{\"name\":\"Fanatical\"},\"price\":{\"amount\":12,\"currency\":\"CAD\"},\"url\":\"javascript:alert(1)\"}," +
            "{\"shop\":{\"name\":\"Humble\"},\"price\":{\"amount\":14,\"currency\":\"CAD\"},\"url\":\"https://itad.link/humble\"}]}]";

        [Fact]
        public void OnlyWebAddressesOpen()
        {
            Assert.True(StoreAllPrices.IsWebAddress("https://gg.deals/game/hades/"));
            Assert.True(StoreAllPrices.IsWebAddress("http://example.com/"));
            Assert.False(StoreAllPrices.IsWebAddress("javascript:alert(1)"));
            Assert.False(StoreAllPrices.IsWebAddress("file:///C:/Windows"));
            Assert.False(StoreAllPrices.IsWebAddress(null));
        }

        [Fact]
        public void TheHintsReadShopsOpenShopGgDealsAndBack()
        {
            Assert.Equal(new[] { "Shops", "Open shop", "GG.deals", "Back" }, HintSets.For(HintPlace.StorePricesGgDeals, ButtonStyle.Xbox).Select(h => h.Label));
            Assert.Equal(new[] { "Shops", "Open shop", "Back" }, HintSets.For(HintPlace.StorePrices, ButtonStyle.Xbox).Select(h => h.Label));
        }

        [Theory]
        [InlineData(200, "No shop prices found for this game")]
        [InlineData(503, "The shop list can't be reached right now")]
        public void WithNoOffersOnlyBackIsShownAndTheNoteExplainsWhy(int status, string note)
        {
            OnSta(() =>
            {
                var shops = new StoreShops(_ => Task.FromResult(new WebAnswer(status, "[]")), () => null);
                var screen = new StoreAllPrices(new LiveState(), shops, Dispatcher.CurrentDispatcher);
                var page = new StorePageModel(new StoreTile(new StoreGame { AppId = 1, Name = "Hades" }, false));

                screen.Open(page, "CA");
                Assert.True(screen.Model.Loading);
                Assert.Equal(HintPlace.StorePricesEmpty, screen.HintPlace);
                Pump(() => !screen.Model.Loading, 3000);

                Assert.Equal(note, screen.Model.Note);
                Assert.Empty(screen.Model.Offers);
                Assert.Equal(-1, screen.Focus);
                Assert.Equal(new[] { "Back" }, HintSets.For(screen.HintPlace, ButtonStyle.Xbox).Select(hint => hint.Label));
            });
        }

        [Fact]
        public void DownTwiceThenAOpensTheThirdShopAndBCloses()
        {
            OnSta(() =>
            {
                var opened = new List<string>();
                var shops = new StoreShops(ask => Task.FromResult(new WebAnswer(200, ask.Method == "POST" ? Prices : Lookup)), () => "itad-key");
                var live = new LiveState();
                var screen = new StoreAllPrices(live, shops, Dispatcher.CurrentDispatcher, url =>
                {
                    opened.Add(url);
                    return true;
                });
                var game = new StoreGame { AppId = 1, Name = "Hades", Price = "C$ 32.09", PriceCents = 3209 };
                var page = new StorePageModel(new StoreTile(game, false)) { StoreCurrency = "CAD" };
                page.Check = new PriceCheck { Source = PriceSource.GgDeals, Currency = "CAD", BestRetail = 10m, LowRetail = 9m, Url = "https://gg.deals/game/hades/" };
                page.Prices = StorePriceView.Build(page.Check, game, StoreCurrencies.For("CA", null), true);

                screen.Open(page, "CA");
                Pump(() => screen.Model.Offers.Count == 3, 3000);

                Assert.Equal(Visibility.Visible, live.StorePricesVisibility);
                Assert.Equal(HintPlace.StorePricesGgDeals, screen.HintPlace);
                Assert.Equal("C$ 10.00", screen.Model.Offers[0].Price);
                Assert.Equal("C$ 20.00", screen.Model.Offers[0].Regular);
                Assert.Equal("Prices from GG.deals · Shops from IsThereAnyDeal", screen.Model.Credit);
                Assert.Null(screen.Model.Note);

                screen.Handle(Press(NagiAction.MoveDown));
                screen.Handle(Press(NagiAction.Confirm));
                screen.Handle(Press(NagiAction.MoveDown));
                screen.Handle(Press(NagiAction.MoveDown));
                screen.Handle(Press(NagiAction.Confirm));
                screen.Handle(Press(NagiAction.Search));
                Assert.True(screen.Model.Offers[2].IsFocused);
                Assert.Equal(new[] { "https://itad.link/humble", "https://gg.deals/game/hades/" }, opened);

                screen.Handle(Press(NagiAction.Back));
                Assert.False(screen.IsOpen);
                Assert.Equal(Visibility.Collapsed, live.StorePricesVisibility);
            });
        }

        [Fact]
        public void WithoutAKeyTheScreenSaysAKeyGivesYourCurrency()
        {
            OnSta(() =>
            {
                var shops = new StoreShops(ask => Task.FromResult(new WebAnswer(200, ask.Url.Contains("steamAppID") ? "[{\"gameID\":\"5\"}]"
                    : ask.Url.EndsWith("stores") ? "[]" : "{\"deals\":[{\"storeID\":\"7\",\"dealID\":\"d\",\"price\":\"9.99\"}]}")), () => "");
                var screen = new StoreAllPrices(new LiveState(), shops, Dispatcher.CurrentDispatcher, url => true);
                var game = new StoreGame { AppId = 1, Name = "Hades", Price = "C$ 32.09", PriceCents = 3209 };
                var page = new StorePageModel(new StoreTile(game, false)) { StoreCurrency = "CAD" };

                screen.Open(page, "CA");
                Pump(() => screen.Model.Credit != null, 3000);

                Assert.Equal("9.99 USD", screen.Model.Offers[0].Price);
                Assert.Equal("Shops from CheapShark", screen.Model.Credit);
                Assert.Contains("IsThereAnyDeal key", screen.Model.Note);
                Assert.Equal(HintPlace.StorePrices, screen.HintPlace);
            });
        }

        private static NagiInput Press(NagiAction action) => new NagiInput(PadButton.A, action, InputKind.Press, InputSource.Controller);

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
