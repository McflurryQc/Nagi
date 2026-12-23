using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace Nagi.Core
{
    // Remembers Library's focused game by its Id and puts focus back on it when Library returns. When focus is lost (a
    // filter hid the game, a panel closed on nothing), it goes to the remembered game if it is still listed, else the
    // first. Playnite moves focus into its own overlays a moment after opening them, so a loss must last two checks.
    public sealed class LibraryFocus
    {
        private static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(250);
        private static readonly TimeSpan BringRetry = TimeSpan.FromMilliseconds(40);
        private const int BringTries = 15;
        private const double QuarterRow = 0.25;

        private static readonly Dictionary<Type, PropertyInfo> IdProperties = new Dictionary<Type, PropertyInfo>();
        private static readonly ConditionalWeakTable<ListBox, BringRequest> Requests = new ConditionalWeakTable<ListBox, BringRequest>();

        private readonly ListBox list;
        private readonly Func<bool> showing;
        private object rememberedId;
        private bool recoveryQueued;
        private bool restoreQueued;
        private int lostChecks;

        public LibraryFocus(ListBox list, Func<bool> showing)
        {
            this.list = list;
            this.showing = showing;
            list.AddHandler(UIElement.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocused), true);
            list.ItemContainerGenerator.ItemsChanged += (s, e) => QueueRecovery();
            var watch = new DispatcherTimer(DispatcherPriority.Background, list.Dispatcher) { Interval = CheckEvery };
            watch.Tick += (s, e) => Check();
            watch.Start();
        }

        public void Restore()
        {
            if (restoreQueued) return;
            restoreQueued = true;
            list.Dispatcher.BeginInvoke(new Action(() =>
            {
                restoreQueued = false;
                if (showing()) FocusRemembered();
            }), DispatcherPriority.Loaded);
        }

        // Playnite's list entries carry the game's Id; anything else is compared as itself.
        public static object IdOf(object item)
        {
            if (item == null) return null;
            var type = item.GetType();
            if (!IdProperties.TryGetValue(type, out var property))
            {
                property = type.GetProperty("Id");
                IdProperties[type] = property;
            }

            return property?.GetValue(item) ?? item;
        }

        internal static int FindIndex(IList items, object gameId, int selectedIndex)
        {
            if (gameId == null) return -1;
            if (selectedIndex >= 0 && selectedIndex < items.Count && Equals(IdOf(items[selectedIndex]), gameId))
                return selectedIndex;

            // A filter or sort can move the game or remove it altogether.
            var index = 0;
            foreach (var item in items)
            {
                if (Equals(IdOf(item), gameId)) return index;
                index++;
            }
            return -1;
        }

        public static object Pick(IList items, object rememberedId, int selectedIndex = -1) =>
            items.Count == 0 ? null : items[Math.Max(0, FindIndex(items, rememberedId, selectedIndex))];

        private void OnFocused(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (!(e.NewFocus is DependencyObject focused) || !(ItemsControl.ContainerFromElement(list, focused) is ListBoxItem container)) return;
            rememberedId = IdOf(list.ItemContainerGenerator.ItemFromContainer(container));
        }

        private void QueueRecovery()
        {
            if (recoveryQueued) return;
            recoveryQueued = true;
            list.Dispatcher.BeginInvoke(new Action(() =>
            {
                recoveryQueued = false;
                if (showing() && FocusLost()) Recover();
            }), DispatcherPriority.Loaded);
        }

        private void Check()
        {
            if (!showing() || !FocusLost())
            {
                lostChecks = 0;
                return;
            }

            if (++lostChecks < 2) return;
            lostChecks = 0;
            Recover();
        }

        private void Recover()
        {
            NagiLog.Info($"Library: focus was lost ({Keyboard.FocusedElement?.GetType().Name ?? "nothing"}); back to the remembered game or the first");
            FocusRemembered();
        }

        // Focus is lost when nothing visible holds it: the removed item, the window itself or the bare list.
        private bool FocusLost()
        {
            var focused = Keyboard.FocusedElement as DependencyObject;
            if (focused == null || focused is Window) return true;
            if (ReferenceEquals(focused, list)) return list.Items.Count > 0;
            return !(focused is UIElement element) || !element.IsVisible || PresentationSource.FromDependencyObject(focused) == null;
        }

        private void FocusRemembered()
        {
            var item = Pick(list.Items, rememberedId, list.SelectedIndex);
            if (item == null)
            {
                list.Focus();
                return;
            }

            Bring(list, item, canFocus: showing);
        }

        // Playnite's tile panel has no BringIndexIntoView, so ListBox.ScrollIntoView does nothing for a game far away, and its
        // ScrollToItem puts the row flush with the top. Playnite's own moves keep the offset a whole number of rows, a quarter
        // row showing above the first; a game out of view is brought in the same way, and focus waits for its cover.
        public static void Bring(ListBox list, object item, bool first = false, Func<bool> canFocus = null, Panel rowPanel = null)
        {
            var request = Requests.GetValue(list, _ => new BringRequest());
            var ticket = ++request.Ticket;
            if (!Equals(list.SelectedItem, item)) list.SelectedItem = item;
            if (list.SelectedIndex < 0 || !Equals(list.SelectedItem, item)) return;
            var tile = rowPanel == null ? null : list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex) as ListBoxItem;
            tile?.Focus();
            var panel = rowPanel ?? VisualTree.Descendants(list).OfType<VirtualizingPanel>().FirstOrDefault();
            var itemRect = panel?.GetType().GetMethod("GetItemRect", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(int) }, null);
            if (first && panel is IScrollInfo start) start.SetVerticalOffset(0);
            else if (panel is IScrollInfo scroll && itemRect?.Invoke(panel, new object[] { list.SelectedIndex }) is Rect rect && rect.Height > 0)
            {
                if (rect.Top < scroll.VerticalOffset || rect.Bottom > scroll.VerticalOffset + scroll.ViewportHeight)
                {
                    // Keep the next row at the bottom even when another press interrupts a scroll.
                    var offset = rowPanel != null && rect.Top >= scroll.VerticalOffset
                        ? rect.Bottom + rect.Height * QuarterRow - scroll.ViewportHeight
                        : rect.Top - rect.Height * QuarterRow;
                    scroll.SetVerticalOffset(offset);
                }
            }
            else list.ScrollIntoView(item);
            if (tile == null) FocusWhenMade(list, item, request, ticket, 0, canFocus);
        }

        private sealed class BringRequest
        {
            public int Ticket;
        }

        private static void FocusWhenMade(ListBox list, object item, BringRequest request, int ticket, int tries, Func<bool> canFocus)
        {
            list.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (canFocus?.Invoke() == false || !list.IsVisible || request.Ticket != ticket || !Equals(list.SelectedItem, item)) return;
                if (list.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem container)
                {
                    container.Focus();
                    return;
                }

                if (tries >= BringTries)
                {
                    list.Focus();
                    return;
                }

                var wait = new DispatcherTimer(DispatcherPriority.Input, list.Dispatcher) { Interval = BringRetry };
                wait.Tick += (s, e) =>
                {
                    wait.Stop();
                    FocusWhenMade(list, item, request, ticket, tries + 1, canFocus);
                };
                wait.Start();
            }), DispatcherPriority.Loaded);
        }
    }
}
