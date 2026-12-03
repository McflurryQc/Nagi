using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Media;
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
        private ImageSource logo;
        private string meta;
        private TrophyCount trophies;
        private string mainAction;

        public HomeGame(Game game, Func<string, Geometry> icon)
        {
            Game = game;
            Name = game.Name;
            IsInstalled = game.IsInstalled;
            Players = PlayersText.For(game.Features?.Select(f => f.Name));
            var badge = PlatformBadge.KeyFor(game.Platforms?.Select(p => p.SpecificationId), game.Source?.Name);
            Badge = badge == null ? null : icon(badge);
            BadgeIsOutline = badge == PlatformBadge.PcIcon;
        }

        public Game Game { get; }

        public string Name { get; }

        public bool IsInstalled { get; }

        public string Players { get; }

        public Geometry Badge { get; }

        // Store and console logos are filled shapes; the PC icon is a Lucide outline.
        public bool BadgeIsOutline { get; }

        public ImageSource Cover
        {
            get => cover;
            set => Set(ref cover, value);
        }

        // Extra Metadata Loader's logo, decoded the first time the game's title shows.
        public string LogoPath { get; set; }

        public bool LogoTried { get; set; }

        public ImageSource Logo
        {
            get => logo;
            set
            {
                Set(ref logo, value);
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
                Notify(nameof(HasGlance));
            }
        }

        public bool HasGlance => trophies != null;

        // Worked out each time the title shows, so "2 h ago" stays true.
        public string Meta
        {
            get => meta;
            set => Set(ref meta, value);
        }

        public string MainAction
        {
            get => mainAction;
            private set => Set(ref mainAction, value);
        }

        public void RefreshMeta(DateTime now) =>
            Meta = MetaText.For(Game.Playtime, Local(Game.LastActivity), Local(Game.Added), now);

        public void RefreshAction() => MainAction = HomeActions.MainLabel(Game.IsRunning || Game.IsLaunching, Game.IsInstalled);

        private static DateTime? Local(DateTime? date) =>
            date?.Kind == DateTimeKind.Utc ? date.Value.ToLocalTime() : date;
    }

    // What Home's theme templates bind to: NagiHomeTemplate (info and shelf) and NagiHomeArtTemplate (the art).
    public sealed class HomeModel : Observable
    {
        private HomeGame selected;
        private HomeGame info;
        private string art;
        private bool artIsCover;
        private string shelfTitle;

        public ObservableCollection<HomeGame> Games { get; } = new ObservableCollection<HomeGame>();

        public HomeGame Selected
        {
            get => selected;
            set => Set(ref selected, value);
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

        public string ShelfTitle
        {
            get => shelfTitle;
            set => Set(ref shelfTitle, value);
        }
    }

    public enum HomeAction { Main, Details, GameMenu }

    public static class HomeActions
    {
        public static readonly HomeAction[] Order = { HomeAction.Main, HomeAction.Details, HomeAction.GameMenu };

        public static string MainLabel(bool running, bool installed) => running ? "Resume" : installed ? "Play" : "Install";
    }

    public static class HomeShelves
    {
        public const int ShelfSize = 30;

        // Played games, most recent first; a library with nothing played yet shows what was added last.
        public static List<Game> JumpBackIn(IEnumerable<Game> games)
        {
            var visible = games.Where(g => !g.Hidden).ToList();
            var played = visible.Where(g => g.LastActivity != null).OrderByDescending(g => g.LastActivity).ToList();
            var shelf = played.Count > 0 ? played : visible.OrderByDescending(g => g.Added ?? DateTime.MinValue).ToList();
            return shelf.Take(ShelfSize).ToList();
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
