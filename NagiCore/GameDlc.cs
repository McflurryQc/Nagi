using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed class DlcRead
    {
        public static readonly DlcRead None = new DlcRead(new StoreGame[0], 0);

        public DlcRead(IReadOnlyList<StoreGame> items, int total)
        {
            Items = items;
            Total = total;
        }

        public IReadOnlyList<StoreGame> Items { get; }

        // How many DLC Steam lists for the game, which can be more than the row shows.
        public int Total { get; }
    }

    // A game's Steam DLC for its page: the Steam app id as for Players online, the first 30 DLC described in the Store's
    // country, locally kept for 24 hours per app id and country.
    public sealed class GameDlc
    {
        public const int Shown = 30;
        public sealed class CatalogEntry
        {
            public int Total { get; set; }
            public List<StoreGame> Games { get; set; }
            private DlcRead read;

            [ScriptIgnore]
            public DlcRead Read => read ?? (read = new DlcRead(Games, Total));
        }

        private readonly Func<int, string, Task<IReadOnlyList<int>>> ids;
        private readonly Func<IList<int>, string, Task<List<StoreGame>>> items;
        private readonly Func<string, Task<int?>> search;
        private readonly Func<bool> online;
        private readonly Func<string, int?> remembered;
        private readonly DlcCache<CatalogEntry> answers;
        private readonly Dictionary<Guid, int> searched = new Dictionary<Guid, int>();
        private readonly Dictionary<string, Task<DlcRead>> pending = new Dictionary<string, Task<DlcRead>>();

        public GameDlc(Func<int, string, Task<IReadOnlyList<int>>> ids, Func<IList<int>, string, Task<List<StoreGame>>> items,
            Func<string, Task<int?>> search, Func<bool> online, Func<DateTime> now = null, string cachePath = null,
            Func<string, int?> remembered = null)
        {
            this.ids = ids;
            this.items = items;
            this.search = search;
            this.online = online;
            this.remembered = remembered;
            answers = new DlcCache<CatalogEntry>(cachePath, now);
        }

        public static bool Eligible(Game game) => GameNews.Eligible(game);

        public bool TryGetCached(Game game, string country, out DlcRead read, out bool fresh) =>
            TryGetCached(Resolve(game.Id, SteamAppIds.Known(game), SteamAppIds.MaySearch(game), game.Name), country, out read, out fresh);

        public Task<DlcRead> For(Game game, string country) =>
            For(game.Id, SteamAppIds.Known(game), SteamAppIds.MaySearch(game), game.Name, country);

        public bool TryGet(Guid gameId, int? knownAppId, string country, out DlcRead read)
        {
            lock (searched)
                if (!knownAppId.HasValue && searched.TryGetValue(gameId, out var found)) knownAppId = found;
            if (TryGetCached(knownAppId, country, out read, out var fresh) && fresh) return true;
            read = null;
            return false;
        }

        private bool TryGetCached(int? appId, string country, out DlcRead read, out bool fresh)
        {
            fresh = false;
            read = null;
            if (!appId.HasValue || !answers.TryGet(Key(appId.Value, country), out var entry, out fresh) || entry.Games == null) return false;
            read = entry.Read;
            return true;
        }

        private int? Resolve(Guid gameId, int? knownAppId, bool maySearch, string name)
        {
            if (knownAppId.HasValue) return knownAppId;
            if (!maySearch || string.IsNullOrWhiteSpace(name)) return null;
            lock (searched)
                if (searched.TryGetValue(gameId, out var found)) return found;
            return remembered?.Invoke(name);
        }

        public async Task<DlcRead> For(Guid gameId, int? knownAppId, bool maySearch, string name, string country)
        {
            var appId = Resolve(gameId, knownAppId, maySearch, name);
            if (appId == null && maySearch && !string.IsNullOrWhiteSpace(name))
            {
                if (!online()) return DlcRead.None;
                appId = await search(name).ConfigureAwait(false);
                if (appId != null) lock (searched) searched[gameId] = appId.Value;
            }

            return appId.HasValue ? await ForApp(appId.Value, country).ConfigureAwait(false) : DlcRead.None;
        }

        private Task<DlcRead> ForApp(int appId, string country)
        {
            var key = Key(appId, country);
            lock (pending)
            {
                if (TryGetCached(appId, country, out var kept, out var fresh) && fresh) return Task.FromResult(kept);
                if (!online()) return Task.FromResult(kept ?? DlcRead.None);
                if (pending.TryGetValue(key, out var request)) return request;
                request = Refresh(appId, country, key, kept);
                if (!request.IsCompleted) pending.Add(key, request);
                return request;
            }
        }

        private async Task<DlcRead> Refresh(int appId, string country, string key, DlcRead kept)
        {
            try
            {
                var read = await Look(appId, country).ConfigureAwait(false);
                if (read == null) return kept ?? DlcRead.None;
                await answers.Keep(key, read).ConfigureAwait(false);
                return read.Read;
            }
            finally
            {
                lock (pending) pending.Remove(key);
            }
        }

        // Null when Steam didn't answer, so the next page open asks again.
        private async Task<CatalogEntry> Look(int appId, string country)
        {
            var listed = await ids(appId, country).ConfigureAwait(false);
            if (listed == null) return null;
            if (listed.Count == 0) return new CatalogEntry { Games = new List<StoreGame>() };
            var described = await items(listed.Take(Shown).ToList(), country).ConfigureAwait(false);
            if (described == null) return null;
            return new CatalogEntry { Games = described, Total = listed.Count };
        }

        private static string Key(int appId, string country) => appId.ToString(CultureInfo.InvariantCulture) + "|" + country;
    }
}
