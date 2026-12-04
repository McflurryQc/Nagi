using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Input;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed class SortOption : Observable
    {
        private bool isCurrent;

        public SortOption(LibrarySort sort, Action<SortOption> pick)
        {
            Sort = sort;
            Label = LibrarySorts.Label(sort);
            Pick = new ActionCommand(() => pick(this));
        }

        public LibrarySort Sort { get; }

        public string Label { get; }

        public ICommand Pick { get; }

        public bool IsCurrent
        {
            get => isCurrent;
            set => Set(ref isCurrent, value);
        }
    }

    // Library's orders. All but HowLongToBeat are Playnite's own sort, set on its fullscreen view settings; HowLongToBeat
    // is a custom sort on Playnite's list, since Playnite has no such field.
    public static class LibrarySorts
    {
        public static readonly LibrarySort[] All = (LibrarySort[])Enum.GetValues(typeof(LibrarySort));

        public static string Label(LibrarySort sort)
        {
            switch (sort)
            {
                case LibrarySort.NameAscending: return Words.Say("Name A–Z");
                case LibrarySort.NameDescending: return Words.Say("Name Z–A");
                case LibrarySort.RecentlyAdded: return Words.Say("Recently added");
                case LibrarySort.MostPlayed: return Words.Say("Most played");
                case LibrarySort.HowLongToBeat: return "HowLongToBeat";
                default: return Words.Say("Last played");
            }
        }

        public static bool ToPlaynite(LibrarySort sort, out SortOrder order, out SortOrderDirection direction)
        {
            direction = SortOrderDirection.Descending;
            switch (sort)
            {
                case LibrarySort.LastPlayed:
                    order = SortOrder.LastActivity;
                    return true;
                case LibrarySort.NameAscending:
                    order = SortOrder.Name;
                    direction = SortOrderDirection.Ascending;
                    return true;
                case LibrarySort.NameDescending:
                    order = SortOrder.Name;
                    return true;
                case LibrarySort.RecentlyAdded:
                    order = SortOrder.Added;
                    return true;
                case LibrarySort.MostPlayed:
                    order = SortOrder.Playtime;
                    return true;
                default:
                    order = SortOrder.Name;
                    return false;
            }
        }

        public static LibrarySort? FromPlaynite(SortOrder order, SortOrderDirection direction) =>
            All.Where(s => ToPlaynite(s, out var o, out var d) && o == order && d == direction).Cast<LibrarySort?>().FirstOrDefault();

        // The label above the grid: Nagi's name for its own orders, Playnite's field for an order a preset brought.
        public static string LabelFor(SortOrder order, SortOrderDirection direction)
        {
            var known = FromPlaynite(order, direction);
            if (known != null) return LabelWithArrow(known.Value);
            var words = Regex.Replace(order.ToString(), "(?<=[a-z])(?=[A-Z])", " ");
            words = words.Substring(0, 1) + words.Substring(1).ToLowerInvariant();
            return words + (direction == SortOrderDirection.Ascending ? " ↑" : " ↓");
        }

        public static string LabelWithArrow(LibrarySort sort)
        {
            switch (sort)
            {
                case LibrarySort.NameAscending:
                case LibrarySort.NameDescending: return Label(sort);
                case LibrarySort.HowLongToBeat: return Label(sort) + " ↑";
                default: return Label(sort) + " ↓";
            }
        }

        // A game's time for sorting, in seconds: its main story, else the next figure it has.
        public static long? SortTime(BeatTimes times)
        {
            if (times == null) return null;
            if (times.MainStory > 0) return times.MainStory;
            if (times.MainExtras > 0) return times.MainExtras;
            if (times.Completionist > 0) return times.Completionist;
            return null;
        }
    }

    // Shortest first, games without a time last, by name within a tie.
    public sealed class HltbOrder : IComparer
    {
        private readonly Func<object, Guid?> idOf;
        private readonly Func<object, string> nameOf;
        private readonly IDictionary<Guid, long?> seconds;

        public HltbOrder(IDictionary<Guid, long?> seconds, Func<object, Guid?> idOf, Func<object, string> nameOf)
        {
            this.seconds = seconds;
            this.idOf = idOf;
            this.nameOf = nameOf;
        }

        public int Compare(object x, object y)
        {
            var a = Time(x);
            var b = Time(y);
            if (a != b)
            {
                if (a == null) return 1;
                if (b == null) return -1;
                return a.Value.CompareTo(b.Value);
            }

            return StringComparer.CurrentCultureIgnoreCase.Compare(nameOf(x) ?? "", nameOf(y) ?? "");
        }

        private long? Time(object entry) => idOf(entry) is Guid id && seconds.TryGetValue(id, out var time) ? time : null;
    }
}
