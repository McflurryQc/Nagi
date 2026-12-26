using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    internal sealed partial class HubScreen
    {
        private readonly MotionPublisher motion;
        private readonly FriendsOnGames names;
        private readonly IPlayniteAPI api;
        private readonly SettingsStore settings;
        private readonly Func<string> profile;
        private readonly SteamAccount steam;
        private readonly DiscordScreen discord;
        private readonly StoreScreen store;
        private readonly StoreClient client;
        private readonly StorePictures pictures;
        private readonly string newsFolder;
        private readonly Action<HubCard, HubTarget> open;
        private readonly Func<NagiScreen, bool> visible;
        private readonly CapturePictures shots = new CapturePictures();
        private readonly CaptureViewer viewer;
        private readonly Dictionary<Widget, HubCard> cards = new Dictionary<Widget, HubCard>();
        private List<HubCard> suggestions = new List<HubCard>();
        private List<HubSlot> layout = new List<HubSlot>();
        private Grid host;
        private AddonData addons;
        private Action changed;
        private CancellationTokenSource visit;
        private readonly HashSet<Widget> requested = new HashSet<Widget>();
        private Game[] library;
        private Game resume;
        private bool active, navigated, focusChanged;
        private int at;
        private Widget remembered = Widget.Continue;
        private string owner;
        private ulong account;
        private string country;
        private HubCard summary;
        private HubEditor editor;

        public HubScreen(IPlayniteAPI api, SettingsStore settings, Func<string> profile, SteamAccount steam,
            DiscordScreen discord, StoreScreen store, StoreClient client, StorePictures pictures, string data,
            TrailerPlayer trailer, MotionPublisher motion, FriendsOnGames names, Action<HubCard, HubTarget> open, Func<NagiScreen, bool> visible)
        {
            this.api = api;
            this.motion = motion;
            this.names = names;
            this.settings = settings;
            this.profile = profile;
            this.steam = steam;
            this.discord = discord;
            this.store = store;
            this.client = client;
            this.pictures = pictures;
            this.open = open;
            this.visible = visible;
            newsFolder = Path.Combine(data, "Cache", "News");
            viewer = new CaptureViewer(shots) { Player = trailer };
        }

        private NagiSettings Options => settings.Current;
        public bool Editing => editor != null || summary != null || viewer.IsOpen;
        public bool AtTop => layout.Count == 0 || HubGrid.Pack(layout)[at].Y == 0;
        private HubCard Current => layout.Count == 0 ? null : cards[layout[at].Id];
        public HintPlace Hints => viewer.IsOpen ? viewer.HintPlace : editor != null ? editor.Hints :
            summary != null ? HintPlace.None : Current?.Id == Widget.Continue ? HintPlace.HubPlay :
            Current?.Id == Widget.Suggestion && suggestions.Count > 1 ? HintPlace.HubNext : HintPlace.Hub;
        public string ActionLabel => Current == null ? "NagiCoreTextCustomize" : Current.Id == Widget.Continue ?
            (api.Database.Games.Get(Current.GameId)?.IsRunning == true ? "NagiCoreTextHubReturn" : "NagiCoreTextPlay") : "NagiCoreTextOpen";

        public void Attach(Grid panel, AddonData data, Action hints)
        {
            host = panel;
            addons = data;
            changed = hints;
            if (host == null) return;
            surface = host.Children.OfType<Viewbox>().First();
            host.IsKeyboardFocusWithinChanged += (sender, args) =>
            {
                if (!active || Editing) return;
                showSelection = host.IsKeyboardFocusWithin;
                if (Current != null && tiles.TryGetValue(Current.Id, out var tile))
                    Highlight(tile, host.IsKeyboardFocusWithin, true);
            };
            viewer.Attach(host.Dispatcher);
            viewer.Changed += hints;
        }

        public void Focus()
        {
            if (active) host.Focus();
        }

        public void Show(bool show)
        {
            if (host == null || active == show) return;
            active = show;
            host.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                showSelection = true;
                settings.Changed += SettingsChanged;
                steam.Connection.LoginChanged += ProfileChanged;
                steam.Connection.Changed += PresenceChanged;
                steam.Chat.Changed += PresenceChanged;
                discord.VoiceChanged += PresenceChanged;
                Refresh();
            }
            else
            {
                settings.Changed -= SettingsChanged;
                steam.Connection.LoginChanged -= ProfileChanged;
                steam.Connection.Changed -= PresenceChanged;
                steam.Chat.Changed -= PresenceChanged;
                discord.VoiceChanged -= PresenceChanged;
                Stop();
                CancelEditor();
                surface.Child = null;
                host.Tag = null;
                artwork.Clear();
                shots.Clear();
                library = null;
                resume = null;
                tiles.Clear();
                canvas = null;
                cards.Clear();
                suggestions.Clear();
                layout.Clear();
            }
        }

        private void Stop()
        {
            visit?.Cancel();
            visit?.Dispose();
            visit = null;
        }

        private void SettingsChanged(object sender, EventArgs args)
        {
            if (active && Options.ShowHubSection && editor == null) Refresh();
        }

        public void ProfileChanged()
        {
            remembered = Widget.Continue;
            at = 0;
            artwork.Clear();
            shots.Clear();
            if (!active) return;
            CancelEditor();
            Refresh();
        }

        public void CancelEditor()
        {
            editor = null;
            summary = null;
            if (viewer.IsOpen) viewer.Close();
        }

        private List<HubSlot> Saved => HubLayout.Preset(Options.HubPreset, Options.HubWidgets);
        private bool Wants(Widget id) => editor != null ? editor.Wants(id) : Saved.Any(s => s.Id == id);

        public void Refresh()
        {
            if (!active) return;
            Stop();
            visit = new CancellationTokenSource();
            var token = visit.Token;
            owner = settings.FilePath;
            country = store.Currency.Country;
            account = steam.Connection.SteamId;
            navigated = focusChanged = false;
            requested.Clear();
            cards.Clear();
            suggestions.Clear();
            var games = library = api.Database.Games.Where(g => !g.Hidden).ToArray();
            var recent = resume = HubData.Resume(games);
            if (recent != null)
                Add(new HubCard(Widget.Continue, recent, MetaText.For(recent.Playtime, recent.LastActivity, recent.Added, DateTime.Now)));
            Social(games);
            UpdateLayout();
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!Valid(token)) return;
                LoadPreview();
            }), DispatcherPriority.Background);
        }

        private bool Valid(CancellationToken token) => HubData.Accept(active && Options.ShowHubSection,
            token, owner, settings.FilePath, country, store.Currency.Country, account, steam.Connection.SteamId);

        private void Add(HubCard card)
        {
            if (card != null) cards[card.Id] = card;
        }

        private void UpdateLayout()
        {
            var prior = layout.Select(s => s.Id).ToList();
            layout = Saved.Where(s => cards.ContainsKey(s.Id) && (!navigated || prior.Count == 0 || prior.Contains(s.Id))).ToList();
            at = HubGrid.Restore(layout, remembered, at);
            if (navigated && Current?.Id != remembered)
            {
                focusChanged = true;
                if (Current != null) remembered = Current.Id;
            }
            if (active && !viewer.IsOpen && summary == null) Render();
        }

        private void PresenceChanged()
        {
            if (!active) return;
            if (!host.Dispatcher.CheckAccess())
            {
                host.Dispatcher.BeginInvoke(new Action(PresenceChanged));
                return;
            }
            if (account != steam.Connection.SteamId) { ProfileChanged(); return; }
            var focused = Current;
            Social(library);
            if (focused != null && cards.TryGetValue(focused.Id, out var updated) &&
                (focused.GameId != updated.GameId || focused.Friend != updated.Friend)) focusChanged = true;
            if (!steam.Connection.IsOnline)
            {
                cards.Remove(Widget.Deals);
                cards.Remove(Widget.Upcoming);
                requested.Remove(Widget.Deals);
                requested.Remove(Widget.Upcoming);
            }
            else LoadPreview();
            UpdateLayout();
        }

        private void Social(IEnumerable<Game> games)
        {
            foreach (var id in new[] { Widget.Friends, Widget.Messages, Widget.Together, Widget.Voice }) cards.Remove(id);
            var friendsVisible = visible(NagiScreen.Friends);
            if (HubData.VoiceAllowed(friendsVisible, Options.ShowDiscord, discord.LocalVoice))
                Add(new HubCard(Widget.Voice, discord.VoiceName, discord.VoiceCard?.Detail));
            if (!HubData.SocialAllowed(friendsVisible, steam.SignedIn, steam.Connection.IsOnline)) return;
            var friends = steam.Friends.List();
            var playing = friends.Where(f => f.InGame).ToList();
            if (playing.Count > 0)
            {
                Add(new HubCard(Widget.Friends, playing[0].Name) {
                    Playing = playing.Take(3).ToArray() });
                if (Wants(Widget.Together) || requested.Contains(Widget.Together))
                {
                    var matches = playing.Where(f => f.AppId != 0).ToLookup(f => f.AppId.ToString());
                    var game = games.FirstOrDefault(g => !g.Hidden && g.IsInstalled && g.PluginId == SteamAppIds.SteamLibrary &&
                        matches.Contains(g.GameId) && g.Features?.Any(f => IsMultiplayer(f.Name)) == true);
                    if (game != null) Add(new HubCard(Widget.Together, game, matches[game.GameId].First().Name));
                }
            }
            var message = friends.FirstOrDefault(f => steam.Chat.Unread(f.SteamId) > 0);
            if (message != null) Add(new HubCard(Widget.Messages, message.Name,
                Words.Say("NagiCoreTextHubUnread", steam.Chat.Unread(message.SteamId))) { Friend = message.SteamId });
        }

        private static bool IsMultiplayer(string name) => new[] { "multiplayer", "multi-player", "co-op", "multijoueur", "coopératif" }
            .Any(word => name?.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);

        private async void ReadLocal(Game[] games, Game recent, HashSet<Widget> wanted, CancellationToken token)
        {
            try
            {
                var readWeek = visible(NagiScreen.Activity) && wanted.Contains(Widget.Week);
                var hltb = Options.HltbTimes != HltbTimes.Off ? addons.Hltb : null;
                var achievements = wanted.Contains(Widget.Latest) || wanted.Contains(Widget.Almost) ? addons.Achievements?.All : null;
                var news = Options.SteamNews && wanted.Contains(Widget.News);
                var picks = new List<HubCard>();
                var results = await Task.Run(() =>
                {
                    var result = new List<HubCard>();
                    token.ThrowIfCancellationRequested();
                    if (wanted.Contains(Widget.Suggestion))
                        picks.AddRange(HubData.Suggestions(games, recent, DateTime.Now).Take(12));
                    if (achievements != null)
                        result.AddRange(HubData.Progress(achievements, games.ToDictionary(g => g.Id)));
                    if (wanted.Contains(Widget.Storage)) result.Add(HubData.Storage(recent?.InstallDirectory));
                    if (readWeek && addons.Sessions != null)
                    {
                        var today = DateTime.Today;
                        var bars = HubData.Week(games.Where(g => g.LastActivity >= today.AddDays(-7))
                            .SelectMany(g => { token.ThrowIfCancellationRequested(); return addons.Sessions.For(g.Id); }), today);
                        if (bars.Sum() > 0) result.Add(new HubCard(Widget.Week, MetaText.Duration((ulong)bars.Sum())) { Bars = bars });
                    }
                    if (hltb != null && wanted.Contains(Widget.Short))
                    {
                        foreach (var game in games.Where(g => HubData.Short(g, 1)))
                        {
                            token.ThrowIfCancellationRequested();
                            var seconds = hltb.Read(game.Id)?.MainStory ?? 0;
                            if (!HubData.Short(game, seconds)) continue;
                            result.Add(new HubCard(Widget.Short, game, MetaText.Duration((ulong)seconds)));
                            break;
                        }
                    }
                    return result;
                }, token);
                if (!Valid(token)) return;
                if (wanted.Contains(Widget.Suggestion))
                {
                    suggestions = picks;
                    Add(picks.FirstOrDefault());
                }
                foreach (var result in results) Add(result);
                UpdateLayout();
                if (news || wanted.Contains(Widget.Captures))
                    await ReadMedia(games, news, wanted.Contains(Widget.Captures), token);
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { NagiLog.Error("Hub library", error); }
        }

        private async Task ReadMedia(Game[] games, bool news, bool captures, CancellationToken token)
        {
            var index = games.Select(CaptureGame.Of).ToArray();
            var cache = new NewsCache(newsFolder, null);
            var found = await Task.Run(() =>
            {
                if (news && Directory.Exists(newsFolder))
                {
                    var byApp = index.Where(g => g.SteamAppId != null).ToLookup(g => g.SteamAppId);
                    NewsPost latest = null;
                    Guid id = Guid.Empty;
                    foreach (var file in Directory.EnumerateFiles(newsFolder, "*.json"))
                    {
                        token.ThrowIfCancellationRequested();
                        var key = Path.GetFileNameWithoutExtension(file);
                        if (!byApp.Contains(key) || !int.TryParse(key, out var app) || !cache.TryGet(app, out var read, out _)) continue;
                        var post = GameNews.Latest(read.Posts, DateTime.Now);
                        if (post != null && (latest == null || post.Date > latest.Date))
                        {
                            latest = post;
                            id = byApp[key].First().Id;
                        }
                    }
                    if (latest != null) return new HubCard(Widget.News, games.First(g => g.Id == id), latest.Title);
                }
                return null;
            }, token);
            if (!Valid(token)) return;
            if (found != null) { Add(found); UpdateLayout(); }
            if (!captures) return;
            var steamId = steam.SignedIn ? account : 0;
            var recent = await Task.Run(() => CaptureIndex.Recent(BigPicture.SteamPath(), CaptureIndex.GameBarFolder(), index, steamId), token);
            if (!Valid(token) || recent.Length == 0) return;
            Add(new HubCard(Widget.Captures, CaptureText.Date(recent[0].Taken, DateTime.Today)) { Captures = recent });
            UpdateLayout();
        }

        private async void ReadStore(CancellationToken token)
        {
            if (!visible(NagiScreen.Store) || !steam.Connection.IsOnline || !store.Wishlist.SignedIn ||
                !(Wants(Widget.Deals) || Wants(Widget.Upcoming))) return;
            try
            {
                var ids = await store.Wishlist.Read();
                if (!Valid(token) || ids == null || ids.Count == 0) return;
                // Keep the dashboard to one Store request even for very large wishlists.
                var offers = await client.Items(ids.Take(50).ToList(), country);
                if (!Valid(token) || !steam.Connection.IsOnline || offers == null) return;
                var deal = offers.Where(g => HubData.Deal(g, DateTime.Now)).OrderByDescending(g => g.Discount).FirstOrDefault();
                var next = offers.Where(g => HubData.ReleaseDay(g) > DateTime.Today).OrderBy(HubData.ReleaseDay).FirstOrDefault();
                if (deal != null) Add(new HubCard(Widget.Deals, deal.Name, deal.Price + " " + store.Currency.Code + "   −" + Words.Say("NagiCoreTextPercent", deal.Discount)) { Offer = deal });
                if (next != null) Add(new HubCard(Widget.Upcoming, next.Name, next.Release ?? Dates.Day(next.ReleaseDate.Value, DateTime.Now)) { Offer = next });
                UpdateLayout();
            }
            catch (Exception error) { NagiLog.Error("Hub wishlist", error); }
        }

        private async void ReadMusic(CancellationToken token)
        {
            if (!Wants(Widget.Music)) return;
            try
            {
                var track = await new WindowsMediaSession().Read();
                if (!Valid(token)) return;
                Add(HubData.Music(track));
                UpdateLayout();
            }
            catch (Exception error) { NagiLog.Error("Hub music", error); }
        }
    }
}
