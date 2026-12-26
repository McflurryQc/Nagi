using System;
using System.Collections.Generic;
using System.Linq;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed class GameCollection
    {
        public Guid Id { get; set; }
        public string Name { get; set; }
        public int Icon { get; set; }
        public List<Guid> Members { get; set; } = new List<Guid>();

        internal GameCollection Copy() => new GameCollection
        {
            Id = Id, Name = Name, Icon = Icon, Members = Members.ToList()
        };
    }

    public sealed class PersonalGames
    {
        public List<Guid> Pins { get; set; } = new List<Guid>();
        public List<GameCollection> Lists { get; set; } = new List<GameCollection>();

        public bool Valid(string name, Guid except)
        {
            var value = name?.Trim();
            return !string.IsNullOrEmpty(value) && !Lists.Where(c => c.Id != except).Select(c => c.Name)
                .Concat(new[] { "Pinned", "Épinglés" }).Contains(value, StringComparer.OrdinalIgnoreCase);
        }

        public List<Guid> Members(Guid list) => list == Guid.Empty ? Pins : Lists.Find(c => c.Id == list)?.Members;

        public void Toggle(Guid id)
        {
            if (!Pins.Remove(id) && id != Guid.Empty) Pins.Add(id);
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

        public List<Game> Promote(List<Game> games)
        {
            if (Pins.Count == 0) return games;
            var byId = new Dictionary<Guid, Game>();
            foreach (var game in games)
                if (!game.Hidden) byId[game.Id] = game;
            var pinned = Pins.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            var ids = new HashSet<Guid>(pinned.Select(g => g.Id));
            pinned.AddRange(games.Where(g => !ids.Contains(g.Id)));
            return pinned;
        }

        internal static PersonalGames Read(Dictionary<string, object> profile)
        {
            var data = new PersonalGames();
            if (!(profile.TryGetValue("Personal", out var raw) && raw is Dictionary<string, object> values)) return data;
            Append(data.Pins, Ids(values, "Pins"));
            if (values.TryGetValue("Lists", out var items) && items is System.Collections.ArrayList lists)
            {
                foreach (var record in lists.OfType<Dictionary<string, object>>())
                {
                    if (!record.TryGetValue("Id", out var key) || !Guid.TryParse(key as string, out var id) ||
                        data.Members(id) != null || !record.TryGetValue("Name", out var title) || !data.Valid(title as string, id)) continue;
                    var item = new GameCollection
                    {
                        Id = id, Name = ((string)title).Trim(),
                        Icon = record.TryGetValue("Icon", out var n) && n is int i && i >= 0 && i < 15 ? i : 14
                    };
                    Append(item.Members, Ids(record, "Members"));
                    data.Lists.Add(item);
                }
            }
            return data;
        }

        private static IEnumerable<Guid> Ids(Dictionary<string, object> values, string key) =>
            values.TryGetValue(key, out var raw) && raw is System.Collections.ArrayList ids
                ? ids.OfType<string>().Select(s => Guid.TryParse(s, out var id) ? id : Guid.Empty)
                : Enumerable.Empty<Guid>();

        public static bool Edit(ProfileStore store, ProfileRecord owner, Action<PersonalGames> edit)
        {
            if (owner == null || store.SignedIn != owner) return false;
            var old = owner.Personal;
            var draft = new PersonalGames { Pins = old.Pins.ToList(), Lists = old.Lists.Select(c => c.Copy()).ToList() };
            edit(draft);
            owner.Personal = draft;
            if (store.Save()) return true;
            owner.Personal = old;
            return false;
        }
    }
}
