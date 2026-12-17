using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Playnite.SDK;

namespace Nagi.Core
{
    internal enum ConfirmationRole { Ok, Yes, No, Cancel, Custom }

    internal struct ConfirmationButton
    {
        public ConfirmationButton(ConfirmationRole role, bool visible, bool isCancel = false)
        {
            Role = role;
            Visible = visible;
            IsCancel = isCancel;
        }

        public ConfirmationRole Role { get; }
        public bool Visible { get; }
        public bool IsCancel { get; }
    }

    // Playnite's confirmation boxes focus Yes and, without a Cancel button, ignore B. Nagi gives them the safe choice its
    // own dialogs use: it takes focus when the box opens, and B or Esc picks it.
    internal static class SafeConfirmation
    {
        public const string WindowName = "MessageBoxWindow";
        private static readonly string[] Named = { "ButtonOK", "ButtonYes", "ButtonNo", "ButtonCancel" };

        public static int SafeChoice(IList<ConfirmationButton> buttons)
        {
            int Find(Func<ConfirmationButton, bool> match)
            {
                for (var i = 0; i < buttons.Count; i++)
                    if (buttons[i].Visible && match(buttons[i])) return i;
                return -1;
            }

            if (Find(button => button.Role == ConfirmationRole.Custom) >= 0)
                return Find(button => button.Role == ConfirmationRole.Custom && button.IsCancel);
            var safe = Find(button => button.Role == ConfirmationRole.Cancel);
            if (safe < 0) safe = Find(button => button.Role == ConfirmationRole.No);
            if (safe < 0) safe = Find(button => button.Role == ConfirmationRole.Ok);
            return safe;
        }

        public static void Attach(Window window, Action<bool> showHints)
        {
            // Nagi's dialogs keep their buttons at the bottom right.
            if (window.FindName("StackButtons") is Panel row) row.HorizontalAlignment = HorizontalAlignment.Right;
            showHints(true);
            window.Closed += (sender, args) => showHints(false);
            window.PreviewKeyDown += OnKey;
            window.PreviewKeyUp += OnKey;
            // Playnite raises controller buttons as bubbling KeyDown and KeyUp only, and sends no key for B.
            window.AddHandler(Keyboard.KeyDownEvent, new KeyEventHandler(OnControllerKey), true);
            window.AddHandler(Keyboard.KeyUpEvent, new KeyEventHandler(OnControllerKey), true);
            // Playnite focuses its first button after the window loads.
            window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => Safe(window)?.Focus()));
        }

        private static void OnControllerKey(object sender, KeyEventArgs args)
        {
            if (InputRouter.ControllerButton(args, out _, out _)) OnKey(sender, args);
        }

        private static void OnKey(object sender, KeyEventArgs args)
        {
            bool back, down;
            if (InputRouter.ControllerButton(args, out var button, out var pressed))
            {
                back = button == PadButton.B;
                down = pressed;
            }
            else
            {
                back = args.Key == Key.Escape;
                down = args.RoutedEvent == Keyboard.PreviewKeyDownEvent;
            }

            if (!back) return;
            var safe = Safe((Window)sender);
            if (safe == null) return;
            args.Handled = true;
            if (down && !args.IsRepeat && new ButtonAutomationPeer(safe) is IInvokeProvider invoke) invoke.Invoke();
        }

        private static Button Safe(Window window)
        {
            var buttons = Buttons(window);
            var safe = SafeChoice(buttons.Select(entry => entry.Value).ToList());
            return safe < 0 ? null : buttons[safe].Key;
        }

        private static List<KeyValuePair<Button, ConfirmationButton>> Buttons(Window window)
        {
            var named = Named.Select(name => window.FindName(name) as Button).ToArray();
            var buttons = new List<KeyValuePair<Button, ConfirmationButton>>();
            for (var i = 0; i < named.Length; i++)
                if (named[i] != null)
                    buttons.Add(Entry(named[i], (ConfirmationRole)i));

            if (window.FindName("StackButtons") is Panel stack)
                foreach (var custom in stack.Children.OfType<Button>().Where(button => !named.Contains(button)))
                    buttons.Add(Entry(custom, ConfirmationRole.Custom,
                        custom.Tag is MessageBoxOption option ? option.IsCancel : custom.IsCancel));
            return buttons;
        }

        private static KeyValuePair<Button, ConfirmationButton> Entry(Button button, ConfirmationRole role, bool isCancel = false) =>
            new KeyValuePair<Button, ConfirmationButton>(button,
                new ConfirmationButton(role, button.Visibility == Visibility.Visible && button.IsEnabled, isCancel));
    }
}
