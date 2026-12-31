using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed class GameCollection
    {
        public Guid Id { get; set; }
        public string Name { get; set; }
        public int Icon { get; set; }
        public List<Guid> Members { get; set; } = new List<Guid>();

        // Preserve the raw record when a newer build wrote a definition this version cannot interpret.
        public object Smart { get; set; }
        internal SmartDefinition Definition => Smart as SmartDefinition;
        internal List<Guid> Matches = new List<Guid>();

        internal GameCollection Copy() => new GameCollection
        {
            Id = Id, Name = Name, Icon = Icon, Members = Members.ToList(),
            Smart = Definition?.Copy() ?? Smart, Matches = Matches.ToList()
        };
    }

    public sealed class PersonalGames
    {
        // The profile's favorites in its own order, saved by ProfileStore as the profile's Favorites. The list ID
        // Guid.Empty stands for it.
        [ScriptIgnore]
        public List<Guid> Favorites { get; set; } = new List<Guid>();
        public List<GameCollection> Lists { get; set; } = new List<GameCollection>();
        // Pins from the first collections build, read once and folded into Favorites.
        [ScriptIgnore]
        internal List<Guid> LegacyPins { get; private set; } = new List<Guid>();

        public Dictionary<string, long> RecapDismissals { get; private set; } = new Dictionary<string, long>();

        internal bool Dismissed(Guid game, DateTime endUtc) =>
            RecapDismissals.TryGetValue(game.ToString(), out var ticks) && ticks >= endUtc.Ticks;

        public bool Valid(string name, Guid except)
        {
            var value = name?.Trim();
            return Available(value, except) && !Words.InEveryLanguage("NagiCoreTextFavorites")
                .Contains(value, StringComparer.OrdinalIgnoreCase);
        }

        // A name accepted by an older release can now be a translation of Favorites.
        private bool Available(string value, Guid except) =>
            !string.IsNullOrEmpty(value) && !Lists.Any(c => c.Id != except &&
                string.Equals(c.Name, value, StringComparison.OrdinalIgnoreCase));

        public List<Guid> Members(Guid list) => list == Guid.Empty ? Favorites : ResolvedIds(Lists.Find(c => c.Id == list));

        private static List<Guid> ResolvedIds(GameCollection item) => item?.Smart == null ? item?.Members : item.Matches;

        public bool IsFavorite(Guid id) => Favorites.Contains(id);

        // True when the game is now a favorite.
        public bool ToggleFavorite(Guid id)
        {
            if (Favorites.Remove(id) || id == Guid.Empty) return false;
            Favorites.Add(id);
            return true;
        }

        internal List<Guid> TakeLegacyPins()
        {
            var pins = LegacyPins;
            LegacyPins = new List<Guid>();
            return pins;
        }

        public static void Append(List<Guid> target, IEnumerable<Guid> ids)
        {
            var known = new HashSet<Guid>(target) { Guid.Empty };
            target.AddRange(ids.Where(known.Add));
        }

        public static void Move(List<Guid> target, List<Guid> visible, int from, int to)
        {
            var slots = new HashSet<Guid>(visible);
            var order = visible.ToList();
            var id = order[from];
            order.RemoveAt(from);
            order.Insert(to, id);
            int next = 0;
            for (int i = 0; i < target.Count; i++)
                if (slots.Contains(target[i])) target[i] = order[next++];
        }

        public List<Game> Resolve(Guid list, Func<Guid, Game> get) =>
            (Members(list) ?? new List<Guid>()).Select(get).Where(g => g != null && !g.Hidden).ToList();

        internal static Predicate<object> Restrict(HashSet<Guid> members, Predicate<object> original) =>
            item => LibraryFocus.IdOf(item) is Guid id && members.Contains(id) && (original == null || original(item));

        internal static PersonalGames Read(Dictionary<string, object> profile)
        {
            var data = new PersonalGames();
            if (!(profile.TryGetValue("Personal", out var raw) && raw is Dictionary<string, object> values)) return data;
            if (values.TryGetValue("RecapDismissals", out var saved) && saved is Dictionary<string, object> markers)
                foreach (var pair in markers)
                    if (Guid.TryParse(pair.Key, out var game) && game != Guid.Empty &&
                        pair.Value is long ticks && ticks > 0 && ticks <= DateTime.UtcNow.Ticks)
                        data.RecapDismissals[game.ToString()] = ticks;
            Append(data.LegacyPins, Ids(values, "Pins"));
            if (values.TryGetValue("Lists", out var items) && items is System.Collections.ArrayList lists)
            {
                foreach (var record in lists.OfType<Dictionary<string, object>>())
                {
                    if (!record.TryGetValue("Id", out var key) || !Guid.TryParse(key as string, out var id) ||
                        data.Members(id) != null || !record.TryGetValue("Name", out var title) || !data.Available((title as string)?.Trim(), id)) continue;
                    var item = new GameCollection
                    {
                        Id = id, Name = ((string)title).Trim(),
                        Icon = record.TryGetValue("Icon", out var n) && n is int i && i >= 0 && i < 15 ? i : 14
                    };
                    if (record.TryGetValue("Smart", out var smart) && smart != null)
                        item.Smart = SmartDefinition.Read(smart) ?? smart;
                    else Append(item.Members, Ids(record, "Members"));
                    data.Lists.Add(item);
                }
            }
            return data;
        }

        internal static IEnumerable<Guid> Ids(Dictionary<string, object> values, string key) =>
            values.TryGetValue(key, out var raw) && raw is System.Collections.ArrayList ids
                ? ids.OfType<string>().Select(s => Guid.TryParse(s, out var id) ? id : Guid.Empty)
                : Enumerable.Empty<Guid>();

        public static bool Edit(ProfileStore store, ProfileRecord owner, Action<PersonalGames> edit)
        {
            if (owner == null || store.SignedIn != owner) return false;
            var old = owner.Personal;
            var draft = new PersonalGames
            {
                Favorites = old.Favorites.ToList(), Lists = old.Lists.Select(c => c.Copy()).ToList(), LegacyPins = old.LegacyPins,
                RecapDismissals = new Dictionary<string, long>(old.RecapDismissals)
            };
            edit(draft);
            owner.Personal = draft;
            if (store.Save()) return true;
            owner.Personal = old;
            return false;
        }
    }
}
