using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    // Holding View opens the sort list over Library. The chosen order is Playnite's own, except HowLongToBeat, a custom sort Nagi
    // keeps on Playnite's list: Playnite drops it whenever it sorts again (a filter applied, a game changed), so it is put
    // back each time.
    public sealed partial class LibraryScreen
    {
        private static readonly Dictionary<Type, PropertyInfo> NameProperties = new Dictionary<Type, PropertyInfo>();

        private PlayniteMain playnite;
        private Task<Dictionary<Guid, long?>> hltbLoad;
        private bool hltbSorted;
        private bool settingSort;
        private int sortIndex;

        private void BuildSorts()
        {
            var hltb = addons?.Hltb;
            foreach (var sort in LibrarySorts.All)
            {
                if (sort != LibrarySort.HowLongToBeat || hltb != null) model.SortOptions.Add(new SortOption(sort, Choose));
            }

            if (hltb != null)
            {
                var ids = api.Database.Games.Select(g => g.Id).ToList();
                hltbLoad = Task.Run(() => ids.ToDictionary(id => id, id => LibrarySorts.SortTime(hltb.Read(id))));
            }

            if (playnite?.Games == null)
            {
                NagiLog.Info("Library: Playnite's list or sort settings were not found; the sort list stays off");
                model.SortOptions.Clear();
                return;
            }

            playnite.SortChanged += () =>
            {
                if (!settingSort) hltbSorted = false;
                list.Dispatcher.BeginInvoke(new Action(ShowSort));
            };
            ((INotifyCollectionChanged)playnite.Games.SortDescriptions).CollectionChanged += (s, e) =>
            {
                if (hltbSorted && playnite.Games.SortDescriptions.Count > 0)
                    list.Dispatcher.BeginInvoke(new Action(ApplyHltbOrder), DispatcherPriority.DataBind);
            };
        }

        private bool HandleSort(NagiInput input, bool acts)
        {
            if (!acts) return true;
            switch (input.Action)
            {
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    sortIndex = LibraryFilters.Step(sortIndex, model.SortOptions.Count, input.Action == NagiAction.MoveDown ? 1 : -1);
                    FocusSortOption();
                    break;
                case NagiAction.Confirm:
                    Choose(model.SortOptions[sortIndex]);
                    break;
                case NagiAction.Back:
                case NagiAction.SortFilter:
                    CloseSort();
                    break;
            }

            return true;
        }

        private void OpenSort()
        {
            if (model.SortOpen || model.SortOptions.Count == 0) return;
            sortIndex = Math.Max(0, model.SortOptions.ToList().FindIndex(o => o.IsCurrent));
            model.SortOpen = true;
            motion.Reveal(VisualTree.Named<FrameworkElement>(host, "NagiLibrarySort"), y: -8, opacity: 0);
            list.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (model.SortOpen) FocusSortOption();
            }), DispatcherPriority.Loaded);
        }

        private void CloseSort()
        {
            model.SortOpen = false;
            FocusGrid();
        }

        private void FocusSortOption()
        {
            var option = model.SortOptions.ElementAtOrDefault(sortIndex);
            VisualTree.Descendants(host).OfType<ButtonBase>().FirstOrDefault(b => b.DataContext == option)?.Focus();
        }

        private void Choose(SortOption option)
        {
            Sort(option.Sort);
            CloseSort();
        }

        private void Sort(LibrarySort sort)
        {
            if (playnite?.Games == null) return;
            if (sort == LibrarySort.HowLongToBeat)
            {
                if (hltbLoad == null) return;
                hltbSorted = true;
                ApplyHltbOrder();
            }
            else
            {
                hltbSorted = false;
                LibrarySorts.ToPlaynite(sort, out var order, out var direction);
                settingSort = true;
                try
                {
                    playnite.SetSort(order, direction);
                }
                finally
                {
                    settingSort = false;
                }

                playnite.RefreshGames();
            }

            ShowSort();
            NagiLog.Info($"Library: sorted by {LibrarySorts.Label(sort)}");
        }

        private void ApplyHltbOrder()
        {
            if (!hltbSorted || playnite?.Games == null || hltbLoad == null) return;
            if (playnite.Games.CustomSort is HltbOrder) return;
            try
            {
                playnite.Games.CustomSort = new HltbOrder(hltbLoad.Result, e => LibraryFocus.IdOf(e) as Guid?, NameOf);
            }
            catch (Exception e)
            {
                hltbSorted = false;
                NagiLog.Error("Library: HowLongToBeat order failed", e);
            }
        }

        private void ShowSort()
        {
            LibrarySort? current = null;
            string label = null;
            if (hltbSorted)
            {
                current = LibrarySort.HowLongToBeat;
                label = LibrarySorts.Label(LibrarySort.HowLongToBeat);
            }
            else if (playnite != null && playnite.ReadSort(out var order, out var direction))
            {
                current = LibrarySorts.FromPlaynite(order, direction);
                label = LibrarySorts.LabelFor(order, direction);
            }

            model.SortOrder = label;
            foreach (var option in model.SortOptions) option.IsCurrent = option.Sort == current;
            ShowRail();
        }

        private static string NameOf(object entry)
        {
            if (entry == null) return null;
            var type = entry.GetType();
            if (!NameProperties.TryGetValue(type, out var property))
            {
                property = type.GetProperty("Name");
                NameProperties[type] = property;
            }

            return property?.GetValue(entry, null) as string;
        }
    }
}
