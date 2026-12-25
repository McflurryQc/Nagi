using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Media;
using Playnite.SDK;

namespace Nagi.Core
{
    // Home's trophies item: "38 / 49" and a ring that much full.
    public sealed class TrophyCount
    {
        // The ring is a 26 px circle with a 4 px stroke; a stroke's dashes are measured in stroke widths.
        public const double RingSize = 26;
        public const double RingThickness = 4;

        public TrophyCount(int unlocked, int total)
        {
            Unlocked = unlocked;
            Total = total;
            Text = unlocked + " / " + total;
            Fraction = total > 0 ? Math.Min(1.0, (double)unlocked / total) : 0;
            RingDash = DashFor(Fraction);
        }

        public int Unlocked { get; }

        public int Total { get; }

        public string Text { get; }

        public double Fraction { get; }

        public int Percent => CompletionPercent(Unlocked, Total);

        public bool IsComplete => Total > 0 && Unlocked >= Total;

        public DoubleCollection RingDash { get; }

        internal static int CompletionPercent(int unlocked, int total) =>
            total > 0 ? (int)(100L * Math.Min(unlocked, total) / total) : 0;

        public static DoubleCollection DashFor(double fraction, double size = RingSize, double thickness = RingThickness)
        {
            var around = Math.PI * (size - thickness) / thickness;
            var dash = new DoubleCollection { fraction * around, around };
            dash.Freeze();
            return dash;
        }
    }

    public enum TrophyGrade { Bronze, Silver, Gold, Platinum }

    public enum TrophyAvailability { Missing, Unsupported, Ready }

    public sealed class Trophy
    {
        internal string ProviderId { get; set; }
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string Icon { get; set; }
        public bool Unlocked { get; set; }
        public bool Hidden { get; set; }
        public DateTime? UnlockedAt { get; set; }

        // Share of players who have it, in percent.
        public double? Rarity { get; set; }

        // Playnite Achievements' tier name: UltraRare, Rare, Uncommon, Common, or empty.
        public string Tier { get; set; } = "";

        // The source's own grade (PlayStation's bronze, silver, gold, platinum), else null.
        public string SourceGrade { get; set; }

        public int? Progress { get; set; }
        public int? ProgressOf { get; set; }
        public int Order { get; set; }

        public TrophyGrade Grade => TrophyGrades.Of(this);
    }

    public sealed class TrophySet
    {
        public TrophySet(Guid gameId, string name, IEnumerable<Trophy> trophies)
        {
            GameId = gameId;
            Name = name ?? "";
            Trophies = trophies.ToList().AsReadOnly();
            Total = Trophies.Count;
            Unlocked = Trophies.Count(t => t.Unlocked);
            var times = Trophies.Where(t => t.Unlocked && t.UnlockedAt.HasValue).Select(t => t.UnlockedAt.Value).ToList();
            LastUnlock = times.Count > 0 ? times.Max() : (DateTime?)null;
            Platinum = TrophyGrades.IsPlatinum(this);
        }

        public Guid GameId { get; }
        public string Name { get; }
        public IReadOnlyList<Trophy> Trophies { get; }
        public int Total { get; }
        public int Unlocked { get; }
        public DateTime? LastUnlock { get; }
        public bool Platinum { get; }

        public int Share => TrophyCount.CompletionPercent(Unlocked, Total);

        public TrophyCount Count => new TrophyCount(Unlocked, Total);

        public int Earned(TrophyGrade grade) => Trophies.Count(t => t.Unlocked && t.Grade == grade);
    }

    public static class TrophyGrades
    {
        public static TrophyGrade Of(Trophy trophy)
        {
            switch ((trophy.SourceGrade ?? "").Trim().ToLowerInvariant())
            {
                case "platinum": return TrophyGrade.Platinum;
                case "gold": return TrophyGrade.Gold;
                case "silver": return TrophyGrade.Silver;
                case "bronze": return TrophyGrade.Bronze;
            }

            if (trophy.Rarity.HasValue) return trophy.Rarity.Value < 5 ? TrophyGrade.Gold : trophy.Rarity.Value < 25 ? TrophyGrade.Silver : TrophyGrade.Bronze;
            switch (trophy.Tier)
            {
                case "UltraRare": return TrophyGrade.Gold;
                case "Rare":
                case "Uncommon": return TrophyGrade.Silver;
                default: return TrophyGrade.Bronze;
            }
        }

        // Every trophy unlocked, or the source's own platinum earned: one platinum for the game either way.
        public static bool IsPlatinum(TrophySet set) =>
            set.Total > 0 && (set.Unlocked == set.Total || set.Trophies.Any(t => t.Unlocked && t.Grade == TrophyGrade.Platinum));

        public static string TierWord(string tier)
        {
            switch (tier)
            {
                case "UltraRare": return Words.Say("NagiCoreTextUltraRare");
                case "Rare": return Words.Say("NagiCoreTextRare");
                case "Uncommon": return Words.Say("NagiCoreTextUncommon");
                case "Common": return Words.Say("NagiCoreTextCommon");
                default: return "";
            }
        }

        public static string RarityLine(Trophy trophy)
        {
            var tier = TierWord(trophy.Tier);
            if (!trophy.Rarity.HasValue) return tier;
            var value = trophy.Rarity.Value;
            var percent = Words.Say("NagiCoreTextPercent", value < 10 ? value.ToString("0.0", Words.Culture) : Math.Round(value).ToString("0", Words.Culture));
            return tier.Length > 0 ? tier + " · " + percent : percent;
        }
    }

    public static class TrophyIcons
    {
        // Playnite Achievements' display form is "cachebust|<token>|gray:<path>": neither prefix is part of the path. Web
        // addresses and files that aren't there give no icon; the grade's trophy shows instead.
        public static string Clean(string path, string folder, Func<string, bool> exists)
        {
            var plain = (path ?? "").Trim();
            while (true)
            {
                if (plain.StartsWith("cachebust|", StringComparison.OrdinalIgnoreCase))
                {
                    var tokenEnd = plain.IndexOf('|', "cachebust|".Length);
                    if (tokenEnd < 0) return null;
                    plain = plain.Substring(tokenEnd + 1);
                }
                else if (plain.StartsWith("gray:", StringComparison.OrdinalIgnoreCase))
                {
                    plain = plain.Substring("gray:".Length);
                }
                else
                {
                    break;
                }
            }

            if (plain.Length == 0 || plain.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || plain.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return null;
            try
            {
                var full = Path.IsPathRooted(plain) ? plain : folder != null ? Path.Combine(folder, plain) : null;
                return full != null && exists(full) ? full : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }

    // Playnite Achievements' data, read through its own data service as its screens do. Its types are not referenced, so
    // a missing or changed add-on only hides trophies.
    public sealed class TrophySource
    {
        public const string PluginType = "PlayniteAchievements.PlayniteAchievementsPlugin";

        private readonly object service;
        private readonly string folder;
        private readonly Func<string, bool> exists;
        private readonly MethodInfo all;
        private readonly MethodInfo ids;
        private readonly MethodInfo byGuid;
        private readonly MethodInfo byText;

        public TrophySource(object service, string folder, object plugin = null, Func<string, bool> exists = null)
        {
            this.service = service;
            this.folder = folder;
            this.exists = exists ?? File.Exists;
            Plugin = plugin;
            var type = service?.GetType();
            all = type?.GetMethod("GetAllVisibleGameAchievementDataForTheme", Type.EmptyTypes);
            ids = type?.GetMethod("GetCachedGameIds", Type.EmptyTypes);
            byGuid = type?.GetMethod("GetVisibleGameAchievementData", new[] { typeof(Guid) });
            byText = type?.GetMethod("GetVisibleGameAchievementData", new[] { typeof(string) });
        }

        public object Plugin { get; }

        public bool CanRead => service != null && (byGuid != null || byText != null);

        public static TrophySource Find(IPlayniteAPI api)
        {
            var plugin = api.Addons.Plugins.FirstOrDefault(p => p.GetType().FullName == PluginType);
            if (plugin == null) return null;
            var service = plugin.GetType().GetProperty("AchievementDataService")?.GetValue(plugin, null);
            string folder = null;
            try
            {
                folder = plugin.GetPluginUserDataPath();
            }
            catch (Exception e)
            {
                NagiLog.Error("Trophies: Playnite Achievements' folder is unknown", e);
            }

            return new TrophySource(service, folder, plugin);
        }

        // Every game the add-on holds trophies for. Playnite Achievements 4.3 dropped its all-games read for themes: then
        // the games it holds, each read as its own screen reads it (ported from Keven's fork of Selene, see NOTICE.md).
        public IReadOnlyList<TrophySet> ReadAll()
        {
            var sets = new List<TrophySet>();
            IEnumerable games = null;
            if (all != null)
            {
                games = all.Invoke(service, null) as IEnumerable;
            }
            else if (ids != null && byText != null)
            {
                var list = new List<object>();
                foreach (var key in ids.Invoke(service, null) as IEnumerable ?? new object[0])
                {
                    try
                    {
                        var data = byText.Invoke(service, new object[] { key?.ToString() });
                        if (data != null) list.Add(data);
                    }
                    catch (Exception e)
                    {
                        NagiLog.Error("Trophies: reading one game failed", e.InnerException ?? e);
                    }
                }

                games = list;
            }

            foreach (var data in games ?? new object[0]) AddIfAny(sets, ToSet(data, Guid.Empty));
            return sets;
        }

        public TrophySet ReadGame(Guid gameId)
        {
            var data = byGuid != null ? byGuid.Invoke(service, new object[] { gameId }) : byText?.Invoke(service, new object[] { gameId.ToString() });
            var set = ToSet(data, gameId);
            return set != null && set.Total > 0 ? set : null;
        }

        private static void AddIfAny(List<TrophySet> sets, TrophySet set)
        {
            if (set != null && set.Total > 0) sets.Add(set);
        }

        private TrophySet ToSet(object data, Guid gameId)
        {
            if (data == null) return null;
            if (Get(data, "PlayniteGameId") is Guid id && id != Guid.Empty) gameId = id;
            if (gameId == Guid.Empty) return null;
            var trophies = new List<Trophy>();
            foreach (var item in Get(data, "Achievements") as IEnumerable ?? new object[0])
            {
                var unlocked = Equals(Get(item, "Unlocked"), true);
                var trophy = new Trophy
                {
                    ProviderId = Get(item, "Name") as string,
                    Name = Get(item, "DisplayName") as string ?? Get(item, "Name") as string ?? "",
                    Description = Get(item, "Description") as string ?? "",
                    Unlocked = unlocked,
                    Hidden = Equals(Get(item, "Hidden"), true),
                    SourceGrade = Get(item, "TrophyType") as string,
                    Tier = Get(item, "Rarity")?.ToString() ?? "",
                    Order = ToInt(Get(item, "DefaultOrderIndex")) ?? trophies.Count,
                    Progress = ToInt(Get(item, "ProgressNum")),
                    ProgressOf = ToInt(Get(item, "ProgressDenom")),
                    Rarity = ToDouble(Get(item, "GlobalPercentUnlocked")),
                };
                if (Get(item, "UnlockTimeUtc") is DateTime when) trophy.UnlockedAt = DateTime.SpecifyKind(when, DateTimeKind.Utc);
                trophy.Icon = Icon(item, unlocked ? "UnlockedIconDisplay" : "LockedIconDisplay")
                    ?? Icon(item, "IconDisplay")
                    ?? Icon(item, unlocked ? "UnlockedIconPath" : "LockedIconPath")
                    ?? Icon(item, "UnlockedIconPath");
                trophies.Add(trophy);
            }

            return new TrophySet(gameId, Get(data, "GameName") as string, trophies);
        }

        private string Icon(object item, string property) => TrophyIcons.Clean(Get(item, property) as string, folder, exists);

        private static object Get(object target, string property) => target?.GetType().GetProperty(property)?.GetValue(target, null);

        private static int? ToInt(object value)
        {
            try
            {
                return value == null ? (int?)null : Convert.ToInt32(value);
            }
            catch (Exception e) when (e is FormatException || e is InvalidCastException || e is OverflowException)
            {
                return null;
            }
        }

        private static double? ToDouble(object value)
        {
            try
            {
                return value == null ? (double?)null : Convert.ToDouble(value);
            }
            catch (Exception e) when (e is FormatException || e is InvalidCastException || e is OverflowException)
            {
                return null;
            }
        }
    }

    // Every game's trophies, read in the background and kept, so screens open at once on the last read. The add-on is
    // looked up on first use, once Playnite has loaded it.
    public sealed class TrophyStore
    {
        private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(60);

        private readonly Func<TrophySource> find;
        private readonly Action<Action> post;
        private readonly Func<DateTime> now;
        private readonly object gate = new object();
        private TrophySource source;
        private bool looked;
        private bool reading;
        private IReadOnlyList<TrophySet> sets = new TrophySet[0];
        private Dictionary<Guid, TrophySet> byGame = new Dictionary<Guid, TrophySet>();
        private int lastLogged = -1;

        public TrophyStore(Func<TrophySource> find, Action<Action> post, Func<DateTime> now = null)
        {
            this.find = find;
            this.post = post;
            this.now = now ?? (() => DateTime.UtcNow);
        }

        // On the UI thread.
        public event Action Changed;

        public TrophyAvailability Availability
        {
            get
            {
                var found = Source;
                return found == null ? TrophyAvailability.Missing : found.CanRead ? TrophyAvailability.Ready : TrophyAvailability.Unsupported;
            }
        }

        public TrophySource Source
        {
            get
            {
                lock (gate)
                {
                    if (looked) return source;
                    looked = true;
                }

                TrophySource found = null;
                try
                {
                    found = find();
                }
                catch (Exception e)
                {
                    NagiLog.Error("Trophies: could not reach Playnite Achievements", e);
                }

                lock (gate) source = found;
                NagiLog.Info(found == null ? "Trophies: Playnite Achievements is not installed"
                    : found.CanRead ? "Trophies: reading Playnite Achievements" : "Trophies: this Playnite Achievements has no data service Nagi knows");
                return found;
            }
        }

        public IReadOnlyList<TrophySet> All
        {
            get
            {
                lock (gate) return sets;
            }
        }

        public bool HasRead { get; private set; }

        public DateTime ReadAt { get; private set; } = DateTime.MinValue;

        public bool Reading
        {
            get
            {
                lock (gate) return reading;
            }
        }

        public TrophyChecking Checking { get; private set; }

        public void ShowChecking(TrophyChecking checking)
        {
            Checking = checking;
            post(() => Changed?.Invoke());
        }

        public void RefreshIfOld()
        {
            if (!HasRead || now() - ReadAt > Fresh) Refresh();
        }

        public void Refresh()
        {
            var found = Source;
            if (found == null || !found.CanRead) return;
            lock (gate)
            {
                if (reading) return;
                reading = true;
            }

            post(() => Changed?.Invoke());
            Task.Run(() =>
            {
                IReadOnlyList<TrophySet> read = null;
                try
                {
                    read = found.ReadAll();
                }
                catch (Exception e)
                {
                    NagiLog.Error("Trophies: reading every game failed", e.InnerException ?? e);
                }

                Apply(read);
            });
        }

        // The last read for the game, or the game read now when there is none. Safe off the UI thread.
        public TrophySet For(Guid gameId)
        {
            lock (gate)
            {
                if (byGame.TryGetValue(gameId, out var known)) return known;
            }

            return Read(gameId);
        }

        // The game read now, kept for the screens. Safe off the UI thread.
        public TrophySet Read(Guid gameId)
        {
            var found = Source;
            if (found == null || !found.CanRead) return null;
            TrophySet set;
            try
            {
                set = found.ReadGame(gameId);
            }
            catch (Exception e)
            {
                NagiLog.Error("Trophies: reading a game failed", e.InnerException ?? e);
                return null;
            }

            lock (gate)
            {
                var had = byGame.TryGetValue(gameId, out var old) ? old : null;
                if (set == null && had == null) return null;
                var next = new Dictionary<Guid, TrophySet>(byGame);
                if (set == null) next.Remove(gameId);
                else next[gameId] = set;
                byGame = next;
                sets = sets.Where(s => s.GameId != gameId).Concat(set == null ? new TrophySet[0] : new[] { set }).ToList().AsReadOnly();
            }

            post(() => Changed?.Invoke());
            return set;
        }

        private void Apply(IReadOnlyList<TrophySet> read)
        {
            lock (gate)
            {
                reading = false;
                if (read != null)
                {
                    sets = read;
                    byGame = read.GroupBy(s => s.GameId).ToDictionary(g => g.Key, g => g.First());
                }
            }

            if (read != null)
            {
                HasRead = true;
                ReadAt = now();
                if (read.Count != lastLogged) NagiLog.Info("Trophies: " + read.Count + " games with trophies");
                lastLogged = read.Count;
            }

            post(() => Changed?.Invoke());
        }
    }

    // Playnite Achievements checking games: how far it got, for the Trophies section's line and bar.
    public sealed class TrophyChecking
    {
        public TrophyChecking(int done, int total, double share)
        {
            Done = done;
            Total = total;
            Share = share;
        }

        public int Done { get; }
        public int Total { get; }
        public double Share { get; }
    }
}
