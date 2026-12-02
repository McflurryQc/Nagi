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
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    public enum ArtKind { Background, Cover, None }

    public sealed class HomeGame : Observable
    {
        private ImageSource cover;

        public HomeGame(Game game)
        {
            Game = game;
            Name = game.Name;
            IsInstalled = game.IsInstalled;
        }

        public Game Game { get; }

        public string Name { get; }

        public bool IsInstalled { get; }

        public ImageSource Cover
        {
            get => cover;
            set => Set(ref cover, value);
        }
    }

    public sealed class Hint
    {
        public Hint(string key, string label)
        {
            Key = key;
            Label = label;
        }

        public string Key { get; }

        public string Label { get; }
    }

    // What Home's theme templates bind to: NagiHomeTemplate (info, shelf, hints) and NagiHomeArtTemplate (the art).
    public sealed class HomeModel : Observable
    {
        private HomeGame selected;
        private HomeGame info;
        private string art;
        private bool artIsCover;
        private string shelfTitle;

        public ObservableCollection<HomeGame> Games { get; } = new ObservableCollection<HomeGame>();

        public IList<Hint> Hints { get; } = new List<Hint>
        {
            new Hint("A", "Play"), new Hint("X", "Options"), new Hint("Y", "Search"), new Hint("≡", "Sort"), new Hint("⧉", "Library")
        };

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
