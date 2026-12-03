using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Nagi.Core
{
    public enum NagiScreen { Home, Library }

    // Which screen shows, and the top bar above it. Library is Playnite's own list: there the shell claims View, LB, RB,
    // Up from the first row and the top bar's buttons, and Playnite keeps the rest. The theme shows each screen through
    // NagiHomeVisibility and NagiLibraryVisibility.
    public sealed class NagiShell
    {
        public const string LibraryListName = "PART_ListGameItems";

        private const double SlideDistance = 160;
        private static readonly string[] HomeParts = { HomeScreen.HostName };
        private static readonly string[] LibraryParts = { "NagiLibraryView", "NagiLibraryFooter" };

        private readonly ResourceDictionary resources;
        private readonly HomeScreen home;
        private readonly LibraryScreen library;
        private readonly TopBar topBar;
        private readonly HintBar hints;
        private readonly SettingsScreen settings;
        private readonly MotionPublisher motion;
        private Window window;
        private FrameworkElement topBarElement;
        private LibraryFocus libraryFocus;
        private bool homeReady;
        private bool restoreOnActivate;
        private PlayniteMain playnite;

        public NagiShell(ResourceDictionary resources, InputRouter input, HomeScreen home, LibraryScreen library, TopBar topBar, HintBar hints,
            SettingsScreen settings, MotionPublisher motion)
        {
            this.resources = resources;
            this.home = home;
            this.library = library;
            this.topBar = topBar;
            this.hints = hints;
            this.settings = settings;
            this.motion = motion;
            topBar.Picked += Switch;
            settings.FocusMoved += ShowHints;
            settings.Closed += () =>
            {
                FocusContent();
                ShowHints();
            };
            home.HandedToPlaynite += () => restoreOnActivate = true;
            input.Listen(Handle, button => !PlayniteInFront() && (Current == NagiScreen.Home || button == PadButton.View));
            Publish();
        }

        public NagiScreen Current { get; private set; } = NagiScreen.Library;

        public void Start(Window mainWindow, AddonData addons)
        {
            window = mainWindow;
            topBarElement = VisualTree.Named<FrameworkElement>(window, TopBar.ElementName);
            var list = VisualTree.Named<ListBox>(window, LibraryListName);
            if (list != null) libraryFocus = new LibraryFocus(list, () => Current == NagiScreen.Library && window.IsActive);
            window.Activated += (s, e) =>
            {
                if (!restoreOnActivate) return;
                restoreOnActivate = false;
                FocusContent();
            };
            window.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) => ShowHints()), true);
            playnite = PlayniteMain.For(window);
            if (playnite != null)
            {
                playnite.DetailsClosed += () =>
                {
                    restoreOnActivate = false;
                    FocusContent();
                    ShowHints();
                };
            }

            homeReady = home.Attach(window, playnite, addons);
            library.Attach(window, addons);
            settings.Attach(window);
            Show(homeReady ? NagiScreen.Home : NagiScreen.Library, 0);
        }

        // After a game Home's shelf is reordered and focus goes back to what was focused, once Playnite is in front.
        public void AfterGame()
        {
            if (window == null) return;
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (homeReady) home.Reload();
                if (window.IsActive) FocusContent();
                else restoreOnActivate = true;
            }), DispatcherPriority.ApplicationIdle);
        }

        public void Switch(NagiScreen screen)
        {
            if (screen == Current) return;
            Show(screen, topBar.Direction(Current, screen));
        }

        private void Show(NagiScreen screen, int direction)
        {
            if (screen == NagiScreen.Home && !homeReady) return;
            Current = screen;
            Publish();
            if (direction != 0) SlideIn(screen, direction);
            FocusContent();
            ShowHints();
        }

        private void ShowHints()
        {
            if (settings.IsOpen) hints.Show(settings.HintPlace, settings.CanReset);
            else if (InTopBar()) hints.Show(HintPlace.TopBar);
            else if (Current == NagiScreen.Home) hints.Show(home.OnActions ? HintPlace.HomeActions : HintPlace.HomeShelf);
            else hints.Show(HintPlace.Library);
        }

        // Playnite's game menu is a window of its own and its details view sits over Home; while either is up, every
        // button goes to Playnite.
        private bool PlayniteInFront() => window != null && (!window.IsActive || playnite != null && playnite.DetailsOpen);

        private void FocusContent()
        {
            if (Current == NagiScreen.Home) home.Focus();
            else FocusLibrary();
        }

        private bool Handle(NagiInput input)
        {
            if (PlayniteInFront()) return false;
            var acts = input.Kind == InputKind.Press || input.Kind == InputKind.Repeat;
            switch (input.Action)
            {
                case NagiAction.SwitchScreen:
                    if (input.Kind == InputKind.Press) Switch(Current == NagiScreen.Home ? NagiScreen.Library : NagiScreen.Home);
                    return true;
                case NagiAction.PreviousSection:
                case NagiAction.NextSection:
                    if (input.Kind == InputKind.Press) Switch(topBar.Step(Current, input.Action == NagiAction.NextSection ? 1 : -1));
                    return true;
            }

            if (InTopBar()) return HandleTopBar(input, acts);
            if (input.Action == NagiAction.MoveUp && acts && AtTopOfContent())
            {
                FocusTopBar();
                return true;
            }

            return Current == NagiScreen.Home && home.Handle(input);
        }

        // In the top bar the shell takes every button, so nothing reaches the screen under it.
        private bool HandleTopBar(NagiInput input, bool acts)
        {
            if (!acts) return true;
            switch (input.Action)
            {
                case NagiAction.MoveLeft:
                    MoveInTopBar(-1);
                    break;
                case NagiAction.MoveRight:
                    MoveInTopBar(1);
                    break;
                case NagiAction.MoveDown:
                case NagiAction.Back:
                    ReturnToContent();
                    break;
                case NagiAction.Confirm:
                    if (input.Kind == InputKind.Press && Keyboard.FocusedElement is ButtonBase button) Invoke(button);
                    break;
            }

            return true;
        }

        private bool InTopBar() =>
            topBarElement != null && Keyboard.FocusedElement is DependencyObject focused && VisualTree.IsInside(topBarElement, focused);

        private bool AtTopOfContent() => Current == NagiScreen.Home ? home.AtTop : AtTopOfLibrary();

        private bool AtTopOfLibrary()
        {
            var list = VisualTree.Named<ListBox>(window, LibraryListName);
            if (list == null || !(Keyboard.FocusedElement is DependencyObject focused) || !VisualTree.IsInside(list, focused)) return false;
            if (!(ItemsControl.ContainerFromElement(list, focused) is FrameworkElement item)) return true;

            var index = list.ItemContainerGenerator.IndexFromContainer(item);
            var row = item.TranslatePoint(new Point(), list).Y;
            // The focused item is in the first row when its index is below the number of items in its row.
            var nearby = Enumerable.Range(Math.Max(0, index - 64), Math.Min(list.Items.Count, index + 64) - Math.Max(0, index - 64));
            var inRow = nearby.Select(i => list.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement)
                .Count(c => c != null && Math.Abs(c.TranslatePoint(new Point(), list).Y - row) < 1);
            return index >= 0 && index < inRow;
        }

        private Control[] TopBarButtons() =>
            VisualTree.Descendants(topBarElement).OfType<ButtonBase>()
                .Where(b => b.Focusable && b.IsVisible && b.IsEnabled)
                .OrderBy(b => b.TranslatePoint(new Point(), topBarElement).X)
                .Cast<Control>().ToArray();

        private void FocusTopBar()
        {
            var buttons = TopBarButtons();
            if (buttons.Length == 0) return;

            var current = buttons.FirstOrDefault(b => b.DataContext is SectionItem section && section.IsCurrent) ?? buttons[0];
            current.Focus();
        }

        private void MoveInTopBar(int by)
        {
            var buttons = TopBarButtons();
            var at = Array.IndexOf(buttons, Keyboard.FocusedElement as Control);
            if (at < 0) return;
            buttons[Math.Max(0, Math.Min(buttons.Length - 1, at + by))].Focus();
        }

        private void ReturnToContent() => FocusContent();

        private static void Invoke(ButtonBase button)
        {
            if (UIElementAutomationPeer.CreatePeerForElement(button)?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke) invoke.Invoke();
        }

        // The new screen comes in from the side that was pressed: from the right for RB, from the left for LB.
        private void SlideIn(NagiScreen screen, int direction)
        {
            if (window == null) return;
            var profile = motion.Profile;
            foreach (var name in screen == NagiScreen.Home ? HomeParts : LibraryParts)
            {
                var part = VisualTree.Named<FrameworkElement>(window, name);
                if (part == null) continue;
                var shift = new TranslateTransform(profile.Slide ? direction * SlideDistance : 0, 0);
                part.RenderTransform = shift;
                var slide = motion.Paced(new DoubleAnimation(0, profile.Move) { EasingFunction = motion.MoveEase });
                shift.BeginAnimation(TranslateTransform.XProperty, slide);
                var fade = motion.Paced(new DoubleAnimation(0, 1, profile.Move) { EasingFunction = motion.MoveEase });
                part.BeginAnimation(UIElement.OpacityProperty, fade);
            }
        }

        private void Publish()
        {
            resources["NagiHomeVisibility"] = Current == NagiScreen.Home ? Visibility.Visible : Visibility.Collapsed;
            resources["NagiLibraryVisibility"] = Current == NagiScreen.Library ? Visibility.Visible : Visibility.Collapsed;
            topBar.SetCurrent(Current);
        }

        private void FocusLibrary()
        {
            if (window == null) return;
            if (libraryFocus != null)
            {
                libraryFocus.Restore();
                return;
            }

            window.Dispatcher.BeginInvoke(new Action(() => VisualTree.Named<FrameworkElement>(window, LibraryListName)?.Focus()), DispatcherPriority.Loaded);
        }
    }
}
