using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;

namespace Nagi.Core
{
    public sealed partial class StoreScreen
    {
        private WishlistAlerts alerts;
        private StoreLists wishlistLists;
        private IDisposable editorInput;
        private InputRouter alertInput;
        private readonly DispatcherTimer refreshAlerts = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        internal bool EditingAlert => model.Editor != null;

        internal void StartAlerts(InputRouter input, Func<string> folder, Func<bool> playing, Func<bool> canShow)
        {
            alertInput = input;
            input.RepeatShoulders = () => model.Editor?.OnValue == true;
            alerts = new WishlistAlerts(Wishlist, new AlertChecks(client, Prices, Shops), folder, () => Currency, keyshops,
                playing, () => !EditingAlert && canShow(), game =>
                {
                    BuildOwned();
                    return owned.HasSteamId(game.AppId);
                });
            alerts.Notice += (game, offer, target) =>
            {
                if (game == null) { model.Notice = null; return; }
                var tile = new StoreTile(game, false);
                PreparePictures(new List<StoreTile> { tile });
                model.Notice = new AlertCard { Tile = tile, Offer = offer, Target = target };
            };
            alerts.Changed += () =>
            {
                if (wishlistLists != alerts.Lists)
                {
                    wishlistLists = alerts.Lists;
                    if (EditingAlert) CloseAlert();
                    ForgetWishlist();
                }
                if (catalog != null) catalog.Tracked = alerts.Ids;
                refreshAlerts.Start();
            };
            refreshAlerts.Tick += (s, e) =>
            {
                if (EditingAlert || input.HasHeldButtons || Page.IsOpen || Search.IsOpen) return;
                refreshAlerts.Stop();
                if (!IsShown || awaitingRefresh) return;
                if (CurrentTab == StoreTabs.Wishlist) RefreshAfterSwitch();
                else PreloadWishlist();
            };
            alerts.Reset();
        }

        internal void StopAlerts()
        {
            refreshAlerts.Stop();
            alerts?.Stop();
        }

        internal void ResetAlerts() => alerts?.Reset();

        private void OpenAlert(StoreTile tile)
        {
            if (EditingAlert || !IsShown || Page.IsOpen || Search.IsOpen || !alerts.Ready || !signedIn()) return;
            Locate(tile.Game.AppId);
            ShowFocus();
            var editor = new AlertEditor(tile, Currency, alerts.Target(tile.Game.AppId), keyshops(), prefill =>
            {
                var current = model.Editor;
                current.Typing = true;
                try
                {
                    var typed = api.Dialogs.SelectString(Words.Say("NagiCoreTextAlertExact"), Words.Say("NagiCoreTextPriceAlert"), prefill);
                    return typed?.Result == true ? typed.SelectedString : null;
                }
                finally { current.Typing = false; }
            }, amount => alerts.Edit(tile.Game, amount), CloseAlert, () => FocusMoved?.Invoke());
            model.Editor = editor;
            editorInput = alertInput.Listen(editor.Handle);
            FocusMoved?.Invoke();
        }

        private void CloseAlert()
        {
            editorInput?.Dispose();
            editorInput = null;
            model.Editor = null;
            ShowFocus();
        }

        private void Locate(int id)
        {
            for (var row = 0; row < model.Rows.Count; row++)
                for (var index = 0; index < model.Rows[row].Tiles.Count; index++)
                    if (model.Rows[row].Tiles[index].Game.AppId == id)
                    {
                        rowIndex = row;
                        tileIndex = index;
                        return;
                    }
        }

        internal static List<List<StoreTile>> Shelves(List<StoreTile> tiles, bool tracking)
        {
            var unique = tiles.Where(t => !t.InLibrary).GroupBy(t => t.Game.AppId).Select(g => g.First()).ToList();
            return new List<List<StoreTile>>
            {
                tracking ? unique.Where(t => t.Tracked).OrderByDescending(t => t.Reached).ToList()
                    : unique.Where(t => t.Game.Discount > 0).OrderByDescending(t => t.Game.Discount).ToList(),
                unique.Where(t => tracking ? !t.Tracked : t.Game.Discount <= 0).ToList()
            };
        }

        private void PlaceWishlist(List<StoreRow> rows)
        {
            var focus = Focused()?.Game.AppId;
            var source = rows.Single(r => r.Kind == StoreRowKind.Wishlist);
            var membership = Wishlist.Current;
            var display = membership == null ? null : new HashSet<int>(StoreCatalog.DisplayIds(membership, alerts.Ids));
            var tiles = source.Games.Where(g => display == null || display.Contains(g.AppId))
                .Select(alerts.Latest).Select(game => new StoreTile(game, owned.Has(game))).ToList();
            var region = Currency;
            var active = 0;
            var ready = alerts.Ready;
            foreach (var tile in tiles.Where(t => !t.InLibrary))
            {
                if (!ready) continue;
                tile.EditAlert = new ActionCommand(() => OpenAlert(tile));
                var id = tile.Game.AppId;
                var target = alerts.Target(id);
                if (target == null) continue;
                var value = AlertMoney.Format(target.Amount, target.Currency);
                if (!target.Matches(region))
                {
                    tile.AlertText = Words.Say("NagiCoreTextAlertPaused", value);
                    continue;
                }
                active++;
                var offer = alerts.Match(id);
                tile.Reached = offer != null;
                tile.AlertText = tile.Reached ? Words.Say("NagiCoreTextAlertReached") : Words.Say("NagiCoreTextAlertTarget", value);
                if (tile.Reached && offer.Kind != AlertShop.Steam)
                    tile.AlertSource = Words.Say("NagiCoreTextAlertOffer", AlertMoney.Format(offer.Amount, region.Code), offer.Label);
                else if (!alerts.Available(id) && (tile.Game.FreshUntil <= DateTime.UtcNow || tile.Game.PriceCents <= 0 && !tile.Game.IsFree))
                    tile.AlertSource = Words.Say("NagiCoreTextAlertUnavailable");
            }

            var tracking = alerts.Ids.Length > 0;
            var shelves = Shelves(tiles, tracking);
            var reached = tiles.Count(t => t.Reached);
            var counts = Words.Say("NagiCoreTextAlertCounts",
                Words.Count(active, "NagiCoreTextAlertActiveOne", "NagiCoreTextAlertActiveMany"),
                Words.Count(reached, "NagiCoreTextAlertReachedOne", "NagiCoreTextAlertReachedMany"));
            model.Rows.Clear();
            for (var index = 0; index < shelves.Count; index++)
            {
                if (shelves[index].Count == 0) continue;
                var row = tracking ? new StoreRow { Kind = StoreRowKind.Wishlist,
                    Title = index == 0 ? Words.Say("NagiCoreTextAlertHeading") : Words.Say("NagiCoreTextAlertOther") } : rows[index];
                var view = new StoreRowView(row) { AlertCounts = tracking && index == 0 ? counts : null };
                foreach (var tile in shelves[index]) view.Tiles.Add(tile);
                model.Rows.Add(view);
            }
            PreparePictures(tiles);
            MarkLows(tiles);
            model.WishlistSummary = StoreText.WishlistSummary(tiles.Count(t => !t.InLibrary && t.Game.Discount > 0));
            var offline = source.OfflineSince ?? (alerts.Offline ? Wishlist.LastRead?.ToLocalTime() : null);
            model.Offline = offline.HasValue ? StoreText.Offline(offline.Value) : null;
            model.Note = model.Rows.Count != 0 ? null : Words.Say(source.Loaded
                ? "NagiCoreTextNothingHereRightNow" : "NagiCoreTextSteamsStoreCantBeReachedRightNow");
            if (focus.HasValue) Locate(focus.Value);
            ShowFocus();
        }
    }
}
