using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace Nagi.Core
{
    internal sealed class LibraryCandidate
    {
        internal Guid Id;
        internal string Name;
        internal bool Hidden;
        internal bool Installed;
        internal Guid[] Series;
        internal Guid[] Developers;
        internal Guid[] Genres;
    }

    public sealed class SimilarGame : Observable
    {
        private ImageSource picture;
        public ImageSource Picture { get => picture; internal set => Set(ref picture, value); }
        private bool contain;
        public bool Contain { get => contain; internal set => Set(ref contain, value); }
        public string Name { get; internal set; }
        internal Guid Id;
        internal string Title;
        internal bool Installed;
        internal bool Series;
        internal string Developer;
        internal string[] Genres;

        public string Reason => Series
            ? Developer == null ? Words.Say("NagiCoreTextSameSeries") : Words.Say("NagiCoreTextSeriesDeveloper", Developer)
            : Developer == null ? Words.Say("NagiCoreTextSharedTraits", Genres[0], Genres[1])
                : Words.Say("NagiCoreTextSharedTraits", Developer, Genres[0]);
    }

    internal sealed class SimilarGames
    {
        internal Guid Current;
        internal string Name;
        internal readonly HashSet<Guid> Series = new HashSet<Guid>();
        internal readonly Dictionary<Guid, string> Developers = new Dictionary<Guid, string>();
        internal readonly Dictionary<Guid, string> Genres = new Dictionary<Guid, string>();

        private static string[] Shared(Guid[] ids, Dictionary<Guid, string> names) =>
            (ids ?? Array.Empty<Guid>()).Where(id => id != Guid.Empty && names.ContainsKey(id))
                .Select(id => names[id]).Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.Ordinal).ToArray();

        private static IOrderedEnumerable<SimilarGame> Ordered(IEnumerable<SimilarGame> matches) =>
            matches.OrderByDescending(m => m.Series).ThenByDescending(m => m.Developer != null)
                .ThenByDescending(m => m.Genres.Length).ThenBy(m => m.Title, StringComparer.Ordinal)
                .ThenByDescending(m => m.Installed).ThenBy(m => m.Id);

        internal SimilarGame[] Rank(IEnumerable<LibraryCandidate> library)
        {
            var current = StoreMatch.WithoutEdition(Name);
            var matches = new List<SimilarGame>();
            foreach (var game in library)
            {
                if (game.Hidden || game.Id == Current || game.Id == Guid.Empty || string.IsNullOrWhiteSpace(game.Name)) continue;
                var series = game.Series?.Any(id => id != Guid.Empty && Series.Contains(id)) == true;
                var genres = Shared(game.Genres, Genres);
                if (!series && genres.Length == 0) continue;
                var developer = Shared(game.Developers, Developers).FirstOrDefault();
                if (!series && developer == null && genres.Length < 2) continue;
                var title = StoreMatch.WithoutEdition(game.Name);
                if (title.Length == 0 || title == current) continue;
                matches.Add(new SimilarGame
                {
                    Id = game.Id, Name = game.Name, Installed = game.Installed, Title = title,
                    Series = series, Developer = developer, Genres = genres
                });
            }

            return Ordered(matches).GroupBy(m => m.Title).Select(group => group.First()).Take(5).ToArray();
        }
    }
}
