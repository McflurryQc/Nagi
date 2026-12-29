using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    public sealed class FriendTile : Observable
    {
        private bool isFocused;
        private int unread;
        private ImageSource art;
        private string line;
        private string offlineLine;

        public FriendTile(SteamFriend friend, FriendFace face, DateTime now)
        {
            Friend = friend;
            Face = face;
            Age(now);
        }

        public SteamFriend Friend { get; }
        public FriendFace Face { get; }
        public string Name => Face.Name;
        public string Line { get => line; private set => Set(ref line, value); }
        public bool InGame => Friend.InGame;
        public bool IsOffline => !Friend.IsOnline;
        public string OfflineLine { get => offlineLine; private set => Set(ref offlineLine, value); }

        internal void Age(DateTime now)
        {
            Line = FriendsText.StateLine(Friend, now);
            OfflineLine = IsOffline ? Words.Capitalized(FriendsText.OfflineLine(Friend, now)) : null;
        }
        public ImageSource Art { get => art; set => Set(ref art, value); }

        public int Unread
        {
            get => unread;
            set
            {
                var hadUnread = HasUnread;
                Set(ref unread, value);
                if (hadUnread != HasUnread) Notify(nameof(HasUnread));
            }
        }

        public bool HasUnread => unread > 0;

        public bool IsFocused
        {
            get => isFocused;
            set => Set(ref isFocused, value);
        }
    }

    public sealed class StatusChoice : Observable
    {
        private bool isFocused;

        public StatusChoice(int status, string label, bool isCurrent)
        {
            Status = status;
            Label = Words.Say(label);
            IsCurrent = isCurrent;
        }

        public int Status { get; }
        public ICommand Pick { get; internal set; }
        public string Label { get; }
        public bool IsCurrent { get; }

        public bool IsFocused
        {
            get => isFocused;
            set => Set(ref isFocused, value);
        }
    }

    public sealed class RecentGameRow : Observable
    {
        private ImageSource picture;
        private bool isFocused;

        public RecentGameRow(RecentGame game, Guid? gameId = null)
        {
            Name = game.Name;
            Line = FriendsText.Hours(game.TwoWeeksMinutes);
            AppId = game.AppId;
            GameId = gameId;
        }

        public string Name { get; }
        public string Line { get; }
        public int AppId { get; }
        public Guid? GameId { get; }
        public bool InLibrary => GameId.HasValue;
        public bool CanOpen => InLibrary || AppId > 0;
        public bool ShowName => Picture == null;
        public bool IsFocused { get => isFocused; internal set => Set(ref isFocused, value); }

        public ImageSource Picture
        {
            get => picture;
            set
            {
                if (picture == value) return;
                var showedName = ShowName;
                Set(ref picture, value);
                if (ShowName != showedName) Notify(nameof(ShowName));
            }
        }
    }

    public sealed class FriendProfileView : Observable
    {
        private bool loading;
        private bool failed;
        private bool isPrivate;
        private string facts;
        private IList<RecentGameRow> recent = Array.Empty<RecentGameRow>();
        private int focusIndex = -1;

        public FriendProfileView(FriendTile tile)
        {
            Tile = tile;
        }

        public FriendTile Tile { get; }
        public FriendFace Face => Tile.Face;
        public string Name => Tile.Name;
        public string Line => Tile.Line;
        public bool InGame => Tile.InGame;

        public bool Loading
        {
            get => loading;
            set => Set(ref loading, value);
        }

        public bool Failed
        {
            get => failed;
            set => Set(ref failed, value);
        }

        public bool IsPrivate
        {
            get => isPrivate;
            set => Set(ref isPrivate, value);
        }

        public string Facts
        {
            get => facts;
            set => Set(ref facts, value);
        }

        public IList<RecentGameRow> Recent
        {
            get => recent;
            set
            {
                var previous = FocusedGame;
                if (HasGameFocused) recent[focusIndex].IsFocused = false;
                recent = value;

                var next = -1;
                for (var i = 0; i < recent.Count; i++)
                {
                    if (!recent[i].CanOpen) continue;
                    if (next < 0) next = i;
                    if (previous == null || (previous.AppId > 0
                        ? recent[i].AppId != previous.AppId : recent[i].GameId != previous.GameId)) continue;
                    next = i;
                    break;
                }

                SetFocus(next);
                Notify(nameof(Recent));
                Notify(nameof(HasRecent));
            }
        }

        public bool HasRecent => recent.Count > 0;
        public int FocusIndex => focusIndex;
        public bool HasGameFocused => focusIndex >= 0;
        public RecentGameRow FocusedGame => HasGameFocused ? recent[focusIndex] : null;
        public HintPlace HintPlace => Failed ? HintPlace.FriendProfileFailed
            : !HasGameFocused ? HintPlace.FriendProfile
            : FocusedGame.InLibrary ? HintPlace.FriendProfileGame : HintPlace.FriendProfileStoreGame;

        public void MoveFocus(bool down)
        {
            if (!HasGameFocused) return;
            var direction = down ? 1 : -1;
            for (var i = focusIndex + direction; i >= 0 && i < recent.Count; i += direction)
            {
                if (!recent[i].CanOpen) continue;
                recent[focusIndex].IsFocused = false;
                SetFocus(i);
                return;
            }
        }

        private void SetFocus(int index)
        {
            var hadGameFocused = HasGameFocused;
            if (index >= 0) recent[index].IsFocused = true;
            Set(ref focusIndex, index, nameof(FocusIndex));
            if (HasGameFocused != hadGameFocused) Notify(nameof(HasGameFocused));
        }
    }

    public enum FriendsFocus { Button, Me, Tile }

    public sealed class FriendsModel : Observable
    {
        public DiscordScreen Discord { get; internal set; }
        private bool stackServiceTabs;
        public bool StackServiceTabs { get => stackServiceTabs; internal set => Set(ref stackServiceTabs, value); }
        public ICommand PickAccount { get; internal set; }
        private bool signedIn;
        private string message;
        private bool hasButton;
        private bool buttonFocused;
        private FriendFace me;
        private string myName;
        private string myStatus;
        private bool meFocused;
        private string summary;
        private string notice;
        private bool statusOpen;
        private IReadOnlyList<StatusChoice> statuses = new StatusChoice[0];
        private FriendProfileView profile;
        private bool active;
        private double tileAreaWidth = 1728;

        public bool SignedIn { get => signedIn; set => Set(ref signedIn, value); }
        public string Message { get => message; set => Set(ref message, value); }
        public bool HasButton { get => hasButton; set => Set(ref hasButton, value); }
        public string ButtonLabel => Words.Say("NagiCoreTextSignIn");
        public bool ButtonFocused { get => buttonFocused; set => Set(ref buttonFocused, value); }
        public FriendFace Me { get => me; set => Set(ref me, value); }
        public string Title => Words.Say("NagiCoreTextFriends");
        public string MyName { get => myName; set => Set(ref myName, value); }
        public string MyStatus { get => myStatus; set => Set(ref myStatus, value); }
        public bool MeFocused { get => meFocused; set => Set(ref meFocused, value); }
        public string Summary { get => summary; set => Set(ref summary, value); }
        public string Notice { get => notice; set => Set(ref notice, value); }
        public IReadOnlyList<FriendTile> Tiles { get; private set; } = Array.Empty<FriendTile>();
        public IReadOnlyList<FriendTile> Playing { get; private set; } = Array.Empty<FriendTile>();
        public IReadOnlyList<FriendTile> Online { get; private set; } = Array.Empty<FriendTile>();
        public IReadOnlyList<FriendTile> Offline { get; private set; } = Array.Empty<FriendTile>();
        public bool HasPlaying => Playing.Count > 0;
        public bool HasOnline => Online.Count > 0;
        public bool HasOffline => Offline.Count > 0;
        public string PlayingHeading => Words.Say("NagiCoreTextInGame0", Playing.Count);
        public string OnlineHeading => Words.Say("NagiCoreTextOnline0", Online.Count);
        public string OfflineHeading => Words.Say("NagiCoreTextOffline0", Offline.Count);
        public double PlayingTileWidth => FriendsLayout.PlayingWidth(tileAreaWidth);
        public double OnlineTileWidth => FriendsLayout.OnlineWidth(tileAreaWidth);
        public double OfflineTileWidth => FriendsLayout.OfflineWidth(tileAreaWidth);
        internal FriendsLayout Layout { get; private set; } = new FriendsLayout(0, 0, 0);
        public bool StatusOpen { get => statusOpen; set => Set(ref statusOpen, value); }
        public IReadOnlyList<StatusChoice> Statuses { get => statuses; set => Set(ref statuses, value); }

        public FriendProfileView Profile
        {
            get => profile;
            set
            {
                Set(ref profile, value);
                Notify(nameof(ProfileOpen));
            }
        }

        public bool ProfileOpen => profile != null;

        internal void SetTileAreaWidth(double width)
        {
            if (width <= 0 || width == tileAreaWidth) return;
            tileAreaWidth = width;
            Notify(nameof(OnlineTileWidth));
            Notify(nameof(PlayingTileWidth));
            Notify(nameof(OfflineTileWidth));
        }

        public void SetTiles(IEnumerable<FriendTile> friends)
        {
            var groups = friends.ToLookup(tile => tile.IsOffline);
            Playing = groups[false].Where(tile => tile.InGame).ToArray();
            Online = groups[false].Where(tile => !tile.InGame).ToArray();
            Offline = groups[true].ToArray();
            Tiles = Playing.Concat(Online).Concat(Offline).ToArray();
            Layout = new FriendsLayout(Playing.Count, Online.Count, Offline.Count);

            Notify(nameof(Tiles));
            Notify(nameof(Playing));
            Notify(nameof(Online));
            Notify(nameof(Offline));
            Notify(nameof(HasPlaying));
            Notify(nameof(HasOnline));
            Notify(nameof(HasOffline));
            Notify(nameof(PlayingHeading));
            Notify(nameof(OnlineHeading));
            Notify(nameof(OfflineHeading));
        }

        public int RestoreFocus(ulong rememberedFriend, int previousIndex)
        {
            for (var i = 0; i < Tiles.Count; i++)
                if (Tiles[i].Friend.SteamId == rememberedFriend) return i;

            return Math.Min(previousIndex, Math.Max(0, Tiles.Count - 1));
        }

        // Focus marks show only while the section has keyboard focus, not while the top bar does.
        public bool Active { get => active; set => Set(ref active, value); }
    }

    // The Friends section (NagiFriendsHost, shown through NagiLive.FriendsVisibility): the player's own card with their Steam
    // status, then their friends as tiles. A on a friend opens their profile over the section; A on the card opens the
    // status list. Focus is drawn from the model; the host's NagiFriendsFocus holds keyboard focus.
    public sealed class FriendsScreen
    {
        public const string HostName = "NagiFriendsHost";
        public const string FocusName = "NagiFriendsFocus";
        public const string GridName = "NagiFriendsGrid";
        private const string PlayingGridName = "NagiFriendsPlaying";
        private const string OfflineGridName = "NagiFriendsOffline";
        private const string ScrollName = "NagiFriendsScroll";
        private const double RingRoom = 8;

        public static readonly int[] StatusOrder = { SteamRules.Online, SteamRules.Away, SteamRules.Invisible, SteamRules.Offline };
        private static readonly string[] StatusLabels = { "NagiCoreTextOnline", "NagiCoreTextAway", "NagiCoreTextInvisible", "NagiCoreTextOffline" };

        private readonly LiveState live;
        private readonly SteamAccount steam;
        private readonly FriendsOnGames names;
        private readonly SteamLibraryIndex steamLibrary;
        private readonly FriendTileArt tileArt;
        private readonly PictureCache<Task<ImageSource>> profileBackgrounds = new PictureCache<Task<ImageSource>>(32);
        private readonly FriendsModel model = new FriendsModel();
        internal FriendsModel Model => model;
        private ContentControl host;
        private MotionPublisher serviceMotion;
        private SectionMotion serviceTransition;
        private FrameworkElement focusElement;
        private FriendsFocus focus = FriendsFocus.Tile;
        private FriendTile focusedTile;
        private int tileIndex;
        private ulong rememberedFriend;
        private int statusIndex;
        private bool awaitingRefresh;
        private string shownSignature;

        public FriendsScreen(LiveState live, SteamAccount steam, FriendsOnGames names, SteamLibraryIndex steamLibrary)
        {
            this.live = live;
            this.steam = steam;
            this.names = names;
            this.steamLibrary = steamLibrary;
            model.PickAccount = new ActionCommand(ToggleStatus);
            tileArt = new FriendTileArt(id => Task.Run<ImageSource>(() => ArtLoader.Decode(steamLibrary.Find(id)?.BackgroundPath, 720)), HeaderArt);
            live.FriendsVisibility = Visibility.Collapsed;
            steam.Connection.Changed += () => Refresh(false);
            steam.Chat.Changed += ShowUnread;
            steam.Connection.LoginChanged += () =>
            {
                Close();
                Refresh(true);
            };
        }

        public event Action SignInRequested;

        public event Action<ulong> ChatRequested;

        public event Action<Guid> GameRequested;
        public event Action<RecentGameRow> StoreGameRequested;

        public event Action FocusMoved;

        public bool IsShown { get; private set; }

        internal void UseDiscord(DiscordScreen screen, MotionPublisher motion = null, Action<TimeSpan> followGlass = null)
        {
            model.Discord = screen;
            serviceMotion = motion;
            serviceTransition = motion == null ? null : new SectionMotion(motion, followGlass);
            screen.PropertyChanged += (sender, args) =>
            {
                if (args.PropertyName == nameof(DiscordScreen.Open)) SwitchService();
                if (args.PropertyName == nameof(DiscordScreen.Enabled) && IsShown) PlaceServiceTabAfterLayout();
            };
            screen.Changed += () =>
            {
                if (screen.Open && model.StatusOpen) CloseStatus();
                if (IsShown) FocusMoved?.Invoke();
            };
            screen.ScrollMessage = (item, down) =>
            {
                if (host == null || !IsShown) return false;
                var box = VisualTree.Named<ListBox>(host, "NagiDiscordDetails");
                if (!(box?.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem row)) return false;
                var scroll = VisualTree.Descendants(box).OfType<ScrollViewer>().FirstOrDefault();
                if (scroll == null || scroll.ViewportHeight <= 0 || row.ActualHeight <= scroll.ViewportHeight) return false;

                // Scroll through a long post before moving focus to the next message.
                var top = row.TranslatePoint(new Point(), scroll).Y;
                var remaining = down ? top + row.ActualHeight - scroll.ViewportHeight : -top;
                if (remaining <= 1) return false;
                var step = Math.Min(remaining, scroll.ViewportHeight * 0.8);
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + (down ? step : -step));
                return true;
            };
            screen.Reveal += (pane, item) =>
            {
                if (host == null || !IsShown) return;
                var name = pane == 0 ? (screen.CallActions.Contains(item) ? "NagiDiscordActions" : "NagiDiscordNavigation")
                    : pane == 1 ? "NagiDiscordBrowser" : "NagiDiscordDetails";
                host.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!IsShown || !screen.Open || !item.Focused) return;
                    var box = VisualTree.Named<ListBox>(host, name);
                    if (box == null) return;
                    var at = box.Items.IndexOf(item);
                    if (at < 0) return;
                    // Keep a group's heading in view with its first friend.
                    if (at > 0 && box.Items[at - 1] is DiscordItem above && above.IsHeading) box.ScrollIntoView(above);
                    box.ScrollIntoView(item);
                }), DispatcherPriority.Loaded);
            };
        }

        public bool AtTop => model.Discord?.Open == true ? model.Discord.AtTop : !model.ProfileOpen && !model.StatusOpen && focus != FriendsFocus.Tile;

        public HintPlace HintPlace
        {
            get
            {
                if (model.Discord?.Open == true) return model.Discord.Hints;
                if (model.ProfileOpen) return model.Profile.HintPlace;
                if (model.StatusOpen) return HintPlace.FriendStatus;
                switch (focus)
                {
                    case FriendsFocus.Button: return model.HasButton ? HintPlace.FriendsSignIn : HintPlace.None;
                    case FriendsFocus.Me: return HintPlace.FriendsMe;
                    default: return model.Tiles.Count > 0 ? HintPlace.Friends : HintPlace.None;
                }
            }
        }

        public void Attach(Window window)
        {
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null)
            {
                NagiLog.Info($"Friends: the theme has no {HostName}");
                return;
            }

            // Keep the centered switch clear of both the title and a full-width account card.
            void ArrangeTabs() => model.StackServiceTabs = host.ActualWidth < 1344;
            host.SizeChanged += (s, e) => ArrangeTabs();
            ArrangeTabs();
            host.Content = model;
        }

        private void FindFocusElement()
        {
            var found = host == null ? null : VisualTree.Named<FrameworkElement>(host, FocusName);
            if (found == null || found == focusElement) return;
            focusElement = found;
            focusElement.IsKeyboardFocusWithinChanged += (s, e) => model.Active = focusElement.IsKeyboardFocusWithin;
            if (VisualTree.Named<ScrollViewer>(focusElement, ScrollName) is ScrollViewer scroll)
            {
                // The viewport includes the ring clearance from the scroll viewer's negative margin.
                model.SetTileAreaWidth(scroll.ViewportWidth - 2 * RingRoom);
                scroll.ScrollChanged += (sender, args) =>
                {
                    if (args.ViewportWidthChange != 0)
                        model.SetTileAreaWidth(args.ViewportWidth - 2 * RingRoom);
                };
            }
        }

        private void SwitchService()
        {
            if (!IsShown || host == null || serviceTransition == null || !model.Discord.Enabled) return;
            var body = VisualTree.Named<FrameworkElement>(host, "NagiFriendsServiceBody");
            var parts = body == null ? Array.Empty<FrameworkElement>() : new[] { body };
            serviceTransition.Switch(parts, model.Discord.Open ? 1 : -1, FollowServiceTab);
        }

        private void FollowServiceTab()
        {
            if (IsShown && serviceMotion != null && model.Discord.Enabled)
                SlidingPill.In(host, SlidingPill.ServicePillName, serviceMotion)?.Follow();
        }

        private void PlaceServiceTabAfterLayout()
        {
            // On the first visit the path can load before its buttons have their tab bindings.
            if (serviceMotion != null && model.Discord.Enabled)
                host?.Dispatcher.BeginInvoke(new Action(FollowServiceTab), DispatcherPriority.Loaded);
        }

        public void Show(bool shown)
        {
            if (IsShown == shown) return;
            IsShown = shown;
            awaitingRefresh = shown;
            live.FriendsVisibility = shown ? Visibility.Visible : Visibility.Hidden;
            if (shown) PlaceServiceTabAfterLayout();
            else
            {
                serviceTransition?.Stop();
                model.Discord?.Close();
                Close();
            }
        }

        // Built ahead at idle, so the visit's refresh finds an unchanged list.
        internal void Preload()
        {
            if (!IsShown) Refresh(true);
        }

        // Rebuilding every tile is what made Friends slow to slide in, so an unchanged list keeps its tiles and only their
        // times and unread marks move on.
        internal void RefreshAfterSwitch()
        {
            awaitingRefresh = false;
            if (shownSignature == null || shownSignature != CurrentSignature())
            {
                Refresh(true);
                return;
            }

            var now = DateTime.Now;
            foreach (var tile in model.Tiles) tile.Age(now);
            ShowUnread();
            ShowFocus();
        }

        // Coming from another section the template may not be applied yet, so the focus waits for it.
        public void Focus()
        {
            FindFocusElement();
            if (focusElement == null)
            {
                host?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!IsShown) return;
                    FindFocusElement();
                    if (focusElement != null) Focus();
                }), DispatcherPriority.Loaded);
                return;
            }

            focusElement.Focus();
            Keyboard.Focus(focusElement);
            ShowFocus();
        }

        private void Close()
        {
            model.StatusOpen = false;
            model.Profile = null;
        }

        public bool Handle(NagiInput input)
        {
            var press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            if (model.ProfileOpen) HandleProfile(model.Profile, input.Action, press);
            else if (model.StatusOpen) HandleStatus(input.Action, press);
            else if (model.Discord?.Open == true) model.Discord.Handle(input.Action, press);
            else if (press && input.Action == NagiAction.NextTab) model.Discord?.Enter();
            else HandleSection(input.Action, press);
            return true;
        }

        private void HandleSection(NagiAction action, bool press)
        {
            switch (action)
            {
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    Move(action);
                    break;
                case NagiAction.Confirm:
                    if (!press) break;
                    if (focus == FriendsFocus.Button && model.HasButton) SignInRequested?.Invoke();
                    else if (focus == FriendsFocus.Me) ToggleStatus();
                    else if (focus == FriendsFocus.Tile && tileIndex < model.Tiles.Count) OpenProfile(model.Tiles[tileIndex]);
                    break;
                case NagiAction.GameMenu:
                    if (press && focus == FriendsFocus.Tile && tileIndex < model.Tiles.Count) ChatRequested?.Invoke(model.Tiles[tileIndex].Friend.SteamId);
                    break;
            }
        }

        private void Move(NagiAction action)
        {
            var count = model.Tiles.Count;
            if (focus == FriendsFocus.Me)
            {
                if (action != NagiAction.MoveDown || count == 0) return;
                focus = FriendsFocus.Tile;
                tileIndex = Math.Min(tileIndex, count - 1);
            }
            else if (focus == FriendsFocus.Tile)
            {
                var next = model.Layout.Step(tileIndex, action);
                if (next < 0)
                {
                    if (!model.SignedIn) return;
                    focus = FriendsFocus.Me;
                }
                else tileIndex = next;
            }
            else return;

            ShowFocus();
        }

        private void HandleStatus(NagiAction action, bool press)
        {
            switch (action)
            {
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    statusIndex = Math.Max(0, Math.Min(model.Statuses.Count - 1, statusIndex + (action == NagiAction.MoveDown ? 1 : -1)));
                    ShowFocus();
                    break;
                case NagiAction.Confirm:
                    if (!press) break;
                    model.Statuses[statusIndex].Pick.Execute(null);
                    break;
                case NagiAction.Back:
                    if (!press) break;
                    CloseStatus();
                    break;
            }
        }

        public void HandleProfile(FriendProfileView profile, NagiAction action, bool press)
        {
            if (action == NagiAction.MoveUp || action == NagiAction.MoveDown)
            {
                profile.MoveFocus(action == NagiAction.MoveDown);
                FocusMoved?.Invoke();
                return;
            }

            if (!press) return;
            switch (action)
            {
                case NagiAction.Back:
                    model.Profile = null;
                    ShowFocus();
                    break;
                case NagiAction.GameMenu:
                    ChatRequested?.Invoke(profile.Tile.Friend.SteamId);
                    break;
                case NagiAction.Confirm:
                    if (profile.Failed)
                    {
                        steam.Profiles.Load(profile.Tile.Friend.SteamId, true);
                        FillProfile(profile);
                        FocusMoved?.Invoke();
                    }
                    else if (profile.FocusedGame is RecentGameRow game)
                    {
                        if (game.GameId is Guid gameId) GameRequested?.Invoke(gameId);
                        else StoreGameRequested?.Invoke(game);
                    }
                    break;
            }
        }

        private void CloseStatus()
        {
            model.StatusOpen = false;
            ShowFocus();
        }

        private void ToggleStatus()
        {
            if (!IsShown || !model.SignedIn || model.ProfileOpen || model.Discord?.Open == true) return;
            if (model.StatusOpen) { CloseStatus(); return; }
            focus = FriendsFocus.Me;
            var chosen = steam.Connection.ChosenStatus;
            model.Statuses = StatusOrder.Select((s, i) => new StatusChoice(s, StatusLabels[i], s == chosen)
            {
                Pick = new ActionCommand(() =>
                {
                    if (!model.StatusOpen || !steam.SignedIn) return;
                    SetStatus(s);
                    CloseStatus();
                })
            }).ToList();
            statusIndex = Math.Max(0, Array.IndexOf(StatusOrder, chosen));
            model.StatusOpen = true;
            ShowFocus();
        }

        private void SetStatus(int status)
        {
            var name = Words.English(StatusLabels[Array.IndexOf(StatusOrder, status)]).ToLowerInvariant();
            NagiLog.Info("Friends: status " + name);
            if (Process.GetProcessesByName("steam").Length > 0)
            {
                try
                {
                    Process.Start("steam://friends/status/" + name);
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException)
                {
                    NagiLog.Info("Friends: Steam desktop's status could not be set (" + e.GetType().Name + ")");
                }
            }

            steam.Connection.SetStatus(status);
            Refresh(true);
        }

        private void OpenProfile(FriendTile tile)
        {
            steam.Profiles.Load(tile.Friend.SteamId);
            var view = new FriendProfileView(tile);
            FillProfile(view);
            model.Profile = view;
            FocusMoved?.Invoke();
        }

        private void FillProfile(FriendProfileView view)
        {
            var id = view.Tile.Friend.SteamId;
            var profile = steam.Profiles.For(id);
            var loading = steam.Profiles.Loading(id);
            view.Loading = loading;
            view.Failed = !loading && profile != null && profile.Failed;
            var facts = new List<string>();
            if (profile != null && !profile.Failed && profile.Public)
            {
                facts.Add(Words.Say("NagiCoreTextLevel0", profile.Level));
                facts.Add(Words.Count(profile.Badges, "NagiCoreText0Badge", "NagiCoreText0Badges"));
            }

            var since = steam.Profiles.FriendsSince(id);
            if (since != null) facts.Add(Words.Say("NagiCoreTextFriendsSince0", Dates.Day(since.Value.ToLocalTime(), DateTime.Now)));
            view.Facts = facts.Count == 0 ? null : string.Join(" · ", facts);
            view.IsPrivate = profile != null && !profile.Failed && !profile.Public;
            view.Recent = profile == null || profile.Failed ? new List<RecentGameRow>() : profile.Recent.Select(RowFor).ToList();
        }

        private RecentGameRow RowFor(RecentGame game)
        {
            var libraryGame = game.AppId > 0 ? steamLibrary.Find((uint)game.AppId) : null;
            var row = new RecentGameRow(game, libraryGame?.GameId);
            if (!string.IsNullOrEmpty(libraryGame?.BackgroundPath))
                LoadProfileBackground(row, game.AppId, libraryGame.BackgroundPath);

            var header = game.AppId > 0 ? steam.AppDetails.Header((uint)game.AppId) : null;
            if (header != null)
            {
                var picture = steam.Headers.Get(header, ready => row.Picture = ready);
                if (picture != null) row.Picture = picture;
            }

            return row;
        }

        private async void LoadProfileBackground(RecentGameRow row, int appId, string path)
        {
            var key = appId + "|" + path;
            var loading = profileBackgrounds.Get(key);
            if (loading == null || loading.IsCompleted && (loading.Status != TaskStatus.RanToCompletion || loading.Result == null))
            {
                loading = Task.Run<ImageSource>(() => ArtLoader.Decode(path, 330));
                profileBackgrounds.Add(key, loading);
            }

            try
            {
                var picture = await loading;
                if (row.ShowName) row.Picture = picture;
            }
            catch (Exception error)
            {
                NagiLog.Info($"Friends: could not load profile art for {appId} ({error.GetType().Name})");
            }
        }

        private async Task<ImageSource> HeaderArt(uint appId)
        {
            var header = steam.AppDetails.Header(appId) ?? (await steam.AppDetails.DetailAsync(appId))?.Header;
            return header == null ? null : await steam.Headers.GetAsync(header);
        }

        private async void LoadTileArt(FriendTile tile)
        {
            try
            {
                tile.Art = await tileArt.Get(tile.Friend.AppId);
            }
            catch (Exception error)
            {
                NagiLog.Info($"Friends: could not load art for {tile.Friend.AppId} ({error.GetType().Name})");
            }
        }

        private void Refresh(bool force)
        {
            if (awaitingRefresh || (!IsShown && !force)) return;
            var friends = Friends();
            var state = steam.Connection.State;
            var signature = Signature(friends);
            if (!force && signature == shownSignature)
            {
                if (model.ProfileOpen)
                {
                    var previousHint = model.Profile.HintPlace;
                    FillProfile(model.Profile);
                    if (model.Profile.HintPlace != previousHint) FocusMoved?.Invoke();
                }

                return;
            }

            shownSignature = signature;
            var now = DateTime.Now;
            model.SignedIn = steam.SignedIn;
            if (!steam.SignedIn)
            {
                model.SetTiles(Array.Empty<FriendTile>());
                model.Me = null;
                model.Message = Words.Say("NagiCoreTextSignInToSteamToSeeYourFriends");
                model.HasButton = true;
                model.Summary = null;
                model.Notice = null;
                focus = FriendsFocus.Button;
                ShowFocus();
                return;
            }

            model.HasButton = false;
            var self = steam.Friends.Self();
            model.Me = self == null ? null : new FriendFace(self, steam.Avatars, FriendFace.RingOfStatus(steam.Connection.ChosenStatus));
            model.MyName = self?.Name ?? steam.Connection.Login?.AccountName;
            var chosen = steam.Connection.ChosenStatus;
            model.MyStatus = Words.Say(StatusLabels[Math.Max(0, Array.IndexOf(StatusOrder, chosen))]);
            foreach (var friend in friends.Where(f => f.InGame)) friend.GameName = names.GameNameOf(friend);
            model.SetTiles(friends.Select(f => new FriendTile(f, new FriendFace(f, steam.Avatars), now)));
            foreach (var tile in model.Playing.Where(t => t.Friend.AppId != 0)) LoadTileArt(tile);
            ShowUnread();
            model.Summary = friends.Count == 0 ? null : FriendsText.Summary(friends);
            var hiding = SteamRules.ForSession(chosen) < 0;
            model.Notice = state == SteamState.Reconnecting ? Words.Say("NagiCoreTextReconnectingToSteam")
                : hiding ? Words.Say("NagiCoreTextFriendsStatusesAreHiddenWhileYouAre0", model.MyStatus) : null;
            model.Message = !steam.Friends.HasList ? Words.Say("NagiCoreTextLoadingFriends") : friends.Count == 0 ? Words.Say("NagiCoreTextNoFriendsOnSteamYet") : null;
            tileIndex = model.RestoreFocus(rememberedFriend, tileIndex);
            if (focus == FriendsFocus.Button || focus == FriendsFocus.Tile && model.Tiles.Count == 0) focus = model.Tiles.Count == 0 ? FriendsFocus.Me : FriendsFocus.Tile;
            if (model.ProfileOpen) FillProfile(model.Profile);
            ShowFocus();
        }

        private void ShowUnread()
        {
            foreach (var tile in model.Tiles) tile.Unread = steam.Chat.Unread(tile.Friend.SteamId);
        }

        private List<SteamFriend> Friends() => steam.SignedIn ? steam.Friends.List() : new List<SteamFriend>();

        private string CurrentSignature() => Signature(Friends());

        private string Signature(List<SteamFriend> friends)
        {
            var self = steam.SignedIn ? steam.Friends.Self() : null;
            return steam.SignedIn + "|" + steam.Friends.HasList + "|" + steam.Connection.State + "|" + steam.Connection.ChosenStatus + "|" + self?.Name + ":" + self?.AvatarUrl + "|"
                + string.Join(";", friends.Select(f => f.SteamId + ":" + f.Name + ":" + f.State + ":" + f.StateKnown + ":" + f.AppId + ":" + f.GameName + ":" + f.AvatarUrl + ":" + f.LastOnline?.Ticks));
        }

        private void ShowFocus()
        {
            var tile = focus == FriendsFocus.Tile ? model.Tiles.ElementAtOrDefault(tileIndex) : null;
            if (tile != null) rememberedFriend = tile.Friend.SteamId;
            if (focusedTile != tile)
            {
                if (focusedTile != null) focusedTile.IsFocused = false;
                focusedTile = tile;
                if (tile != null) tile.IsFocused = true;
            }
            model.ButtonFocused = focus == FriendsFocus.Button;
            model.MeFocused = focus == FriendsFocus.Me && !model.StatusOpen;
            for (var i = 0; i < model.Statuses.Count; i++) model.Statuses[i].IsFocused = i == statusIndex;
            BringIntoView();
            FocusMoved?.Invoke();
        }

        private void BringIntoView()
        {
            if (host == null || focus != FriendsFocus.Tile || tileIndex >= model.Tiles.Count) return;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!IsShown || focus != FriendsFocus.Tile || tileIndex >= model.Tiles.Count) return;
                var focused = model.Tiles[tileIndex];
                var gridName = focused.InGame ? PlayingGridName : focused.IsOffline ? OfflineGridName : GridName;
                var grid = VisualTree.Named<ItemsControl>(host, gridName);
                if (grid?.ItemContainerGenerator.ContainerFromItem(focused) is FrameworkElement tile)
                    tile.BringIntoView(new Rect(-RingRoom, -RingRoom, tile.ActualWidth + 2 * RingRoom, tile.ActualHeight + RingRoom));
            }), DispatcherPriority.Loaded);
        }
    }
}
