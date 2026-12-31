using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public abstract class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            Notify(name);
        }

        protected void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public enum ArtKind { Background, Cover, None }

    public sealed class HomeGame : Observable
    {
        private ImageSource cover;
        private ImageSource square;
        private ImageSource logo;
        private string meta;
        private string ageRating;
        private AgeRatingBadge ageRatingBadge;
        private TrophyCount trophies;
        private string mainAction;
        private string trailerPath;
        private HltbShown hltb;
        private PlayingNowShown playingNow;

        public HomeGame(Game game, Func<string, Geometry> icon)
        {
            Game = game;
            Name = game.Name;
            IsInstalled = game.IsInstalled;
            var badge = PlatformBadge.KeyFor(game.Platforms, game.Source?.Name, out var badgeName);
            Badge = badge == null ? null : icon(badge);
            BadgeName = badgeName;
            BadgeIsOutline = badge == PlatformBadge.PcIcon;
        }

        public Game Game { get; }

        public string Name { get; }

        public bool IsInstalled { get; }

        private bool isSelected;
        public bool IsSelected { get => isSelected; internal set => Set(ref isSelected, value); }

        // The left shelf opens the selected game only while focus is on Home, not up in the top bar.
        private bool isSpotlit;
        public bool IsSpotlit { get => isSpotlit; internal set => Set(ref isSpotlit, value); }

        public string SpotlightStatus => MetaText.Append(
            Words.Say(IsInstalled ? "NagiCoreTextGameStatusInstalled" : "NagiCoreTextNotInstalled"),
            MetaText.PlayedTime(Game.Playtime));

        private ImageSource spotlightArt;
        public ImageSource SpotlightArt { get => spotlightArt; internal set => Set(ref spotlightArt, value); }

        public Geometry Badge { get; }

        public string BadgeName { get; }

        // Store and console logos are filled shapes; the PC icon is a Lucide outline.
        public bool BadgeIsOutline { get; }

        public ImageSource Cover
        {
            get => cover;
            set => Set(ref cover, value);
        }

        // Square tiles' art; without it the tile shows the top of the cover.
        public ImageSource Square
        {
            get => square;
            set => Set(ref square, value);
        }

        // Extra Metadata Loader's logo, decoded the first time the game's title shows.
        public string LogoPath { get; set; }

        public static string LogoPathFor(IPlayniteAPI api, Game game) =>
            Path.Combine(api.Paths.ConfigurationPath, "ExtraMetadata", "games", game.Id.ToString(), "Logo.png");

        private bool logoTried;
        private Size logoSize;
        private Size bandLogoSize;

        // Read on the UI thread once the selection settles, so the logo is there when the text enters.
        public void LoadLogo()
        {
            if (logoTried) return;
            logoTried = true;
            Logo = ArtLoader.DecodeLogo(LogoPath);
        }

        public double LogoWidth => logoSize.Width;
        public double LogoHeight => logoSize.Height;
        public double BandLogoWidth => bandLogoSize.Width;
        public double BandLogoHeight => bandLogoSize.Height;

        public ImageSource Logo
        {
            get => logo;
            set
            {
                if (ReferenceEquals(logo, value)) return;
                logoSize = value == null ? new Size() : LogoShape.Fit(value.Width, value.Height, LogoBox.Home);
                bandLogoSize = value == null ? new Size() : LogoShape.Fit(value.Width, value.Height, LogoBox.Band);
                Set(ref logo, value);
                Notify(nameof(LogoWidth));
                Notify(nameof(LogoHeight));
                Notify(nameof(BandLogoWidth));
                Notify(nameof(BandLogoHeight));
                Notify(nameof(HasLogo));
            }
        }

        public bool HasLogo => logo != null;

        // Read in the background after the shelf loads; null while unread or when Playnite Achievements has nothing.
        public TrophyCount Trophies
        {
            get => trophies;
            set
            {
                Set(ref trophies, value);
                Notify(nameof(HasAchievements));
            }
        }

        public bool HasAchievements => trophies?.Total > 0;

        private FriendsGlance friendsGlance;
        private IList<FriendRow> friendRows;
        private string friendsTitle;

        // Null when no friend plays the game (friends).
        public FriendsGlance FriendsGlance
        {
            get => friendsGlance;
            set
            {
                WantsFriends = true;
                Set(ref friendsGlance, value);
            }
        }

        // Shown once: friends follow it from then on.
        public bool WantsFriends { get; private set; }

        public IList<FriendRow> FriendRows
        {
            get => friendRows;
            set
            {
                WantsFriends = true;
                Set(ref friendRows, value);
                Notify(nameof(HasFriendRows));
            }
        }

        public bool HasFriendRows => friendRows != null && friendRows.Count > 0;

        public string FriendsTitle
        {
            get => friendsTitle;
            set => Set(ref friendsTitle, value);
        }

        // Null when the game has no Steam app id: no space for it; otherwise the count, once it arrives (live-player-count).
        public PlayingNowShown PlayingNow
        {
            get => playingNow;
            set => Set(ref playingNow, value);
        }

        // HowLongToBeat's times, read in the background after the shelf loads; what shows of them follows the setting.
        public BeatTimes Beat { get; set; }

        public HltbShown Hltb
        {
            get => hltb;
            private set
            {
                Set(ref hltb, value);
                Notify(nameof(History));
                Notify(nameof(HistoryWithAgeRating));
            }
        }

        public void ShowTimes(HltbTimes mode) => Hltb = HltbText.For(Beat, mode, Game.Playtime);

        // Worked out each time the title shows, so "2 h ago" stays true.
        public string Meta
        {
            get => meta;
            private set
            {
                Set(ref meta, value);
                Notify(nameof(History));
                Notify(nameof(HistoryWithAgeRating));
            }
        }

        public string History => MetaText.Home(Meta, Hltb);

        public string HistoryWithAgeRating => MetaText.Append(History, ageRating);

        // About's badge on the game page; null while age ratings are hidden or the game has none.
        public AgeRatingBadge AgeRating
        {
            get => ageRatingBadge;
            private set => Set(ref ageRatingBadge, value);
        }

        internal void ApplyAgeRating(bool show, Func<Guid, string> ratingName)
        {
            var name = show ? Game.AgeRatingIds?.Select(ratingName).FirstOrDefault(label => !string.IsNullOrWhiteSpace(label)) : null;
            var text = name == null ? null : Words.Say("NagiCoreTextAgeRating0", name.Trim());
            if (ageRating == text) return;
            ageRating = text;
            AgeRating = AgeRatingBadge.From(name);
            Notify(nameof(HistoryWithAgeRating));
        }

        public string MainAction
        {
            get => mainAction;
            private set => Set(ref mainAction, value);
        }

        // Extra Metadata Loader's trailer, looked up when the selection settles; null hides the Trailer button.
        public string TrailerPath
        {
            get => trailerPath;
            set
            {
                if (trailerPath == value) return;
                trailerPath = value;
                Notify(nameof(TrailerPath));
                Notify(nameof(TrailerVisibility));
            }
        }

        public Visibility TrailerVisibility => trailerPath == null ? Visibility.Collapsed : Visibility.Visible;

        // What the autoplay preview plays: the trailer or Extra Metadata Loader's short clip, per Preview video.
        internal string PreviewPath { get; set; }

        public void RefreshMeta(DateTime now) =>
            Meta = MetaText.For(Game.Playtime, Local(Game.LastActivity), Local(Game.Added), now);

        public string MainActionKey => HomeActions.MainLabelKey(Game.IsRunning || Game.IsLaunching, Game.IsInstalled);

        public void RefreshAction() => MainAction = HomeActions.MainLabel(Game.IsRunning || Game.IsLaunching, Game.IsInstalled);

        private static DateTime? Local(DateTime? date) =>
            date?.Kind == DateTimeKind.Utc ? date.Value.ToLocalTime() : date;
    }

    // What Home's theme templates bind to: NagiHomeTemplate (info and shelf) and NagiHomeArtTemplate (the art).
    public sealed class HomeModel : Observable
    {
        private HomeShelfLayout layout = new HomeShelfLayout(HomeLayout.BottomShelf, false);
        public HomeShelfLayout Layout { get => layout; internal set => Set(ref layout, value); }

        private HomeGame selected;
        private HomeGame info;
        private string art;
        private bool artIsCover;
        private string artPicture;
        private string emptyMessage;

        public ResettableCollection<HomeGame> Games { get; } = new ResettableCollection<HomeGame>();

        public HomeGame Selected
        {
            get => selected;
            set
            {
                if (selected == value) return;
                if (selected != null) selected.IsSelected = selected.IsSpotlit = false;
                if (value != null)
                {
                    value.IsSelected = true;
                    value.IsSpotlit = !inTopBar;
                }
                Set(ref selected, value);
            }
        }

        private bool inTopBar;
        internal bool InTopBar
        {
            get => inTopBar;
            set
            {
                inTopBar = value;
                if (selected != null) selected.IsSpotlit = !value;
            }
        }

        // The game whose title shows; it follows Selected a moment after the art so text never leads its picture.
        public HomeGame Info
        {
            get => info;
            set => Set(ref info, value);
        }

        // A file path: Playnite's FadeImage decodes and caches it.
        public string Art
        {
            get => art;
            set => Set(ref art, value);
        }

        public bool ArtIsCover
        {
            get => artIsCover;
            set => Set(ref artIsCover, value);
        }

        // The file the art shows: the background, or the cover's blurred copy (CoverBackdrop).
        public string ArtPicture
        {
            get => artPicture;
            set => Set(ref artPicture, value);
        }

        public ShelfSelector Selector { get; } = new ShelfSelector();
        public ObservableCollection<ShelfTab> Tabs { get; } = new ObservableCollection<ShelfTab>();

        // Null while the shelf has games.
        public string EmptyMessage
        {
            get => emptyMessage;
            set => Set(ref emptyMessage, value);
        }
    }

    public sealed class ShelfTab : IconTab, ICurrentItem
    {
        private bool isCurrent;

        public ShelfTab(string key, string label, string emptyMessage, Func<IEnumerable<Game>, List<Game>> games,
            Func<int> countGames, Action<ShelfTab> pick)
        {
            Key = key;
            Label = label;
            EmptyMessage = Words.Say(emptyMessage);
            Games = games;
            CountGames = countGames;
            Pick = new ActionCommand(() => pick(this));
        }

        public ICommand Pick { get; }

        public string Key { get; }
        public string Label { get; }
        public string EmptyMessage { get; }
        public Func<IEnumerable<Game>, List<Game>> Games { get; }
        public Func<int> CountGames { get; }
        public int? Count { get; set; }

        public Guid? RememberedGame { get; set; }
        public int RememberedIndex { get; set; }

        public bool IsCurrent
        {
            get => isCurrent;
            set => Set(ref isCurrent, value);
        }
    }

    public enum HomeAction { Main, Details, Trailer, Achievements, GameMenu }

    public static class HomeActions
    {
        private static readonly HomeAction[] WithTrailer = { HomeAction.Main, HomeAction.Details, HomeAction.Trailer, HomeAction.GameMenu };
        private static readonly HomeAction[] WithAchievements = { HomeAction.Main, HomeAction.Details, HomeAction.Achievements, HomeAction.GameMenu };
        private static readonly HomeAction[] WithTrailerAndAchievements = { HomeAction.Main, HomeAction.Details, HomeAction.Trailer, HomeAction.Achievements, HomeAction.GameMenu };
        private static readonly HomeAction[] Basic = { HomeAction.Main, HomeAction.Details, HomeAction.GameMenu };

        public static HomeAction[] For(bool hasTrailer, bool hasAchievements)
        {
            if (hasTrailer) return hasAchievements ? WithTrailerAndAchievements : WithTrailer;
            return hasAchievements ? WithAchievements : Basic;
        }

        public static string NameOf(HomeAction action)
        {
            switch (action)
            {
                case HomeAction.Details: return "NagiHomeDetails";
                case HomeAction.Trailer: return "NagiHomeTrailer";
                case HomeAction.Achievements: return "NagiHomeAchievements";
                case HomeAction.GameMenu: return "NagiHomeGameMenu";
                default: return "NagiHomeMainAction";
            }
        }

        public static string MainLabel(bool running, bool installed) => Words.Say(MainLabelKey(running, installed));

        internal static string MainLabelKey(bool running, bool installed) => running ? "NagiCoreTextResume" : installed ? "NagiCoreTextPlay" : "NagiCoreTextInstall";

        public static HomeAction? ForShelfInput(NagiInput input, bool onActions = false)
        {
            if (input.Kind != InputKind.Press) return null;
            if (onActions && input.Action != NagiAction.Search) return null;
            switch (input.Action)
            {
                case NagiAction.Confirm: return HomeAction.Main;
                case NagiAction.GameMenu: return HomeAction.Details;
                case NagiAction.Search: return HomeAction.GameMenu;
                default: return null;
            }
        }
    }

    public static class HomeShelves
    {
        public const int ShelfSize = 30;

        // The shelf keeps one game to the left of the selection until the last cover reaches the right edge.
        internal static IEnumerable<int> CoverOrder(int count, int selected, int visible, int? firstVisible = null)
        {
            var first = firstVisible ?? Math.Max(0, Math.Min(selected - 1, count - visible));
            return Enumerable.Range(0, count)
                .OrderBy(at => at < first || at >= first + visible)
                .ThenBy(at => Math.Abs(at - selected));
        }

        // Played games, most recent first; a library with nothing played yet shows what was added last.
        public static List<Game> JumpBackIn(IEnumerable<Game> games)
        {
            var visible = games.Where(g => !g.Hidden).ToList();
            var played = visible.Where(g => g.LastActivity != null).OrderByDescending(g => g.LastActivity).ToList();
            var shelf = played.Count > 0 ? played : visible.OrderByDescending(g => g.Added ?? DateTime.MinValue).ToList();
            return shelf.Take(ShelfSize).ToList();
        }

        public static bool IsInstalled(Game game) => !game.Hidden && game.IsInstalled;
        public static bool IsUnplayed(Game game) => !game.Hidden && game.LastActivity == null && game.Playtime == 0;

        public static List<Game> Installed(IEnumerable<Game> games) => RecentFirst(games.Where(IsInstalled));

        public static List<Game> NeverPlayed(IEnumerable<Game> games) =>
            games.Where(IsUnplayed)
                .OrderByDescending(g => g.Added ?? DateTime.MinValue).ThenBy(SortName, NameOrder)
                .Take(ShelfSize).ToList();

        // A preset's games, already filtered by Playnite, in the preset's own order (by name when it has none).
        public static List<Game> Preset(IEnumerable<Game> matching, bool showsHidden, SortOrder? order, SortOrderDirection? direction)
        {
            var games = matching.Where(g => showsHidden || !g.Hidden);
            var key = SortKey(order);
            var descending = direction == SortOrderDirection.Descending;
            var sorted = key == null
                ? (descending ? games.OrderByDescending(SortName, NameOrder) : games.OrderBy(SortName, NameOrder))
                : (descending ? games.OrderByDescending(key, ValueOrder) : games.OrderBy(key, ValueOrder)).ThenBy(SortName, NameOrder);
            return sorted.Take(ShelfSize).ToList();
        }

        private static readonly StringComparer NameOrder = StringComparer.CurrentCultureIgnoreCase;
        private static readonly Comparer<IComparable> ValueOrder = Comparer<IComparable>.Default;

        private static string SortName(Game game) => string.IsNullOrEmpty(game.SortingName) ? game.Name ?? "" : game.SortingName;

        private static List<Game> RecentFirst(IEnumerable<Game> games) =>
            games.OrderByDescending(g => g.LastActivity ?? DateTime.MinValue).ThenBy(SortName, NameOrder).Take(ShelfSize).ToList();

        private static Func<Game, IComparable> SortKey(SortOrder? order)
        {
            switch (order)
            {
                case SortOrder.LastActivity:
                case SortOrder.RecentActivity: return g => g.LastActivity;
                case SortOrder.Added: return g => g.Added;
                case SortOrder.Modified: return g => g.Modified;
                case SortOrder.ReleaseDate: return g => g.ReleaseDate?.Date;
                case SortOrder.Playtime: return g => g.Playtime;
                case SortOrder.PlayCount: return g => g.PlayCount;
                case SortOrder.UserScore: return g => g.UserScore;
                case SortOrder.CriticScore: return g => g.CriticScore;
                case SortOrder.CommunityScore: return g => g.CommunityScore;
                case SortOrder.InstallSize: return g => g.InstallSize;
                default: return null;
            }
        }

        // The kept game where it now is; if it left the shelf, its old place, which is now its nearest neighbour.
        public static int IndexToKeep(IList<Guid> shelf, Guid? kept, int oldIndex)
        {
            if (shelf.Count == 0) return -1;
            var at = kept.HasValue ? shelf.IndexOf(kept.Value) : -1;
            return at >= 0 ? at : Math.Max(0, Math.Min(shelf.Count - 1, oldIndex));
        }

        public static ArtKind ArtFor(bool hasBackground, bool hasCover) =>
            hasBackground ? ArtKind.Background : hasCover ? ArtKind.Cover : ArtKind.None;
    }
}
