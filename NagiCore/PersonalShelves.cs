using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed class ShelfSelector : Observable
    {
        private ProfileKeeper profiles;
        private string position;
        private IconTab emptyCollection;
        public bool Personal { get; private set; }
        internal static ShelfSelector CollectionPreview() => new ShelfSelector { Personal = true };
        internal PersonalGames Data => profiles?.SignedIn?.Personal;
        public Visibility Visible => Data == null ? Visibility.Collapsed : Visibility.Visible;
        public string Title => Words.Say(Personal ? "NagiCoreTextCollectionView" : "NagiCoreTextFilterView");
        public string SwitchLabel => Words.Say(Personal ? "NagiCoreTextSwitchToFilters" : "NagiCoreTextSwitchToCollections");
        public Visibility PositionVisibility => position == null ? Visibility.Collapsed : Visibility.Visible;
        public string Position
        {
            get => position;
            private set
            {
                if (position == value) return;
                Set(ref position, value);
                Notify(nameof(PositionVisibility));
            }
        }
        public DoubleCollection HoldDash { get; private set; }

        internal void SetHoldProgress(DoubleCollection dash)
        {
            if (HoldDash == dash) return;
            HoldDash = dash;
            Notify(nameof(HoldDash));
        }

        public IconTab EmptyCollection
        {
            get => emptyCollection;
            internal set => Set(ref emptyCollection, value);
        }

        internal static string EmptyTitleKey(Guid id) => id == Guid.Empty ? "NagiCoreTextPinnedEmpty" : "NagiCoreTextEmptyList";
        public string ManageLabel => Words.Say("NagiCoreTextManageCollections");
        public ICommand Manage { get; private set; }
        public ICommand Switch { get; private set; }
        private ScrollViewer viewport;
        private int index;
        private int count;

        internal void Connect(ProfileKeeper keeper, Action change, Action manage)
        {
            profiles = keeper;
            Switch = new ActionCommand(change);
            Manage = new ActionCommand(manage);
        }

        internal bool HandleEmptyCollection(NagiInput input)
        {
            if (EmptyCollection == null || input.Action != NagiAction.Confirm) return false;
            if (input.Kind == InputKind.Press) Manage.Execute(null);
            return true;
        }

        internal void SetView(bool personal)
        {
            Personal = personal && Data != null;
            Notify(nameof(Visible));
            Notify(nameof(Title));
            Notify(nameof(Personal));
            Notify(nameof(SwitchLabel));
        }

        internal IEnumerable<GameCollection> Choices()
        {
            yield return new GameCollection { Name = Words.Say("NagiCoreTextPinnedGames"), Icon = -1 };
            foreach (var c in Data.Lists) yield return c;
        }

        public static string Overflow(int at, int total, double extent, double width)
        {
            if (at < 0 || total <= 1 || width <= 0 || extent <= width + 1) return null;
            return (at > 0 ? "‹  " : "") + (at + 1) + " / " + total + (at < total - 1 ? "  ›" : "");
        }

        internal void Reveal(FrameworkElement root, string name, int at, int total)
        {
            if (root == null) return;
            index = at;
            count = total;
            root.Dispatcher.BeginInvoke(new Action(() =>
            {
                var items = VisualTree.Named<ItemsControl>(root, name);
                if (items == null) return;
                var scroll = VisualTree.Named<ScrollViewer>(root, "NagiShelfViewport");
                if (scroll != viewport)
                {
                    if (viewport != null) viewport.ScrollChanged -= Changed;
                    viewport = scroll;
                    if (viewport != null) viewport.ScrollChanged += Changed;
                }
                if (viewport == null) return;
                Position = Overflow(index, count, viewport.ExtentWidth, viewport.ViewportWidth);
                if (index >= 0) (items.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement)?.BringIntoView();
            }), DispatcherPriority.Loaded);
        }

        private void Changed(object sender, ScrollChangedEventArgs e)
        {
            if (e.ViewportWidthChange == 0 && e.ExtentWidthChange == 0) return;
            Position = Overflow(index, count, viewport.ExtentWidth, viewport.ViewportWidth);
            if (viewport.Content is Grid grid && grid.Children.OfType<ItemsControl>().FirstOrDefault() is ItemsControl items && index >= 0)
                (items.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement)?.BringIntoView();
        }
    }

    public sealed partial class HomeScreen
    {
        internal ShelfSelector Selector => model.Selector;
        private readonly Dictionary<string, ShelfTab> remembered = new Dictionary<string, ShelfTab>();
        private string filterKey, collectionKey;
        internal Guid CollectionId => Selector.Personal && Guid.TryParse(currentTab?.Key, out var id) ? id : Guid.Empty;

        private List<Game> OrderedShelf(ShelfTab tab)
        {
            var games = tab.Games(api.Database.Games);
            return Selector.Data?.Promote(games) ?? games;
        }

        private ShelfTab PersonalTab(GameCollection item)
        {
            var tab = new ShelfTab(item.Id.ToString(), item.Name, ShelfSelector.EmptyTitleKey(item.Id),
                games => Selector.Data.Resolve(item.Id, id => api.Database.Games.Get(id)), () => 1, PickTab);
            tab.UseCollectionIcon(item.Icon);
            return tab;
        }

        internal void SwitchView() => categoryResults.Switch(Selector.Personal ? -1 : 1, () => ChangeShelves(true),
            VisualTree.Named<FrameworkElement>(host, "NagiHomeResults"));

        internal void ChangeShelves(bool toggle, bool reset = false)
        {
            if (currentTab == null) return;
            RememberTab();
            if (Selector.Personal) collectionKey = currentTab.Key;
            else filterKey = currentTab.Key;
            if (reset)
            {
                remembered.Clear();
                tabs.Clear();
                filterKey = collectionKey = null;
            }
            Selector.SetView(!reset && (toggle != Selector.Personal));
            requestedTab = null;
            BuildTabs(settings().TabSource);
            var key = Selector.Personal ? collectionKey : filterKey;
            var tab = tabs.FirstOrDefault(t => t.Key == key) ?? tabs[0];
            if (!Selector.Personal && tab != tabs[0] && LibraryFilters.CountGames(tab.Label, tab.CountGames) == 0) tab = tabs[0];
            SelectTab(tab);
            CountTabs();
            onActions = false;
            Load(tab.RememberedGame, tab.RememberedIndex);
            if (toggle) Focus();
        }
    }
}
