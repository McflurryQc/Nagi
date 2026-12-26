using System;
using System.Collections.Generic;
using System.Linq;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    internal sealed class CollectionPicker
    {
        internal enum Order { Name, Reverse, Added, LastPlayed }
        internal const int Columns = 4;
        internal const int PageSize = Columns * 2;

        private readonly HashSet<Guid> existing;
        private readonly List<Guid> pending = new List<Guid>();
        private readonly HashSet<Guid> selected = new HashSet<Guid>();
        private readonly Dictionary<Guid, Game> library = new Dictionary<Guid, Game>();
        private readonly Dictionary<Guid, string> sourceNames;
        private readonly Dictionary<Guid, string> platformNames;
        private List<Game> ordered;
        private Order sortedBy;
        internal List<Game> Results { get; private set; }
        internal IReadOnlyList<Guid> Pending => pending;
        internal string[] Sources { get; private set; }
        internal string[] Platforms { get; private set; }
        internal string Source { get; set; }
        internal string Platform { get; set; }
        internal string Query { get; set; }
        internal Order Sort { get; set; }
        internal bool Installed { get; set; }
        internal int Index { get; private set; }
        internal int First { get; private set; }
        internal Game Current => Results.Count > 0 ? Results[Index] : null;
        internal Game Find(Guid id) => library.TryGetValue(id, out var game) ? game : null;
        internal bool Contains(Guid id) => existing.Contains(id);
        internal bool Selected(Guid id) => selected.Contains(id);
        internal int VisibleCount => Math.Min(PageSize, Results.Count - First);

        internal CollectionPicker(IEnumerable<Game> games, IEnumerable<Guid> members,
            Dictionary<Guid, string> sources, Dictionary<Guid, string> platforms)
        {
            existing = new HashSet<Guid>(members);
            sourceNames = sources;
            platformNames = platforms;
            Refresh(games);
        }

        internal string SourceName(Game game) => sourceNames.TryGetValue(game.SourceId, out var name) ? name : null;
        private string PlatformName(Guid id) => platformNames.TryGetValue(id, out var name) ? name : null;

        internal void Refresh(IEnumerable<Game> games)
        {
            var keep = Results == null ? null : Current;
            library.Clear();
            var sources = new HashSet<string>();
            var platforms = new HashSet<string>();
            foreach (var game in games)
            {
                if (game == null || game.Hidden || game.Id == Guid.Empty) continue;
                library[game.Id] = game;
                var source = SourceName(game);
                if (!string.IsNullOrWhiteSpace(source)) sources.Add(source);
                if (game.PlatformIds != null)
                    foreach (var platform in game.PlatformIds)
                    {
                        var name = PlatformName(platform);
                        if (!string.IsNullOrWhiteSpace(name)) platforms.Add(name);
                    }
            }
            Sources = sources.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray();
            Platforms = platforms.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray();
            ordered = null;
            Apply();
            if (keep != null) Select(Results.FindIndex(g => g.Id == keep.Id));
        }

        internal void Apply()
        {
            if (ordered == null || sortedBy != Sort)
            {
                sortedBy = Sort;
                var comparer = StringComparer.CurrentCultureIgnoreCase;
                var games = library.Values;
                switch (Sort)
                {
                    case Order.Added:
                        ordered = games.OrderByDescending(g => g.Added).ThenBy(g => g.Name, comparer).ToList();
                        break;
                    case Order.LastPlayed:
                        ordered = games.OrderByDescending(g => g.LastActivity).ThenBy(g => g.Name, comparer).ToList();
                        break;
                    case Order.Reverse:
                        ordered = games.OrderByDescending(g => g.Name, comparer).ToList();
                        break;
                    default:
                        ordered = games.OrderBy(g => g.Name, comparer).ToList();
                        break;
                }
            }

            string query = Query?.Trim();
            Results = ordered.Where(g => (!Installed || g.IsInstalled)
                && (Source == null || SourceName(g) == Source)
                && (Platform == null || g.PlatformIds?.Any(id => PlatformName(id) == Platform) == true)
                && (string.IsNullOrEmpty(query) || (g.Name ?? "").IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0))
                .ToList();
            First = Index = 0;
        }

        internal void Clear()
        {
            Source = Platform = Query = null;
            Installed = false;
            Apply();
        }

        internal void Select(int at)
        {
            Index = Math.Max(0, Math.Min(Results.Count - 1, at));
            if (Index < First) First = Index / Columns * Columns;
            if (Index >= First + PageSize) First = (Index / Columns - 1) * Columns;
        }

        internal void Toggle(Guid id)
        {
            if (selected.Remove(id)) pending.Remove(id);
            else if (!existing.Contains(id) && library.ContainsKey(id))
            {
                selected.Add(id);
                pending.Add(id);
            }
        }

        internal List<Guid> Available(IEnumerable<Guid> members, Func<Guid, Game> find)
        {
            var skip = new HashSet<Guid>(members);
            return pending.Where(id => !skip.Contains(id) && find(id)?.Hidden == false).ToList();
        }
    }
}
