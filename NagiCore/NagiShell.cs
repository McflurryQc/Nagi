using System;
using System.Windows;
using System.Windows.Threading;

namespace Nagi.Core
{
    public enum NagiScreen { Home, Library }

    // Which screen shows. Library is Playnite's own list: there the shell claims only View and Playnite keeps every
    // other button. The theme shows each screen through NagiHomeVisibility and NagiLibraryVisibility.
    public sealed class NagiShell
    {
        private readonly ResourceDictionary resources;
        private readonly HomeScreen home;
        private bool homeReady;

        public NagiShell(ResourceDictionary resources, InputRouter input, HomeScreen home)
        {
            this.resources = resources;
            this.home = home;
            input.Listen(Handle, button => Current == NagiScreen.Home || button == PadButton.View);
            Publish();
        }

        public NagiScreen Current { get; private set; } = NagiScreen.Library;

        public void Start(Window window)
        {
            homeReady = home.Attach(window);
            Show(homeReady ? NagiScreen.Home : NagiScreen.Library);
        }

        public void Show(NagiScreen screen)
        {
            if (screen == NagiScreen.Home && !homeReady) return;
            Current = screen;
            Publish();
            if (screen == NagiScreen.Home) home.Focus();
            else FocusLibrary();
        }

        private bool Handle(NagiInput input)
        {
            if (input.Action == NagiAction.SwitchScreen)
            {
                if (input.Kind == InputKind.Press) Show(Current == NagiScreen.Home ? NagiScreen.Library : NagiScreen.Home);
                return true;
            }

            return Current == NagiScreen.Home && home.Handle(input);
        }

        private void Publish()
        {
            resources["NagiHomeVisibility"] = Current == NagiScreen.Home ? Visibility.Visible : Visibility.Collapsed;
            resources["NagiLibraryVisibility"] = Current == NagiScreen.Library ? Visibility.Visible : Visibility.Collapsed;
        }

        private static void FocusLibrary()
        {
            var window = Application.Current.MainWindow;
            if (window == null) return;
            window.Dispatcher.BeginInvoke(new Action(() => VisualTree.Named<FrameworkElement>(window, "PART_ListGameItems")?.Focus()), DispatcherPriority.Loaded);
        }
    }
}
