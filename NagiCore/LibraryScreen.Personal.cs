using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed partial class LibraryScreen
    {
        internal ShelfSelector Selector => model.Selector;
        internal Guid CollectionId => Selector.Personal && Guid.TryParse(currentChip?.Key, out var id) ? id : Guid.Empty;
        private FilterChip savedFilter;
        private Guid savedList;
        private readonly Dictionary<string, Guid> rememberedGames = new Dictionary<string, Guid>();
        private Predicate<object> originalFilter;
        private Predicate<object> membership;
        private int restoreVersion;
        private bool customFilter;

        internal void SwitchView() => categoryResults.Switch(Selector.Personal ? -1 : 1, () => ChangeShelves(true),
            list, VisualTree.Named<System.Windows.FrameworkElement>(host, EmptyName));

        private void RemoveMembership()
        {
            if (membership != null && playnite.Games.Filter == membership) playnite.Games.Filter = originalFilter;
            membership = null;
            originalFilter = null;
        }

        private void RememberResult()
        {
            if (currentChip != null) rememberedGames[currentChip.Key] = LibraryFocus.IdOf(list.SelectedItem) as Guid? ?? shownId;
        }

        private void RestoreResult(bool focus, int fallback = -1)
        {
            var version = ++restoreVersion;
            var key = currentChip?.Key;
            list.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (version != restoreVersion || key != currentChip?.Key) return;
                var id = Guid.Empty;
                if (key != null) rememberedGames.TryGetValue(key, out id);
                if (id != Guid.Empty && list.Items.Count > 0)
                {
                    var at = LibraryFocus.FindIndex(list.Items, id, fallback);
                    Want(list.Items[at >= 0 ? at : Math.Max(0, Math.Min(fallback, list.Items.Count - 1))], true);
                }
                else RefreshResults(true);
                if (focus && list.IsVisible && !FiltersOpen && !model.SortOpen && System.Windows.Window.GetWindow(list)?.IsActive == true) FocusGrid();
                ShowChip();
                ShowRail();
            }), DispatcherPriority.ContextIdle);
        }

        internal void ChangeShelves(bool toggle, bool reset = false)
        {
            if (list == null || chips == null || playnite?.Games == null) return;
            var fallback = !toggle && !reset && Selector.Personal ? list.SelectedIndex : -1;
            var personal = Selector.Personal;
            if (personal) savedList = CollectionId;
            Selector.SetView(!reset && (toggle != personal));
            if (!personal && !Selector.Personal && !reset) return;
            requestedChip = null;
            RememberResult();
            if (!personal)
            {
                savedFilter = currentChip;
                customFilter = currentChip == null;
            }
            if (reset)
            {
                savedList = Guid.Empty;
                rememberedGames.Clear();
                savedFilter = null;
                customFilter = false;
            }
            RemoveMembership();
            if (Selector.Personal)
            {
                if (!personal && currentChip != null && currentChip != chips[0]) ApplyFilter(chips[0]);
                chips = Selector.Choices().Select(item =>
                {
                    var chip = new FilterChip(item.Id.ToString(), item.Name, item.Smart != null ? "NagiCoreTextSmartEmpty" : ShelfSelector.EmptyTitleKey(item.Id),
                        LibraryFilters.Transient(item.Name, new FilterPresetSettings()), Pick);
                    chip.UseCollectionIcon(item.Icon, item.Smart != null);
                    return chip;
                }).ToList();
                model.Chips.Clear();
                quickPresetChip = null;
                SelectChip(chips.FirstOrDefault(ch => ch.Key == savedList.ToString()) ?? chips[0]);
                FilterMembers();
            }
            else
            {
                BuildChips(settings().TabSource);
                var match = chips.FirstOrDefault(ch => ch.Key == savedFilter?.Key);
                if (match == null && savedFilter != null && savedFilter.Preset.Id != Guid.Empty)
                    match = ChipForPreset(api.Database.FilterPresets.Get(savedFilter.Preset.Id));
                SelectChip(customFilter ? null : match ?? chips[0]);
                if (savedFilter != null || reset) ApplyFilter(currentChip);
                CountChips();
            }
            RestoreResult(toggle, fallback);
        }

        private void FilterMembers(bool recountAll = true)
        {
            var view = playnite.Games;
            if (membership == null || view.Filter != membership) originalFilter = view.Filter;
            var include = originalFilter;
            var data = Selector.Data;
            var ids = new HashSet<Guid>(data.Resolve(CollectionId, id => api.Database.Games.Get(id)).Select(g => g.Id));
            membership = PersonalGames.Restrict(ids, include);
            view.Filter = membership;
            if (!recountAll)
            {
                RefreshResults();
                ShowChip();
                return;
            }
            var available = new HashSet<Guid>();
            foreach (var item in view.SourceCollection)
                if ((include == null || include(item)) && LibraryFocus.IdOf(item) is Guid id) available.Add(id);
            foreach (var chip in chips)
                chip.Count = data.Members(Guid.Parse(chip.Key))?.Count(id => available.Contains(id) && api.Database.Games.Get(id)?.Hidden == false) ?? 0;
            UpdateVisibleChips();
            RefreshResults();
            ShowChip();
        }
    }
}
