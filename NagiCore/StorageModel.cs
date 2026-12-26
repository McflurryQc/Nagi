using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Nagi.Core
{
    internal sealed class StorageGame
    {
        public Guid Id, Plugin, Source;
        public string Name, Folder, Provider, Cover, Background;
        public DateTime? Played;
        public ulong? Size;
        public bool Busy, Shared;

        public static StorageGame Read(Game game, Func<Game, string, string> expand)
        {
            if (game == null || !game.IsInstalled || game.Hidden) return null;
            string folder = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(game.InstallDirectory))
                    folder = LocalPath(expand(game, game.InstallDirectory));
            }
            catch (Exception) { /* A library plugin may no longer resolve its variables. */ }
            return new StorageGame
            {
                Id = game.Id, Name = game.Name ?? "", Source = game.SourceId, Plugin = game.PluginId,
                Folder = folder, Played = game.LastActivity, Cover = game.CoverImage, Background = game.BackgroundImage,
                Size = game.InstallSize > 0 ? game.InstallSize : null,
                Busy = game.IsRunning || game.IsLaunching || game.IsInstalling || game.IsUninstalling
            };
        }

        internal static string LocalPath(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var path = value.Replace('/', '\\');
            if (path.Length < 3 || path[1] != ':' || path[2] != '\\' || !char.IsLetter(path[0]) ||
                path.IndexOf(':', 2) >= 0 || path.IndexOfAny(new[] { '*', '?', '{', '}' }) >= 0) return null;
            try { return Path.GetFullPath(path).TrimEnd('\\') + "\\"; }
            catch (Exception) { return null; }
        }

        public bool Matches(StorageGame other) => other != null && Id == other.Id && Plugin == other.Plugin &&
            Source == other.Source && Name == other.Name && Size == other.Size &&
            string.Equals(Folder, other.Folder, StringComparison.OrdinalIgnoreCase);
    }

    internal enum StorageSort { Largest, Name, Recent }

    internal sealed class StorageVolume
    {
        public string Id, Label;
        public string[] Roots = Array.Empty<string>();
        public bool Disconnected;
        public long Total, Free, Available;
        public List<StorageGame> Games = new List<StorageGame>();
        public bool Known => Total > 0 && Available >= 0 && Available <= Total;
        public long? GameBytes { get; private set; }
        public string Root => Roots.FirstOrDefault()?.TrimEnd('\\');
        public long? Recovery(StorageGame item) => Known && Free == Available && !item.Shared &&
            item.Size > 0 && item.Size <= (ulong)(Total - Available) ? (long?)item.Size : null;

        public static List<StorageVolume> Group(IEnumerable<StorageVolume> volumes, IEnumerable<StorageGame> games,
            ISet<string> remote)
        {
            var result = volumes.OrderBy(v => v.Root, StringComparer.OrdinalIgnoreCase).ToList();
            var roots = new Dictionary<string, StorageVolume>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in result)
                foreach (var path in v.Roots) roots[path] = v;
            var unknown = new StorageVolume { Id = "?" };
            foreach (var item in games)
            {
                var path = item.Folder;
                StorageVolume volume = null;
                if (path != null && !remote.Contains(path.Substring(0, 3)))
                {
                    var parent = path;
                    while (!roots.TryGetValue(parent, out volume) && parent.Length > 3)
                        parent = parent.Substring(0, parent.LastIndexOf('\\', parent.Length - 2) + 1);
                    if (volume == null)
                    {
                        volume = new StorageVolume { Id = parent, Roots = new[] { parent }, Disconnected = true };
                        roots.Add(parent, volume);
                        result.Add(volume);
                    }
                }
                (volume ?? unknown).Games.Add(item);
            }
            if (unknown.Games.Count > 0) result.Add(unknown);
            foreach (var volume in result) volume.Calculate();
            return result;
        }

        internal void Calculate()
        {
            long sum = 0;
            bool reliable = Known && Free == Available;
            var folders = new Dictionary<string, StorageGame>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in Games)
            {
                item.Shared = false;
                if (item.Folder == null) { reliable = false; continue; }
                var root = Roots.Where(r => item.Folder.StartsWith(r, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(r => r.Length).FirstOrDefault();
                var key = item.Folder.Substring(root?.Length ?? 0);
                if (folders.TryGetValue(key, out var same)) same.Shared = item.Shared = true;
                folders[key] = item;
                if (!item.Size.HasValue || item.Size.Value > (ulong)(long.MaxValue - sum)) reliable = false;
                else sum += (long)item.Size.Value;
            }
            foreach (var pair in folders)
            {
                var key = pair.Key;
                for (var i = key.IndexOf('\\'); i >= 0 && i < key.Length - 1; i = key.IndexOf('\\', i + 1))
                    if (folders.TryGetValue(key.Substring(0, i + 1), out var parent))
                        parent.Shared = pair.Value.Shared = true;
                if (folders.ContainsKey("")) pair.Value.Shared = true;
            }
            GameBytes = reliable && sum <= Total - Available && !Games.Any(g => g.Shared) ? (long?)sum : null;
        }

        public int Sort(StorageSort sort, Guid? selected, int previous)
        {
            var ordered = Games.OrderByDescending(g => sort == StorageSort.Largest ? g.Size : null)
                .ThenByDescending(g => sort == StorageSort.Recent ? g.Played : null)
                .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.Id);
            Games = ordered.ToList();
            int found = Games.FindIndex(g => g.Id == selected);
            return found >= 0 ? found : Math.Max(0, Math.Min(previous, Games.Count - 1));
        }
    }
}
