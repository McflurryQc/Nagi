using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Playnite.SDK.Events;

namespace Nagi.Core
{
    // Playnite's fullscreen message box lays its text out without scrolling, so long text such as release notes runs
    // past the screen. Nagi caps the text's height in a scroll area; focus stays on the buttons, and Up, Down or the
    // right stick scroll it.
    internal static class ScrollableMessage
    {
        // Leaves room for the caption, the buttons and the hints inside Playnite's 1080-unit window.
        public const double MaxHeight = 560;
        public const double Step = 48;

        public static void Attach(Window window)
        {
            var style = window.TryFindResource("MessageBoxMessageText") as Style;
            var text = style == null ? null : VisualTree.Descendants(window).OfType<TextBlock>().FirstOrDefault(block => ReferenceEquals(block.Style, style));
            var scroller = text == null ? null : Wrap(text);
            if (scroller == null)
            {
                NagiLog.Info("Dialogs: the message box text could not be made scrollable");
                return;
            }

            void OnKey(object sender, KeyEventArgs args)
            {
                var direction = Direction(args);
                if (direction == 0 || scroller.ScrollableHeight <= 0) return;
                args.Handled = true;
                scroller.ScrollToVerticalOffset(scroller.VerticalOffset + direction * Step);
            }

            window.PreviewKeyDown += OnKey;
            // Playnite raises controller buttons as bubbling KeyDown only.
            window.AddHandler(Keyboard.KeyDownEvent, new KeyEventHandler(OnKey), true);
        }

        public static ScrollViewer Wrap(TextBlock text)
        {
            if (!(text.Parent is Panel panel)) return null;
            var index = panel.Children.IndexOf(text);
            panel.Children.RemoveAt(index);
            var scroller = new ScrollViewer
            {
                MaxHeight = MaxHeight,
                Focusable = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = text.Margin,
                HorizontalAlignment = text.HorizontalAlignment,
                VerticalAlignment = text.VerticalAlignment,
            };
            Grid.SetRow(scroller, Grid.GetRow(text));
            Grid.SetColumn(scroller, Grid.GetColumn(text));
            Grid.SetRowSpan(scroller, Grid.GetRowSpan(text));
            Grid.SetColumnSpan(scroller, Grid.GetColumnSpan(text));
            DockPanel.SetDock(scroller, DockPanel.GetDock(text));
            text.Margin = new Thickness(0);
            scroller.Content = text;
            panel.Children.Insert(index, scroller);
            return scroller;
        }

        // -1 scrolls up, 1 scrolls down, 0 leaves the input alone.
        public static int Direction(ControllerInput input)
        {
            var button = ButtonGrammar.FromController(input);
            if (button == PadButton.Up || input == ControllerInput.RightStickUp) return -1;
            if (button == PadButton.Down || input == ControllerInput.RightStickDown) return 1;
            return 0;
        }

        private static int Direction(KeyEventArgs args)
        {
            if (InputRouter.ControllerInputOf(args, out var input, out var down))
                return down && args.RoutedEvent == Keyboard.KeyDownEvent ? Direction(input) : 0;
            if (args.RoutedEvent != Keyboard.PreviewKeyDownEvent) return 0;
            return args.Key == Key.Up ? -1 : args.Key == Key.Down ? 1 : 0;
        }
    }
}
