using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Nagi.Core
{
    public enum FriendRing { None, Game, Online, Away, Hidden }

    // A friend's avatar as the theme draws it: the picture once it arrives, else the first letter, with a ring for the state.
    public sealed class FriendFace : Observable
    {
        private ImageSource picture;

        public FriendFace(SteamFriend friend, SteamPictures avatars, FriendRing? ring = null)
        {
            SteamId = friend.SteamId;
            Name = friend.Name ?? Words.Say("NagiCoreTextSteamFriend");
            Letter = TopBar.InitialOf(Name);
            Ring = ring ?? RingOf(friend);
            AvatarUrl = friend.AvatarUrl;
            picture = avatars?.Get(AvatarUrl, image => Picture = image);
        }

        internal string AvatarUrl { get; }
        public ulong SteamId { get; }
        public string Name { get; }
        public string Letter { get; }
        public FriendRing Ring { get; }

        public ImageSource Picture
        {
            get => picture;
            private set
            {
                Set(ref picture, value);
                Notify(nameof(PictureVisibility));
                Notify(nameof(LetterVisibility));
            }
        }

        public Visibility PictureVisibility => picture == null ? Visibility.Collapsed : Visibility.Visible;
        public Visibility LetterVisibility => picture == null ? Visibility.Visible : Visibility.Collapsed;

        public static FriendRing RingOf(SteamFriend friend)
        {
            if (friend.InGame) return FriendRing.Game;
            if (!friend.IsOnline) return FriendRing.None;
            return friend.State == FriendState.Online ? FriendRing.Online : FriendRing.Away;
        }

        // The player's own ring follows the status they chose, not what Steam reports for them.
        public static FriendRing RingOfStatus(int status)
        {
            switch (status)
            {
                case SteamRules.Online: return FriendRing.Online;
                case SteamRules.Away:
                case SteamRules.Busy:
                case SteamRules.Snooze: return FriendRing.Away;
                case SteamRules.Invisible: return FriendRing.Hidden;
                default: return FriendRing.None;
            }
        }
    }

    public sealed class FriendsGlance
    {
        private FriendsGlance(IList<FriendFace> faces, int moreCount)
        {
            Faces = faces;
            MoreCount = moreCount;
        }

        public IList<FriendFace> Faces { get; }
        public int MoreCount { get; }
        public string More => MoreCount == 0 ? null : "+" + MoreCount.ToString(Words.Culture);

        public static FriendsGlance For(IList<FriendOfGame> friends, SteamPictures avatars, FriendsGlance current = null)
        {
            if (friends.Count == 0) return null;
            var visible = friends.Take(3).ToList();
            var more = friends.Count - visible.Count;
            if (current != null && current.MoreCount == more && current.Faces.Count == visible.Count &&
                current.Faces.Zip(visible, (face, friend) => face.SteamId == friend.Friend.SteamId && face.Ring == GameRing(friend)
                    && face.AvatarUrl == friend.Friend.AvatarUrl && face.Name == (friend.Friend.Name ?? Words.Say("NagiCoreTextSteamFriend"))).All(matches => matches))
                return current;

            return new FriendsGlance(visible.Select(friend => new FriendFace(friend.Friend, avatars, GameRing(friend))).ToList(), more);
        }

        private static FriendRing GameRing(FriendOfGame friend) => friend.PlayingNow ? FriendRing.Game : FriendRing.None;
    }

    public sealed class FriendRow
    {
        public FriendRow(FriendFace face, string line, bool inGame)
        {
            Face = face;
            Line = line;
            InGame = inGame;
        }

        public FriendFace Face { get; }
        public string Name => Face.Name;
        public string Line { get; }
        public bool InGame { get; }
    }

    public static class FriendsText
    {
        public static string CardLine(FriendOfGame friend)
        {
            var total = Hours(friend.TotalMinutes);
            if (friend.PlayingNow) return total == null ? Words.Say("NagiCoreTextInGameNow") : Words.Say("NagiCoreTextInGameNow0Total", total);
            return total == null ? Words.Say("NagiCoreTextPlayedLately") : Words.Say("NagiCoreTextPlayedLately0Total", total);
        }

        // The name Steam sent, else the first of the given sources that knows the app.
        public static string GameName(SteamFriend friend, params Func<uint, string>[] sources) =>
            friend.GameName ?? (friend.AppId == 0 ? null : sources.Select(source => source(friend.AppId)).FirstOrDefault(name => name != null));

        public static string CardTitle(int count) => Words.Say("NagiCoreTextFRIENDSWHOPLAYIT0", count);

        public static string Hours(int minutes)
        {
            if (minutes <= 0) return null;
            if (minutes < 60) return Words.Say("NagiCoreTextMinutes", minutes);
            var hours = minutes / 60.0;
            return Words.Say("NagiCoreTextHours", hours < 10 ? Math.Round(hours, 1).ToString("0.#", Words.Culture) : Math.Round(hours).ToString("0", Words.Culture));
        }

        public static string StateLine(SteamFriend friend, DateTime now)
        {
            if (!friend.StateKnown) return null;
            if (friend.InGame) return friend.GameName ?? Words.Say("NagiCoreTextInAGame");
            switch (friend.State)
            {
                case FriendState.Online: return Words.Say("NagiCoreTextOnline");
                case FriendState.Away: return Words.Say("NagiCoreTextAway");
                case FriendState.Busy: return Words.Say("NagiCoreTextBusy");
            }

            var offline = OfflineLine(friend, now);
            return offline == null ? Words.Say("NagiCoreTextOffline") : Words.Say("NagiCoreTextLastOnline0", offline);
        }

        public static string OfflineLine(SteamFriend friend, DateTime now) =>
            friend.LastOnline == null ? null : MetaText.Ago(friend.LastOnline.Value.ToLocalTime(), now);

        public static string Summary(IList<SteamFriend> friends)
        {
            var online = friends.Count(f => f.IsOnline);
            var inGame = friends.Count(f => f.InGame);
            return inGame == 0 ? Words.Say("NagiCoreText0Online", online) : Words.Say("NagiCoreText0Online1InGame", online, inGame);
        }
    }

    // Supplies the friends stat, Home cover avatars and the game page’s friends card.
    public sealed class FriendsOnGames
    {
        private readonly SteamAccount steam;
        private readonly SteamLibraryIndex library;
        private readonly List<Func<IEnumerable<HomeGame>>> shown = new List<Func<IEnumerable<HomeGame>>>();

        public FriendsOnGames(SteamAccount steam, SteamLibraryIndex library)
        {
            this.steam = steam;
            this.library = library;
            steam.Connection.Changed += RefreshShown;
            steam.Connection.LoginChanged += RefreshShown;
        }

        public void Watch(Func<IEnumerable<HomeGame>> games) => shown.Add(games);

        public void Apply(HomeGame game)
        {
            if (game == null) return;
            var friends = Named(steam.FriendsOf(SteamAppIds.Known(game.Game)));
            if (friends.Count == 0)
            {
                game.FriendsGlance = null;
                game.FriendRows = null;
                return;
            }

            game.FriendsGlance = FriendsGlance.For(friends, steam.Avatars, game.FriendsGlance);
            game.FriendsTitle = FriendsText.CardTitle(friends.Count);
            game.FriendRows = friends.Take(3).Select(f => new FriendRow(new FriendFace(f.Friend, steam.Avatars), FriendsText.CardLine(f), f.PlayingNow)).ToList();
        }

        public void ApplyCovers(IEnumerable<HomeGame> games)
        {
            var list = steam.SignedIn ? steam.Friends.List().Where(f => f.InGame && f.AppId != 0).ToList() : new List<SteamFriend>();
            foreach (var game in games)
            {
                var appId = SteamAppIds.Known(game.Game);
                var friend = appId == null ? null : list.FirstOrDefault(f => f.AppId == appId.Value);
                if (friend == null) game.FriendOnCover = null;
                else if (game.FriendOnCover?.SteamId != friend.SteamId) game.FriendOnCover = new FriendFace(friend, steam.Avatars);
            }
        }

        public string GameNameOf(SteamFriend friend) => FriendsText.GameName(friend, library.NameOf, RecentName, steam.AppDetails.Name);

        private string RecentName(uint appId) => SteamWeb.NameIn(steam.Games.Snapshot(), appId);

        private List<FriendOfGame> Named(List<FriendOfGame> friends)
        {
            foreach (var f in friends) f.Friend.GameName = GameNameOf(f.Friend);
            return friends;
        }

        private void RefreshShown()
        {
            foreach (var source in shown)
            {
                var games = source().Where(g => g != null).ToList();
                ApplyCovers(games);
                foreach (var game in games.Where(g => g.FriendsGlance != null || g.WantsFriends)) Apply(game);
            }
        }
    }
}
