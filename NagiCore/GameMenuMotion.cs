using System;
using System.Collections;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed class GameMenuMotion
    {
        private static readonly ConditionalWeakTable<Window, GameMenuMotion> Menus = new ConditionalWeakTable<Window, GameMenuMotion>();
        private static readonly ConditionalWeakTable<Window, Border> NativeDimmers = new ConditionalWeakTable<Window, Border>();
        private const double Travel = 24;

        private readonly Grid layout;
        private readonly Border panel;
        private readonly Border shade;
        private readonly Window menu;
        private readonly MotionPublisher motion;
        private readonly GlassSurfaces glass;
        private readonly OverlayMotion transition;
        private Action afterExit;
        private Action passThrough;
        private bool returning;
        private FrameworkElement cachedCovers;
        private readonly TaskCompletionSource<GameMenuEntry> selection;

        internal Task<GameMenuEntry> Selection => selection.Task;

        // Closing, or opened only to go straight on to one of its follow-ups: either way presses are not its own.
        public bool Closing => afterExit != null || passThrough != null;
        public ICommand Dismiss { get; }

        public static GameMenuMotion For(Window menu) => Menus.TryGetValue(menu, out var found) ? found : null;

        // prepare runs once the rows are wrapped and before the entrance, so content it puts in the panel is what the
        // first frame shows.
        public static void Attach(Window menu, GlassSurfaces glass, MotionPublisher motion, Action<Window, ItemsControl> prepare = null)
        {
            if (For(menu) != null || !(menu.FindName("GridMain") is Grid layout) ||
                !(menu.FindName("PART_ItemsHost") is ItemsControl items) ||
                !(menu.TryFindResource("GameMenuBorder") is Style style)) return;
            var panel = layout.Children.OfType<Border>().FirstOrDefault(border => ReferenceEquals(border.Style, style));
            if (panel == null) return;

            var animation = new GameMenuMotion(menu, layout, panel, glass, motion);
            Menus.Add(menu, animation);
            SetNativeDimmer(DialogBackdrop.PageWindow(menu), null);
            animation.WrapRows(items);
            prepare?.Invoke(menu, items);
            // A menu that only passes through is never seen, so it skips the view of the page behind the glass.
            if (animation.passThrough == null) glass.TrackDialogSurface(panel);
            // Loaded comes well before the window's first frame reaches the screen, long enough to use up most of the
            // entrance. The layout stays hidden for that first frame and the entrance starts once it is shown, so the
            // player sees it from its first pose.
            layout.Opacity = 0;
            EventHandler rendered = null;
            rendered = (sender, args) =>
            {
                menu.ContentRendered -= rendered;
                if (animation.passThrough != null)
                {
                    // Never shown: Playnite closes the window as it opens the follow-up.
                    var run = animation.passThrough;
                    menu.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        animation.passThrough = null;
                        if (menu.IsVisible) run();
                    }), DispatcherPriority.ContextIdle);
                    return;
                }
                if (animation.Closing) return;
                layout.ClearValue(UIElement.OpacityProperty);
                animation.Enter();
            };
            menu.ContentRendered += rendered;
        }

        private void Enter()
        {
            transition.Show(panel, y: Travel, shade: shade, duration: motion.Profile.GameMenu,
                shadeOpacity: returning ? 1 : 0);
            Shown?.Invoke();
            GameSettingsLayout.For(menu)?.Enter(motion);
            Follow(motion.Profile.GameMenu);
        }

        internal static GameMenuMotion OpenOverlay(Window window, Grid host, IList rows, Guid gameId,
            GameMenuServices services, GameMenuRow focus, bool returning)
        {
            if (host == null || For(window) != null || !(window.TryFindResource("GameMenuBorder") is Style style)) return null;
            var panel = new Border { Style = style, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center };
            host.Children.Add(panel);
            host.Visibility = Visibility.Visible;
            var animation = new GameMenuMotion(window, host, panel, services.Glass, services.Motion, true);
            Menus.Add(window, animation);
            animation.returning = returning;
            if (GameSettingsLayout.Show(window, null, gameId, services, focus, panel, rows) == null)
            {
                animation.DetachOverlay();
                return null;
            }
            animation.cachedCovers = CacheCovers(services.LibraryView, services.Glass.Enabled);
            services.Glass.TrackDialogSurface(panel);
            // Allow the glass, focus and footer to finish layout before starting the entrance clocks.
            panel.Opacity = 0;
            if (!returning) animation.shade.Opacity = 0;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (animation.Closing || For(window) != animation) return;
                panel.ClearValue(UIElement.OpacityProperty);
                animation.shade.ClearValue(UIElement.OpacityProperty);
                animation.Enter();
            }), DispatcherPriority.Loaded);
            return animation;
        }

        // The page and the dialog's live glass both draw Library's masked grid. Share its pixels
        // while the panel is up, leaving the art and its zoom outside the cache.
        internal static FrameworkElement CacheCovers(FrameworkElement covers, bool glassEnabled)
        {
            if (!glassEnabled || RenderCapability.Tier >> 16 < 2 || covers?.IsVisible != true ||
                covers.CacheMode != null || covers.ActualWidth <= 0) return null;

            // Match the scale Playnite applies between its 1080p layout and the window.
            var window = Window.GetWindow(covers);
            if (window == null) return null;
            var transform = covers.TransformToAncestor(window);
            var width = (transform.Transform(new Point(covers.ActualWidth, 0)) - transform.Transform(new Point())).Length;
            if (width <= 0) return null;
            var cache = new BitmapCache(width / covers.ActualWidth) { SnapsToDevicePixels = true };
            MotionPublisher.Hold(covers, UIElement.CacheModeProperty, cache);
            return covers;
        }

        internal void DetachOverlay()
        {
            cachedCovers?.BeginAnimation(UIElement.CacheModeProperty, null);
            Menus.Remove(menu);
            GameSettingsLayout.Detach(menu);
            layout.Visibility = Visibility.Collapsed;
            layout.Children.Clear();
        }

        // The native commands call Close on their own window. Keep the original command until that window is ready.
        internal ICommand SelectAfterExit(GameMenuEntry entry) =>
            new AfterExitCommand(this, entry.RowCommand, true, entry);

        private static void SetNativeDimmer(Window owner, Brush shade)
        {
            if (owner == null ||
                !(VisualTree.Named<Border>(owner, DialogBackdrop.NativeDimmerName) is Border dimmer)) return;
            if (!NativeDimmers.TryGetValue(owner, out _))
            {
                NativeDimmers.Add(owner, dimmer);
                dimmer.IsVisibleChanged += OnNativeDimmerVisibility;
            }
            MotionPublisher.Hold(dimmer, UIElement.OpacityProperty, shade == null ? 0d : 1d);
            if (shade == null) dimmer.BeginAnimation(Border.BackgroundProperty, null);
            else MotionPublisher.Hold(dimmer, Border.BackgroundProperty, shade);
        }

        private static void OnNativeDimmerVisibility(object sender, DependencyPropertyChangedEventArgs args)
        {
            var dimmer = (Border)sender;
            if (!dimmer.IsVisible) RestoreNativeDimmer(Window.GetWindow(dimmer));
        }

        // A menu action can open a second modal without the owner's native dimmer ever collapsing.
        public static void UseDimmerForFollowup(Window window, MotionPublisher motion, bool useDialogShade)
        {
            var owner = DialogBackdrop.PageWindow(window);
            if (owner == null || ReferenceEquals(owner, window) ||
                owner.OwnedWindows.OfType<Window>().Any(child => child.IsVisible && For(child) != null)) return;
            if (useDialogShade && window.TryFindResource(DialogBackdrop.ShadeResource) is Brush shade)
            {
                SetNativeDimmer(owner, shade);
                return;
            }
            if (!NativeDimmers.TryGetValue(owner, out var dimmer)) return;
            RestoreNativeDimmer(owner);
            motion.Reveal(dimmer, opacity: 0, duration: motion.Profile.GameMenu);
        }

        private static void RestoreNativeDimmer(Window owner)
        {
            if (owner == null || !NativeDimmers.TryGetValue(owner, out var dimmer)) return;
            NativeDimmers.Remove(owner);
            dimmer.IsVisibleChanged -= OnNativeDimmerVisibility;
            dimmer.BeginAnimation(UIElement.OpacityProperty, null);
            dimmer.BeginAnimation(Border.BackgroundProperty, null);
        }

        private GameMenuMotion(Window menu, Grid layout, Border panel, GlassSurfaces glass, MotionPublisher motion, bool overlay = false)
        {
            this.menu = menu;
            this.layout = layout;
            this.panel = panel;
            this.glass = glass;
            this.motion = motion;
            shade = new Border { IsHitTestVisible = false };
            shade.SetResourceReference(Border.BackgroundProperty, DialogBackdrop.ShadeResource);
            Grid.SetColumnSpan(shade, Math.Max(1, layout.ColumnDefinitions.Count));
            Grid.SetRowSpan(shade, Math.Max(1, layout.RowDefinitions.Count));
            layout.Children.Insert(0, shade);
            transition = new OverlayMotion(motion, layout, FinishExit);

            if (overlay)
            {
                selection = new TaskCompletionSource<GameMenuEntry>(TaskCreationOptions.RunContinuationsAsynchronously);
                Dismiss = new ActionCommand(() => Exit(() => selection.TrySetResult(null), false));
                return;
            }

            // Run the native command after the exit so its modal can close before any follow-up window opens.
            foreach (var binding in menu.InputBindings.OfType<InputBinding>())
            {
                if (BindingOperations.GetBinding(binding, InputBinding.CommandProperty)?.Path?.Path != "CloseCommand" ||
                    binding.Command == null) continue;
                Dismiss = Dismiss ?? new AfterExitCommand(this, binding.Command);
                binding.Command = Dismiss;
            }
            menu.PreviewKeyDown += (sender, args) => { if (Closing) args.Handled = true; };
            menu.Closed += (sender, args) =>
            {
                afterExit = null;
                passThrough = null;
            };
        }

        // From the prepare callback: the menu stays hidden and, once its window is up, runs one of its rows instead.
        public void PassThrough(Action run) => passThrough = run;

        // From the prepare callback: the menu comes back from one of its follow-ups over a page that is still dimmed.
        public void Return() => returning = true;

        // The first frame is on screen and the entrance has started.
        public event Action Shown;

        public void WrapRows(ItemsControl items)
        {
            // Submenus swap the panel's contents while its window stays open.
            var screenshots = menu.TryFindResource(ScreenshotSourceMenu.ParentRowTemplate);
            var trailer = menu.TryFindResource(ManageTrailerMenu.ParentRowTemplate);
            foreach (var button in VisualTree.Descendants(items).OfType<ButtonBase>())
            {
                if (button.ContentTemplate != null &&
                    (ReferenceEquals(button.ContentTemplate, screenshots) || ReferenceEquals(button.ContentTemplate, trailer))) continue;
                if (button.Command != null && !(button.Command is AfterExitCommand))
                    button.SetCurrentValue(ButtonBase.CommandProperty, new AfterExitCommand(this, button.Command, keepShade: true));
            }
        }

        private void Exit(Action command, bool keepShade)
        {
            if (Closing || !menu.IsVisible) return;
            afterExit = command;
            transition.Hide(motion.Profile.GameMenuExit, keepShade);
            Follow(motion.Profile.GameMenuExit);
        }

        private void FinishExit()
        {
            if (selection != null)
            {
                // Hide the panel but keep the shade through the handoff to a follow-up.
                panel.Visibility = Visibility.Hidden;
                afterExit?.Invoke();
                return;
            }

            // OverlayMotion clears its clocks after this callback. Keep the final pose until the command runs.
            layout.Opacity = 0;
            layout.IsHitTestVisible = false;
            menu.Dispatcher.BeginInvoke(new Action(() =>
            {
                var command = afterExit;
                afterExit = null;
                if (command == null || !menu.IsVisible) return;
                command();
                if (menu.IsVisible)
                {
                    layout.ClearValue(UIElement.OpacityProperty);
                    layout.ClearValue(UIElement.IsHitTestVisibleProperty);
                    transition.Show(panel, y: Travel, shade: shade, duration: motion.Profile.GameMenu, shadeOpacity: 1);
                    Follow(motion.Profile.GameMenu);
                }
            }), DispatcherPriority.Input);
        }

        private void Follow(Duration duration)
        {
            if (motion.Profile.Slide) glass.Follow(duration.TimeSpan);
        }

        private sealed class AfterExitCommand : ICommand
        {
            private readonly GameMenuMotion owner;
            private readonly ICommand command;
            private readonly bool keepShade;
            private readonly GameMenuEntry entry;

            public AfterExitCommand(GameMenuMotion owner, ICommand command, bool keepShade = false, GameMenuEntry entry = null)
            {
                this.owner = owner;
                this.command = command;
                this.keepShade = keepShade;
                this.entry = entry;
            }

            public event EventHandler CanExecuteChanged
            {
                add => command.CanExecuteChanged += value;
                remove => command.CanExecuteChanged -= value;
            }

            public bool CanExecute(object parameter) => command.CanExecute(parameter);

            public void Execute(object parameter) => owner.Exit(() =>
            {
                if (entry != null) owner.selection.TrySetResult(entry);
                else if (command.CanExecute(parameter)) command.Execute(parameter);
            }, keepShade);
        }
    }
}
