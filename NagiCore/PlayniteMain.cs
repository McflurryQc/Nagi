using System;
using System.Collections;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    // Playnite's fullscreen view model, reached by reflection: Home opens Playnite's own details view and game menu for
    // its game by selecting it there first. Library sorts its list and the Quick menu can switch to desktop mode.
    public sealed class PlayniteMain
    {
        private readonly Window window;
        private readonly object viewModel;
        private readonly PropertyInfo selectedGame;
        private readonly PropertyInfo detailsVisible;
        private readonly ICommand toggleDetails;
        private readonly ICommand openGameMenu;
        private readonly ICommand closeGameStatus;
        private readonly IEnumerable entries;
        private readonly object gamesView;
        private readonly object viewSettings;
        private readonly PropertyInfo sortOrder;
        private readonly PropertyInfo sortDirection;
        internal LibraryUpdate LibraryUpdate { get; }
        private FrameworkElement gameStatus;

        private PlayniteMain(Window window, object viewModel)
        {
            this.window = window;
            LibraryUpdate = LibraryUpdate.Find(viewModel);
            this.viewModel = viewModel;
            var type = viewModel.GetType();
            selectedGame = type.GetProperty("SelectedGame");
            detailsVisible = type.GetProperty("GameDetailsVisible");
            toggleDetails = type.GetProperty("ToggleGameDetailsCommand")?.GetValue(viewModel, null) as ICommand;
            openGameMenu = type.GetProperty("OpenGameMenuCommand")?.GetValue(viewModel, null) as ICommand;
            closeGameStatus = type.GetProperty("CloseGameStatusCommand")?.GetValue(viewModel, null) as ICommand;
            gamesView = type.GetProperty("GamesView")?.GetValue(viewModel, null);
            entries = gamesView?.GetType().GetProperty("Items")?.GetValue(gamesView, null) as IEnumerable;
            Games = gamesView?.GetType().GetProperty("CollectionView")?.GetValue(gamesView, null) as ListCollectionView;
            var appSettings = type.GetProperty("AppSettings")?.GetValue(viewModel, null);
            var fullscreen = appSettings?.GetType().GetProperty("Fullscreen")?.GetValue(appSettings, null);
            viewSettings = fullscreen?.GetType().GetProperty("ViewSettings")?.GetValue(fullscreen, null);
            sortOrder = viewSettings?.GetType().GetProperty("SortingOrder");
            sortDirection = viewSettings?.GetType().GetProperty("SortingOrderDirection");
            if (viewSettings is INotifyPropertyChanged sorting)
            {
                sorting.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == "SortingOrder" || e.PropertyName == "SortingOrderDirection") SortChanged?.Invoke();
                };
            }
            if (viewModel is INotifyPropertyChanged notifying)
            {
                notifying.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == "GameDetailsVisible" && !DetailsOpen) DetailsClosed?.Invoke();
                };
            }
        }

        public event Action DetailsClosed;

        public event Action SortChanged;

        // The game menu is modal: OpenGameMenu returns once it has closed.
        public event Action GameMenuClosed;

        public bool DetailsOpen => detailsVisible?.GetValue(viewModel, null) is bool open && open;

        public bool CanOpenDetails => toggleDetails != null && entries != null && selectedGame != null;

        // Playnite's "game is running" view over the whole main window. Its view model's GameStatusVisible stays true after
        // the view is closed while the game runs, so the element itself says whether it shows.
        public bool GameStatusOpen
        {
            get
            {
                if (gameStatus == null) gameStatus = VisualTree.Named<FrameworkElement>(window, "PART_ElemGameStatus");
                return gameStatus != null && gameStatus.IsVisible;
            }
        }

        public bool CanCloseRunningView => closeGameStatus != null;

        // Hides the view with the game still running; Playnite then focuses its game list.
        public void CloseRunningView()
        {
            if (closeGameStatus != null && closeGameStatus.CanExecute(null)) closeGameStatus.Execute(null);
        }

        // The game Playnite's details view shows: the one Home selected for it, or Library's focused cover.
        public Guid? SelectedGameId
        {
            get
            {
                var entry = selectedGame?.GetValue(viewModel, null);
                return entry?.GetType().GetProperty("Id")?.GetValue(entry, null) as Guid?;
            }
        }

        // Playnite's list of games as shown: filtered and sorted.
        public ListCollectionView Games { get; }

        public bool ReadSort(out SortOrder order, out SortOrderDirection direction)
        {
            order = SortOrder.Name;
            direction = SortOrderDirection.Ascending;
            var orderValue = sortOrder?.GetValue(viewSettings, null);
            var directionValue = sortDirection?.GetValue(viewSettings, null);
            return orderValue != null && directionValue != null
                && Enum.TryParse(orderValue.ToString(), out order) && Enum.TryParse(directionValue.ToString(), out direction);
        }

        public bool SetSort(SortOrder order, SortOrderDirection direction)
        {
            if (sortOrder == null || sortDirection == null) return false;
            sortOrder.SetValue(viewSettings, Enum.Parse(sortOrder.PropertyType, order.ToString()), null);
            sortDirection.SetValue(viewSettings, Enum.Parse(sortDirection.PropertyType, direction.ToString()), null);
            return true;
        }

        // Playnite sorts its list again from its view settings, which drops a custom sort.
        public void RefreshGames() =>
            gamesView?.GetType().GetMethod("RefreshView", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null)
                ?.Invoke(gamesView, null);

        public static PlayniteMain For(Window window)
        {
            var viewModel = window?.DataContext;
            if (viewModel == null) return null;
            var main = new PlayniteMain(window, viewModel);
            var missing = new[] { main.selectedGame == null ? "SelectedGame" : null, main.toggleDetails == null ? "ToggleGameDetailsCommand" : null,
                main.openGameMenu == null ? "OpenGameMenuCommand" : null, main.entries == null ? "GamesView" : null }.Where(n => n != null).ToList();
            if (missing.Count > 0) NagiLog.Info("Playnite: its fullscreen view has no " + string.Join(", ", missing) + "; Details and Game settings stay off");
            return main;
        }

        internal static void Restart()
        {
            try
            {
                var app = PlayniteSettingsSource.Application;
                var type = app?.GetType();
                var restart = type?.GetMethod("Restart", new[] { typeof(bool) });
                if (restart != null)
                {
                    restart.Invoke(app, new object[] { true });
                    return;
                }
                restart = type?.GetMethod("Restart", Type.EmptyTypes);
                if (restart != null)
                {
                    restart.Invoke(app, null);
                    return;
                }
                var withOptions = type?.GetMethods().Where(m => m.Name == "Restart").FirstOrDefault(m =>
                {
                    var p = m.GetParameters();
                    return (p.Length == 1 || p.Length == 2 && p[1].ParameterType == typeof(bool)) && p[0].ParameterType.Name == "CmdLineOptions";
                });
                if (withOptions != null)
                {
                    var parameters = withOptions.GetParameters();
                    var options = Activator.CreateInstance(parameters[0].ParameterType);
                    withOptions.Invoke(app, parameters.Length == 1 ? new[] { options } : new[] { options, true });
                    return;
                }
            }
            catch (Exception e) { NagiLog.Error("Playnite: native restart failed", e); }

            try
            {
                var exe = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Playnite.FullscreenApp.exe");
                if (!System.IO.File.Exists(exe)) { NagiLog.Info("Playnite: fullscreen executable missing"); return; }
                var id = System.Diagnostics.Process.GetCurrentProcess().Id;
                var script = "Wait-Process -Id " + id + " -ErrorAction SilentlyContinue\n& '" + exe.Replace("'", "''") + "'";
                var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe",
                    "-NoProfile -NonInteractive -EncodedCommand " + encoded) { UseShellExecute = false, CreateNoWindow = true });
                Quit();
            }
            catch (Exception e) { NagiLog.Error("Playnite: fullscreen restart failed", e); }
        }

        public bool SwitchToDesktop()
        {
            var method = viewModel.GetType().GetMethod("SwitchToDesktopMode", Type.EmptyTypes);
            if (method == null) return false;
            method.Invoke(viewModel, null);
            return true;
        }

        // Playnite's own exit, which saves its settings first; WPF's shutdown is the fallback.
        public static void Quit()
        {
            var type = Type.GetType("Playnite.PlayniteApplication, Playnite");
            var current = type?.GetProperty("Current", BindingFlags.Public | BindingFlags.Static)?.GetValue(null, null);
            var quit = type?.GetMethod("Quit", new[] { typeof(bool) });
            if (current != null && quit != null) quit.Invoke(current, new object[] { true });
            else
            {
                NagiLog.Info("Playnite: its Quit was not found; closing the application");
                Application.Current?.Shutdown();
            }
        }

        public void CloseDetails()
        {
            if (DetailsOpen && detailsVisible?.CanWrite == true) detailsVisible.SetValue(viewModel, false, null);
        }

        public bool OpenDetails(Guid gameId)
        {
            var entry = Select(gameId);
            if (entry == null || toggleDetails == null || !toggleDetails.CanExecute(entry)) return false;
            toggleDetails.Execute(entry);
            return true;
        }

        public bool OpenGameMenu(Guid gameId)
        {
            if (Select(gameId) == null || openGameMenu == null || !openGameMenu.CanExecute(null)) return false;
            FocusGameMenu(5);
            openGameMenu.Execute(null);
            GameMenuClosed?.Invoke();
            return true;
        }

        // The game menu is modal and opens while Nagi is still handling the button press, so it comes up with the
        // window itself focused and no row lit; its first row takes focus once it shows.
        private static void FocusGameMenu(int tries) => Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            var menu = Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w.GetType().Name == "GameMenuWindow" && w.IsVisible);
            if (menu == null)
            {
                if (tries > 0) FocusGameMenu(tries - 1);
                return;
            }

            if (Keyboard.FocusedElement is DependencyObject focused && !(focused is Window) && Window.GetWindow(focused) == menu) return;
            menu.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }), DispatcherPriority.ApplicationIdle);

        private object Select(Guid gameId)
        {
            if (entries == null || selectedGame == null) return null;
            var entry = entries.Cast<object>().FirstOrDefault(e => e.GetType().GetProperty("Id")?.GetValue(e, null) is Guid id && id == gameId);
            if (entry == null)
            {
                NagiLog.Info("Playnite: no entry for game " + gameId);
                return null;
            }

            selectedGame.SetValue(viewModel, entry, null);
            return entry;
        }
    }
}
