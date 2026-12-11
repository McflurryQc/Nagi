using System;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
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
        private static bool releaseNotesFontRegistered;

        public static void Attach(GlassSurfaces glass, InputRouter input, Func<bool> gameMenuPending)
        {
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler(OnWindowLoaded));
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, args) =>
                {
                    var window = (Window)sender;
                    var type = window.GetType();
                    if (type.Namespace != WindowNamespace) return;

                    var isKeyboard = type.Name == "TextInputWindow";
                    if (!isKeyboard && type.Name != "GameMenuWindow" && !gameMenuPending()) return;

                    // The keyboard receives the release of the press that opened it.
                    if (isKeyboard) input.Forget();

                    // Playnite closes the parent menu before it opens a selector or confirmation.
                    var styleKeys = isKeyboard ? KeyboardPanelStyles : GameMenuPanelStyles;
                    var styles = styleKeys.Select(key => window.TryFindResource(key)).OfType<Style>().ToArray();
                    var panels = VisualTree.Descendants(window).OfType<Border>().Where(panel => styles.Contains(panel.Style)).ToArray();
                    foreach (var panel in panels)
                        glass.TrackModalSurface(panel);
                    if (isKeyboard)
                    {
                        var keys = panels.FirstOrDefault(panel => ReferenceEquals(panel.Style, window.TryFindResource(KeyboardKeysStyle)));
                        StyleKeyboard(window, keys, glass);
                    }
                }));
            EventManager.RegisterClassHandler(typeof(CheckBox), FrameworkElement.LoadedEvent,
                new RoutedEventHandler(OnCheckBoxLoaded));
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
            if (keys?.Parent is StackPanel panel) AddKeyboardPaste(window, input, keys, panel);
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

        private static void AddKeyboardPaste(Window window, TextBox input, Grid keys, StackPanel panel)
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
            var pasteText = Words.Say("Paste");
            var label = new TextBlock { Text = pasteText, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.FontSizeProperty, "NagiTextLabel");
            label.SetResourceReference(TextBlock.ForegroundProperty, "NagiInkBrush");
            var hint = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(16, 4, 16, 14)
            };
            capsContent.Children.Remove(glyph);
            glyph.ContentTemplate = null;
            glyph.SetResourceReference(FrameworkElement.StyleProperty, "NagiKeyCapStyle");
            glyph.SetResourceReference(ContentControl.ContentProperty, "NagiKeyKeyboardPaste");
            hint.Children.Add(glyph);
            hint.Children.Add(label);
            panel.Children.Add(hint);

            // Playnite's button type handles the native controller confirm gesture.
            var pasteKey = (Button)Activator.CreateInstance(caps.GetType());
            pasteKey.Style = caps.Style;
            pasteKey.Command = paste;
            pasteKey.Content = pasteText;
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
                        action.SetResourceReference(FrameworkElement.StyleProperty, "NagiNativeButton");
                    break;
                case "NotificationsWindow":
                    StyleNotificationsHeader(window);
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
                if (!releaseNotesFontRegistered && note.TryFindResource("NagiFont") is FontFamily font
                    && font.FamilyNames.Count != 0)
                {
                    var renderer = type.Assembly.GetType("TheArtOfDev.HtmlRenderer.WPF.HtmlRender");
                    renderer?.GetMethod("AddFontFamily", new[] { typeof(FontFamily) })?.Invoke(null, new object[] { font });
                    releaseNotesFontRegistered = true;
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

        private static void StyleNotificationsHeader(Window window)
        {
            var glyph = VisualTree.Descendants(window).OfType<TextBlock>().FirstOrDefault(label => label.Text == "\uEEA3");
            if (!(glyph?.Parent is StackPanel header)) return;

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
