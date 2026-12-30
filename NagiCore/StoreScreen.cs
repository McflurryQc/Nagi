using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Playnite.SDK;

namespace Nagi.Core
{
    internal sealed class StoreOrigin
    {
        public StoreOrigin(string backLabel, Action returnTo, bool isDlc = false)
        {
            BackLabel = backLabel;
            ReturnTo = returnTo;
            IsDlc = isDlc;
        }

        public string BackLabel { get; }
        public Action ReturnTo { get; }
        public bool IsDlc { get; }
    }

    public sealed class StoreTile : Observable
    {
        private bool isFocused;
        private bool inLibrary;
        private bool dlcOwned;
        private bool isHistoricalLow;
        private ImageSource picture;
        private WeakReference<ImageSource> lastPoster;

        public StoreTile(StoreGame game, bool owned)
        {
            Game = game;
            inLibrary = owned;
            offerPrice = StoreText.Price(game);
            offerDiscount = game.Discount > 0 && !game.IsFree ? "-" + game.Discount + "%" : game.FreeToKeep ? "-100%" : null;
        }

        public StoreGame Game { get; }
        public double Width => StoreGrid.TileWidth;
        public Thickness Margin => new Thickness(0, 0, StoreGrid.TileGap, 0);
        public ICommand EditAlert { get; internal set; }
        public bool CanAlert => EditAlert != null;
        public string AlertText { get; internal set; }
        public string AlertSource { get; internal set; }
        public bool Reached { get; internal set; }
        public bool Tracked => AlertText != null;
        public string Name => Game.Name;
        private readonly string offerPrice;
        private readonly string offerDiscount;
        public string PriceText => DlcOwned ? null : offerPrice;
        public string OldPrice => DlcOwned ? null : Game.OldPrice;
        public bool HasOldPrice => !string.IsNullOrEmpty(OldPrice);
        public string DiscountText => DlcOwned ? null : offerDiscount;
        public bool HasDiscount => DiscountText != null;
        public bool InLibrary
        {
            get => inLibrary;
            set
            {
                Set(ref inLibrary, value);
                Notify(nameof(HasOwnershipBadge));
            }
        }
        public bool DlcOwned
        {
            get => dlcOwned;
            internal set
            {
                if (dlcOwned == value) return;
                Set(ref dlcOwned, value);
                Notify(nameof(HasOwnershipBadge));
                Notify(nameof(OwnershipText));
                Notify(nameof(PriceText));
                Notify(nameof(OldPrice));
                Notify(nameof(HasOldPrice));
                Notify(nameof(DiscountText));
                Notify(nameof(HasDiscount));
            }
        }
        public bool HasOwnershipBadge => InLibrary || DlcOwned;
        public string OwnershipText => Words.Say(DlcOwned ? "NagiCoreTextDlcOwned" : "NagiCoreTextInLibrary");
        public bool IsHistoricalLow { get => isHistoricalLow; set => Set(ref isHistoricalLow, value); }
        public string HistoricalLowText => Words.Say("NagiCoreTextHistoricalLow");
        internal BoundPictures Posters { get; set; }

        // A visible brush can still have the poster after a long search evicted it from the cache.
        internal ImageSource PagePicture => lastPoster != null && lastPoster.TryGetTarget(out var shown) ? shown : Picture;

        public ImageSource Picture
        {
            get
            {
                if (Posters == null) return picture;
                var poster = Posters.Read(Game.Picture, PosterReady);
                if (poster != null)
                {
                    if (lastPoster == null) lastPoster = new WeakReference<ImageSource>(poster);
                    else lastPoster.SetTarget(poster);
                }
                return poster;
            }
            set
            {
                Posters = null;
                lastPoster = null;
                Set(ref picture, value);
            }
        }

        private void PosterReady() => Notify(nameof(Picture));
        public bool IsFocused { get => isFocused; set => Set(ref isFocused, value); }
    }

    public sealed class StoreRowView
    {
        public StoreRowView(StoreRow row)
        {
            Row = row;
            Title = row.TitleFromGames?.Invoke(row.Games) ?? row.Title;
        }

        public StoreRow Row { get; }
        public string AlertCounts { get; internal set; }
        public string Title { get; }
        public ObservableCollection<StoreTile> Tiles { get; } = new ObservableCollection<StoreTile>();
    }

    public sealed class StoreTabItem : Observable, ICurrentItem
    {
        private bool isCurrent;

        public StoreTabItem(string name, Action pick)
        {
            Name = name;
            Text = StoreTabs.Label(name);
            Pick = new ActionCommand(pick);
        }

        public string Name { get; }
        public string Text { get; }
        public ICommand Pick { get; }
        public bool IsCurrent { get => isCurrent; set => Set(ref isCurrent, value); }
    }

    public sealed class StoreModel : Observable
    {
        private IReadOnlyList<StoreTabItem> tabs = new StoreTabItem[0];
        private string note;
        private string offline;
        private string wishlistSummary;
        private Visibility wishlistSlot = Visibility.Collapsed;
        private bool active;
        private StorePageModel page;
        private StoreSearchModel search;
        private StoreAllPricesModel allPrices;

        public string Title => Words.Say("NagiCoreTextStore");
        public ICommand Back { get; internal set; }
        public IReadOnlyList<StoreTabItem> Tabs { get => tabs; set => Set(ref tabs, value); }
        public ObservableCollection<StoreRowView> Rows { get; } = new ObservableCollection<StoreRowView>();
        public string Note { get => note; set => Set(ref note, value); }
        private AlertEditor editor;
        private AlertCard notice;
        public AlertEditor Editor { get => editor; internal set { Set(ref editor, value); Notify(nameof(FooterOpacity)); } }
        public double FooterOpacity => Editor == null ? 1 : 0;
        public AlertCard Notice { get => notice; internal set => Set(ref notice, value); }
        public string WishlistSummary { get => wishlistSummary; set => Set(ref wishlistSummary, value); }
        public Visibility WishlistSlot { get => wishlistSlot; set => Set(ref wishlistSlot, value); }
        public string Offline { get => offline; set => Set(ref offline, value); }
        public bool Active { get => active; set => Set(ref active, value); }
        public StorePageModel Page { get => page; set => Set(ref page, value); }
        public StoreSearchModel Search { get => search; set => Set(ref search, value); }
        public StoreAllPricesModel AllPrices { get => allPrices; set => Set(ref allPrices, value); }
    }

    public static class StoreText
    {
        public static string Price(StoreGame game)
        {
            if (game.IsFree) return Words.Say("NagiCoreTextFree");
            if (game.Price != null) return game.Price;
            return string.IsNullOrWhiteSpace(game.Release) ? Words.Say("NagiCoreTextComingSoon") : game.Release;
        }

        public static string WishlistSummary(int count) => count == 0 ? null
            : count == 1 ? Words.Say("NagiCoreText1WishlistGameOnSale") : Words.Say("NagiCoreText0WishlistGamesOnSale", count);

        public static string Offline(DateTime savedAt) => Words.Say("NagiCoreTextOfflinePricesFrom0", Dates.Day(savedAt, DateTime.Now));
    }

    public static class StoreGrid
    {
        internal const double TileWidth = 260;
        internal const double TileGap = 32;
        internal const double TileStride = TileWidth + TileGap;

        public static int Nearest(int fromIndex, double fromOffset, int toCount, double toOffset)
        {
            if (toCount <= 0) return 0;
            var target = fromIndex + (toOffset - fromOffset) / TileStride;
            return (int)Math.Max(0, Math.Min(toCount - 1, Math.Round(target)));
        }

        public static bool WantsMore(int index, int count, int within = 5) => count > 0 && index >= count - within;

        public static List<StoreGame> TakeUnseen(IEnumerable<StoreGame> games, HashSet<int> shown) =>
            games.Where(game => shown.Add(game.AppId)).ToList();

        public static async Task<List<StoreGame>> MoreUnseen(StoreRow row, HashSet<int> shown, Func<Task<int>> read,
            Func<bool> isCurrent)
        {
            while (row.More && isCurrent())
            {
                var before = row.Games.Count;
                if (await read() < 0 || !isCurrent()) break;
                var games = TakeUnseen(row.Games.Skip(before), shown);
                if (games.Count > 0) return games;
            }

            return new List<StoreGame>();
        }

        internal static IEnumerable<StoreRowView> NextShelves(List<StoreRowView> ready, int displayed) =>
            ready.Skip(displayed).Take(2);

        // The rows that may join the shown ones: in the tab's order, each after every row above it has answered, empty
        // ones left out.
        public static List<StoreRow> Joinable(IEnumerable<StoreRow> rows, ICollection<StoreRow> settled, ICollection<StoreRow> shown)
        {
            var join = new List<StoreRow>();
            foreach (var row in rows)
            {
                if (!settled.Contains(row)) break;
                if (!shown.Contains(row) && row.Games.Count > 0) join.Add(row);
            }

            return join;
        }
    }

    // The Store section (NagiStoreHost, shown through NagiLive.StoreVisibility): Steam's store in tabs of rows. LB/RB change
    // tab; A opens a game's store page. Rows load one after another in the tab's order and join the end of the list as
    // they come; genre rows go one at a time, so a tab of 22 searches doesn't make Steam turn Nagi away.
    public sealed partial class StoreScreen
    {
        public const string HostName = "NagiStoreHost";
        public const string FocusName = "NagiStoreFocus";
        public const string RowsName = "NagiStoreRows";
        public const string RowsScrollName = "NagiStoreRowsScroll";
        public const string ShotsName = "NagiStoreShots";
        public const string PricesListName = "NagiStorePricesList";
        public const string ResultsName = "NagiStoreResults";
        internal const int TileDecodeWidth = 420;
        private const double Room = 10;

        private readonly IPlayniteAPI api;
        private readonly LiveState live;
        private readonly StoreClient client;
        private readonly StoreLists lists;
        private readonly Func<string> chosenCountry;
        private readonly Func<bool> signedIn;
        private readonly Func<bool> keyshops;
        private readonly StoreModel model = new StoreModel();
        private readonly SemaphoreSlim steam = new SemaphoreSlim(4);
        private readonly HashSet<StoreRow> loading = new HashSet<StoreRow>();
        private Task genreChain = Task.FromResult(0);

        // A tab of genre searches sent back to back gets Nagi turned away (429).
        private static readonly TimeSpan GenreGap = TimeSpan.FromSeconds(1);

        private sealed class TabRows
        {
            public TabRows(List<StoreRow> rows) { Rows = rows; }

            public List<StoreRow> Rows { get; }
            public List<StoreRowView> Views { get; } = new List<StoreRowView>();
            public HashSet<StoreRow> Placed { get; } = new HashSet<StoreRow>();
            public HashSet<int> AppIds { get; } = new HashSet<int>();
        }

        private readonly Dictionary<string, TabRows> tabRows = new Dictionary<string, TabRows>();
        private readonly Dictionary<string, DateTime> tabLoadedAt = new Dictionary<string, DateTime>();
        private readonly HashSet<StoreRow> paging = new HashSet<StoreRow>();
        private readonly HashSet<StoreRow> settled = new HashSet<StoreRow>();
        private readonly BoundPictures decoded;
        private DispatcherOperation placement;
        private bool waitingForFrame;
        private ContentControl host;
        private MotionPublisher motion;

        // Tells the glass to follow surfaces that move without layout, such as the tiles' badges while a tab slides in.
        public Action<TimeSpan> FollowGlass { get; set; }
        private FrameworkElement focusElement;
        private ItemsControl rowsControl;
        private ScrollViewer rowsScroll;
        private StoreTile focusedTile;
        private bool bringQueued;
        private StoreCatalog catalog;
        private StoreOwned owned = new StoreOwned();
        private int libraryVersion = 1;
        private int ownedVersion;
        private List<StoreGenre> forYou;
        private string country;
        private int tabIndex;
        private int rowIndex;
        private int tileIndex;
        private int generation;
        private bool awaitingRefresh;

        public StoreScreen(IPlayniteAPI api, LiveState live, StoreClient client, StoreLists lists, StorePictures pictures,
            Func<string> chosenCountry, Func<bool> signedIn, StoreWishlist wishlist, PlayerCounts counts, InputRouter input,
            StorePrices prices = null, StoreShops shops = null, Func<bool> keyshops = null)
        {
            this.api = api;
            Prices = prices;
            Shops = shops;
            this.keyshops = keyshops ?? (() => true);
            this.live = live;
            this.client = client;
            this.lists = lists;
            decoded = new BoundPictures(64, url => pictures.Decode(url, TileDecodeWidth));
            this.chosenCountry = chosenCountry;
            this.signedIn = signedIn;
            Wishlist = wishlist;
            Page = new StorePage(live, client, pictures, counts, game => owned.Find(game), Dispatcher.CurrentDispatcher, wishlist, signedIn,
                prices, this.keyshops);
            Page.WishlistChanged += ForgetWishlist;
            Search = new StoreSearch(live, client, () => Country, game => owned.Has(game), PreparePictures, input,
                () => IsShown && !Page.IsOpen && Application.Current?.MainWindow?.IsActive == true, Dispatcher.CurrentDispatcher);
            Search.Changed += () =>
            {
                if (Search.IsOpen && model.Search == null) RevealLayer("NagiStoreSearch");
                model.Search = Search.IsOpen ? Search.Model : null;
                BringResultIntoView(Search.ResultIndex);
                FocusMoved?.Invoke();
            };
            Search.ResultRequested += tile => Page.Open(tile, Country);
            Page.Changed += () =>
            {
                if (model.Page != Page.Model) live.BackLabel = PageBackLabel;
                if (Page.Model != null && model.Page != Page.Model) RevealLayer("NagiStorePage");
                model.Page = Page.Model;
                BringShotIntoView(Page.ShotIndex, Page.Model?.TrailerFocused == true);
                FocusMoved?.Invoke();
            };
            AllPrices = new StoreAllPrices(live, shops, Dispatcher.CurrentDispatcher);
            model.Back = new ActionCommand(() =>
            {
                if (Page.IsOpen) Handle(new NagiInput(PadButton.B, NagiAction.Back, InputKind.Press, InputSource.Keyboard));
            });
            Page.AllPricesRequested += page => AllPrices.Open(page, Country);
            AllPrices.Changed += () =>
            {
                live.BackLabel = AllPrices.Model.Page.Name;
                if (model.AllPrices != AllPrices.Model) RevealLayer("NagiStorePrices");
                model.AllPrices = AllPrices.Model;
                BringOfferIntoView(AllPrices.Focus);
                FocusMoved?.Invoke();
            };
            AllPrices.Closed += () =>
            {
                live.BackLabel = PageBackLabel;
                model.AllPrices = null;
                FocusMoved?.Invoke();
            };
            Page.Closed += _ =>
            {
                live.BackLabel = null;
                model.Page = null;
                if (IsFromElsewhere)
                {
                    IsFromElsewhere = false;
                    live.StoreVisibility = IsShown ? Visibility.Visible : Visibility.Collapsed;
                    var back = origin?.ReturnTo;
                    origin = null;
                    ElsewherePageClosed?.Invoke(back);
                    return;
                }

                Search.Resume();
                if (CurrentTab == StoreTabs.Wishlist && !tabRows.ContainsKey(StoreTabs.Wishlist)) OpenTab(tabIndex, false);
                else
                {
                    ShowFocus();
                    PreloadWishlist();
                }
            };
            live.StoreVisibility = Visibility.Collapsed;
        }

        public StoreWishlist Wishlist { get; }

        public StorePrices Prices { get; }

        public StoreShops Shops { get; }

        public StorePage Page { get; }

        public StoreAllPrices AllPrices { get; }

        public StoreSearch Search { get; }

        public event Action SteamStoreRequested;

        public event Action FocusMoved;

        public bool IsShown { get; private set; }

        // A store page opened from another screen (a friend's game, a game's DLC) over that screen, not in the Store.
        internal bool IsFromElsewhere { get; private set; }
        internal bool CanSwitchFromOutsidePage => origin?.IsDlc == true && !AllPrices.IsOpen
            && Page.Model?.Zone != StorePageZone.Viewer;

        // With the way back to the screen it was opened from, when that screen gave one.
        internal event Action<Action> ElsewherePageClosed;

        private StoreOrigin origin;

        private string PageBackLabel => origin?.BackLabel ?? Words.Say("NagiCoreTextStore");

        public StoreModel Model => model;

        public StoreOwned Owned => owned;

        public string Country => country ?? Currency.Country;

        public StoreCurrency Currency => StoreCurrencies.For(chosenCountry(), StoreCurrencies.WindowsRegion());

        public bool AtTop => !AllPrices.IsOpen && !Page.IsOpen && !Search.IsOpen && (rowIndex == 0 || model.Rows.Count == 0);

        public HintPlace HintPlace => model.Editor != null ? model.Editor.Hints : AllPrices.IsOpen ? AllPrices.HintPlace : Page.IsOpen ? Page.HintPlace : Search.IsOpen ? Search.HintPlace :
            CurrentTab != StoreTabs.Wishlist ? HintPlace.Store :
            Focused()?.CanAlert == true ? HintPlace.StoreAlert : HintPlace.StoreWishlistEmpty;

        public string HintAction => HintPlace == HintPlace.StoreAlert ? (Focused().Tracked ? "NagiCoreTextAlertEdit" : "NagiCoreTextAlertSet") : !AllPrices.IsOpen && Page.IsOpen ? Page.HintActionKey : null;

        private string CurrentTab => tabIndex < model.Tabs.Count ? model.Tabs[tabIndex].Name : StoreTabs.Featured;

        public void Attach(Window window, MotionPublisher publisher)
        {
            motion = publisher;
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null)
            {
                NagiLog.Info($"Store: the theme has no {HostName}");
                return;
            }

            host.Content = model;
            var initialCountry = Country;
            _ = Task.Run(() => lists.Read(initialCountry));
            api.Database.Games.ItemCollectionChanged += (s, e) => Interlocked.Increment(ref libraryVersion);
            api.Database.Games.ItemUpdated += (s, e) => Interlocked.Increment(ref libraryVersion);
        }

        private void RevealLayer(string name)
        {
            if (host == null) return;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                var layer = VisualTree.Named<FrameworkElement>(host, name);
                if (layer?.IsVisible == true) motion.Reveal(layer, y: 14, opacity: 0.45, duration: motion.Profile.Move);
            }), DispatcherPriority.Loaded);
        }

        private void FindFocusElement()
        {
            var found = host == null ? null : VisualTree.Named<FrameworkElement>(host, FocusName);
            if (found == null || found == focusElement) return;
            focusElement = found;
            focusElement.IsKeyboardFocusWithinChanged += (s, e) => 
            {
                model.Active = focusElement.IsKeyboardFocusWithin;
                Search.Model.Active = model.Active;
            };
        }

        internal void OpenFrom(StoreOrigin source, StoreTile tile, bool loadOffer = false)
        {
            AllPrices.Close();
            Page.Close();
            Search.Close();
            BuildOwned();
            IsFromElsewhere = true;
            origin = source;
            live.StoreVisibility = Visibility.Visible;
            Page.Open(tile, Country, loadOffer, source.IsDlc ? StoreItemKinds.Dlc : null);
            Focus();
        }

        // Leaving for another section or Home: the page closes without going back where it came from.
        internal void CloseElsewherePage()
        {
            if (!IsFromElsewhere) return;
            AllPrices.Close();
            origin = null;
            Page.Close();
        }

        public void Show(bool shown)
        {
            if (IsShown == shown) return;
            if (!shown) CancelPlacement();
            IsShown = shown;
            awaitingRefresh = shown;
            live.StoreVisibility = shown ? Visibility.Visible : Visibility.Hidden;
        }

        internal bool ResumeDisplayedTab()
        {
            var tab = CurrentTab;
            if (model.Rows.Count == 0 || catalog == null || ownedVersion != Volatile.Read(ref libraryVersion)
                || country != Currency.Country || signedIn() != (model.WishlistSlot == Visibility.Visible)
                || !tabLoadedAt.TryGetValue(tab, out var loaded) || DateTime.UtcNow - loaded > StoreClient.Fresh
                || !tabRows.TryGetValue(tab, out var state) || state.Views.Count != model.Rows.Count
                || state.Rows.Any(row => !settled.Contains(row) || row.Games.Count > 0 && !state.Placed.Contains(row)))
                return false;

            awaitingRefresh = false;
            return true;
        }

        internal void RefreshAfterSwitch()
        {
            awaitingRefresh = false;
            PrepareTabs();
            OpenTab(tabIndex, false);
        }

        // Starts loading the open tab's rows at idle. The visit's refresh places them.
        internal void Preload()
        {
            if (IsShown) return;
            PrepareTabs();
            if (model.Tabs.Count > 0) OpenTab(CurrentTab, changed: false, display: false);
        }

        private void PrepareTabs()
        {
            BuildOwned();
            var currency = Currency;
            if (catalog == null || country != currency.Country) Restart(currency.Country);
            var connected = signedIn();
            model.WishlistSlot = connected ? Visibility.Visible : Visibility.Collapsed;
            var offered = StoreTabs.Offered(connected);
            if (model.Tabs.Count != offered.Count)
            {
                var current = CurrentTab;
                model.Tabs = offered.Select((tab, index) => new StoreTabItem(tab, () => OpenTab(index, true))).ToList();
                tabIndex = Math.Max(0, model.Tabs.ToList().FindIndex(t => t.Name == current));
            }
        }

        // Nagi settings changed: a new currency loads every row again in its prices.
        public void Apply()
        {
            Page.ShowPrices();
            if (catalog == null || Currency.Country == country) return;
            Restart(Currency.Country);
            if (IsShown) OpenTab(tabIndex, false);
        }

        // Currency or Steam sign-in changed: everything is fetched again.
        public void Restart(string newCountry)
        {
            CancelPlacement();
            country = newCountry;
            generation++;
            // First entry can open Search before the deferred catalog initialization.
            if (catalog != null)
            {
                AllPrices.Close();
                Page.Close();
                Search.Close();
            }
            catalog = new StoreCatalog(client, () => Country, game => owned.Has(game), () => signedIn() && Wishlist != null ? Wishlist.Read() : Task.FromResult<List<int>>(null));
            if (alerts != null) catalog.Tracked = alerts.Ids;
            client.Forget();
            model.WishlistSummary = null;
            tabRows.Clear();
            tabLoadedAt.Clear();
            settled.Clear();
            loading.Clear();
            paging.Clear();
            model.Rows.Clear();
            model.Offline = null;
            NagiLog.Info("Store: prices for " + newCountry);
        }

        public void Focus()
        {
            FindFocusElement();
            if (focusElement == null)
            {
                host?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!IsShown && !IsFromElsewhere) return;
                    FindFocusElement();
                    if (focusElement != null) Focus();
                }), DispatcherPriority.Loaded);
                return;
            }

            focusElement.Focus();
            Keyboard.Focus(focusElement);
            ShowFocus();
        }

        public bool Handle(NagiInput input)
        {
            var press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            if (AllPrices.IsOpen)
            {
                AllPrices.Handle(input);
                return true;
            }

            if (Page.IsOpen)
            {
                Page.Handle(input);
                return true;
            }

            if (Search.IsOpen)
            {
                Search.Handle(input);
                return true;
            }

            switch (input.Action)
            {
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    Move(input.Action);
                    break;
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                    if (press) OpenTab(tabIndex + (input.Action == NagiAction.NextTab ? 1 : -1), true);
                    break;
                case NagiAction.Confirm:
                    if (press && Focused() is StoreTile tile) Page.Open(tile, Country);
                    break;
                case NagiAction.GameMenu:
                    if (press) Search.Open();
                    break;
                case NagiAction.Search:
                    if (!press) break;
                    if (CurrentTab != StoreTabs.Wishlist) SteamStoreRequested?.Invoke();
                    else if (Focused()?.CanAlert == true) OpenAlert(Focused());
                    break;
            }

            return true;
        }

        public StoreTile Focused() =>
            rowIndex < model.Rows.Count && tileIndex < model.Rows[rowIndex].Tiles.Count ? model.Rows[rowIndex].Tiles[tileIndex] : null;

        // A game's page came back with the wishlist or library changed: its marks follow.
        public void RefreshOwned()
        {
            BuildOwned();
            foreach (var tile in model.Rows.SelectMany(r => r.Tiles)) tile.InLibrary = owned.Has(tile.Game);
        }

        public void ForgetWishlist()
        {
            model.WishlistSummary = null;
            model.WishlistSlot = signedIn() ? Visibility.Visible : Visibility.Collapsed;
            if (tabRows.TryGetValue(StoreTabs.Wishlist, out var rows))
                foreach (var row in rows.Rows) settled.Remove(row);
            tabRows.Remove(StoreTabs.Wishlist);
            tabLoadedAt.Remove(StoreTabs.Wishlist);
            if (CurrentTab == StoreTabs.Wishlist) model.Rows.Clear();
        }

        private void OpenTab(int index, bool moved)
        {
            if (model.Tabs.Count == 0) return;
            index = Math.Max(0, Math.Min(model.Tabs.Count - 1, index));
            if (moved && index == tabIndex) return;
            CancelPlacement();
            var changed = index != tabIndex;
            var direction = Math.Sign(index - tabIndex);
            tabIndex = index;
            for (var i = 0; i < model.Tabs.Count; i++) model.Tabs[i].IsCurrent = i == tabIndex;
            if (motion != null) SlidingPill.In(host, SlidingPill.ChipPillName, motion)?.Follow();
            OpenTab(CurrentTab, changed, display: true);
            if (changed && moved && motion != null) motion.SlideTab(RowsScroll(), direction, FollowGlass);
            PreloadWishlist();
        }

        private void OpenTab(string tab, bool changed, bool display)
        {
            var stale = tabLoadedAt.TryGetValue(tab, out var at) && DateTime.UtcNow - at > StoreClient.Fresh;
            var rebuilt = !tabRows.ContainsKey(tab) || stale;
            if (!display && !rebuilt) return;
            if (rebuilt)
            {
                if (tab == StoreTabs.Wishlist) model.WishlistSummary = null;
                if (tabRows.TryGetValue(tab, out var previousRows))
                    foreach (var row in previousRows.Rows) settled.Remove(row);
                tabRows[tab] = new TabRows(StoreTabs.Rows(tab, ForYou(), Currency));
                tabLoadedAt[tab] = DateTime.UtcNow;
            }

            if (display && (changed || rebuilt || model.Rows.Count == 0))
            {
                rowIndex = 0;
                tileIndex = 0;
                model.Rows.Clear();
                var scroll = RowsScroll();
                if (scroll != null && scroll.VerticalOffset != 0) scroll.ScrollToVerticalOffset(0);
            }

            Fill(tab, display);
            if (display && model.Rows.Count == 0) FocusMoved?.Invoke();
        }

        private void PreloadWishlist()
        {
            if (!IsShown || awaitingRefresh || CurrentTab == StoreTabs.Wishlist || !signedIn()) return;
            if (tabRows.TryGetValue(StoreTabs.Featured, out var featured) && featured.Rows.Any(r => settled.Contains(r) && r.Games.Count > 0))
                OpenTab(StoreTabs.Wishlist, changed: false, display: false);
        }

        private List<StoreGenre> ForYou()
        {
            if (forYou != null) return forYou;
            try
            {
                forYou = StoreForYou.Pick(api.Database.Games.Where(g => !g.Hidden && g.Genres != null)
                    .Select(g => new KeyValuePair<IEnumerable<string>, ulong>(g.Genres.Select(x => x.Name).ToList(), g.Playtime)).ToList());
            }
            catch (Exception error)
            {
                NagiLog.Error("Store: For you genres failed", error);
                forYou = new List<StoreGenre>();
            }

            NagiLog.Info("Store: For you " + (forYou.Count == 0 ? "none" : string.Join(", ", forYou.Select(g => g.Name))));
            return forYou;
        }

        private void BuildOwned()
        {
            var version = Volatile.Read(ref libraryVersion);
            if (version == ownedVersion) return;
            var index = new StoreOwned();
            foreach (var game in api.Database.Games)
            {
                var steamId = game.PluginId == SteamAppIds.SteamLibrary && int.TryParse(game.GameId, out var id) ? id : 0;
                index.Add(game.Id, steamId, game.Name);
            }

            owned = index;
            ownedVersion = version;
        }

        private void Fill(string tab, bool display)
        {
            var state = tabRows[tab];
            var rows = state.Rows;
            var shownGeneration = generation;
            if (display)
            {
                if (rows.All(r => !settled.Contains(r))) model.Note = Words.Say("NagiCoreTextLoadingTheStore");
                Place(tab);
            }
            foreach (var row in rows.Where(r => !settled.Contains(r) && !r.Loaded && !loading.Contains(r)))
            {
                loading.Add(row);
                Task work;
                if (row.IsGenre)
                {
                    work = genreChain.ContinueWith(_ => LoadRow(row, shownGeneration)).Unwrap();
                    genreChain = work.ContinueWith(_ => Task.Delay(GenreGap)).Unwrap();
                }
                else work = Task.Run(async () =>
                {
                    await steam.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        await LoadRow(row, shownGeneration).ConfigureAwait(false);
                    }
                    finally
                    {
                        steam.Release();
                    }
                });
                work.ContinueWith(done => host?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    loading.Remove(row);
                    if (done.IsFaulted) NagiLog.Error("Store: " + row.Key + " failed", done.Exception);
                    if (shownGeneration != generation || !tabRows.TryGetValue(tab, out var currentRows) || currentRows != state) return;
                    Settle(row);
                    if (row.Kind == StoreRowKind.WishlistSale && signedIn() && row.Loaded)
                        model.WishlistSummary = StoreText.WishlistSummary(row.Games.Count);
                    if (IsShown && !awaitingRefresh && CurrentTab == tab) QueuePlacement();
                    if (tab == StoreTabs.Featured) PreloadWishlist();
                }), DispatcherPriority.Background));
            }
        }

        private Task LoadRow(StoreRow row, int shownGeneration)
        {
            if (shownGeneration != generation || row.Loaded) return Task.FromResult(false);
            return catalog.Load(row);
        }

        // A row that answered keeps its games for next time; one that didn't shows what was kept.
        private void Settle(StoreRow row)
        {
            settled.Add(row);
            var cache = row.Kind == StoreRowKind.Wishlist || row.Kind == StoreRowKind.WishlistSale ? wishlistLists : lists;
            if (cache == null) return;
            if (row.Loaded)
            {
                NagiLog.Info($"Store: {row.Key} {row.Games.Count} games");
                if (row.Games.Count > 0 || cache == wishlistLists) _ = cache.KeepAsync(Country, row.Key, row.Games, DateTime.Now);
                return;
            }

            var kept = cache.Read(Country);
            if (kept != null && kept.Rows.TryGetValue(row.Key, out var games) && games.Count > 0)
            {
                row.Games.Clear();
                row.Games.AddRange(games);
                row.OfflineSince = kept.SavedAt;
                NagiLog.Info($"Store: {row.Key} offline, {games.Count} kept games");
            }
            else NagiLog.Info($"Store: {row.Key} unavailable");
        }

        // Rows join in the tab's order: one waits for those above it, and an empty one is left out.
        private void QueuePlacement()
        {
            if (waitingForFrame || placement != null) return;
            placement = host.Dispatcher.BeginInvoke(new Action(() =>
            {
                placement = null;
                if (IsShown && !awaitingRefresh && tabRows.ContainsKey(CurrentTab)) Place(CurrentTab);
            }), DispatcherPriority.Background);
        }

        private void RowsRendered(object sender, EventArgs args)
        {
            CompositionTarget.Rendering -= RowsRendered;
            waitingForFrame = false;
            QueuePlacement();
        }

        private void CancelPlacement()
        {
            if (waitingForFrame) CompositionTarget.Rendering -= RowsRendered;
            waitingForFrame = false;
            placement?.Abort();
            placement = null;
        }

        private void Place(string tab)
        {
            var state = tabRows[tab];
            var rows = state.Rows;
            if (tab == StoreTabs.Wishlist && alerts != null)
            {
                if (rows.All(settled.Contains)) PlaceWishlist(rows);
                else
                {
                    model.Offline = null;
                    model.Note = Words.Say("NagiCoreTextLoadingTheStore");
                }
                return;
            }
            foreach (var row in StoreGrid.Joinable(rows, settled, state.Placed))
            {
                state.Placed.Add(row);
                var games = StoreGrid.TakeUnseen(row.Games, state.AppIds);
                if (games.Count == 0) continue;
                var view = new StoreRowView(row);
                var tiles = games.Select(game => new StoreTile(game, owned.Has(game))).ToList();
                PreparePictures(tiles);
                foreach (var tile in tiles) view.Tiles.Add(tile);
                state.Views.Add(view);
                if (row.Kind == StoreRowKind.Wishlist || row.Kind == StoreRowKind.WishlistSale) MarkLows(tiles);
            }

            var hadRows = model.Rows.Count > 0;
            // Prewarming can make the entire tab ready at once. Let WPF render the first
            // shelves before asking it to create the next set of poster templates.
            foreach (var view in StoreGrid.NextShelves(state.Views, model.Rows.Count))
            {
                foreach (var tile in view.Tiles) tile.InLibrary = owned.Has(tile.Game);
                model.Rows.Add(view);
            }

            if (model.Rows.Count < state.Views.Count && !waitingForFrame)
            {
                waitingForFrame = true;
                CompositionTarget.Rendering += RowsRendered;
            }

            var allSettled = rows.All(settled.Contains);
            if (model.Rows.Count > 0) model.Note = null;
            else if (allSettled) model.Note = rows.Any(r => r.Loaded) ? Words.Say("NagiCoreTextNothingHereRightNow") : Words.Say("NagiCoreTextSteamsStoreCantBeReachedRightNow");
            var offlineSince = rows.Min(row => row.OfflineSince);
            model.Offline = offlineSince.HasValue ? StoreText.Offline(offlineSince.Value) : null;
            if (!hadRows && model.Rows.Count > 0) ShowFocus();
        }

        // Wishlist tiles at their historical low, from GG.deals in one request; the tiles never wait for it.
        private void MarkLows(List<StoreTile> tiles)
        {
            var priced = tiles.Where(t => !t.InLibrary && !t.Game.IsFree && t.Game.PriceCents > 0).ToList();
            if (Prices == null || priced.Count == 0) return;
            var currency = StoreCurrencies.For(Country, null);
            var shownGeneration = generation;
            Prices.Badges(priced.Select(t => t.Game.AppId).ToList(), currency).ContinueWith(task =>
            {
                if (task.Status != TaskStatus.RanToCompletion) return;
                host?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (shownGeneration != generation) return;
                    foreach (var tile in priced)
                    {
                        task.Result.TryGetValue(tile.Game.AppId, out var check);
                        tile.IsHistoricalLow = PriceVerdicts.IsHistoricalLow(tile.Game.PriceCents, check, currency);
                    }
                }));
            });
        }

        private void Move(NagiAction action)
        {
            if (model.Rows.Count == 0) return;
            var row = model.Rows[rowIndex];
            if (action == NagiAction.MoveLeft) tileIndex = Math.Max(0, tileIndex - 1);
            else if (action == NagiAction.MoveRight) tileIndex = Math.Min(row.Tiles.Count - 1, tileIndex + 1);
            else
            {
                var to = rowIndex + (action == NagiAction.MoveDown ? 1 : -1);
                if (to < 0 || to >= model.Rows.Count) return;
                tileIndex = StoreGrid.Nearest(tileIndex, TileOffset(rowIndex), model.Rows[to].Tiles.Count, TileOffset(to));
                rowIndex = to;
            }

            ShowFocus();
            _ = MaybeMore();
        }

        private async Task MaybeMore()
        {
            if (rowIndex >= model.Rows.Count) return;
            var view = model.Rows[rowIndex];
            var row = view.Row;
            if (!row.Pages || !row.More || !row.Loaded || paging.Contains(row) || !StoreGrid.WantsMore(tileIndex, view.Tiles.Count)) return;
            var tab = CurrentTab;
            var state = tabRows[tab];
            var source = catalog;
            paging.Add(row);
            try
            {
                var games = await StoreGrid.MoreUnseen(row, state.AppIds, () => Task.Run(() => source.More(row)),
                    () => tabRows.TryGetValue(tab, out var current) && current == state);
                if (games.Count == 0) return;
                var fresh = games.Select(game => new StoreTile(game, owned.Has(game))).ToList();
                PreparePictures(fresh);
                foreach (var tile in fresh) view.Tiles.Add(tile);
                NagiLog.Info($"Store: {row.Key} now {view.Tiles.Count} games");
            }
            catch (Exception error)
            {
                NagiLog.Error("Store: " + row.Key + " could not load more games", error);
            }
            finally
            {
                paging.Remove(row);
            }
        }

        private double TileOffset(int row) => TileScroller(row)?.HorizontalOffset ?? 0;

        private ScrollViewer TileScroller(int row)
        {
            var container = RowsControl()?.ItemContainerGenerator.ContainerFromIndex(row) as DependencyObject;
            return container == null ? null : VisualTree.Descendants(container).OfType<ScrollViewer>().FirstOrDefault();
        }

        private void PreparePictures(List<StoreTile> tiles)
        {
            foreach (var tile in tiles) tile.Posters = decoded;
        }

        private void ShowFocus()
        {
            if (rowIndex >= model.Rows.Count) rowIndex = Math.Max(0, model.Rows.Count - 1);
            if (rowIndex < model.Rows.Count) tileIndex = Math.Max(0, Math.Min(model.Rows[rowIndex].Tiles.Count - 1, tileIndex));
            var tile = Focused();
            if (tile != focusedTile)
            {
                if (focusedTile != null) focusedTile.IsFocused = false;
                focusedTile = tile;
                if (tile != null) tile.IsFocused = true;
            }

            BringIntoView();
            FocusMoved?.Invoke();
        }

        private void BringIntoView()
        {
            if (host == null || rowIndex >= model.Rows.Count || bringQueued) return;
            bringQueued = true;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                bringQueued = false;
                if (!IsShown || Focused() == null) return;
                var rowsControl = RowsControl();
                var rowsScroll = RowsScroll();
                if (rowsScroll == null || rowsControl == null || !(rowsControl.ItemContainerGenerator.ContainerFromIndex(rowIndex) is FrameworkElement row)) return;

                var bounds = row.TransformToAncestor(rowsScroll).TransformBounds(new Rect(row.RenderSize));
                var visibleBottom = rowsScroll.ViewportHeight;
                var vertical = rowsScroll.VerticalOffset;
                if (bounds.Top < 0) vertical += bounds.Top - Room;
                else if (bounds.Bottom > visibleBottom)
                    vertical = RowStartAtOrAfter(rowsControl, rowsScroll, vertical + bounds.Bottom - visibleBottom);
                vertical = Math.Max(0, Math.Min(rowsScroll.ScrollableHeight, vertical));
                if (vertical != rowsScroll.VerticalOffset) rowsScroll.ScrollToVerticalOffset(vertical);

                var scroll = TileScroller(rowIndex);
                if (scroll == null) return;
                var left = tileIndex * StoreGrid.TileStride;
                var right = left + StoreGrid.TileWidth;
                var horizontal = scroll.HorizontalOffset;
                if (left < horizontal + Room) horizontal = left - Room;
                else if (right + Room > horizontal + scroll.ViewportWidth)
                    horizontal = right + Room - scroll.ViewportWidth;
                horizontal = Math.Max(0, Math.Min(scroll.ScrollableWidth, horizontal));
                if (horizontal != scroll.HorizontalOffset) scroll.ScrollToHorizontalOffset(horizontal);
            }), DispatcherPriority.Loaded);
        }

        private ItemsControl RowsControl() => host == null ? null : rowsControl ?? (rowsControl = VisualTree.Named<ItemsControl>(host, RowsName));

        private ScrollViewer RowsScroll() => host == null ? null : rowsScroll ?? (rowsScroll = VisualTree.Named<ScrollViewer>(host, RowsScrollName));

        // Scrolling down stops at a row's start, so the top row never shows cut in half under the tabs.
        private double RowStartAtOrAfter(ItemsControl rowsControl, ScrollViewer rowsScroll, double offset)
        {
            for (var r = 0; r <= rowIndex; r++)
            {
                if (!(rowsControl.ItemContainerGenerator.ContainerFromIndex(r) is FrameworkElement row)) continue;
                var start = rowsScroll.VerticalOffset + row.TransformToAncestor(rowsScroll).Transform(new Point()).Y - Room;
                if (start >= offset) return start;
            }

            return offset;
        }

        private void BringResultIntoView(int index)
        {
            if (host == null || index < 0) return;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!IsShown) return;
                var rows = VisualTree.Named<ItemsControl>(host, ResultsName);
                var row = rows?.ItemContainerGenerator.ContainerFromIndex(0) as DependencyObject;
                var tiles = row == null ? null : VisualTree.Descendants(row).OfType<ItemsControl>().FirstOrDefault();
                if (tiles?.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement tile)
                    tile.BringIntoView(new Rect(-Room * 4, -Room, tile.ActualWidth + Room * 8, tile.ActualHeight + 2 * Room));
            }), DispatcherPriority.Loaded);
        }

        private void BringOfferIntoView(int index)
        {
            if (host == null || index < 0) return;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!IsShown && !IsFromElsewhere) return;
                var list = VisualTree.Named<ScrollViewer>(host, PricesListName);
                var offers = list == null ? null : VisualTree.Descendants(list).OfType<ItemsControl>().FirstOrDefault();
                if (offers?.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement offer)
                    offer.BringIntoView(new Rect(0, -Room, offer.ActualWidth, offer.ActualHeight + Room * 2));
            }), DispatcherPriority.Loaded);
        }

        private void BringShotIntoView(int index, bool trailerFocused)
        {
            if (host == null || (!trailerFocused && index < 0)) return;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!IsShown && !IsFromElsewhere) return;
                var shots = VisualTree.Named<ScrollViewer>(host, ShotsName);
                if (trailerFocused)
                {
                    shots?.ScrollToHorizontalOffset(0);
                    return;
                }
                var list = shots == null ? null : VisualTree.Descendants(shots).OfType<ItemsControl>().FirstOrDefault();
                if (list?.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement shot)
                    shot.BringIntoView(new Rect(-Room * 4, 0, shot.ActualWidth + Room * 8, shot.ActualHeight));
            }), DispatcherPriority.Loaded);
        }
    }
}
