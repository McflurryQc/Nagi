using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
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

        private static readonly Dictionary<Type, PropertyInfo> IdProperties = new Dictionary<Type, PropertyInfo>();

        private readonly ListBox list;
        private readonly Func<bool> showing;
        private object rememberedId;
        private bool recoveryQueued;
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

        public void Restore() => list.Dispatcher.BeginInvoke(new Action(FocusRemembered), DispatcherPriority.Loaded);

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

        public static object Pick(IEnumerable<object> items, object rememberedId) =>
            items.FirstOrDefault(i => Equals(IdOf(i), rememberedId)) ?? items.FirstOrDefault();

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
            var item = Pick(list.Items.Cast<object>(), rememberedId);
            if (item == null)
            {
                list.Focus();
                return;
            }

            list.SelectedItem = item;
            list.ScrollIntoView(item);
            list.UpdateLayout();
            if (list.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem container) container.Focus();
            else list.Focus();
        }
    }
}
