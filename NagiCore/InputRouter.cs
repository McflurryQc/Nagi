using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Playnite.SDK.Events;

namespace Nagi.Core
{
    public interface ITextEntry
    {
        bool Active { get; }

        void Type(string text);

        void Erase();

        void Submit();
    }

    // One entry point for buttons. Playnite's controller presses (GameControllerInputEventArgs, a KeyEventArgs sent through
    // WPF's InputManager), keyboard keys and the XInput Guide button become NagiInputs for the screens listening, newest
    // first. A press a screen takes is kept from Playnite; with no Nagi screen listening, Playnite handles everything.
    public sealed class InputRouter : IDisposable
    {
        private const double PlayniteKeyCopyMs = 300;

        private readonly ButtonTracker tracker;
        private readonly List<Listener> listeners = new List<Listener>();
        private readonly HashSet<string> logged = new HashSet<string>();
        private readonly DispatcherTimer timer;
        private readonly Dispatcher dispatcher;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private TimeSpan? lastButton;
        private readonly XInputWatch pads;
        private readonly object controllerManager;
        private readonly EventInfo controllerChanged;
        private readonly EventHandler<OnControllerButtonStateChangedArgs> onControllerChanged;
        internal Func<bool> SuppressNavigationCopies { get; set; }
        private readonly NavigationCopies keyCopies = new NavigationCopies();
        private readonly HashSet<Key> wakeCopies = new HashSet<Key>();
        private readonly IdleWakeGesture<PadButton> wakeButtons = new IdleWakeGesture<PadButton>();
        private readonly IdleWakeGesture<Key> wakeKeys = new IdleWakeGesture<Key>();
        private readonly IdleWakeGesture<MouseButton> wakeClicks = new IdleWakeGesture<MouseButton>();
        private KeyEventArgs lastControllerArgs;
        private bool lastControllerTaken;
        private PadButton passedButton;
        private bool passedFresh;
        private readonly RoutedKeyGuard routedKey = new RoutedKeyGuard();
        private readonly MouseFeedback mouseFeedback;

        public InputRouter(Dispatcher dispatcher)
        {
            this.dispatcher = dispatcher;
            tracker = new ButtonTracker(Deliver, () => CanHoldView?.Invoke() == true, () => CanHoldLibraryFilters?.Invoke() == true);
            tracker.HoldProgressChanged += (button, progress) => HoldProgressChanged?.Invoke(button, progress);
            timer = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += (s, e) => Tick();
            mouseFeedback = new MouseFeedback(Application.Current?.Resources, PointerOnScreen());
            var playnite = PlayniteSettingsSource.Application;
            controllerManager = playnite?.GetType().GetProperty("GameController")?.GetValue(playnite);
            controllerChanged = controllerManager?.GetType().GetEvent("ButtonChanged");
            if (controllerChanged?.EventHandlerType == typeof(EventHandler<OnControllerButtonStateChangedArgs>))
            {
                onControllerChanged = ObservePlayniteController;
                controllerChanged.AddEventHandler(controllerManager, onControllerChanged);
            }
            else NagiLog.Info("Input: Playnite controller identity unavailable for automatic prompts");
            InputManager.Current.PreProcessInput += OnPreProcessInput;
            if (Application.Current != null) Application.Current.Deactivated += OnDeactivated;
            pads = new XInputWatch((button, down) => dispatcher.BeginInvoke(new Action(() => FromWatch(button, down))));
            pads.Start();
        }

        // B on any controller, read directly: it arrives whichever window has the focus, so a press Playnite also hears
        // comes twice. Only for screens that act on it while Playnite's window is not active.
        public event Action PadBackPressed;
        internal event Action<PadButton, double> HoldProgressChanged;
        internal event Action<ButtonStyle?> PromptInput;

        private void ObservePlayniteController(object sender, OnControllerButtonStateChangedArgs args)
        {
            if (args.Button == ControllerInput.Y && args.State == ControllerInputState.Released)
            {
                // A busy window can process the routed release after the hold timer.
                var releasedAt = clock.Elapsed.TotalMilliseconds;
                dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => tracker.ReleaseShelfButton(releasedAt)));
                return;
            }

            if (args.Button == ControllerInput.None || (args.Button != ControllerInput.Guide && args.State != ControllerInputState.Pressed)) return;
            if (!dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(new Action(() => ObservePlayniteController(sender, args)));
                return;
            }

            // Playnite also delivers Guide for controllers that XInput cannot see.
            if (args.Button == ControllerInput.Guide && pads.Sample == 0 && Keyboard.PrimaryDevice.ActiveSource == null)
                FromWatch(PadButton.Guide, args.State == ControllerInputState.Pressed);
            if (args.State != ControllerInputState.Pressed || Keyboard.PrimaryDevice.ActiveSource == null) return;
            mouseFeedback.Navigate(PointerOnScreen(), true);
            var controller = args.Controller;
            PromptInput?.Invoke(InputPrompts.ControllerStyle(controller?.Name, controller?.Path));
        }

        // Around every input offered to the screens; Delivered says whether one took it, after it acted on it.
        public event Action<NagiInput> Delivering;

        public event Action<NagiInput, bool> Delivered;

        // A key or controller event left for Playnite: in its own windows, or one no Nagi screen took. It carries the button
        // the event stands for (None for a key that types) and whether it is a fresh press of the player's own, not a release,
        // a repeat or Playnite's key copy of a controller press.
        public event Action<PadButton, bool> PassedToPlaynite;

        // An on-screen keyboard wrote with the press being handled: a letter, space, erase or caps, not its send key.
        internal event Action KeyTyped;

        internal void Typed() => KeyTyped?.Invoke();

        private void FromWatch(PadButton button, bool down)
        {
            if (button == PadButton.Guide)
            {
                if (down && Keyboard.PrimaryDevice.ActiveSource != null) mouseFeedback.Navigate(PointerOnScreen(), true);
                if (!wakeButtons.Take(button, down, IdleActivity)) Route(button, down, InputSource.Controller);
            }
            else if (button == PadButton.B && down) PadBackPressed?.Invoke();
        }

        // owns names the buttons the screen claims before knowing whether it is a tap or a hold (Start); null claims all.
        public IDisposable Listen(Func<NagiInput, bool> handle, Func<PadButton, bool> owns = null)
        {
            var listener = new Listener { Handle = handle, Owns = owns ?? (b => true) };
            listeners.Add(listener);
            return new Subscription(() => listeners.Remove(listener));
        }

        // While set and active, a physical keyboard writes into it: typed characters go to Type, Backspace and Enter to Erase and
        // Submit, and only Escape, the arrows, PageUp/PageDown, Tab and Home still act as buttons.
        public ITextEntry TextEntry { get; set; }

        internal Window InputWindow { get; set; }
        internal Func<bool> CanSwitchShelves { set => tracker.CanSwitchShelves = value; }
        internal int ControllerSample => pads.Sample;
        internal Func<bool> CanHoldView { get; set; }
        internal Func<bool> CanHoldLibraryFilters { get; set; }
        internal Func<bool> IdleActivity { get; set; }
        internal TimeSpan ButtonIdle => HasHeldButtons ? TimeSpan.Zero :
            lastButton.HasValue ? clock.Elapsed - lastButton.Value : TimeSpan.MaxValue;
        internal Func<bool> RepeatShoulders { set => tracker.RepeatShoulders = value; }
        internal bool HasHeldButtons => tracker.AnyHeld || wakeButtons.AnyHeld || wakeKeys.AnyHeld || wakeClicks.AnyHeld;
        internal bool IsTyping => Typing() || TextEntry?.Active == true;

        // A modal window of Playnite's takes the releases of the buttons that opened it; they are no longer held.
        public void Forget() => tracker.Forget();

        private void OnDeactivated(object sender, EventArgs args)
        {
            tracker.Forget();
            ClearIdleWake();
        }

        internal void ClearIdleWake()
        {
            wakeButtons.Clear();
            wakeKeys.Clear();
            wakeClicks.Clear();
            wakeCopies.Clear();
            keyCopies.Clear();
        }

        public void Dispose()
        {
            if (Application.Current != null) Application.Current.Deactivated -= OnDeactivated;
            InputManager.Current.PreProcessInput -= OnPreProcessInput;
            if (onControllerChanged != null) controllerChanged.RemoveEventHandler(controllerManager, onControllerChanged);
            timer.Stop();
            pads.Dispose();
            mouseFeedback.Restore();
        }

        private void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
        {
            var input = e.StagingItem.Input;
            if (input is MouseEventArgs mouse)
            {
                if (ObserveMouse(mouse)) e.Cancel();
                return;
            }

            if (input is TextCompositionEventArgs text)
            {
                if (TakeText(text)) e.Cancel();
                return;
            }

            if (!(input is KeyEventArgs key)) return;
            if (Take(key)) e.Cancel();
            else PassedToPlaynite?.Invoke(passedButton, passedFresh);
        }

        // Where text is written, and in Playnite's own windows, letters, Space and Backspace are text, not buttons.
        internal static PadButton PassedKey(Key pressed, ModifierKeys modifiers, bool textual) =>
            !textual ? ButtonGrammar.FromKey(pressed, modifiers)
            : pressed == Key.Enter ? ButtonGrammar.FromKey(pressed, modifiers)
            : ButtonGrammar.FromKeyWhileTyping(pressed, modifiers);

        private bool Take(KeyEventArgs key)
        {
            passedButton = PadButton.None;
            passedFresh = false;
            var otherWindow = InOtherWindow();
            if (ControllerButton(key, out var button, out var down))
            {
                if (!ReferenceEquals(key, lastControllerArgs))
                {
                    lastControllerArgs = key;
                    var copy = InputPrompts.PlayniteKeyCopy(button);
                    if (down && onControllerChanged == null) PromptInput?.Invoke(ButtonStyle.Xbox);
                    if (down) mouseFeedback.Navigate(PointerOnScreen(), true);
                    var waking = wakeButtons.Take(button, down, otherWindow ? null : IdleActivity);
                    if (copy != Key.None && (down || waking))
                    {
                        keyCopies.Record(copy, clock.Elapsed.TotalMilliseconds);
                        if (waking) wakeCopies.Add(copy);
                        else wakeCopies.Remove(copy);
                    }

                    var suppressCopy = down && !otherWindow && SuppressNavigationCopies?.Invoke() == true;
                    lastControllerTaken = waking || !otherWindow && Route(button, down, InputSource.Controller);
                    if (suppressCopy && lastControllerTaken && copy != Key.None) keyCopies.Consumed(button);
                    passedButton = button;
                    passedFresh = down && !lastControllerTaken;
                }

                return lastControllerTaken;
            }

            var preview = key.RoutedEvent == Keyboard.PreviewKeyDownEvent || key.RoutedEvent == Keyboard.PreviewKeyUpEvent;
            if (!preview) return false;
            var pressed = key.Key == Key.System ? key.SystemKey : key.Key;
            var keyDown = key.RoutedEvent == Keyboard.PreviewKeyDownEvent;
            routedKey.Seen(pressed, keyDown);
            var padCopy = keyCopies.IsRecent(pressed, clock.Elapsed.TotalMilliseconds, out var consumed) &&
                GetAsyncKeyState(KeyInterop.VirtualKeyFromKey(pressed)) >= 0;
            if (padCopy && wakeCopies.Contains(pressed)) return true;
            // A posted copy may arrive after the controller has already been released.
            if (!otherWindow && padCopy && keyDown && consumed) return true;
            if (keyDown && pressed != Key.None && !key.IsRepeat && !padCopy) PromptInput?.Invoke(null);
            if (pressed != Key.None && !padCopy && wakeKeys.Take(pressed, keyDown, otherWindow ? null : IdleActivity)) return true;
            passedButton = PassedKey(pressed, Keyboard.Modifiers, otherWindow || IsTyping);
            passedFresh = keyDown && !key.IsRepeat && !padCopy;
            if (otherWindow || (Typing() && pressed != Key.Escape)) return false;
            var entry = TextEntry;
            if (entry != null && entry.Active) return TakeTyping(entry, pressed, keyDown);
            var keyButton = ButtonGrammar.FromKey(pressed, Keyboard.Modifiers);
            if (keyDown && keyButton != PadButton.None) mouseFeedback.Navigate(PointerOnScreen(), false);
            if (keyDown && keyButton == PadButton.FilterPresetsKey && CanHoldLibraryFilters?.Invoke() != true) return false;
            if (keyButton == PadButton.None || !Route(keyButton, keyDown, InputSource.Keyboard)) return false;
            if (keyDown) routedKey.Routed(pressed);
            return true;
        }

        // Keys that type are kept from Playnite; their characters still arrive as text input (WM_CHAR), dead keys included.
        private bool TakeTyping(ITextEntry entry, Key pressed, bool keyDown)
        {
            var button = ButtonGrammar.FromKeyWhileTyping(pressed, Keyboard.Modifiers);
            if (button != PadButton.None) return Route(button, keyDown, InputSource.Keyboard);
            if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Windows)) != 0) return false;
            if (keyDown && pressed == Key.Back) entry.Erase();
            else if (keyDown && pressed == Key.Enter) entry.Submit();
            return true;
        }

        private bool TakeText(TextCompositionEventArgs text)
        {
            // A key taken as a button still sends its character. Dropped until the key is let go, so it neither types into
            // the search it opened nor makes Playnite's list jump to a game starting with that letter.
            if (routedKey.SwallowsText) return true;
            var entry = TextEntry;
            if (entry == null || !entry.Active || text.RoutedEvent != TextCompositionManager.PreviewTextInputEvent || InOtherWindow()) return false;
            var typed = new string((text.Text ?? "").Where(c => !char.IsControl(c)).ToArray());
            if (typed.Length > 0) entry.Type(typed);
            return true;
        }

        private static PropertyInfo buttonProperty;
        private static PropertyInfo stateProperty;

        internal static bool ControllerButton(KeyEventArgs key, out PadButton button, out bool down)
        {
            button = ControllerInputOf(key, out var input, out down) ? ButtonGrammar.FromController(input) : PadButton.None;
            return button != PadButton.None;
        }

        internal static bool ControllerInputOf(KeyEventArgs key, out ControllerInput input, out bool down)
        {
            input = ControllerInput.None;
            down = false;
            var type = key.GetType();
            if (type.Name != "GameControllerInputEventArgs") return false;
            if (buttonProperty?.DeclaringType != type)
            {
                buttonProperty = type.GetProperty("Button");
                stateProperty = type.GetProperty("ButtonState");
            }

            if (!(buttonProperty?.GetValue(key) is ControllerInput raw) || !(stateProperty?.GetValue(key) is ControllerInputState state)) return false;
            input = raw;
            down = state == ControllerInputState.Pressed;
            return true;
        }

        // Playnite's dialogs keep their input unless Nagi explicitly handles the active modal.
        private bool InOtherWindow()
        {
            if (InputWindow?.IsActive == true) return false;
            var main = Application.Current?.MainWindow;
            if (main == null || !(Keyboard.FocusedElement is DependencyObject focused)) return false;
            var window = Window.GetWindow(focused);
            return window != null && window != main && window != InputWindow;
        }

        private static bool Typing() => Keyboard.FocusedElement is TextBoxBase || Keyboard.FocusedElement is PasswordBox;

        private bool Route(PadButton button, bool down, InputSource source)
        {
            lastButton = clock.Elapsed;
            var now = lastButton.Value.TotalMilliseconds;
            var taken = down ? tracker.Down(button, source, now) : tracker.Up(button, source, now);
            if (tracker.AnyHeld) timer.Start();
            return taken;
        }

        private void Tick()
        {
            tracker.Tick(clock.Elapsed.TotalMilliseconds);
            if (!tracker.AnyHeld) timer.Stop();
        }

        private bool Deliver(NagiInput input)
        {
            if (input.Kind == InputKind.Press && logged.Add(input.Button + " " + input.Kind))
                NagiLog.Info("Input: first " + input);
            Delivering?.Invoke(input);
            var taken = false;
            for (var i = listeners.Count - 1; i >= 0 && !taken; i--) taken = listeners[i].Handle(input);
            Delivered?.Invoke(input, taken);
            return taken;
        }

        // Playnite sends navigation copies as window messages. They do not change the physical key state.
        internal sealed class NavigationCopies
        {
            private readonly Dictionary<Key, double> sent = new Dictionary<Key, double>();
            private readonly HashSet<Key> handled = new HashSet<Key>();

            internal void Clear()
            {
                sent.Clear();
                handled.Clear();
            }

            internal void Record(Key key, double now)
            {
                sent[key] = now;
                handled.Remove(key);
            }

            internal void Consumed(PadButton button)
            {
                var key = InputPrompts.PlayniteKeyCopy(button);
                if (!sent.TryGetValue(key, out var time)) return;
                handled.Add(key);
                if (button != PadButton.B) return;
                sent[Key.Escape] = sent[Key.Back] = time;
                handled.Add(Key.Escape);
                handled.Add(Key.Back);
            }

            internal bool IsRecent(Key key, double now, out bool consumed)
            {
                consumed = handled.Contains(key);
                return sent.TryGetValue(key, out var time) && now - time <= PlayniteKeyCopyMs;
            }
        }

        // Layout changes raise mouse moves too. Require pointer travel, a click or a scroll.
        private bool ObserveMouse(MouseEventArgs mouse)
        {
            var click = mouse.RoutedEvent == Mouse.PreviewMouseDownEvent;
            var scroll = mouse.RoutedEvent == Mouse.PreviewMouseWheelEvent;
            if (mouse.RoutedEvent == Mouse.PreviewMouseUpEvent && mouse is MouseButtonEventArgs released)
                return wakeClicks.Take(released.ChangedButton, false, null);
            if (!click && !scroll && mouse.RoutedEvent != Mouse.PreviewMouseMoveEvent) return false;
            if (!mouseFeedback.Observe(PointerOnScreen(), click || scroll)) return false;
            PromptInput?.Invoke(null);
            var activity = InOtherWindow() ? null : IdleActivity;
            return click && mouse is MouseButtonEventArgs pressed
                ? wakeClicks.Take(pressed.ChangedButton, true, activity)
                : activity?.Invoke() == true;
        }

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out NativePoint point);

        private static Point PointerOnScreen() => GetCursorPos(out var point) ? new Point(point.X, point.Y) : default(Point);

        private sealed class Listener
        {
            public Func<NagiInput, bool> Handle;
            public Func<PadButton, bool> Owns;
        }

        private sealed class Subscription : IDisposable
        {
            private Action dispose;

            public Subscription(Action dispose) => this.dispose = dispose;

            public void Dispose()
            {
                dispose?.Invoke();
                dispose = null;
            }
        }
    }
}
