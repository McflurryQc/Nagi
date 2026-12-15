using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed class GameMenuMotion
    {
        private static readonly ConditionalWeakTable<Window, GameMenuMotion> Menus = new ConditionalWeakTable<Window, GameMenuMotion>();
        private static readonly ConditionalWeakTable<Window, Border> NativeDimmers = new ConditionalWeakTable<Window, Border>();
        private const double Travel = 14;

        private readonly Grid layout;
        private readonly Border panel;
        private readonly Border shade;
        private readonly Window menu;
        private readonly MotionPublisher motion;
        private readonly GlassSurfaces glass;
        private readonly OverlayMotion transition;
        private Action afterExit;

        public bool Closing => afterExit != null;
        public ICommand Dismiss { get; }

        public static GameMenuMotion For(Window menu) => Menus.TryGetValue(menu, out var found) ? found : null;

        public static void Attach(Window menu, GlassSurfaces glass, MotionPublisher motion)
        {
            if (For(menu) != null || !(menu.FindName("GridMain") is Grid layout) ||
                !(menu.FindName("PART_ItemsHost") is ItemsControl items) ||
                !(menu.TryFindResource("GameMenuBorder") is Style style)) return;
            var panel = layout.Children.OfType<Border>().FirstOrDefault(border => ReferenceEquals(border.Style, style));
            if (panel == null) return;

            var animation = new GameMenuMotion(menu, layout, panel, glass, motion);
            Menus.Add(menu, animation);
            MuteNativeDimmer(menu.Owner);
            animation.WrapRows(items);
            animation.transition.Show(panel, y: Travel, shade: animation.shade, duration: motion.Profile.GameMenu);
            glass.TrackModalSurface(panel);
            animation.Follow(motion.Profile.GameMenu);
        }

        private static void MuteNativeDimmer(Window owner)
        {
            if (owner == null || NativeDimmers.TryGetValue(owner, out _) ||
                !(VisualTree.Named<Border>(owner, "BorderDim") is Border dimmer)) return;
            NativeDimmers.Add(owner, dimmer);
            MotionPublisher.Hold(dimmer, UIElement.OpacityProperty, 0d);
            dimmer.IsVisibleChanged += OnNativeDimmerVisibility;
        }

        private static void OnNativeDimmerVisibility(object sender, DependencyPropertyChangedEventArgs args)
        {
            var dimmer = (Border)sender;
            if (!dimmer.IsVisible) RestoreNativeDimmer(Window.GetWindow(dimmer));
        }

        // A menu action can open a second modal without the owner's native dimmer ever collapsing.
        public static void RestoreDimmerForFollowup(Window window, MotionPublisher motion)
        {
            var owner = window.Owner;
            if (owner == null || !NativeDimmers.TryGetValue(owner, out var dimmer) ||
                owner.OwnedWindows.OfType<Window>().Any(child => child.IsVisible && For(child) != null)) return;
            RestoreNativeDimmer(owner);
            motion.Reveal(dimmer, opacity: 0, duration: motion.Profile.GameMenu);
        }

        private static void RestoreNativeDimmer(Window owner)
        {
            if (owner == null || !NativeDimmers.TryGetValue(owner, out var dimmer)) return;
            NativeDimmers.Remove(owner);
            dimmer.IsVisibleChanged -= OnNativeDimmerVisibility;
            dimmer.BeginAnimation(UIElement.OpacityProperty, null);
        }

        private GameMenuMotion(Window menu, Grid layout, Border panel, GlassSurfaces glass, MotionPublisher motion)
        {
            this.menu = menu;
            this.layout = layout;
            this.panel = panel;
            this.glass = glass;
            this.motion = motion;
            shade = new Border { IsHitTestVisible = false };
            shade.SetResourceReference(Border.BackgroundProperty, "NagiScrimSoftBrush");
            Grid.SetColumnSpan(shade, Math.Max(1, layout.ColumnDefinitions.Count));
            Grid.SetRowSpan(shade, Math.Max(1, layout.RowDefinitions.Count));
            layout.Children.Insert(0, shade);
            transition = new OverlayMotion(motion, layout, FinishExit);

            // Run the native command after the exit so its modal can close before any follow-up window opens.
            foreach (var binding in menu.InputBindings.OfType<InputBinding>())
            {
                if (BindingOperations.GetBinding(binding, InputBinding.CommandProperty)?.Path?.Path != "CloseCommand" ||
                    binding.Command == null) continue;
                Dismiss = Dismiss ?? new AfterExitCommand(this, binding.Command);
                binding.Command = Dismiss;
            }
            menu.PreviewKeyDown += (sender, args) => { if (Closing) args.Handled = true; };
            menu.Closed += (sender, args) => afterExit = null;
        }

        public void WrapRows(ItemsControl items)
        {
            // Screenshot Source replaces the contents in place and keeps the game menu's window open.
            var inPlace = menu.TryFindResource("NagiScreenshotSourceMenuTemplate");
            foreach (var button in VisualTree.Descendants(items).OfType<ButtonBase>())
            {
                if (inPlace != null && ReferenceEquals(button.ContentTemplate, inPlace)) continue;
                if (button.Command != null && !(button.Command is AfterExitCommand))
                    button.SetCurrentValue(ButtonBase.CommandProperty, new AfterExitCommand(this, button.Command));
            }
        }

        private void Exit(Action command)
        {
            if (Closing || !menu.IsVisible) return;
            afterExit = command;
            transition.Hide(motion.Profile.GameMenuExit);
            Follow(motion.Profile.GameMenuExit);
        }

        private void FinishExit()
        {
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
                    transition.Show(panel, y: Travel, shade: shade, duration: motion.Profile.GameMenu);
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

            public AfterExitCommand(GameMenuMotion owner, ICommand command)
            {
                this.owner = owner;
                this.command = command;
            }

            public event EventHandler CanExecuteChanged
            {
                add => command.CanExecuteChanged += value;
                remove => command.CanExecuteChanged -= value;
            }

            public bool CanExecute(object parameter) => command.CanExecute(parameter);

            public void Execute(object parameter) => owner.Exit(() =>
            {
                if (command.CanExecute(parameter)) command.Execute(parameter);
            });
        }
    }
}
