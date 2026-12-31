using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Nagi.Core
{
    internal static class NativeFullscreenDialogs
    {
        private const string WindowNamespace = "Playnite.FullscreenApp.Windows";
        private const string KeyboardKeysStyle = "TextInputKeysBorder";
        private static readonly string[] GameMenuPanelStyles =
        {
            "GameMenuBorder", "ItemSelectionBorder", "ExtensionsBorder", "MessageBoxBorder",
            "GameClientsBorder", "SoftwareToolsBorder"
        };
        private static readonly string[] KeyboardPanelStyles =
        {
            KeyboardKeysStyle, "TextInputOptionsBorder"
        };
        private static readonly HashSet<FontFamily> releaseNotesFonts = new HashSet<FontFamily>();

        // Any of Playnite's fullscreen windows, as it loads.
        internal static event Action<Window> PlayniteWindowLoaded;

        // A key of Playnite's on-screen keyboard that writes, rather than its Done key.
        internal static bool TypesOnKeyboard(object focused)
        {
            return focused is Button key && key.Parent is Grid keys && keys.Name == "GridInput"
                && Window.GetWindow(key)?.GetType().Name == "TextInputWindow"
                && !WritesNothing(BindingOperations.GetBinding(key, ButtonBase.CommandProperty)?.Path?.Path);
        }

        internal static bool WritesNothing(string command) =>
            command == "ConfirmCommand" || command == "CancelCommand" || command == "CloseCommand";

        // The footer hints for a Playnite window, or None to keep the screen's own.
        internal static HintPlace ModalPlace(string windowName, bool fromGameMenu)
        {
            switch (windowName)
            {
                case "GameMenuWindow": return HintPlace.GameMenu;
                case "TextInputWindow": return HintPlace.Keyboard;
                case "SingleItemSelectionWindow": return HintPlace.GameMenuList;
                case "MainMenuWindow":
                case "NotificationsWindow":
                case "AddonsUpdateWindow":
                    return HintPlace.GameMenu;
                default:
                    return fromGameMenu ? HintPlace.GameMenuList : HintPlace.None;
            }
        }

        internal static bool UsesSoftShade(string windowName, bool fromGameMenu) =>
            fromGameMenu || windowName == SafeConfirmation.WindowName || windowName == "SingleItemSelectionWindow"
            || windowName == "TextInputWindow" || windowName == "MainMenuWindow"
            || windowName == "NotificationsWindow" || windowName == "AddonsUpdateWindow";

        private static void ShowModalHints(Window window, HintPlace place, Action<HintPlace, bool> modalHints)
        {
            if (place == HintPlace.None) return;
            modalHints(place, true);
            window.Closed += (sender, args) => modalHints(place, false);
            RaiseHints(window);
        }

        // The page's hints sit under the dim behind a Playnite window; draw them again on top, in the same place.
        private static void RaiseHints(Window window)
        {
            var root = window.FindName("GridMain") as Panel ?? window.Content as Panel ??
                (window.Content as Decorator)?.Child as Panel;
            if (root == null)
            {
                NagiLog.Info($"Hints: {window.GetType().Name} has no panel to hold them");
                return;
            }
            var hints = new ItemsControl
            {
                Focusable = false,
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            hints.SetResourceReference(ItemsControl.ItemsSourceProperty, "NagiHints");
            hints.SetResourceReference(ItemsControl.ItemTemplateProperty, "NagiHintTemplate");
            hints.SetResourceReference(ItemsControl.ItemsPanelProperty, "NagiHintsPanel");
            hints.SetResourceReference(FrameworkElement.MarginProperty, "NagiHintsMargin");
            hints.SetResourceReference(UIElement.VisibilityProperty, "NagiFooterHintsVisibility");
            if (root is Grid grid)
            {
                Grid.SetRowSpan(hints, Math.Max(1, grid.RowDefinitions.Count));
                Grid.SetColumnSpan(hints, Math.Max(1, grid.ColumnDefinitions.Count));
            }
            Panel.SetZIndex(hints, int.MaxValue);
            root.Children.Add(hints);
        }

        public static void Attach(GlassSurfaces glass, MotionPublisher motion, InputRouter input, Func<bool> gameMenuPending,
            Func<bool> filterPresetsPending,
            Action<Window> itemSelectionOpened, Action<HintPlace, bool> modalHints, Action<Window, ItemsControl> gameMenuLoaded = null)
        {
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler(OnWindowLoaded));
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, args) =>
                {
                    var window = (Window)sender;
                    var type = window.GetType();
                    var fromGameMenu = gameMenuPending();
                    var softShade = type.Namespace == WindowNamespace && UsesSoftShade(type.Name, fromGameMenu);
                    if (type.Name != "GameMenuWindow") GameMenuMotion.UseDimmerForFollowup(window, motion, softShade);
                    if (type.Namespace != WindowNamespace) return;
                    PlayniteWindowLoaded?.Invoke(window);
                    var fromGameMenuOrFilters = fromGameMenu || filterPresetsPending();

                    if (type.Name == "SingleItemSelectionWindow") itemSelectionOpened(window);
                    if (type.Name == SafeConfirmation.WindowName)
                    {
                        SafeConfirmation.Attach(window, open => modalHints(HintPlace.Confirmation, open));
                        ScrollableMessage.Attach(window);
                        RaiseHints(window);
                        GlassMessageBox(window, glass);
                    }
                    else ShowModalHints(window, ModalPlace(type.Name, fromGameMenuOrFilters), modalHints);

                    if (type.Name == "NotificationsWindow")
                    {
                        OpenNotifications(window, glass, motion);
                        return;
                    }

                    if (type.Name == "AddonsUpdateWindow")
                    {
                        OpenAddonsUpdate(window, glass, motion);
                        return;
                    }

                    if (type.Name == "GameMenuWindow")
                    {
                        GameMenuMotion.Attach(window, glass, motion, gameMenuLoaded);
                        return;
                    }

                    var isKeyboard = type.Name == "TextInputWindow";
                    var isMainMenu = type.Name == "MainMenuWindow";
                    if (!isKeyboard && !isMainMenu && !fromGameMenuOrFilters && type.Name != "SingleItemSelectionWindow") return;

                    // The keyboard receives the release of the press that opened it.
                    if (isKeyboard) input.Forget();

                    // Playnite closes the parent menu before it opens a selector or confirmation.
                    var styleKeys = isKeyboard ? KeyboardPanelStyles : isMainMenu ? new[] { "MainMenuBorder" } : GameMenuPanelStyles;
                    var styles = styleKeys.Select(key => window.TryFindResource(key)).OfType<Style>().ToArray();
                    var panels = VisualTree.Descendants(window).OfType<Border>().Where(panel => styles.Contains(panel.Style)).ToArray();
                    foreach (var panel in panels)
                        ShowFloatingCard(panel, glass, motion, isKeyboard ? 0 : 32, isKeyboard ? 16 : 0);
                    if (isKeyboard)
                    {
                        var keys = panels.FirstOrDefault(panel => ReferenceEquals(panel.Style, window.TryFindResource(KeyboardKeysStyle)));
                        StyleKeyboard(window, keys, glass);
                    }
                }));
            EventManager.RegisterClassHandler(typeof(CheckBox), FrameworkElement.LoadedEvent,
                new RoutedEventHandler(OnCheckBoxLoaded));
        }

        private static void GlassMessageBox(Window window, GlassSurfaces glass)
        {
            var style = window.TryFindResource("MessageBoxBorder") as Style;
            var card = style == null ? null : VisualTree.Descendants(window).OfType<Border>().FirstOrDefault(border => ReferenceEquals(border.Style, style));
            if (card == null)
            {
                NagiLog.Info("Dialogs: the message box has no MessageBoxBorder card");
                return;
            }
            glass.TrackModalSurface(card);
        }

        private static void StyleKeyboard(Window window, Border keysPanel, GlassSurfaces glass)
        {
            var input = VisualTree.Named<TextBox>(window, "TextInputText");
            if (input == null || keysPanel == null) return;

            input.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(FrameworkElement.ActualWidth)) { Source = keysPanel });
            input.TextChanged += LimitKeyboardInput;
            if (input.Template?.FindName("NagiKeyboardInputSurface", input) is Border surface)
                glass.TrackModalSurface(surface);

            var keys = VisualTree.Named<Grid>(keysPanel, "GridInput");
            if (keys == null) return;
            AddKeyboardPaste(window, input, keys);
            TitleDoneKey(window, keys);
            FollowKeyInk(window, keys);
        }

        // Playnite labels Done, Cancel, Clear, Space, Caps and Backspace with TextBlockBaseStyle, whose fixed light ink would
        // vanish on a focused key's light fill. The labels follow their key's ink instead, as typed letters already do.
        private static void FollowKeyInk(Window window, Grid keys)
        {
            if (!(window.TryFindResource("TextBlockBaseStyle") is Style labelStyle)) return;
            foreach (var key in keys.Children.OfType<ButtonBase>())
                foreach (var label in VisualTree.Descendants(key).OfType<TextBlock>().Where(text => ReferenceEquals(text.Style, labelStyle)))
                    label.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Control.Foreground)) { Source = key });
        }

        // Playnite writes its confirm key in capitals ("DONE"); Nagi's buttons use sentence case.
        private static void TitleDoneKey(Window window, Grid keys)
        {
            var caps = window.TryFindResource("LOCDoneCapLabel") as string;
            if (string.IsNullOrEmpty(caps)) return;
            foreach (var label in VisualTree.Descendants(keys).OfType<TextBlock>().Where(text => text.Text == caps))
                label.Text = Words.Say("NagiCoreTextDone");
            foreach (var key in keys.Children.OfType<ContentControl>().Where(key => key.Content as string == caps))
                key.Content = Words.Say("NagiCoreTextDone");
        }

        private static void LimitKeyboardInput(object sender, TextChangedEventArgs args)
        {
            var input = (TextBox)sender;
            var length = input.MaxLength;
            var text = input.Text;
            if (length == 0 || text.Length <= length) return;

            if (char.IsHighSurrogate(text[length - 1]) && char.IsLowSurrogate(text[length])) length--;
            var limited = text.Substring(0, length);

            // On-screen keys write directly to Playnite's model, bypassing MaxLength and the binding's source update.
            var binding = input.GetBindingExpression(TextBox.TextProperty);
            if (binding?.ResolvedSource != null && binding.ResolvedSourcePropertyName == "InputText")
                TypeDescriptor.GetProperties(binding.ResolvedSource)["InputText"]?.SetValue(binding.ResolvedSource, limited);
            if (input.Text != limited) input.SetCurrentValue(TextBox.TextProperty, limited);
        }

        private static void AddKeyboardPaste(Window window, TextBox input, Grid keys)
        {
            var capsShortcut = window.InputBindings.OfType<InputBinding>().FirstOrDefault(binding =>
                BindingOperations.GetBinding(binding, InputBinding.CommandProperty)?.Path?.Path == "ToggleCapsCommand");
            var caps = keys.Children.OfType<Button>().FirstOrDefault(button =>
                BindingOperations.GetBinding(button, Button.CommandProperty)?.Path?.Path == "ToggleCapsCommand");
            var space = keys.Children.OfType<Button>().FirstOrDefault(button =>
                BindingOperations.GetBinding(button, Button.CommandProperty)?.Path?.Path == "AddSpaceCommand");
            if (capsShortcut == null || !(caps?.Content is StackPanel capsContent) || space == null
                || Grid.GetColumnSpan(space) < 4) return;

            var glyph = capsContent.Children.OfType<ContentControl>().FirstOrDefault();
            if (glyph == null) return;

            var paste = new ActionCommand(() =>
            {
                if (!input.IsKeyboardFocusWithin) input.Select(input.Text.Length, 0);
                input.Paste();
            });
            // The Paste key carries its RS glyph like Space carries Y, so Paste shows once.
            capsContent.Children.Remove(glyph);
            glyph.ContentTemplate = null;
            glyph.SetResourceReference(FrameworkElement.StyleProperty, "NagiKeyCapStyle");
            glyph.SetResourceReference(ContentControl.ContentProperty, "NagiKeyKeyboardPaste");
            glyph.Margin = new Thickness(0, 0, 8, 0);
            glyph.VerticalAlignment = VerticalAlignment.Center;
            var pasteContent = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            pasteContent.Children.Add(glyph);
            pasteContent.Children.Add(new TextBlock { Text = Words.Say("NagiCoreTextPaste"), VerticalAlignment = VerticalAlignment.Center });

            // Playnite's button type handles the native controller confirm gesture.
            var pasteKey = (Button)Activator.CreateInstance(caps.GetType());
            pasteKey.Style = caps.Style;
            pasteKey.Command = paste;
            pasteKey.Content = pasteContent;
            var spaceWidth = Grid.GetColumnSpan(space) - 2;
            Grid.SetColumnSpan(space, spaceWidth);
            Grid.SetRow(pasteKey, Grid.GetRow(space));
            Grid.SetColumn(pasteKey, Grid.GetColumn(space) + spaceWidth);
            Grid.SetColumnSpan(pasteKey, 2);
            keys.Children.Add(pasteKey);
            capsShortcut.Command = paste;
            window.InputBindings.Add(new KeyBinding(paste, Key.V, ModifierKeys.Control));
        }

        private static void OnWindowLoaded(object sender, RoutedEventArgs args)
        {
            var window = (Window)sender;
            var type = window.GetType();
            if (type.Namespace != WindowNamespace) return;

            switch (type.Name)
            {
                case "UpdateWindow":
                case "AddonsUpdateWindow":
                case "RandomGameSelectWindow":
                case "LicenseAgreementWindow":
                case "CrashWindow":
                case "ExtensionCrashWindow":
                    StyleFixedPanels(window);
                    break;
                case "ProgressWindow":
                    window.SetResourceReference(Control.BackgroundProperty, "NagiBackgroundBrush");
                    foreach (var action in VisualTree.Descendants(window).OfType<Button>())
                        action.SetResourceReference(FrameworkElement.StyleProperty, "NagiDialogButtonStyle");
                    break;
            }

            if (type.Name == "AddonsUpdateWindow" || type.Name == "RandomGameSelectWindow"
                || type.Name == "ExtensionCrashWindow")
            {
                foreach (var row in VisualTree.Descendants(window).OfType<CheckBox>())
                    StyleChoice(row);
            }

            if (type.Name == "UpdateWindow")
                StyleReleaseNotes(window);
        }

        private static void StyleReleaseNotes(Window window)
        {
            foreach (var note in VisualTree.Descendants(window).OfType<Control>()
                .Where(control => control.GetType().FullName == "TheArtOfDev.HtmlRenderer.WPF.HtmlPanel"))
            {
                var type = note.GetType();
                var stylesheet = type.GetField("BaseStylesheetProperty", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                if (!(stylesheet?.GetValue(null) is DependencyProperty property)) continue;

                // The HTML renderer uses its own stylesheet and font collection, separate from WPF control styling.
                if (note.TryFindResource("NagiFont") is FontFamily font && font.FamilyNames.Count != 0
                    && releaseNotesFonts.Add(font))
                {
                    var renderer = type.Assembly.GetType("TheArtOfDev.HtmlRenderer.WPF.HtmlRender");
                    renderer?.GetMethod("AddFontFamily", new[] { typeof(FontFamily) })?.Invoke(null, new object[] { font });
                }
                note.SetResourceReference(property, "NagiReleaseNotesCss");
            }
        }

        private static void StyleFixedPanels(Window window)
        {
            // Playnite sets the panel brush and corners locally in these windows, bypassing theme styles.
            var layout = VisualTree.Named<Grid>(window, "GridMain");
            if (layout == null) return;

            foreach (var panel in layout.Children.OfType<Border>()
                .Where(panel => Grid.GetColumn(panel) == 1 && panel.CornerRadius == new CornerRadius(3)))
            {
                panel.SetResourceReference(Border.BackgroundProperty, "NagiSurfaceBrush");
                panel.SetResourceReference(Border.BorderBrushProperty, "NagiGlassBorderBrush");
                panel.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
                panel.SetCurrentValue(Border.BorderThicknessProperty, new Thickness(1));
            }

            if (window.GetType().Name == "CrashWindow" || window.GetType().Name == "ExtensionCrashWindow")
            {
                foreach (var label in VisualTree.Descendants(layout).OfType<TextBlock>()
                    .Where(label => label.ReadLocalValue(TextBlock.ForegroundProperty) != DependencyProperty.UnsetValue))
                    label.SetResourceReference(TextBlock.ForegroundProperty, "NagiInkBrush");
            }
        }

        private static void OpenNotifications(Window window, GlassSurfaces glass, MotionPublisher motion)
        {
            var layout = VisualTree.Named<Grid>(window, "GridMain");
            var style = window.TryFindResource("NotificationsMenuBorder") as Style;
            var panel = layout?.Children.OfType<Border>().FirstOrDefault(border => ReferenceEquals(border.Style, style));
            if (panel == null || style == null || layout.ColumnDefinitions.Count == 0) return;

            Grid.SetColumn(panel, 0);
            Grid.SetColumnSpan(panel, layout.ColumnDefinitions.Count);
            StyleNotificationsHeader(panel);
            StyleNotificationActions(window, panel);
            ShowFloatingCard(panel, glass, motion);
        }

        private static void StyleNotificationActions(Window window, Border panel)
        {
            var items = VisualTree.Descendants(panel).OfType<ItemsControl>().FirstOrDefault();
            if (items == null) return;
            var dismissStyle = window.TryFindResource("NotificationsMenuDismissButton") as Style;
            var dismiss = dismissStyle == null ? null
                : VisualTree.Descendants(panel).OfType<Button>().FirstOrDefault(button => ReferenceEquals(button.Style, dismissStyle));
            if (dismiss != null)
            {
                dismiss.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(ItemsControl.HasItems))
                {
                    Source = items,
                    Converter = new BooleanToVisibilityConverter()
                });
                MoveDismissBelow(dismiss, items);
            }

            items.ApplyTemplate();
            var close = items.Template?.FindName("NagiCloseEmptyNotifications", items) as Button;
            if (close != null)
            {
                close.Command = new ActionCommand(window.Close);
                close.IsVisibleChanged += (s, e) =>
                {
                    if (close.IsVisible) close.Focus();
                };
            }

            Func<List<Button>> stops = () => NotificationStops(items, dismiss);
            window.PreviewKeyDown += (s, e) =>
            {
                var step = e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0;
                if (step == 0) return;
                var list = stops();
                var at = list.IndexOf(Keyboard.FocusedElement as Button);
                if (list.Count == 0 || at < 0) return;
                e.Handled = true;
                var next = list[FocusStep(at, list.Count, step)];
                next.Focus();
                next.BringIntoView();
            };
            // After Playnite's own behaviour focuses its first control.
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (close?.IsVisible == true) close.Focus();
                else stops().FirstOrDefault()?.Focus();
            }), System.Windows.Threading.DispatcherPriority.Input);
        }

        // Dismiss all ends the card as a regular button on the right, like a dialog's buttons, instead of leading the list.
        private static void MoveDismissBelow(Button dismiss, ItemsControl items)
        {
            if (!(dismiss.Parent is Panel column) || !ReferenceEquals(items.Parent, column)) return;
            column.Children.Remove(dismiss);
            column.Children.Insert(column.Children.IndexOf(items) + 1, dismiss);
            dismiss.SetResourceReference(FrameworkElement.StyleProperty, "MessageBoxButton");
            dismiss.HorizontalAlignment = HorizontalAlignment.Right;
            dismiss.Margin = new Thickness(0, 16, 0, 0);
            dismiss.Content = Words.Say("NagiCoreTextDismissAll");
        }

        private static List<Button> NotificationStops(ItemsControl items, Button dismiss)
        {
            var stops = VisualTree.Descendants(items).OfType<Button>().Where(button => button.IsVisible && button.Focusable).ToList();
            if (dismiss?.IsVisible == true) stops.Add(dismiss);
            return stops;
        }

        // Up and Down move one stop and stop at either end, like Nagi's own lists.
        internal static int FocusStep(int at, int count, int step) => Math.Max(0, Math.Min(count - 1, at + step));

        private static void OpenAddonsUpdate(Window window, GlassSurfaces glass, MotionPublisher motion)
        {
            var layout = VisualTree.Named<Grid>(window, "GridMain");
            if (layout == null || layout.RowDefinitions.Count == 0) return;

            var items = VisualTree.Named<ItemsControl>(layout, "ItemsNotes");
            var close = VisualTree.Named<Button>(layout, "ButtonClose");
            if (!(items?.Parent is DockPanel content) || !(content.Parent is Border panel)
                || !(close?.Parent is DockPanel actions) || !(actions.Parent is Border footer)
                || !layout.Children.Contains(panel) || !layout.Children.Contains(footer)) return;

            foreach (var action in actions.Children.OfType<Button>())
                action.SetResourceReference(FrameworkElement.StyleProperty, "MessageBoxButton");

            // Move the native controls together so their commands, bindings and focus behavior stay attached.
            panel.Child = null;
            footer.Child = null;
            layout.Children.Remove(footer);
            items.MaxHeight = 496;
            actions.Margin = new Thickness(0, 16, 0, 0);
            if (content.Children.OfType<TextBlock>().FirstOrDefault() is TextBlock heading)
            {
                heading.Margin = new Thickness(8, 0, 8, 16);
                heading.SetResourceReference(TextBlock.FontSizeProperty, "NagiTextHeading");
                heading.FontWeight = FontWeights.ExtraBold;
                heading.TextWrapping = TextWrapping.Wrap;
            }

            panel.Child = new StackPanel { Children = { content, actions } };
            Grid.SetRow(panel, 0);
            Grid.SetRowSpan(panel, layout.RowDefinitions.Count);
            panel.VerticalAlignment = VerticalAlignment.Center;
            panel.Padding = new Thickness(24);
            panel.ClearValue(Border.BackgroundProperty);
            panel.SetResourceReference(FrameworkElement.StyleProperty, "NagiGlassStyle");
            ShowFloatingCard(panel, glass, motion);
        }

        private static void ShowFloatingCard(Border panel, GlassSurfaces glass, MotionPublisher motion,
            double x = 32, double y = 0)
        {
            glass.TrackModalSurface(panel);
            var profile = motion.Profile;
            motion.Reveal(panel, x, y, opacity: 0, duration: profile.Move);
            if (profile.Slide) glass.Follow(profile.Move.TimeSpan);
        }

        private static void StyleNotificationsHeader(Border panel)
        {
            var glyph = VisualTree.Descendants(panel).OfType<TextBlock>().FirstOrDefault(label => label.Text == "\uEEA3");
            if (!(glyph?.Parent is StackPanel header)) return;

            header.HorizontalAlignment = HorizontalAlignment.Left;
            header.Margin = new Thickness(8, 0, 8, 16);
            var icon = new Path { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            icon.SetResourceReference(Path.DataProperty, "NagiIconBell");
            icon.SetResourceReference(FrameworkElement.StyleProperty, "NagiIconStyle");
            var index = header.Children.IndexOf(glyph);
            header.Children.RemoveAt(index);
            header.Children.Insert(index, icon);
        }

        private static void OnCheckBoxLoaded(object sender, RoutedEventArgs args)
        {
            var row = (CheckBox)sender;
            if (Window.GetWindow(row)?.GetType().FullName == WindowNamespace + ".AddonsUpdateWindow")
                StyleChoice(row);
        }

        private static void StyleChoice(CheckBox row)
        {
            if (!(row.TryFindResource("NagiNativeChoice") is Style choice) || ReferenceEquals(row.Style, choice)) return;

            row.Style = choice;
            if (!(row.Content is FrameworkElement content)) return;

            foreach (var label in VisualTree.Descendants(content).OfType<TextBlock>())
            {
                var style = new Style(typeof(TextBlock), label.Style);
                var focused = new DataTrigger
                {
                    Binding = new Binding(nameof(UIElement.IsFocused)) { Source = row },
                    Value = true
                };
                focused.Setters.Add(new Setter(TextElement.ForegroundProperty, new DynamicResourceExtension("NagiOnFocusBrush")));
                style.Triggers.Add(focused);
                label.SetCurrentValue(FrameworkElement.StyleProperty, style);
            }
        }
    }
}
