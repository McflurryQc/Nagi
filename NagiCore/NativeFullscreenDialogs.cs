using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Nagi.Core
{
    internal static class NativeFullscreenDialogs
    {
        private const string WindowNamespace = "Playnite.FullscreenApp.Windows";
        private static bool releaseNotesFontRegistered;

        public static void Attach()
        {
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler(OnWindowLoaded));
            EventManager.RegisterClassHandler(typeof(CheckBox), FrameworkElement.LoadedEvent,
                new RoutedEventHandler(OnCheckBoxLoaded));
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
