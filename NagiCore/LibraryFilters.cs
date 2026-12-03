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
            Label = label;
            EmptyMessage = emptyMessage;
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

        public static IEnumerable<FilterPreset> FullscreenPresets(IPlayniteAPI api)
        {
            try
            {
                var presets = api.MainView.GetSortedFilterPresets() ?? api.Database.FilterPresets.ToList();
                return presets.Where(p => p.ShowInFullscreeQuickSelection).ToList();
            }
            catch (Exception e)
            {
                NagiLog.Error("Filter presets could not be read", e);
                return Enumerable.Empty<FilterPreset>();
            }
        }

        public static int Step(int current, int count, int by) => Math.Max(0, Math.Min(count - 1, current + by));
    }
}
