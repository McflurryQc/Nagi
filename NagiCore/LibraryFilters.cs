using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Input;
using System.Windows.Media;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace Nagi.Core
{
    // A Home tab or Library chip that can show its preset's platform icon, as the Preset labels setting says.
    public abstract class IconTab : Observable
    {
        private Geometry icon;
        private bool iconIsOutline;
        private SectionLabels labels;

        public Geometry Icon
        {
            get => icon;
            private set => Set(ref icon, value);
        }

        public bool IconIsOutline
        {
            get => iconIsOutline;
            private set => Set(ref iconIsOutline, value);
        }

        // What an icon-only tab shows beside its icon; nothing on Home.
        public virtual string CountText => null;
        public virtual string PersonalCount => null;
        protected internal bool IsCollection { get; private set; }
        public string EmptyDescription { get; private set; }

        // Stays Text without an icon, so a tab never loses its name.
        public SectionLabels Labels
        {
            get => labels;
            set => Set(ref labels, Icon == null ? SectionLabels.Text : value);
        }

        internal void UseCollectionIcon(int index)
        {
            IsCollection = true;
            EmptyDescription = Words.Say(index == -1 ? "NagiCoreTextPinnedEmptyDescription" : "NagiCoreTextCollectionEmpty");
            Icon = CollectionIcons.At(index);
            IconIsOutline = true;
            Labels = SectionLabels.TextAndIcon;
        }

        internal void ShowIcon(string key, Func<string, Geometry> find)
        {
            Icon = key == null ? null : find(key);
            IconIsOutline = Icon != null && key == PlatformBadge.PcIcon;
        }
    }

    public sealed class FilterChip : IconTab, ICurrentItem
    {
        private int? count;
        private bool isCurrent;

        public FilterChip(string key, string label, string emptyMessage, FilterPreset preset, Action<FilterChip> pick)
        {
            Key = key;
            Label = label;
            EmptyMessage = Words.Say(emptyMessage);
            Preset = preset;
            Pick = new ActionCommand(() => pick(this));
        }

        public string Key { get; }

        public string Label { get; }

        public string EmptyMessage { get; }

        public FilterPreset Preset { get; }

        public ICommand Pick { get; }

        public override string PersonalCount => IsCollection && count != null ? $" · {count}" : null;

        public string Text => IsCollection || count == null ? Label : $"{Label} · {count}";

        public override string CountText => count?.ToString();

        public int? Count
        {
            get => count;
            set
            {
                Set(ref count, value);
                Notify(nameof(Text));
                Notify(nameof(CountText));
                Notify(nameof(PersonalCount));
            }
        }

        public bool IsCurrent
        {
            get => isCurrent;
            set => Set(ref isCurrent, value);
        }
    }

    public sealed class GameTab
    {
        public GameTab(string key, string label, FilterPreset preset = null)
        {
            Key = key;
            LabelKey = label;
            Preset = preset;
        }

        public string Key { get; }
        public string Label => Preset == null ? Words.English(LabelKey) : LabelKey;
        internal string DisplayLabel => Preset == null ? Words.Say(LabelKey) : LabelKey;
        private string LabelKey { get; }
        public FilterPreset Preset { get; }
    }

    // Library's own filters are presets that never enter Playnite's database: applied the way a saved preset is, with no
    // sort of their own so the chosen order stays, and an empty Id so Playnite remembers no preset for them.
    public static class LibraryFilters
    {
        public static FilterPreset Transient(string name, FilterPresetSettings settings) =>
            new FilterPreset { Id = Guid.Empty, Name = name, Settings = settings };

        public static IEnumerable<GameTab> BuildTabs(
            TabSource source, bool home, IEnumerable<FilterPreset> presets, Func<string, IEnumerable<string>> playniteWords)
        {
            var firstKey = home ? "JumpBackIn" : "All";
            var firstLabel = home ? "NagiCoreTextRecent" : "NagiCoreTextAll";
            yield return new GameTab(firstKey, firstLabel);

            if (source == TabSource.Playnite)
            {
                var fullscreen = presets.Where(p => p.ShowInFullscreeQuickSelection).ToList();
                if (fullscreen.Count > 0)
                {
                    var names = NamesOf(firstKey, Words.English(firstLabel), playniteWords).Concat(Words.InEveryLanguage(firstLabel));
                    foreach (var preset in WithoutNames(fullscreen, names))
                        yield return new GameTab(preset.Id.ToString(), preset.Name, preset);
                    yield break;
                }
            }

            yield return new GameTab("Installed", "NagiCoreTextLibraryFilterInstalled");
            yield return new GameTab("Favorites", "NagiCoreTextFavorites");
            yield return new GameTab("NeverPlayed", "NagiCoreTextUnplayed");
        }

        public static IEnumerable<GameTab> BuildTabs(IPlayniteAPI api, TabSource source, bool home) =>
            source == TabSource.Playnite
                ? BuildTabs(source, home, ReadPresets(api), PlayniteWords.For(api))
                : BuildTabs(source, home, Enumerable.Empty<FilterPreset>(), null);

        public static string IconKey(IPlayniteAPI api, FilterPreset preset)
        {
            try
            {
                return PresetBadge.KeyFor(preset,
                    id => api.Addons.Plugins.OfType<LibraryPlugin>().FirstOrDefault(p => p.Id == id)?.Name,
                    id => api.Database.Sources.Get(id)?.Name,
                    id => api.Database.Platforms.Get(id));
            }
            catch (Exception e)
            {
                NagiLog.Error($"Preset {preset?.Name} could not be matched to a platform", e);
                return null;
            }
        }

        public static FilterChip Chip(GameTab tab, Action<FilterChip> pick)
        {
            switch (tab.Key)
            {
                case "All":
                    return new FilterChip(tab.Key, tab.DisplayLabel, "NagiCoreTextYourLibraryIsEmpty", Transient(tab.Label, new FilterPresetSettings()), pick);
                case "Installed":
                    return new FilterChip(tab.Key, tab.DisplayLabel, "NagiCoreTextNothingInstalled",
                        Transient(tab.Label, new FilterPresetSettings { IsInstalled = true }), pick);
                case "Favorites":
                    return new FilterChip(tab.Key, tab.DisplayLabel, "NagiCoreTextNoFavoritesYet",
                        Transient(tab.Label, new FilterPresetSettings { Favorite = true }), pick);
                case "NeverPlayed":
                    return new FilterChip(tab.Key, tab.DisplayLabel, "NagiCoreTextYouHavePlayedEveryGame",
                        Transient(tab.Label, new FilterPresetSettings { PlayTime = new EnumFilterItemProperties((int)PlaytimeCategory.NotPlayed) }), pick);
                default:
                    return new FilterChip(tab.Key, tab.Label, "NagiCoreTextNothingMatchesThisFilter", tab.Preset, pick);
            }
        }

        internal static readonly TimeSpan RecountDelay = TimeSpan.FromSeconds(1);

        public static int? CountGames(string label, Func<int> count)
        {
            try
            {
                return count();
            }
            catch (Exception e)
            {
                NagiLog.Error($"Tab {label} could not be counted", e);
                return null;
            }
        }

        public static bool Shows(int position, int? count, bool current) => position == 0 || count != 0 || current;

        public static void UpdateVisible<T>(IReadOnlyList<T> tabs, ObservableCollection<T> visible, T current, Func<T, int?> count)
            where T : class
        {
            var position = 0;
            for (var i = 0; i < tabs.Count; i++)
            {
                var tab = tabs[i];
                var alreadyVisible = position < visible.Count && visible[position] == tab;
                if (Shows(i, count(tab), tab == current))
                {
                    if (!alreadyVisible) visible.Insert(position, tab);
                    position++;
                }
                else if (alreadyVisible) visible.RemoveAt(position);
            }
        }

        private static readonly Dictionary<string, string[]> PlayniteKeys = new Dictionary<string, string[]>
        {
            { "All", new[] { "LOCQuickFilterAllGames", "LOCAll", "LOCAllGames" } },
            { "JumpBackIn", new[] { "LOCQuickFilterRecentlyPlayed" } },
            { "Installed", new[] { "LOCGameIsInstalledTitle" } },
            { "Favorites", new[] { "LOCQuickFilterFavorites", "LOCGameFavoriteTitle" } },
            { "NeverPlayed", new[] { "LOCPlayedNone" } }
        };

        public static IEnumerable<string> PlayniteResourceKeys => PlayniteKeys.Values.SelectMany(k => k).Distinct();

        // A built-in tab or chip goes by its English label and by Playnite's own words for it in any language: Playnite
        // names its default presets in the language it runs in when it creates them, which may not be today's.
        public static IEnumerable<string> NamesOf(string key, string label, Func<string, IEnumerable<string>> playniteWords)
        {
            yield return label;
            if (key == "All") yield return "All games";
            if (!PlayniteKeys.TryGetValue(key, out var keys)) yield break;
            foreach (var resource in keys)
            {
                foreach (var name in playniteWords(resource) ?? Enumerable.Empty<string>())
                    if (!string.IsNullOrWhiteSpace(name) && name != resource) yield return name;
            }
        }

        // A fresh Playnite has fullscreen presets ("All", "Favorites") that repeat Nagi's own tabs and chips.
        public static List<FilterPreset> WithoutNames(IEnumerable<FilterPreset> presets, IEnumerable<string> names)
        {
            var taken = new HashSet<string>(names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()), StringComparer.InvariantCultureIgnoreCase);
            return presets.Where(p => !taken.Contains((p.Name ?? "").Trim())).ToList();
        }

        private static IEnumerable<FilterPreset> ReadPresets(IPlayniteAPI api)
        {
            try
            {
                return api.MainView.GetSortedFilterPresets() ?? api.Database.FilterPresets.ToList();
            }
            catch (Exception e)
            {
                NagiLog.Error("Filter presets could not be read", e);
                return new List<FilterPreset>();
            }
        }

        public static int Step(int current, int count, int by) => Math.Max(0, Math.Min(count - 1, current + by));

        internal static FilterChip FindPresetChip(IEnumerable<FilterChip> chips, FilterPreset preset, Func<string, IEnumerable<string>> playniteWords)
        {
            if (preset == null) return null;
            var saved = chips.FirstOrDefault(chip => chip.Preset.Id != Guid.Empty && chip.Preset.Id == preset.Id);
            if (saved != null) return saved;

            // Sort-only presets can have the same criteria as All. Check the built-in name as well.
            var serializer = new JavaScriptSerializer();
            var criteria = serializer.Serialize(preset.Settings ?? new FilterPresetSettings());
            return chips.FirstOrDefault(chip => chip.Preset.Id == Guid.Empty
                && NamesOf(chip.Key, chip.Preset.Name, playniteWords).Concat(new[] { chip.Label })
                    .Any(name => string.Equals(name?.Trim(), preset.Name?.Trim(), StringComparison.InvariantCultureIgnoreCase))
                && serializer.Serialize(chip.Preset.Settings) == criteria);
        }
    }
}
