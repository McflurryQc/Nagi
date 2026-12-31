using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    public enum StoreMainButton { Play, GetItFree, ViewInSteam, BuyInSteam }

    public enum StorePageZone { Buttons, Shots, Viewer }

    public enum StorePageButton { Main, Wishlist, AllPrices }

    public static class StorePageText
    {
        public static StoreMainButton Main(StoreGame game, bool owned, bool dlcOwned = false) =>
            dlcOwned ? StoreMainButton.ViewInSteam : owned ? StoreMainButton.Play : game.IsFree ? StoreMainButton.GetItFree : game.ComingSoon ? StoreMainButton.ViewInSteam : StoreMainButton.BuyInSteam;

        public static string Label(StoreMainButton button) => Words.Say(LabelKey(button));

        public static string English(StoreMainButton button) => Words.English(LabelKey(button));

        internal static string LabelKey(StoreMainButton button)
        {
            switch (button)
            {
                case StoreMainButton.Play: return "NagiCoreTextPlay";
                case StoreMainButton.GetItFree: return "NagiCoreTextGetItFree";
                case StoreMainButton.ViewInSteam: return "NagiCoreTextViewInSteam";
                default: return "NagiCoreTextBuyInSteam";
            }
        }

        public static readonly string[] ReviewLabels =
        {
            "NagiCoreTextOverwhelminglyPositive", "NagiCoreTextVeryPositive", "NagiCoreTextPositive", "NagiCoreTextMostlyPositive", "NagiCoreTextMixed", "NagiCoreTextMostlyNegative", "NagiCoreTextOverwhelminglyNegative",
            "NagiCoreTextVeryNegative", "NagiCoreTextNegative"
        };

        // Steam's own review words, from the share of positive reviews and how many there are.
        public static string ReviewWords(int percent, int count) => Words.English(ReviewKey(percent, count));

        private static string ReviewKey(int percent, int count)
        {
            if (count < 10) return null;
            if (percent >= 95 && count >= 500) return ReviewLabels[0];
            if (percent >= 80) return count >= 50 ? ReviewLabels[1] : ReviewLabels[2];
            if (percent >= 70) return ReviewLabels[3];
            if (percent >= 40) return ReviewLabels[4];
            if (percent >= 20) return ReviewLabels[5];
            return count >= 500 ? ReviewLabels[6] : count >= 50 ? ReviewLabels[7] : ReviewLabels[8];
        }

        public static string Reviews(int percent, int count)
        {
            var words = ReviewKey(percent, count);
            return words == null ? null : Words.Say("NagiCoreTextReviewWithPercent", Words.Say(words), percent);
        }

        public static string Facts(string released, IEnumerable<string> genres, string developer) =>
            string.Join(" · ", new[] { released, string.Join(", ", genres ?? Enumerable.Empty<string>()), developer }.Where(s => !string.IsNullOrWhiteSpace(s)));

        public static string SaleEnds(DateTime? ends) => ends == null ? null : Words.Say("NagiCoreTextSaleEnds0", Dates.Day(ends.Value, DateTime.Now));
    }

    public sealed class StoreShot : Observable
    {
        private ImageSource picture;
        private bool isFocused;

        public StoreShot(string url)
        {
            Url = url;
        }

        public string Url { get; }
        public ImageSource Picture { get => picture; set => Set(ref picture, value); }
        public bool IsFocused { get => isFocused; set => Set(ref isFocused, value); }
    }

    public sealed class StorePageModel : Observable
    {
        private ImageSource logo;
        private bool logoNeedsLightShadow;
        private ImageSource background;
        private string facts;
        private string reviews;
        private string metacritic;
        private PlayingNowShown playingNow;
        private string saleEnds;
        private string description;
        private string mainLabel;
        private bool showWishlist;
        private string wishlistLabel;
        private bool onWishlist;
        private StorePageZone zone;
        private int buttonIndex;
        private ImageSource viewed;
        private string viewedCount;
        private StorePriceView prices;
        private bool showAllPrices;
        private bool showOffer;
        private Uri trailer;
        private ImageSource trailerPicture;
        private bool trailerFocused;

        public StorePageModel(StoreTile tile, bool showOffer = true)
        {
            Tile = tile;
            this.showOffer = showOffer;
        }

        public StoreTile Tile { get; private set; }
        public StoreGame Game => Tile.Game;
        public string Name => Game.Name;
        public bool DlcOwned => Tile.DlcOwned;
        public string Price => DlcOwned ? Tile.OwnershipText : showOffer ? Tile.PriceText : null;
        public string OldPrice => Tile.OldPrice;
        public bool HasOldPrice => Tile.HasOldPrice;
        public string Discount => Tile.DiscountText;
        public bool HasDiscount => Tile.HasDiscount;

        internal void SetOffer(StoreGame offer)
        {
            Tile = new StoreTile(offer, Tile.InLibrary) { DlcOwned = DlcOwned };
            showOffer = true;
            Notify(nameof(Name));
            NotifyOffer();
        }

        internal void SetDlcOwned(bool owned)
        {
            Tile.DlcOwned = owned;
            NotifyOffer();
            Notify(nameof(SaleEnds));
        }

        private void NotifyOffer()
        {
            Notify(nameof(Price));
            Notify(nameof(OldPrice));
            Notify(nameof(HasOldPrice));
            Notify(nameof(Discount));
            Notify(nameof(HasDiscount));
        }
        public ObservableCollection<StoreShot> Shots { get; } = new ObservableCollection<StoreShot>();
        public ImageSource Logo { get => logo; set => Set(ref logo, value); }
        public bool LogoNeedsLightShadow { get => logoNeedsLightShadow; internal set => Set(ref logoNeedsLightShadow, value); }
        public ImageSource Background { get => background; set => Set(ref background, value); }
        public string Facts { get => facts; set => Set(ref facts, value); }
        public string Reviews { get => reviews; set => Set(ref reviews, value); }
        public string Metacritic { get => metacritic; set => Set(ref metacritic, value); }
        public PlayingNowShown PlayingNow { get => playingNow; set => Set(ref playingNow, value); }
        public string SaleEnds { get => DlcOwned ? null : saleEnds; set => Set(ref saleEnds, value); }
        public string Description { get => description; set => Set(ref description, value); }
        public string MainLabel { get => mainLabel; set => Set(ref mainLabel, value); }
        public bool ShowWishlist { get => showWishlist; set => Set(ref showWishlist, value); }
        public string WishlistLabel { get => wishlistLabel; set => Set(ref wishlistLabel, value); }
        public bool OnWishlist { get => onWishlist; set => Set(ref onWishlist, value); }
        public PriceCheck Check { get; set; }

        // The code of the Store's currency, which Steam's price is in.
        public string StoreCurrency { get; set; }

        public StorePriceView Prices
        {
            get => prices;
            set
            {
                Set(ref prices, value);
                Notify(nameof(HasPrices));
            }
        }

        public bool HasPrices => prices != null;

        public bool ShowAllPrices
        {
            get => showAllPrices;
            set
            {
                Set(ref showAllPrices, value);
                NotifyFocus();
            }
        }

        public IReadOnlyList<StorePageButton> Buttons
        {
            get
            {
                var buttons = new List<StorePageButton> { StorePageButton.Main };
                if (showWishlist) buttons.Add(StorePageButton.Wishlist);
                if (showAllPrices) buttons.Add(StorePageButton.AllPrices);
                return buttons;
            }
        }

        public StorePageButton? FocusedButton => zone == StorePageZone.Buttons && buttonIndex < Buttons.Count ? Buttons[buttonIndex] : (StorePageButton?)null;

        public StorePageZone Zone
        {
            get => zone;
            set
            {
                Set(ref zone, value);
                NotifyFocus();
            }
        }

        public int ButtonIndex
        {
            get => buttonIndex;
            set
            {
                Set(ref buttonIndex, value);
                NotifyFocus();
            }
        }

        public bool MainFocused => FocusedButton == StorePageButton.Main;
        public bool WishlistFocused => FocusedButton == StorePageButton.Wishlist;
        public bool AllPricesFocused => FocusedButton == StorePageButton.AllPrices;
        public string AllPricesLabel => Words.Say("NagiCoreTextAllPrices");
        public ImageSource Viewed { get => viewed; set => Set(ref viewed, value); }
        public string ViewedCount { get => viewedCount; set => Set(ref viewedCount, value); }
        public Uri Trailer { get => trailer; set => Set(ref trailer, value); }
        public ImageSource TrailerPicture { get => trailerPicture; set => Set(ref trailerPicture, value); }
        public bool TrailerFocused { get => trailerFocused; set => Set(ref trailerFocused, value); }
        public ActionCommand PlayTrailer { get; set; }

        private void NotifyFocus()
        {
            Notify(nameof(MainFocused));
            Notify(nameof(WishlistFocused));
            Notify(nameof(AllPricesFocused));
        }
    }

    // A game's store page over the Store section (NagiLive.StorePageVisibility): the tile's name, picture and price at once,
    // then Steam's details, reviews and players online. B returns to the tile it was opened from.
    public sealed class StorePage
    {
        internal const int ShotDecodeWidth = 480;
        internal const int ViewerDecodeWidth = 1920;
        private const int ArtDecodeWidth = 1248;
        private const int LogoDecodeWidth = 640;

        private readonly LiveState live;
        private readonly StoreClient client;
        private readonly StorePictures pictures;
        private readonly PlayerCounts counts;
        private readonly Func<StoreGame, Guid?> ownedGame;
        private readonly Dispatcher dispatcher;
        private readonly StoreWishlist wishlist;
        private readonly Func<bool> signedIn;
        private readonly StorePrices prices;
        private readonly Func<bool> keyshops;
        private StoreCurrency currency;
        private int shotIndex;
        private int opened;
        private bool changing;

        public StorePage(LiveState live, StoreClient client, StorePictures pictures, PlayerCounts counts,
            Func<StoreGame, Guid?> ownedGame, Dispatcher dispatcher, StoreWishlist wishlist, Func<bool> signedIn, StorePrices prices = null, Func<bool> keyshops = null)
        {
            this.prices = prices;
            this.keyshops = keyshops ?? (() => true);
            this.wishlist = wishlist;
            this.signedIn = signedIn;
            this.live = live;
            this.client = client;
            this.pictures = pictures;
            this.counts = counts;
            this.ownedGame = ownedGame;
            this.dispatcher = dispatcher;
            live.StorePageVisibility = Visibility.Collapsed;
        }

        public event Action Changed;

        public event Action<StorePageModel> Closed;

        // The main button: Play opens Nagi's game page for the game in the library, the others Steam.
        public event Action<Guid> PlayRequested;

        public event Action<StoreGame, StoreMainButton> SteamRequested;

        public event Action<Uri, string> TrailerRequested;

        public event Action WishlistChanged;

        public event Action WishlistRefused;

        public event Action<StorePageModel> AllPricesRequested;

        public StorePageModel Model { get; private set; }

        public bool IsOpen => Model != null;
        internal bool MediaOpen => Model?.Zone == StorePageZone.Viewer;

        public StoreMainButton Main { get; private set; }

        public int ShotIndex => Model?.Zone == StorePageZone.Buttons ? -1 : shotIndex;

        public HintPlace HintPlace => Model?.Zone == StorePageZone.Viewer ? HintPlace.StoreShot
            : Model?.ShowWishlist == true && Model.FocusedButton != StorePageButton.Wishlist ? HintPlace.StorePageWishlist : HintPlace.StorePage;

        public string HintAction => Words.Say(HintActionKey);

        internal string HintActionKey
        {
            get
            {
                if (Model == null) return null;
                if (Model.TrailerFocused) return "NagiCoreTextTrailer";
                switch (Model.FocusedButton)
                {
                    case null: return "NagiCoreTextView";
                    case StorePageButton.Wishlist: return "NagiCoreTextWishlist";
                    case StorePageButton.AllPrices: return "NagiCoreTextAllPrices";
                    default: return StorePageText.LabelKey(Main);
                }
            }
        }

        internal SteamDlcOwnership DlcOwnership { get; set; }
        private bool isDlc;

        public void Open(StoreTile tile, string country, bool loadOffer = false, IReadOnlyCollection<int> kinds = null)
        {
            isDlc = kinds == StoreItemKinds.Dlc;
            tile.DlcOwned = isDlc && DlcOwnership?.Kept(tile.Game.AppId, out _) == true;
            var model = new StorePageModel(tile, showOffer: !loadOffer) { Background = tile.PagePicture, Facts = tile.Game.Release };
            model.PlayTrailer = new ActionCommand(() => OpenTrailer(model));
            Model = model;
            opened++;
            currency = StoreCurrencies.For(country, null);
            model.StoreCurrency = currency.Code;
            Main = StorePageText.Main(tile.Game, !isDlc && ownedGame(tile.Game) != null, model.DlcOwned);
            model.MainLabel = StorePageText.Label(Main);
            model.SaleEnds = StorePageText.SaleEnds(tile.Game.SaleEnds);
            model.Reviews = StorePageText.Reviews(tile.Game.ReviewPercent, tile.Game.Reviews);
            model.ShowWishlist = wishlist != null && signedIn() && !model.DlcOwned && Main != StoreMainButton.Play;
            if (model.ShowWishlist) ShowWishlist(model, opened);
            shotIndex = 0;
            live.StorePageVisibility = Visibility.Visible;
            NagiLog.Info($"Store page: {tile.Game.AppId}, {Main}");
            counts?.ShowStore(model);
            Changed?.Invoke();
            LoadLogo(model);
            LoadDetails(model, country, opened, loadOffer, kinds);
            LoadCheck(model, opened);
            RefreshDlcOwnership();
        }

        internal async void RefreshDlcOwnership()
        {
            var model = Model;
            if (!isDlc || model == null || DlcOwnership == null) return;
            var appId = model.Game.AppId;
            var revision = DlcOwnership.Revision;
            ApplyDlcOwnership(model, DlcOwnership.Kept(appId, out var fresh) == true);
            if (fresh) return;
            var owned = await DlcOwnership.Check(appId);
            if (ReferenceEquals(model, Model) && revision == DlcOwnership.Revision)
                ApplyDlcOwnership(model, owned == true);
        }

        private void ApplyDlcOwnership(StorePageModel model, bool owned)
        {
            if (owned == model.DlcOwned) return;
            model.SetDlcOwned(owned);
            Main = StorePageText.Main(model.Game, false, owned);
            model.MainLabel = StorePageText.Label(Main);
            if (owned && model.FocusedButton == StorePageButton.Wishlist) model.ButtonIndex = 0;
            model.ShowWishlist = !owned && wishlist != null && signedIn();
            if (model.ShowWishlist) ShowWishlist(model, opened);
            if (!owned) LoadCheck(model, opened);
            ShowPrices();
        }

        public void Close()
        {
            if (Model == null) return;
            var model = Model;
            Model = null;
            opened++;
            counts?.ShowStore(null);
            live.StorePageVisibility = Visibility.Collapsed;
            Closed?.Invoke(model);
        }

        // The page owns every button but LT/RT and View while it is open.
        public void Handle(NagiInput input)
        {
            var model = Model;
            if (model == null) return;
            var press = input.Kind == InputKind.Press;
            switch (input.Action)
            {
                case NagiAction.Back:
                    if (!press) return;
                    if (model.Zone == StorePageZone.Viewer) CloseViewer();
                    else Close();
                    break;
                case NagiAction.Confirm:
                    if (!press) return;
                    if (model.TrailerFocused)
                    {
                        OpenTrailer(model);
                        return;
                    }
                    if (model.Zone == StorePageZone.Shots) OpenViewer();
                    else if (model.FocusedButton == StorePageButton.Main) RunMain();
                    else if (model.FocusedButton == StorePageButton.Wishlist) ToggleWishlist();
                    else if (model.FocusedButton == StorePageButton.AllPrices) AllPricesRequested?.Invoke(model);
                    break;
                case NagiAction.Search:
                    if (press && model.Zone != StorePageZone.Viewer) ToggleWishlist();
                    break;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    var step = input.Action == NagiAction.MoveRight ? 1 : -1;
                    if (model.Zone == StorePageZone.Buttons) model.ButtonIndex = Math.Max(0, Math.Min(model.Buttons.Count - 1, model.ButtonIndex + step));
                    else FocusShot(shotIndex + step);
                    break;
                case NagiAction.MoveDown:
                    if (model.Zone == StorePageZone.Buttons && (model.Trailer != null || model.Shots.Count > 0))
                    {
                        model.Zone = StorePageZone.Shots;
                        FocusShot(model.Trailer != null ? -1 : shotIndex);
                    }

                    break;
                case NagiAction.MoveUp:
                    if (model.Zone == StorePageZone.Shots)
                    {
                        model.Zone = StorePageZone.Buttons;
                        FocusShot(-1);
                    }

                    break;
                default:
                    return;
            }

            Changed?.Invoke();
        }

        public void RunMain()
        {
            var model = Model;
            if (model == null) return;
            var id = ownedGame(model.Game);
            NagiLog.Info($"Store page: {Main} {model.Game.AppId}");
            if (Main == StoreMainButton.Play && id != null) PlayRequested?.Invoke(id.Value);
            else SteamRequested?.Invoke(model.Game, Main);
        }

        private void ShowWishlist(StorePageModel model, int openedAs)
        {
            void Label(bool on)
            {
                model.OnWishlist = on;
                model.WishlistLabel = Words.Say(on ? "NagiCoreTextOnWishlist" : "NagiCoreTextAddToWishlist");
            }

            var known = wishlist.Has(model.Game.AppId);
            Label(known == true);
            if (known != null) return;
            wishlist.Read().ContinueWith(task => dispatcher.BeginInvoke(new Action(() =>
            {
                if (opened == openedAs && !changing) Label(wishlist.Has(model.Game.AppId) == true);
            })));
        }

        private void ToggleWishlist()
        {
            var model = Model;
            if (model == null || !model.ShowWishlist || changing) return;
            changing = true;
            var openedAs = opened;
            wishlist.Toggle(model.Game.AppId).ContinueWith(task =>
            {
                var now = task.Status == TaskStatus.RanToCompletion ? task.Result : null;
                dispatcher.BeginInvoke(new Action(() =>
                {
                    changing = false;
                    if (now == null)
                    {
                        WishlistRefused?.Invoke();
                        return;
                    }

                    if (opened == openedAs)
                    {
                        model.OnWishlist = now.Value;
                        model.WishlistLabel = Words.Say(now.Value ? "NagiCoreTextOnWishlist" : "NagiCoreTextAddToWishlist");
                    }

                    WishlistChanged?.Invoke();
                    Changed?.Invoke();
                }));
            });
        }

        private void FocusShot(int index)
        {
            var model = Model;
            if (model == null) return;
            var inMedia = model.Zone != StorePageZone.Buttons;
            if (inMedia)
            {
                var first = model.Zone == StorePageZone.Shots && model.Trailer != null ? -1 : 0;
                shotIndex = Math.Max(first, Math.Min(model.Shots.Count - 1, index));
            }
            model.TrailerFocused = inMedia && shotIndex == -1;
            for (var i = 0; i < model.Shots.Count; i++) model.Shots[i].IsFocused = inMedia && i == shotIndex;
            if (model.Zone == StorePageZone.Viewer) ShowViewed();
        }

        private void OpenTrailer(StorePageModel model)
        {
            if (model != Model || model.Trailer == null || model.Zone == StorePageZone.Viewer) return;
            model.Zone = StorePageZone.Shots;
            FocusShot(-1);
            Changed?.Invoke();
            TrailerRequested?.Invoke(model.Trailer, model.Name);
        }

        private void OpenViewer()
        {
            if (Model == null || Model.Shots.Count == 0) return;
            Model.Zone = StorePageZone.Viewer;
            ShowViewed();
        }

        private void CloseViewer()
        {
            Model.Zone = StorePageZone.Shots;
            Model.Viewed = null;
            FocusShot(shotIndex);
        }

        private void ShowViewed()
        {
            var model = Model;
            var shot = model.Shots[shotIndex];
            model.ViewedCount = (shotIndex + 1) + " / " + model.Shots.Count;
            model.Viewed = shot.Picture;
            Picture(shot.Url, ViewerDecodeWidth, picture =>
            {
                if (Model == model && model.Zone == StorePageZone.Viewer && model.Shots.IndexOf(shot) == shotIndex) model.Viewed = picture;
            });
        }

        private void LoadDetails(StorePageModel model, string country, int openedAs, bool loadOffer, IReadOnlyCollection<int> kinds)
        {
            var game = model.Game;
            client.Details(game.AppId, country).ContinueWith(task =>
            {
                var details = task.Status == TaskStatus.RanToCompletion ? task.Result : null;
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (opened != openedAs) return;
                    if (details == null)
                    {
                        NagiLog.Info($"Store page: no details for {game.AppId}");
                        return;
                    }

                    model.Facts = StorePageText.Facts(details.Released ?? game.Release, details.Genres, details.Developer);
                    model.Description = details.Description;
                    model.Trailer = details.Trailer;
                    if (details.TrailerThumbnail != null)
                        Picture(details.TrailerThumbnail.AbsoluteUri, ShotDecodeWidth, picture => model.TrailerPicture = picture);
                    model.Metacritic = details.Metacritic == null ? null : Words.Say("NagiCoreTextMetacritic0", details.Metacritic.Value);
                    foreach (var url in details.Screenshots)
                    {
                        var shot = new StoreShot(url);
                        model.Shots.Add(shot);
                        Picture(url, ShotDecodeWidth, picture => shot.Picture = picture);
                    }

                    var behind = details.Screenshots.FirstOrDefault() ?? details.Background;
                    if (behind != null) Picture(behind, ArtDecodeWidth, picture => model.Background = picture);
                    Changed?.Invoke();
                }));
            });

            client.Items(new[] { game.AppId }, country, reviews: true, kinds: kinds).ContinueWith(task =>
            {
                var found = task.Status == TaskStatus.RanToCompletion ? task.Result?.FirstOrDefault(item => item.AppId == game.AppId) : null;
                if (found == null) return;
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (opened != openedAs) return;
                    model.Reviews = model.Reviews ?? StorePageText.Reviews(found.ReviewPercent, found.Reviews);
                    model.SaleEnds = model.SaleEnds ?? StorePageText.SaleEnds(found.SaleEnds);
                    if (!loadOffer) return;
                    model.SetOffer(found);
                    Main = StorePageText.Main(found, ownedGame(found) != null);
                    model.MainLabel = StorePageText.Label(Main);
                    Changed?.Invoke();
                    LoadCheck(model, openedAs);
                }));
            });
        }

        public static bool NeedsCheck(StoreGame game, StoreMainButton main) =>
            main == StoreMainButton.BuyInSteam && !game.IsFree && game.Price != null && game.PriceCents > 0;

        // Keyshop prices was switched, or the check arrived: the view is built again from the kept check.
        public void ShowPrices()
        {
            var model = Model;
            if (model == null) return;
            model.Prices = model.DlcOwned ? null : StorePriceView.Build(model.Check, model.Game, currency, keyshops());
            var focused = model.FocusedButton;
            model.ShowAllPrices = model.Prices != null;
            if (focused == StorePageButton.AllPrices && !model.ShowAllPrices) model.ButtonIndex = 0;
            Changed?.Invoke();
        }

        private void LoadCheck(StorePageModel model, int openedAs)
        {
            if (prices == null || !NeedsCheck(model.Game, Main)) return;
            var game = model.Game;
            prices.Check(game.AppId, currency).ContinueWith(task =>
            {
                var check = task.Status == TaskStatus.RanToCompletion ? task.Result : null;
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (opened != openedAs) return;
                    NagiLog.Info($"Store page: price check for {game.AppId}: " + (check == null ? "none" : check.Source + " " + check.Currency));
                    if (check == null) return;
                    model.Check = check;
                    ShowPrices();
                }));
            });
        }

        private void LoadLogo(StorePageModel model)
        {
            var url = $"{StoreItems.Assets}steam/apps/{model.Game.AppId}/logo.png";
            pictures.Decode(url, LogoDecodeWidth).ContinueWith(task =>
            {
                if (task.Status != TaskStatus.RanToCompletion || task.Result == null) return;
                var picture = task.Result;
                var lightShadow = false;
                try { lightShadow = LogoShape.NeedsLightShadow(picture); }
                catch (Exception error) when (error is ArgumentException || error is InvalidOperationException || error is NotSupportedException)
                {
                    NagiLog.Info("Store: logo contrast unavailable (" + error.GetType().Name + ")");
                }
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (Model != model) return;
                    model.LogoNeedsLightShadow = lightShadow;
                    model.Logo = picture;
                }));
            }, TaskScheduler.Default);
        }

        private void Picture(string url, int width, Action<ImageSource> shown)
        {
            pictures.Decode(url, width).ContinueWith(task =>
            {
                if (task.Status == TaskStatus.RanToCompletion && task.Result != null)
                    dispatcher.BeginInvoke(new Action(() => shown(task.Result)));
            }, TaskScheduler.Default);
        }
    }
}
