using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed class GameSettingsSubmenu
    {
        private readonly Window menu;
        private readonly Border surface;
        private readonly double? width;
        private readonly Style buttonStyle;
        private readonly InputRouter input;
        private readonly StackPanel body = new StackPanel();
        private readonly StackPanel normal = new StackPanel();
        private UIElement alternate;
        private Action backFromAlternate;
        private UIElement original;
        private object originalWidth;
        private ButtonBase returnFocus;
        private readonly DataTemplate parentRowTemplate;
        private readonly string parentRowKey;
        private IDisposable listener;

        private GameSettingsSubmenu(Window menu, Border surface, Style buttonStyle, InputRouter input, string caption,
            string parentRowKey, double? width)
        {
            this.menu = menu;
            this.surface = surface;
            this.width = width;
            this.buttonStyle = buttonStyle;
            this.parentRowKey = parentRowKey;
            parentRowTemplate = menu.TryFindResource(parentRowKey) as DataTemplate;
            this.input = input;
            var title = new TextBlock { Text = caption, Padding = new Thickness(24, 24, 24, 4) };
            title.SetResourceReference(FrameworkElement.StyleProperty, "GameMenuHeaderText");
            normal.Children.Add(title);
            body.Children.Add(normal);
        }

        // A wide submenu keeps the theme's wide width on every page, so its pages never resize as they change.
        internal static GameSettingsSubmenu Create(Window menu, InputRouter input, string caption, string parentRowKey, bool wide = false)
        {
            var borderStyle = menu.TryFindResource("GameMenuBorder") as Style;
            var buttonStyle = menu.TryFindResource("GameMenuButton") as Style;
            if (borderStyle == null || buttonStyle == null) return null;
            var panel = GameSettingsLayout.For(menu)?.Panel ?? VisualTree.Descendants(menu).OfType<Border>().FirstOrDefault(border => border.Style == borderStyle);
            var width = wide ? menu.TryFindResource("NagiGameMenuWideWidth") as double? : null;
            return panel?.Child == null ? null : new GameSettingsSubmenu(menu, panel, buttonStyle, input, caption, parentRowKey, width);
        }

        internal bool IsOpen => menu.IsVisible && surface.Child == body;
        internal event Action Closed;

        internal TextBlock AddText()
        {
            var text = CreateText();
            normal.Children.Add(text);
            return text;
        }

        internal TextBlock CreateText()
        {
            var text = new TextBlock { Margin = new Thickness(24, 0, 24, 6), TextWrapping = TextWrapping.Wrap };
            text.SetResourceReference(FrameworkElement.StyleProperty, "NagiLabelText");
            text.SetResourceReference(TextBlock.ForegroundProperty, "NagiMutedInkBrush");
            return text;
        }

        internal TextBlock CreateHeader(string caption)
        {
            var header = new TextBlock { Text = caption, Padding = new Thickness(24, 24, 24, 4) };
            header.SetResourceReference(FrameworkElement.StyleProperty, "GameMenuHeaderText");
            return header;
        }

        internal ButtonBase AddRow(string label, Action act)
        {
            var row = CreateRow(label, act);
            normal.Children.Add(row);
            return row;
        }

        internal ButtonBase CreateRow(object content, Action act)
        {
            var button = (ButtonBase)Activator.CreateInstance(buttonStyle.TargetType);
            button.Style = buttonStyle;
            button.Content = content;
            button.Command = new ActionCommand(act);
            return button;
        }

        internal void ShowAlternate(UIElement view, Action back)
        {
            ShowNormal();
            alternate = view;
            backFromAlternate = back;
            normal.Visibility = Visibility.Collapsed;
            body.Children.Add(view);
        }

        internal void ShowNormal()
        {
            if (alternate != null) body.Children.Remove(alternate);
            alternate = null;
            backFromAlternate = null;
            normal.Visibility = Visibility.Visible;
        }

        internal void Show(MotionPublisher motion, IInputElement initial)
        {
            original = surface.Child;
            returnFocus = Keyboard.FocusedElement as ButtonBase;
            originalWidth = surface.ReadLocalValue(FrameworkElement.WidthProperty);
            if (width.HasValue) surface.Width = width.Value;
            surface.Child = body;
            motion.Reveal(body, y: 8, opacity: 0.45);
            menu.Closed += MenuClosed;
            listener = input.Listen(Handle, _ => menu.IsActive);
            Focus(initial);
        }

        internal void Focus(IInputElement row) => menu.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!menu.IsActive || row == null) return;
            FocusManager.SetFocusedElement(menu, row);
            Keyboard.Focus(row);
        }), DispatcherPriority.ContextIdle);

        private bool Handle(NagiInput press)
        {
            if (!menu.IsActive || !IsOpen) return false;
            if (press.Kind == InputKind.Release) return true;
            if (press.Button == PadButton.B && press.Kind == InputKind.Press)
            {
                menu.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (backFromAlternate != null) backFromAlternate();
                    else Close();
                }), DispatcherPriority.Input);
                return true;
            }

            var rows = VisualTree.Descendants(body).OfType<ButtonBase>()
                .Where(row => row.Style == buttonStyle && row.IsEnabled && row.IsVisible).ToList();
            if (rows.Count == 0) return true;
            var index = rows.FindIndex(row => row.IsKeyboardFocusWithin);
            switch (press.Button)
            {
                case PadButton.Up:
                    Keyboard.Focus(rows[Math.Max(0, index - 1)]);
                    break;
                case PadButton.Down:
                    Keyboard.Focus(rows[Math.Min(rows.Count - 1, index + 1)]);
                    break;
                case PadButton.A when press.Kind == InputKind.Press:
                    var row = rows[Math.Max(0, index)];
                    menu.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (IsOpen && menu.IsActive && row.IsEnabled && row.IsVisible) row.Command.Execute(null);
                    }), DispatcherPriority.Input);
                    break;
            }
            return true;
        }

        // Leaves Game settings entirely, through the same animated dismiss as B on the menu itself.
        internal void CloseMenu()
        {
            Close();
            var close = GameMenuMotion.For(menu)?.Dismiss ??
                menu.DataContext?.GetType().GetProperty("CloseCommand")?.GetValue(menu.DataContext) as ICommand;
            if (close?.CanExecute(null) == true) close.Execute(null);
            else if (menu != Application.Current.MainWindow) menu.Close();
        }

        // Back to Game settings, as B does on the submenu's first page.
        internal void Return() => Close();

        private void Close()
        {
            if (!IsOpen) return;
            MenuClosed(menu, EventArgs.Empty);
            if (width.HasValue)
            {
                if (originalWidth == DependencyProperty.UnsetValue) surface.ClearValue(FrameworkElement.WidthProperty);
                else surface.SetValue(FrameworkElement.WidthProperty, originalWidth);
            }
            surface.Child = original;
            menu.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!menu.IsActive) return;
                menu.UpdateLayout();
                // Reattaching Playnite's items host can recreate its row buttons. Game settings' own layout marks
                // its items with the row's template key instead.
                var row = returnFocus;
                if (row?.IsVisible != true || !VisualTree.IsInside(surface, row))
                    row = VisualTree.Descendants(original).OfType<ButtonBase>()
                        .FirstOrDefault(button => button.IsVisible && button.IsEnabled &&
                            ((parentRowTemplate != null && ReferenceEquals(button.ContentTemplate, parentRowTemplate)) ||
                             (button.DataContext as GameMenuEntry)?.TemplateKey == parentRowKey));
                if (row == null) return;
                FocusManager.SetFocusedElement(menu, row);
                Keyboard.Focus(row);
            }), DispatcherPriority.ContextIdle);
        }

        private void MenuClosed(object sender, EventArgs args)
        {
            menu.Closed -= MenuClosed;
            listener.Dispose();
            input.Forget();
            Closed?.Invoke();
        }
    }
}
