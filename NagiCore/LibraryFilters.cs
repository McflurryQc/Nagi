using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed class FilterChip : Observable
    {
        private int? count;
        private bool isCurrent;

        public FilterChip(string key, string label, string emptyMessage, FilterPreset preset, Action<FilterChip> pick)
        {
            Key = key;
            Label = Words.Say(label);
            EmptyMessage = Words.Say(emptyMessage);
            Preset = preset;
            Pick = new ActionCommand(() => pick(this));
        }

        public string Key { get; }

        public string Label { get; }

        public string EmptyMessage { get; }

        public FilterPreset Preset { get; }

        public ICommand Pick { get; }

        public string Text => count == null ? Label : $"{Label} · {count}";

        public int? Count
        {
            get => count;
            set
            {
                Set(ref count, value);
                Notify(nameof(Text));
            }
        }

        public bool IsCurrent
        {
            get => isCurrent;
            set => Set(ref isCurrent, value);
        }
    }

    // Library's own filters are presets that never enter Playnite's database: applied the way a saved preset is, with no
    // sort of their own so the chosen order stays, and an empty Id so Playnite remembers no preset for them.
    public static class LibraryFilters
    {
        public static FilterPreset Transient(string name, FilterPresetSettings settings) =>
            new FilterPreset { Id = Guid.Empty, Name = name, Settings = settings };

        public static IEnumerable<FilterChip> BuiltIn(Action<FilterChip> pick)
        {
            yield return new FilterChip("All", "All", "Your library is empty", Transient("All", new FilterPresetSettings()), pick);
            yield return new FilterChip("Installed", "Installed", "Nothing installed",
                Transient("Installed", new FilterPresetSettings { IsInstalled = true }), pick);
            yield return new FilterChip("Favorites", "Favorites", "No favorites yet",
                Transient("Favorites", new FilterPresetSettings { Favorite = true }), pick);
            yield return new FilterChip("NeverPlayed", "Never played", "You have played every game",
                Transient("Never played", new FilterPresetSettings { PlayTime = new EnumFilterItemProperties((int)PlaytimeCategory.NotPlayed) }), pick);
        }

        private static readonly Dictionary<string, string[]> PlayniteKeys = new Dictionary<string, string[]>
        {
            { "All", new[] { "LOCQuickFilterAllGames", "LOCAll" } },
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

        public static List<FilterPreset> FullscreenPresets(IPlayniteAPI api, IEnumerable<string> builtInNames)
        {
            try
            {
                var presets = api.MainView.GetSortedFilterPresets() ?? api.Database.FilterPresets.ToList();
                return WithoutNames(presets.Where(p => p.ShowInFullscreeQuickSelection), builtInNames);
            }
            catch (Exception e)
            {
                NagiLog.Error("Filter presets could not be read", e);
                return new List<FilterPreset>();
            }
        }

        public static int Step(int current, int count, int by) => Math.Max(0, Math.Min(count - 1, current + by));
    }
}
