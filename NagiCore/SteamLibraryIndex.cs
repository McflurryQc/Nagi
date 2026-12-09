using System;
using System.Collections.Generic;
using System.Linq;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed class SteamLibraryGame
    {
        public SteamLibraryGame(Guid gameId, string name, string backgroundPath)
        {
            GameId = gameId;
            Name = name;
            BackgroundPath = backgroundPath;
        }

        public Guid GameId { get; }
        public string Name { get; }
        public string BackgroundPath { get; }
    }

    public sealed class SteamLibraryIndex
    {
        private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(5);
        private readonly Func<IEnumerable<Game>> games;
        private readonly Func<string, string> fullPath;
        private readonly Func<DateTime> utcNow;
        private readonly object gate = new object();
        private IReadOnlyDictionary<uint, SteamLibraryGame> entries;
        private DateTime builtAt;

        public SteamLibraryIndex(Func<IEnumerable<Game>> games, Func<string, string> fullPath, Func<DateTime> utcNow = null)
        {
            this.games = games;
            this.fullPath = fullPath;
            this.utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public SteamLibraryGame Find(uint appId)
        {
            lock (gate)
            {
                if (entries == null || utcNow() - builtAt >= RefreshInterval)
                {
                    entries = Build(games(), fullPath);
                    builtAt = utcNow();
                }

                return entries.TryGetValue(appId, out var game) ? game : null;
            }
        }

        public string NameOf(uint appId)
        {
            var name = Find(appId)?.Name;
            return string.IsNullOrEmpty(name) ? null : name;
        }

        public static IReadOnlyDictionary<uint, SteamLibraryGame> Build(IEnumerable<Game> games, Func<string, string> fullPath)
        {
            var matches = new Dictionary<uint, Game>();
            foreach (var game in games)
            {
                var appId = SteamAppIds.Known(game);
                if (!appId.HasValue) continue;
                var id = (uint)appId.Value;
                if (!matches.TryGetValue(id, out var current) ||
                    game.PluginId == SteamAppIds.SteamLibrary && current.PluginId != SteamAppIds.SteamLibrary)
                    matches[id] = game;
            }

            return matches.ToDictionary(pair => pair.Key, pair =>
            {
                var game = pair.Value;
                var path = string.IsNullOrEmpty(game.BackgroundImage) ? null : fullPath(game.BackgroundImage);
                return new SteamLibraryGame(game.Id, game.Name, path);
            });
        }
    }
}
