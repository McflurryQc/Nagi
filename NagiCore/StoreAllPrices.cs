using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Nagi.Core
{
    public sealed class ShopOfferView : Observable
    {
        private bool isFocused;

        public ShopOfferView(ShopOffer offer, string steamPrice, string storeCurrency)
        {
            Offer = offer;
            var same = string.Equals(offer.Currency, storeCurrency, StringComparison.OrdinalIgnoreCase);
            Price = StorePriceView.Format(offer.Price, offer.Currency, steamPrice, same);
            Regular = offer.Regular > offer.Price ? StorePriceView.Format(offer.Regular.Value, offer.Currency, steamPrice, same) : null;
            Cut = offer.Cut > 0 ? "-" + offer.Cut + "%" : null;
            var details = new List<string>();
            if (offer.Drm.Count > 0)
            {
                var drm = string.Join(", ", offer.Drm);
                details.Add(Words.Say("NagiCoreTextDRM0", drm));
            }

            if (offer.Platforms.Count > 0) details.Add(string.Join(", ", offer.Platforms));
            if (offer.Voucher != null) details.Add(Words.Say("NagiCoreTextCode0", offer.Voucher));
            if (offer.Ends != null) details.Add(Words.Say("NagiCoreTextEnds0", offer.Ends.Value.ToLocalTime().ToString(Words.Say("NagiCoreTextMonthAndDay"), Words.Culture)));
            Details = details.Count == 0 ? null : string.Join("  ·  ", details);
            Low = offer.HistoricalLow ? Words.Say("NagiCoreTextHistoricalLow") : offer.ShopLow ? Words.Say("NagiCoreTextShopLow") : null;
        }

        public ShopOffer Offer { get; }
        public string Shop => Offer.Shop;
        public string Price { get; }
        public string Regular { get; }
        public string Cut { get; }
        public string Details { get; }
        public string Low { get; }
        public bool IsFocused { get => isFocused; set => Set(ref isFocused, value); }
    }

    public sealed class StoreAllPricesModel : Observable
    {
        private string note;
        private string credit;
        private bool loading = true;

        public StoreAllPricesModel(StorePageModel page)
        {
            Page = page;
            credit = page.Prices?.Credit;
        }

        public StorePageModel Page { get; }
        public string Title => Words.Say("NagiCoreTextAllPrices");
        public string SteamPrice => Page.Price;
        public string LoadingText => Words.Say("NagiCoreTextLoadingShopPrices");
        public StorePriceView Prices => Page.Prices;
        public ObservableCollection<ShopOfferView> Offers { get; } = new ObservableCollection<ShopOfferView>();
        public string Note { get => note; set => Set(ref note, value); }
        public string Credit { get => credit; set => Set(ref credit, value); }
        public bool Loading { get => loading; set => Set(ref loading, value); }
    }

    // All prices over the store page (NagiLive.StorePricesVisibility): the page's check, then every official shop's price.
    // Up/Down go through the shops, A opens the focused shop's page, Y the game's GG.deals page, B closes.
    public sealed class StoreAllPrices
    {
        private readonly LiveState live;
        private readonly StoreShops shops;
        private readonly Func<string, bool> openUrl;
        private readonly Dispatcher dispatcher;
        private int opened;
        private int focus;

        public StoreAllPrices(LiveState live, StoreShops shops, Dispatcher dispatcher, Func<string, bool> openUrl = null)
        {
            this.live = live;
            this.shops = shops;
            this.dispatcher = dispatcher;
            this.openUrl = openUrl ?? OpenInBrowser;
            live.StorePricesVisibility = Visibility.Collapsed;
        }

        public event Action Changed;

        public event Action Closed;

        public StoreAllPricesModel Model { get; private set; }

        public bool IsOpen => Model != null;

        public int Focus => Model == null || Model.Offers.Count == 0 ? -1 : focus;

        public HintPlace HintPlace
        {
            get
            {
                var hasGgDeals = Model?.Prices?.GgDealsUrl != null;
                if (Model?.Offers.Count > 0)
                    return hasGgDeals ? HintPlace.StorePricesGgDeals : HintPlace.StorePrices;
                return hasGgDeals ? HintPlace.StorePricesEmptyGgDeals : HintPlace.StorePricesEmpty;
            }
        }

        public void Open(StorePageModel page, string country)
        {
            var model = new StoreAllPricesModel(page);
            Model = model;
            focus = 0;
            var openedAs = ++opened;
            live.StorePricesVisibility = Visibility.Visible;
            NagiLog.Info($"Store: all prices for {page.Game.AppId}");
            Changed?.Invoke();
            if (shops == null)
            {
                Show(model, null);
                return;
            }

            shops.Shops(page.Game.AppId, country).ContinueWith(task =>
            {
                var list = task.Status == TaskStatus.RanToCompletion ? task.Result : null;
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (opened == openedAs && Model == model) Show(model, list);
                }));
            });
        }

        public void Close()
        {
            if (Model == null) return;
            Model = null;
            opened++;
            live.StorePricesVisibility = Visibility.Collapsed;
            Closed?.Invoke();
        }

        public void Handle(NagiInput input)
        {
            var model = Model;
            if (model == null) return;
            var press = input.Kind == InputKind.Press;
            switch (input.Action)
            {
                case NagiAction.Back:
                    if (press) Close();
                    return;
                case NagiAction.MoveUp:
                    Move(-1);
                    break;
                case NagiAction.MoveDown:
                    Move(1);
                    break;
                case NagiAction.Confirm:
                    if (press && focus < model.Offers.Count) Open(model.Offers[focus].Offer.Url, "shop");
                    return;
                case NagiAction.Search:
                    if (press && model.Prices?.GgDealsUrl != null) Open(model.Prices.GgDealsUrl, "GG.deals");
                    return;
                default:
                    return;
            }

            Changed?.Invoke();
        }

        public static bool IsWebAddress(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

        private void Show(StoreAllPricesModel model, ShopList list)
        {
            model.Loading = false;
            model.Offers.Clear();
            foreach (var offer in list?.Offers ?? new List<ShopOffer>())
            {
                model.Offers.Add(new ShopOfferView(offer, model.Page.Game.Price, model.Page.StoreCurrency));
            }

            if (list == null) model.Note = Words.Say("NagiCoreTextTheShopListCantBeReachedRightNow");
            else if (model.Offers.Count == 0) model.Note = Words.Say("NagiCoreTextNoShopPricesFound");
            else if (list.Source == ShopSource.CheapShark && !(shops?.HasKey == true && !shops.KeyRefused))
                model.Note = Words.Say("NagiCoreTextPricesInUSDollarsAnIsThereAnyDealKeyNagiSettingsStoreGivesEvery");
            if (list != null)
            {
                var shopsCredit = Words.Say(list.Source == ShopSource.IsThereAnyDeal ? "NagiCoreTextShopsFromIsThereAnyDeal" : "NagiCoreTextShopsFromCheapShark");
                model.Credit = model.Prices?.Credit == null ? shopsCredit : model.Prices.Credit + " · " + shopsCredit;
            }

            focus = 0;
            ShowFocus();
            NagiLog.Info("Store: all prices answered, " + (list == null ? "unreachable" : list.Source + " " + list.Offers.Count + " shops"));
            Changed?.Invoke();
        }

        private void Move(int step)
        {
            if (Model == null || Model.Offers.Count == 0) return;
            focus = Math.Max(0, Math.Min(Model.Offers.Count - 1, focus + step));
            ShowFocus();
        }

        private void ShowFocus()
        {
            if (Model == null) return;
            for (var i = 0; i < Model.Offers.Count; i++) Model.Offers[i].IsFocused = i == focus;
        }

        private void Open(string url, string what)
        {
            if (!IsWebAddress(url))
            {
                NagiLog.Info("Store: all prices: the " + what + " link is not a web address; not opened");
                return;
            }

            NagiLog.Info("Store: all prices: opening the " + what + " page");
            openUrl(url);
        }

        private static bool OpenInBrowser(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
                return true;
            }
            catch (Exception error)
            {
                NagiLog.Info("Store: all prices: the browser could not be opened (" + error.GetType().Name + ")");
                return false;
            }
        }
    }
}
