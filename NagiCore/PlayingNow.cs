using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    // What the theme shows: the number while it counts, an invisible text as wide as any number on the way, and whether
    // a count has arrived (until then the item keeps its space unseen).
    public sealed class PlayingNowShown : Observable
    {
        private string text = "";
        private string sizing = "";
        private bool hasCount;

        public string Text
        {
            get => text;
            set => Set(ref text, value);
        }

        public string Sizing
        {
            get => sizing;
            set => Set(ref sizing, value);
        }

        public bool HasCount
        {
            get => hasCount;
            set => Set(ref hasCount, value);
        }

        public double Value { get; set; }
    }

    public static class PlayerCountTargets
    {
        public const int EachSide = 2;

        public static List<int> Pick<T>(IReadOnlyList<T> list, int index, Func<T, int?> appId)
        {
            var picked = new List<int>();
            if (list == null || index < 0 || index >= list.Count) return picked;
            var own = appId(list[index]);
            if (own != null) picked.Add(own.Value);
            foreach (var step in new[] { -1, 1 })
            {
                var found = 0;
                for (var i = index + step; i >= 0 && i < list.Count && found < EachSide; i += step)
                {
                    var id = appId(list[i]);
                    if (id == null || picked.Contains(id.Value)) continue;
                    picked.Add(id.Value);
                    found++;
                }
            }

            return picked;
        }

        public static double Eased(double fraction)
        {
            var t = Math.Max(0, Math.Min(1, fraction));
            return 1 - Math.Pow(1 - t, 3);
        }
    }

    // One place for every screen that shows a game: Home and Library when their text changes game, the game page while it
    // is open. Counts are asked for only once the selection rests, with the neighbours on each side fetched ahead.
    public sealed class PlayerCounts
    {
        public const string Home = "home";
        public const string Library = "library";
        public const string Page = "page";

        private static readonly TimeSpan RestDelay = TimeSpan.FromMilliseconds(700);
        private static readonly TimeSpan CountDuration = TimeSpan.FromSeconds(1);

        private readonly PlayerCountClient client;
        private readonly SteamSearchMemory memory;
        private readonly Dispatcher dispatcher;
        private readonly Func<NagiSettings> settings;
        private readonly PlayerCountCache cache = new PlayerCountCache();
        private readonly HashSet<int> asking = new HashSet<int>();
        private readonly HashSet<string> searching = new HashSet<string>();
        private readonly Dictionary<string, HomeGame> shown = new Dictionary<string, HomeGame>();
        private readonly Dictionary<PlayingNowShown, Counting> counting = new Dictionary<PlayingNowShown, Counting>();
        private readonly DispatcherTimer rest;
        private readonly DispatcherTimer tick;
        private Resting resting;
        private double lastShown;
        private bool enabled;

        public PlayerCounts(PlayerCountClient client, SteamSearchMemory memory, Dispatcher dispatcher, Func<NagiSettings> settings)
        {
            this.client = client;
            this.memory = memory;
            this.dispatcher = dispatcher;
            this.settings = settings;
            enabled = settings().PlayersOnline;
            rest = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = RestDelay };
            rest.Tick += (s, e) => Rested();
            tick = new DispatcherTimer(DispatcherPriority.Render, dispatcher) { Interval = TimeSpan.FromMilliseconds(30) };
            tick.Tick += (s, e) => Tick();
        }

        public void Show(string place, HomeGame game, IReadOnlyList<Game> list = null, int index = -1)
        {
            if (game == null)
            {
                shown.Remove(place);
                return;
            }

            shown[place] = game;
            if (!enabled)
            {
                game.PlayingNow = null;
                return;
            }

            var id = AppIdOf(game.Game);
            game.PlayingNow = id == null ? null : new PlayingNowShown();
            if (id != null && cache.TryGet(id.Value, out var count)) Arrived(id.Value, count);
            resting = new Resting { Game = game, List = list, Index = index };
            rest.Stop();
            rest.Start();
        }

        public void Leave(string place)
        {
            if (shown.TryGetValue(place, out var game) && resting?.Game == game) resting = null;
            shown.Remove(place);
        }

        public void Refresh(string place)
        {
            if (!enabled || !shown.TryGetValue(place, out var game)) return;
            var id = AppIdOf(game.Game);
            if (id != null) Ask(id.Value);
        }

        public void Apply(NagiSettings current)
        {
            if (enabled == current.PlayersOnline) return;
            enabled = current.PlayersOnline;
            NagiLog.Info("Players online: " + (enabled ? "on" : "off"));
            if (!enabled)
            {
                rest.Stop();
                resting = null;
                foreach (var game in shown.Values) game.PlayingNow = null;
                return;
            }

            foreach (var pair in shown.ToList()) Show(pair.Key, pair.Value);
        }

        private int? AppIdOf(Game game)
        {
            if (game == null) return null;
            var known = SteamAppIds.Known(game);
            if (known != null) return known;
            return memory.TryGet(game.Name, out var remembered) ? remembered : null;
        }

        private void Rested()
        {
            rest.Stop();
            var now = resting;
            resting = null;
            if (now == null || !enabled || !Online()) return;
            var game = now.Game.Game;
            var appId = AppIdOf(game);
            if (appId.HasValue && now.Game.PlayingNow == null)
            {
                now.Game.PlayingNow = new PlayingNowShown();
                if (cache.TryGet(appId.Value, out var count)) Arrived(appId.Value, count);
            }

            var ids = now.List != null && now.Index >= 0 && now.Index < now.List.Count && now.List[now.Index]?.Id == game.Id
                ? PlayerCountTargets.Pick(now.List, now.Index, AppIdOf)
                : appId is int own ? new List<int> { own } : new List<int>();
            foreach (var id in ids.Where(id => !cache.TryGet(id, out _))) Ask(id);
            if (appId == null && SteamAppIds.MaySearch(game) && (!memory.TryGet(game.Name, out var kept) || kept.HasValue))
                Search(game);
        }

        private static bool Online()
        {
            try { return NetworkInterface.GetIsNetworkAvailable(); }
            catch (Exception) { return true; }
        }

        private void Ask(int id)
        {
            if (!asking.Add(id)) return;
            NagiLog.Info($"Players online: asking Steam for app {id}");
            client.Fetch(id).ContinueWith(t => dispatcher.BeginInvoke(new Action(() =>
            {
                asking.Remove(id);
                var count = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
                cache.Put(id, count);
                if (enabled) Arrived(id, count);
            })));
        }

        private void Search(Game game)
        {
            var name = game.Name;
            if (string.IsNullOrWhiteSpace(name) || !searching.Add(name)) return;
            memory.Find(name, client.Search).ContinueWith(t => dispatcher.BeginInvoke(new Action(() =>
            {
                searching.Remove(name);
                if (t.Status != TaskStatus.RanToCompletion || !memory.TryGet(name, out var id)) return;
                NagiLog.Info(id == null ? $"Players online: \"{name}\" not found on Steam's store" : $"Players online: \"{name}\" is Steam app {id}");
                if (id == null || !enabled) return;
                foreach (var pair in shown.Where(p => p.Value.Game.Id == game.Id).ToList())
                {
                    pair.Value.PlayingNow = new PlayingNowShown();
                    Ask(id.Value);
                }
            })));
        }

        private void Arrived(int id, int? count)
        {
            foreach (var game in shown.Values.Where(g => g.PlayingNow != null && AppIdOf(g.Game) == id).Distinct().ToList())
            {
                if (count == null)
                {
                    game.PlayingNow = null;
                    continue;
                }

                CountTo(game.PlayingNow, count.Value);
            }
        }

        private void CountTo(PlayingNowShown item, int target)
        {
            var from = item.HasCount ? item.Value : lastShown;
            lastShown = target;
            item.HasCount = true;
            if (settings().Motion == MotionStyle.Reduced || Math.Abs(from - target) < 1)
            {
                counting.Remove(item);
                Set(item, target);
                item.Sizing = item.Text;
                return;
            }

            item.Sizing = PlayerCountText.Sizing((long)from, target);
            counting[item] = new Counting { From = from, To = target, Started = DateTime.UtcNow };
            Set(item, from);
            tick.Start();
        }

        private void Tick()
        {
            var now = DateTime.UtcNow;
            foreach (var pair in counting.ToList())
            {
                var fraction = (now - pair.Value.Started).TotalMilliseconds / CountDuration.TotalMilliseconds;
                var c = pair.Value;
                Set(pair.Key, c.From + (c.To - c.From) * PlayerCountTargets.Eased(fraction));
                if (fraction < 1) continue;
                counting.Remove(pair.Key);
                pair.Key.Sizing = pair.Key.Text;
            }

            if (counting.Count == 0) tick.Stop();
        }

        private static void Set(PlayingNowShown item, double value)
        {
            item.Value = value;
            item.Text = PlayerCountText.Compact((long)Math.Round(value));
        }

        private sealed class Resting
        {
            public HomeGame Game;
            public IReadOnlyList<Game> List;
            public int Index;
        }

        private sealed class Counting
        {
            public double From;
            public double To;
            public DateTime Started;
        }
    }
}
