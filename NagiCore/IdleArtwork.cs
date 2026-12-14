using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Nagi.Core
{
    internal sealed class IdleArt
    {
        public IdleArt(string path, string title, DateTime? lastPlayed, DateTime? added, ulong playtime)
        {
            Path = path;
            Title = title;
            LastPlayed = lastPlayed;
            Added = added;
            Playtime = playtime;
        }

        public string Path { get; }
        public string Title { get; }
        public DateTime? LastPlayed { get; }
        public DateTime? Added { get; }
        public ulong Playtime { get; }
    }

    internal sealed class IdleArtwork
    {
        private const int ShortlistSize = 12;
        private readonly List<IdleArt> slides = new List<IdleArt>();
        private int next;

        public IdleArtwork(IEnumerable<IdleArt> candidates, Random random)
        {
            var games = candidates.Where(art => !string.IsNullOrWhiteSpace(art.Path)).ToList();
            var groups = new[]
            {
                Shortlist(games.Where(art => art.LastPlayed.HasValue).OrderByDescending(art => art.LastPlayed), random),
                Shortlist(games.Where(art => art.Added.HasValue).OrderByDescending(art => art.Added), random),
                Shortlist(games.Where(art => art.Playtime > 0).OrderByDescending(art => art.Playtime), random)
            };

            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < ShortlistSize; i++)
            {
                foreach (var group in groups)
                {
                    if (i < group.Count && used.Add(group[i].Path)) slides.Add(group[i]);
                }
            }
        }

        private static List<IdleArt> Shortlist(IEnumerable<IdleArt> ranked, Random random)
        {
            var shortlist = ranked.GroupBy(art => art.Path, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First()).Take(ShortlistSize).ToList();
            for (var i = shortlist.Count - 1; i > 0; i--)
            {
                var other = random.Next(i + 1);
                var slide = shortlist[i];
                shortlist[i] = shortlist[other];
                shortlist[other] = slide;
            }

            return shortlist;
        }

        public IdleArt Next(string showing, Func<IdleArt, bool> prepare, CancellationToken cancellation)
        {
            while (slides.Count > 0 && !cancellation.IsCancellationRequested)
            {
                var slide = slides[next];
                if (slide.Path.Equals(showing, StringComparison.OrdinalIgnoreCase))
                {
                    if (slides.Count == 1) return null;
                    next = (next + 1) % slides.Count;
                    slide = slides[next];
                }

                if (prepare(slide))
                {
                    next = (next + 1) % slides.Count;
                    return slide;
                }

                slides.RemoveAt(next);
                if (next == slides.Count) next = 0;
            }

            return null;
        }

        public static bool CanResolve(string path) =>
            !string.IsNullOrWhiteSpace(path) && (!Uri.TryCreate(path, UriKind.Absolute, out var uri) || uri.IsFile);
    }
}
