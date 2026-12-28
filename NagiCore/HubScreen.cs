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
        private readonly ControllerBattery battery;
        private readonly List<HubCard> inbox = new List<HubCard>();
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
        private DateTime loadedAt;
        private WindowsMediaSession player;
        private List<StorageVolume> drives = new List<StorageVolume>();
        private string currentDrive;
        private HubEditor editor;

        private HubCard summary;

        public HubScreen(IPlayniteAPI api, SettingsStore settings, Func<string> profile, SteamAccount steam,
            DiscordScreen discord, StoreScreen store, StoreClient client, StorePictures pictures, string data,
            TrailerPlayer trailer, MotionPublisher motion, FriendsOnGames names, Action<HubCard, HubTarget> open, Func<NagiScreen, bool> visible, ControllerBattery battery)
        {
            this.api = api;
            this.motion = motion;
            this.names = names;
            this.settings = settings;
            this.profile = profile;
            this.steam = steam;
            this.discord = discord;
            this.battery = battery;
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
        public HintPlace Hints => summary != null ? HintPlace.None : viewer.IsOpen ? viewer.HintPlace : editor != null ? editor.Hints :
            Current?.Id == Widget.Continue ? HintPlace.HubPlay :
            (Current?.Id == Widget.Suggestion && suggestions.Count > 1 ||
             Current?.Id == Widget.Storage && drives.Count > 1 ||
             Current?.Id == Widget.Messages && inbox.Count > 1) ? HintPlace.HubNext : HintPlace.Hub;
        public string ActionLabel => Current == null ? "NagiCoreTextCustomize" : Current.Id == Widget.Continue ?
            (api.Database.Games.Get(Current.GameId)?.IsRunning == true ? "NagiCoreTextHubReturn" : "NagiCoreTextPlay") : "NagiCoreTextOpen";

        public void Attach(Grid panel, AddonData data, Action hints)
        {
            host = panel;
            addons = data;
            changed = hints;
            if (host == null) return;
            surface = host.Children.OfType<Viewbox>().First();
            settings.Changed += SettingsChanged;
            steam.Connection.LoginChanged += ProfileChanged;
            host.IsKeyboardFocusWithinChanged += (sender, args) =>
            {
                if (!active || Editing) return;
                showSelection = host.IsKeyboardFocusWithin;
                if (Current != null && tiles.TryGetValue(Current.Id, out var tile))
                    Highlight(tile, host.IsKeyboardFocusWithin, true);
            };
            var footer = host.Children.OfType<ItemsControl>().FirstOrDefault();
            if (footer != null)
                footer.PreviewMouseLeftButtonUp += (sender, e) =>
                {
                    if (!active || Editing || !(e.OriginalSource is FrameworkElement element) ||
                        !(element.DataContext is Hint hint) || hint.LabelKey != "NagiCoreTextCustomize") return;
                    e.Handled = true;
                    Press(PadButton.Y);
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
            if (show)
            {
                showSelection = true;
                steam.Connection.Changed += PresenceChanged;
                steam.Chat.Changed += PresenceChanged;
                discord.VoiceChanged += PresenceChanged;
                discord.InboxChanged += PresenceChanged;
                battery.Changed += BatteryChanged;
                if (CanResume()) ResumeBoard();
                else Refresh();
                host.Visibility = Visibility.Visible;
            }
            else
            {
                host.Visibility = Visibility.Hidden;
                steam.Connection.Changed -= PresenceChanged;
                steam.Chat.Changed -= PresenceChanged;
                discord.VoiceChanged -= PresenceChanged;
                discord.InboxChanged -= PresenceChanged;
                battery.Changed -= BatteryChanged;
                inbox.Clear();
                Stop();
                CancelEditor();
                if (host.Tag != null || !Options.ShowHubSection) ClearBoard();
            }
        }

        internal void Detach()
        {
            Show(false);
            settings.Changed -= SettingsChanged;
            steam.Connection.LoginChanged -= ProfileChanged;
            ClearBoard();
        }

        private void ClearBoard()
        {
            if (surface != null) surface.Child = null;
            if (host != null) host.Tag = null;
            artwork.Clear();
            shots.Clear();
            player = null;
            library = null;
            resume = null;
            tiles.Clear();
            drawn.Clear();
            dashboard = null;
            canvas = null;
            cards.Clear();
            suggestions.Clear();
            layout.Clear();
            inbox.Clear();
            drives.Clear();
        }

        private bool CanResume()
        {
            if (library == null || !HubData.CanResume(loadedAt, DateTime.Now, owner, settings.FilePath, country,
                store.Currency.Country, account, steam.Connection.SteamId)) return false;
            return cards.Values.All(c => c.GameId == Guid.Empty || api.Database.Games.Get(c.GameId)?.Hidden == false);
        }

        private void ResumeBoard()
        {
            visit = new CancellationTokenSource();
            var token = visit.Token;
            navigated = focusChanged = false;
            // Retry unfinished reads. Live sources resume only while the Hub is on screen.
            requested.IntersectWith(cards.Keys);
            requested.Remove(Widget.Music);
            requested.Remove(Widget.Storage);
            foreach (var id in new[] { Widget.Deals, Widget.Upcoming })
            {
                if (cards.TryGetValue(id, out var item) && (!steam.Connection.IsOnline ||
                    store.Wishlist.Has(item.Offer.AppId) != true || id == Widget.Deals && !HubData.Deal(item.Offer, DateTime.Now)))
                {
                    cards.Remove(id);
                    requested.Remove(id);
                }
            }
            Social(library);
            cards.Remove(Widget.Battery);
            Add(HubData.Battery(battery.Shown));
            UpdateLayout();
            QueuePreview(token);
        }

        private void Stop()
        {
            visit?.Cancel();
            visit?.Dispose();
            visit = null;
        }

        private void SettingsChanged(object sender, EventArgs args)
        {
            if (editor != null) return;
            if (active && !Options.ShowHubSection) Show(false);
            else if (!active) ClearBoard();
            else Refresh();
        }

        public void ProfileChanged()
        {
            if (host != null && !host.Dispatcher.CheckAccess())
            {
                host.Dispatcher.BeginInvoke(new Action(ProfileChanged));
                return;
            }
            remembered = Widget.Continue;
            at = 0;
            if (active) CancelEditor();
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
            Stop();
            ClearBoard();
            if (!active || !Options.ShowHubSection) return;
            loadedAt = DateTime.Now;
            visit = new CancellationTokenSource();
            var token = visit.Token;
            owner = settings.FilePath;
            country = store.Currency.Country;
            account = steam.Connection.SteamId;
            navigated = focusChanged = false;
            requested.Clear();
            currentDrive = Options.HubDrive;
            var games = library = api.Database.Games.Where(g => !g.Hidden).ToArray();
            var recent = resume = HubData.Resume(games);
            if (recent != null)
                Add(new HubCard(Widget.Continue, recent, MetaText.For(recent.Playtime, recent.LastActivity, recent.Added, DateTime.Now)));
            Social(games);
            Add(HubData.Battery(battery.Shown));
            UpdateLayout();
            QueuePreview(token);
        }

        private void QueuePreview(CancellationToken token)
        {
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
            if (active && !viewer.IsOpen) Render();
        }

        private void BatteryChanged()
        {
            var card = HubData.Battery(battery.Shown);
            cards.Remove(Widget.Battery);
            Add(card);
            if (summary != null) summary = card;
            if (Wants(Widget.Battery) || layout.Any(s => s.Id == Widget.Battery)) UpdateLayout();
        }

        private void PresenceChanged()
        {
            if (!active) return;
            if (!host.Dispatcher.CheckAccess())
            {
                host.Dispatcher.BeginInvoke(new Action(PresenceChanged));
                return;
            }
            if (!active || library == null) return;
            if (account != steam.Connection.SteamId) { ProfileChanged(); return; }
            var focused = Current;
            Social(library);
            if (focused != null && cards.TryGetValue(focused.Id, out var updated) &&
                (focused.GameId != updated.GameId || !focused.SameConversation(updated))) focusChanged = true;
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
            cards.TryGetValue(Widget.Messages, out var previous);
            inbox.Clear();
            foreach (var id in new[] { Widget.Friends, Widget.Messages, Widget.Together, Widget.Voice }) cards.Remove(id);
            var friendsVisible = visible(NagiScreen.Friends);
            if (HubData.VoiceAllowed(friendsVisible, Options.ShowDiscord, discord.LocalVoice))
            {
                var voice = discord.VoiceCard;
                Add(new HubCard(Widget.Voice, voice?.Label ?? discord.VoiceName, voice?.Detail) { Voice = voice, VoiceState = discord.VoiceStatus });
            }
            if (friendsVisible && Options.ShowDiscord) inbox.AddRange(discord.UnreadConversations());
            if (HubData.SocialAllowed(friendsVisible, steam.SignedIn, steam.Connection.IsOnline))
            {
                var online = steam.Friends.List();
                foreach (var friend in online)
                {
                    var unread = steam.Chat.Unread(friend.SteamId);
                    if (unread > 0) inbox.Add(new HubCard(Widget.Messages, friend.Name,
                        Words.Say("NagiCoreTextSteam") + " · " + Words.Say("NagiCoreTextHubUnread", unread)) { Friend = friend.SteamId });
                }
                PlayingFriends(games, online);
            }
            Add(inbox.FirstOrDefault(c => c.SameConversation(previous)) ?? inbox.FirstOrDefault());
        }

        private void PlayingFriends(IEnumerable<Game> games, IEnumerable<SteamFriend> friends)
        {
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
        }

        private static bool IsMultiplayer(string name) => new[] { "multiplayer", "multi-player", "co-op", "multijoueur", "coopératif" }
            .Any(word => name?.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);

        private async void ReadLocal(Game[] games, Game recent, HashSet<Widget> wanted, CancellationToken token)
        {
            try
            {
                var readWeek = visible(NagiScreen.Activity) && wanted.Contains(Widget.Week);
                var readReplay = visible(NagiScreen.Activity) && wanted.Contains(Widget.Replay) && addons.Sessions != null;
                var replayGames = readReplay ? ActivityGame.Capture(games, path => api.Database.GetFullFilePath(path)) : null;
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
                    if (readWeek && addons.Sessions != null)
                    {
                        var today = DateTime.Today;
                        var bars = HubData.Week(games.Where(g => g.LastActivity >= today.AddDays(-7))
                            .SelectMany(g => { token.ThrowIfCancellationRequested(); return addons.Sessions.For(g.Id); }), today);
                        if (bars.Sum() > 0) result.Add(new HubCard(Widget.Week, MetaText.Duration((ulong)bars.Sum())) { Bars = bars });
                    }
                    if (readReplay)
                    {
                        var now = DateTime.Now;
                        var preview = ReplayPreview.Read(addons.Sessions.Read, replayGames, new[] { ReplayPreview.Widget(now) }, now, token, 0, addons.Sessions.Written)?.FirstOrDefault();
                        if (preview != null) result.Add(new HubCard(Widget.Replay, preview.Title, preview.Caption)
                            { GameId = preview.Top.Id, Art = preview.Top.BackdropPath, Replay = preview });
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

        internal void ReturnFromStorage()
        {
            if (!active || visit == null) return;
            Focus();
            ReadDrives(visit.Token);
        }

        private async void ReadDrives(CancellationToken token)
        {
            try
            {
                var all = await StorageReader.Load(new List<StorageGame>(), token);
                if (!Valid(token)) return;
                var volumes = all?.Where(d => d.Known && !d.Disconnected).ToList() ?? new List<StorageVolume>();
                if (drives.Select(d => new { d.Id, d.Label, d.Root, d.Total, d.Available })
                    .SequenceEqual(volumes.Select(d => new { d.Id, d.Label, d.Root, d.Total, d.Available }))) return;
                drives = volumes;
                if (editor != null) editor.Drives = drives;
                SelectDrive(currentDrive);
                UpdateLayout();
            }
            catch (Exception error) { NagiLog.Error("Hub storage", error); }
        }

        private void SelectDrive(string id)
        {
            currentDrive = id;
            var drive = HubData.SelectedDrive(drives, id, resume?.InstallDirectory);
            if (drive == null) cards.Remove(Widget.Storage);
            else Add(new HubCard(Widget.Storage, StorageScreen.Title(drive)) { Drive = drive });
        }

        private async void ReadMusic(CancellationToken token)
        {
            var session = player ?? (player = new WindowsMediaSession());
            var previous = cards.TryGetValue(Widget.Music, out var music) ? music.Track : null;
            try
            {
                while (Valid(token))
                {
                    if (Wants(Widget.Music))
                    {
                        var track = await session.Read(previous, true);
                        if (!Valid(token)) return;
                        if (track != previous)
                        {
                            previous = track;
                            cards.Remove(Widget.Music);
                            Add(HubData.Music(track));
                            UpdateLayout();
                        }
                    }
                    await Task.Delay(5000, token);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { NagiLog.Error("Hub music", error); }
        }
    }
}
