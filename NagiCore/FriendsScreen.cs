using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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

        public FriendTile(SteamFriend friend, FriendFace face, string line)
        {
            Friend = friend;
            Face = face;
            Line = line;
        }

        public SteamFriend Friend { get; }
        public FriendFace Face { get; }
        public string Name => Face.Name;
        public string Line { get; }
        public bool InGame => Friend.InGame;
        public bool IsOffline => !Friend.IsOnline;

        public int Unread
        {
            get => unread;
            set
            {
                Set(ref unread, value);
                Notify(nameof(HasUnread));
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

        public RecentGameRow(RecentGame game)
        {
            Name = game.Name;
            Line = Words.Say("{0} in the last two weeks", FriendsText.Hours(game.TwoWeeksMinutes));
        }

        public string Name { get; }
        public string Line { get; }

        public ImageSource Picture
        {
            get => picture;
            set => Set(ref picture, value);
        }
    }

    public sealed class FriendProfileView : Observable
    {
        private bool loading;
        private bool failed;
        private bool isPrivate;
        private string facts;
        private IList<RecentGameRow> recent = new RecentGameRow[0];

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
                Set(ref recent, value);
                Notify(nameof(HasRecent));
            }
        }

        public bool HasRecent => recent.Count > 0;
    }

    public enum FriendsFocus { Button, Me, Tile }

    public sealed class FriendsModel : Observable
    {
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
        private IReadOnlyList<FriendTile> tiles = new FriendTile[0];
        private bool statusOpen;
        private IReadOnlyList<StatusChoice> statuses = new StatusChoice[0];
        private FriendProfileView profile;
        private bool active;

        public bool SignedIn { get => signedIn; set => Set(ref signedIn, value); }
        public string Message { get => message; set => Set(ref message, value); }
        public bool HasButton { get => hasButton; set => Set(ref hasButton, value); }
        public string ButtonLabel => Words.Say("Sign in");
        public bool ButtonFocused { get => buttonFocused; set => Set(ref buttonFocused, value); }
        public FriendFace Me { get => me; set => Set(ref me, value); }
        public string Title => Words.Say("Friends");
        public string MyName { get => myName; set => Set(ref myName, value); }
        public string MyStatus { get => myStatus; set => Set(ref myStatus, value); }
        public bool MeFocused { get => meFocused; set => Set(ref meFocused, value); }
        public string Summary { get => summary; set => Set(ref summary, value); }
        public string Notice { get => notice; set => Set(ref notice, value); }
        public IReadOnlyList<FriendTile> Tiles { get => tiles; set => Set(ref tiles, value); }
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

        // Focus marks show only while the section has keyboard focus, not while the top bar does.
        public bool Active { get => active; set => Set(ref active, value); }
    }

    public static class FriendsGrid
    {
        public const int Columns = 5;

        public static int Step(int index, int count, NagiAction action)
        {
            if (count == 0) return -1;
            switch (action)
            {
                case NagiAction.MoveLeft: return index % Columns == 0 ? index : index - 1;
                case NagiAction.MoveRight: return index % Columns == Columns - 1 || index + 1 >= count ? index : index + 1;
                case NagiAction.MoveUp: return index - Columns;
                case NagiAction.MoveDown: return index + Columns < count ? index + Columns : (index / Columns < (count - 1) / Columns ? count - 1 : index);
                default: return index;
            }
        }
    }

    // The Friends section (NagiFriendsHost, shown through NagiLive.FriendsVisibility): the player's own card with their Steam
    // status, then their friends as tiles. A on a friend opens their profile over the section; A on the card opens the
    // status list. Focus is drawn from the model; the host's NagiFriendsFocus holds keyboard focus.
    public sealed class FriendsScreen
    {
        public const string HostName = "NagiFriendsHost";
        public const string FocusName = "NagiFriendsFocus";
        public const string GridName = "NagiFriendsGrid";
        private const double RingRoom = 8;

        public static readonly int[] StatusOrder = { SteamRules.Online, SteamRules.Away, SteamRules.Invisible, SteamRules.Offline };
        private static readonly string[] StatusLabels = { "Online", "Away", "Invisible", "Offline" };

        private readonly LiveState live;
        private readonly SteamAccount steam;
        private readonly FriendsOnGames names;
        private readonly FriendsModel model = new FriendsModel();
        private ContentControl host;
        private FrameworkElement focusElement;
        private FriendsFocus focus = FriendsFocus.Tile;
        private int tileIndex;
        private ulong rememberedFriend;
        private int statusIndex;
        private bool awaitingRefresh;
        private string shownSignature;

        public FriendsScreen(LiveState live, SteamAccount steam, FriendsOnGames names)
        {
            this.live = live;
            this.steam = steam;
            this.names = names;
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

        public event Action FocusMoved;

        public bool IsShown { get; private set; }

        public bool AtTop => !model.ProfileOpen && !model.StatusOpen && focus != FriendsFocus.Tile;

        public HintPlace HintPlace
        {
            get
            {
                if (model.ProfileOpen) return model.Profile.Failed ? HintPlace.FriendProfileFailed : HintPlace.FriendProfile;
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

            host.Content = model;
        }

        private void FindFocusElement()
        {
            var found = host == null ? null : VisualTree.Named<FrameworkElement>(host, FocusName);
            if (found == null || found == focusElement) return;
            focusElement = found;
            focusElement.IsKeyboardFocusWithinChanged += (s, e) => model.Active = focusElement.IsKeyboardFocusWithin;
        }

        public void Show(bool shown)
        {
            IsShown = shown;
            awaitingRefresh = shown;
            live.FriendsVisibility = shown ? Visibility.Visible : Visibility.Collapsed;
            if (!shown) Close();
        }

        internal void RefreshAfterSwitch()
        {
            awaitingRefresh = false;
            Refresh(true);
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
            if (model.ProfileOpen) HandleProfile(input.Action, press);
            else if (model.StatusOpen) HandleStatus(input.Action, press);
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
                    else if (focus == FriendsFocus.Me) OpenStatus();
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
                var next = FriendsGrid.Step(tileIndex, count, action);
                if (next < 0)
                {
                    if (!model.SignedIn) return;
                    focus = FriendsFocus.Me;
                }
                else tileIndex = next;
            }
            else return;

            if (focus == FriendsFocus.Tile && tileIndex < count) rememberedFriend = model.Tiles[tileIndex].Friend.SteamId;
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
                    SetStatus(model.Statuses[statusIndex].Status);
                    model.StatusOpen = false;
                    ShowFocus();
                    break;
                case NagiAction.Back:
                    if (!press) break;
                    model.StatusOpen = false;
                    ShowFocus();
                    break;
            }
        }

        private void HandleProfile(NagiAction action, bool press)
        {
            if (!press) return;
            if (action == NagiAction.Back)
            {
                model.Profile = null;
                ShowFocus();
            }
            else if (action == NagiAction.GameMenu)
            {
                ChatRequested?.Invoke(model.Profile.Tile.Friend.SteamId);
            }
            else if (action == NagiAction.Confirm && model.Profile.Failed)
            {
                steam.Profiles.Load(model.Profile.Tile.Friend.SteamId, true);
                FillProfile(model.Profile);
                FocusMoved?.Invoke();
            }
        }

        private void OpenStatus()
        {
            var chosen = steam.Connection.ChosenStatus;
            model.Statuses = StatusOrder.Select((s, i) => new StatusChoice(s, StatusLabels[i], s == chosen)).ToList();
            statusIndex = Math.Max(0, Array.IndexOf(StatusOrder, chosen));
            model.StatusOpen = true;
            ShowFocus();
        }

        private void SetStatus(int status)
        {
            var name = StatusLabels[Array.IndexOf(StatusOrder, status)].ToLowerInvariant();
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
                facts.Add(Words.Say("Level {0}", profile.Level));
                facts.Add(Words.Count(profile.Badges, "{0} badge", "{0} badges"));
            }

            var since = steam.Profiles.FriendsSince(id);
            if (since != null) facts.Add(Words.Say("Friends since {0}", since.Value.ToLocalTime().ToString(Words.Say("MMMM d, yyyy"), Words.Culture)));
            view.Facts = facts.Count == 0 ? null : string.Join(" · ", facts);
            view.IsPrivate = profile != null && !profile.Failed && !profile.Public;
            view.Recent = profile == null || profile.Failed ? new List<RecentGameRow>() : profile.Recent.Select(RowFor).ToList();
        }

        // The store header of the game, once the store has said where it is and it is downloaded.
        private RecentGameRow RowFor(RecentGame game)
        {
            var row = new RecentGameRow(game);
            var header = game.AppId > 0 ? steam.AppDetails.Header((uint)game.AppId) : null;
            if (header != null) row.Picture = steam.Headers.Get(header, picture => row.Picture = picture);
            return row;
        }

        private void Refresh(bool force)
        {
            if (awaitingRefresh || (!IsShown && !force)) return;
            var friends = steam.SignedIn ? steam.Friends.List() : new List<SteamFriend>();
            var state = steam.Connection.State;
            var signature = Signature(friends, state, steam.Connection.ChosenStatus);
            if (!force && signature == shownSignature)
            {
                if (model.ProfileOpen) FillProfile(model.Profile);
                return;
            }

            shownSignature = signature;
            var now = DateTime.Now;
            model.SignedIn = steam.SignedIn;
            if (!steam.SignedIn)
            {
                model.Tiles = new FriendTile[0];
                model.Me = null;
                model.Message = Words.Say("Sign in to Steam to see your friends");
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
            model.Tiles = friends.Select(f => new FriendTile(f, new FriendFace(f, steam.Avatars), FriendsText.StateLine(f, now))).ToList();
            ShowUnread();
            model.Summary = friends.Count == 0 ? null : FriendsText.Summary(friends);
            var hiding = SteamRules.ForSession(chosen) < 0;
            model.Notice = state == SteamState.Reconnecting ? Words.Say("Reconnecting to Steam…")
                : hiding ? Words.Say("Friends' statuses are hidden while you are {0}", model.MyStatus) : null;
            model.Message = !steam.Friends.HasList ? Words.Say("Loading friends…") : friends.Count == 0 ? Words.Say("No friends on Steam yet") : null;
            var kept = model.Tiles.Select((t, i) => new { t, i }).FirstOrDefault(x => x.t.Friend.SteamId == rememberedFriend);
            tileIndex = kept != null ? kept.i : Math.Min(tileIndex, Math.Max(0, model.Tiles.Count - 1));
            if (focus == FriendsFocus.Button || focus == FriendsFocus.Tile && model.Tiles.Count == 0) focus = model.Tiles.Count == 0 ? FriendsFocus.Me : FriendsFocus.Tile;
            if (model.ProfileOpen) FillProfile(model.Profile);
            ShowFocus();
        }

        private void ShowUnread()
        {
            foreach (var tile in model.Tiles) tile.Unread = steam.Chat.Unread(tile.Friend.SteamId);
        }

        private static string Signature(List<SteamFriend> friends, SteamState state, int chosen) =>
            state + "|" + chosen + "|" + string.Join(";", friends.Select(f => f.SteamId + ":" + f.Name + ":" + f.State + ":" + f.StateKnown + ":" + f.AppId + ":" + f.GameName + ":" + f.AvatarUrl));

        private void ShowFocus()
        {
            model.ButtonFocused = focus == FriendsFocus.Button;
            model.MeFocused = focus == FriendsFocus.Me && !model.StatusOpen;
            for (var i = 0; i < model.Tiles.Count; i++) model.Tiles[i].IsFocused = focus == FriendsFocus.Tile && i == tileIndex;
            for (var i = 0; i < model.Statuses.Count; i++) model.Statuses[i].IsFocused = i == statusIndex;
            BringIntoView();
            FocusMoved?.Invoke();
        }

        private void BringIntoView()
        {
            if (host == null || focus != FriendsFocus.Tile || tileIndex >= model.Tiles.Count) return;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!IsShown) return;
                var grid = VisualTree.Named<ItemsControl>(host, GridName);
                if (grid?.ItemContainerGenerator.ContainerFromIndex(tileIndex) is FrameworkElement tile)
                    tile.BringIntoView(new Rect(-RingRoom, -RingRoom, tile.ActualWidth + 2 * RingRoom, tile.ActualHeight + RingRoom));
            }), DispatcherPriority.Loaded);
        }
    }
}
