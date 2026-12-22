using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Playnite.SDK;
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
        private readonly ICommand openSearch;
        private readonly ICommand toggleFilters;
        private readonly ICommand selectFilterPreset;
        private readonly ICommand closeGameStatus;
        private readonly IEnumerable entries;
        private readonly object gamesView;
        private readonly object viewSettings;
        private readonly PropertyInfo sortOrder;
        private readonly PropertyInfo sortDirection;
        internal LibraryUpdate LibraryUpdate { get; }
        private FrameworkElement gameStatus;
        private bool gameMenuPending;
        internal bool FilterPresetsPending { get; private set; }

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
            openSearch = type.GetProperty("OpenSearchCommand")?.GetValue(viewModel, null) as ICommand;
            toggleFilters = type.GetProperty("ToggleFiltersCommand")?.GetValue(viewModel, null) as ICommand;
            selectFilterPreset = type.GetProperty("SelectFilterPresetCommand")?.GetValue(viewModel, null) as ICommand;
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
                    if (e.PropertyName != "GameDetailsVisible") return;
                    if (DetailsOpen) DetailsOpened?.Invoke();
                    else
                    {
                        RequestedDetailsGame = null;
                        DetailsClosed?.Invoke();
                    }
                };
            }
        }

        public event Action DetailsClosed;
        internal event Action DetailsOpened;

        public event Action SortChanged;

        public event Action SearchClosed;

        // The game menu is modal: OpenGameMenu returns once it has closed.
        public event Action GameMenuClosed;

        internal Action<Guid> EditImages { get; set; }
        internal Action<Guid, Window> OpenScreenshotSource { get; set; }
        internal Action<Guid, Window> OpenManageTrailer { get; set; }
        internal Func<bool> CanOpenAchievements { get; set; }
        internal Action<Guid, Action> OpenAchievements { get; set; }
        internal bool GameMenuPending => gameMenuPending;
        internal InputRouter GameMenuInput { get; set; }

        public bool DetailsOpen => detailsVisible?.GetValue(viewModel, null) is bool open && open;

        internal Guid? RequestedDetailsGame { get; private set; }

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
            if (!DetailsOpen) return;
            var entry = selectedGame?.GetValue(viewModel, null);
            if (entry != null && toggleDetails?.CanExecute(entry) == true) toggleDetails.Execute(entry);
            else if (toggleDetails?.CanExecute(null) == true) toggleDetails.Execute(null);

            // If the selected game was removed, restore both of Playnite's view flags.
            if (!DetailsOpen || detailsVisible?.CanWrite != true) return;
            detailsVisible.SetValue(viewModel, false, null);
            var listVisible = viewModel.GetType().GetProperty("GameListVisible");
            if (listVisible?.CanWrite == true) listVisible.SetValue(viewModel, true, null);
        }

        public bool OpenDetails(Guid gameId)
        {
            var entry = SelectedGameId == gameId ? selectedGame.GetValue(viewModel, null) : Select(gameId);
            if (entry == null || toggleDetails == null || !toggleDetails.CanExecute(entry)) return false;
            RequestedDetailsGame = gameId;
            toggleDetails.Execute(entry);
            if (!DetailsOpen) RequestedDetailsGame = null;
            return true;
        }

        public void OpenSearch()
        {
            // Finish handling the opening press before Playnite's search enters its modal loop.
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (openSearch?.CanExecute(null) != true) return;
                openSearch.Execute(null);
                SearchClosed?.Invoke();
            }), DispatcherPriority.Background);
        }

        internal bool CanOpenFilters => toggleFilters?.CanExecute(null) == true;
        internal bool CanOpenFilterPresets => selectFilterPreset?.CanExecute(null) == true;

        internal void ToggleFilters()
        {
            if (CanOpenFilters) toggleFilters.Execute(null);
        }

        internal void OpenFilterPresets(Action closed)
        {
            if (FilterPresetsPending) return;
            FilterPresetsPending = true;
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (CanOpenFilterPresets && window.IsActive) selectFilterPreset.Execute(null);
                }
                finally
                {
                    FilterPresetsPending = false;
                    closed();
                }
            }), DispatcherPriority.Background);
        }

        public void OpenGameMenu(Guid gameId, Action afterClose)
        {
            if (gameMenuPending) return;
            gameMenuPending = true;
            // ShowDialog starts a nested dispatcher loop. Finish processing the opening press before entering it.
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var entry = Select(gameId);
                    if (entry == null || openGameMenu == null || !openGameMenu.CanExecute(null)) return;
                    Action afterMenu = null;
                    var restoreFocus = true;
                    Action requestEdit = EditImages == null ? (Action)null : () =>
                        afterMenu = () => EditImages?.Invoke(gameId);
                    Action InGameMenu(Action<Guid, Window> request)
                    {
                        if (request == null) return null;
                        return () =>
                        {
                            var menu = Application.Current.Windows.OfType<Window>()
                                .FirstOrDefault(candidate => candidate.IsActive && candidate.GetType().Name == "GameMenuWindow");
                            if (menu != null) request(gameId, menu);
                        };
                    }

                    var requestScreenshots = InGameMenu(OpenScreenshotSource);
                    var requestTrailer = InGameMenu(OpenManageTrailer);
                    Action requestAchievements = OpenAchievements == null || CanOpenAchievements?.Invoke() != true ? (Action)null : () =>
                    {
                        restoreFocus = false;
                        afterMenu = () => OpenAchievements(gameId, afterClose);
                    };

                    Func<object, IList, FrameworkElement, bool> extraRows = null;
                    if (requestEdit != null || requestAchievements != null || requestScreenshots != null || requestTrailer != null)
                        extraRows = (model, rows, resourceHost) => AddGameMenuRows(model, rows, resourceHost,
                            requestEdit, requestAchievements, requestScreenshots, requestTrailer);
                    var openPrepared = extraRows == null ? null : PrepareGameMenu(entry, extraRows);
                    FocusGameMenu(5, openPrepared == null ? extraRows : null);
                    if (openPrepared == null) openGameMenu.Execute(null);
                    else openPrepared();
                    GameMenuClosed?.Invoke();
                    if (restoreFocus) afterClose?.Invoke();
                    if (afterMenu != null) window.Dispatcher.BeginInvoke(afterMenu, DispatcherPriority.ContextIdle);
                }
                finally
                {
                    gameMenuPending = false;
                }
            }), DispatcherPriority.Background);
        }

        private Action PrepareGameMenu(object entry, Func<object, IList, FrameworkElement, bool> addRows)
        {
            try
            {
                var type = viewModel.GetType();
                var assembly = type.Assembly;
                // Prepare Playnite's ordinary menu view model before its window binds the rows.
                var modelType = assembly.GetType("Playnite.FullscreenApp.ViewModels.GameMenuViewModel");
                var factoryType = assembly.GetType("Playnite.FullscreenApp.Windows.GameMenuWindowFactory");
                var game = entry.GetType().GetProperty("Game")?.GetValue(entry) as Game;
                var editor = type.GetProperty("GamesEditor")?.GetValue(viewModel);
                if (modelType == null || factoryType == null || game == null || editor == null) return null;
                var factory = Activator.CreateInstance(factoryType);
                var model = Activator.CreateInstance(modelType, factory, viewModel, game, editor);
                var open = modelType.GetMethod("OpenView", Type.EmptyTypes);
                var rows = modelType.GetProperty("GameItems")?.GetValue(model) as IList;
                if (open == null || !addRows(model, rows, window)) return null;
                return () => open.Invoke(model, null);
            }
            catch (Exception error) when (error is ReflectionTypeLoadException || error is MissingMemberException ||
                error is TargetInvocationException || error is ArgumentException || error is MemberAccessException)
            {
                NagiLog.Info("Game menu: could not prepare the native menu (" + error.GetType().Name + ")");
                return null;
            }
        }

        private void FocusGameMenu(int tries, Func<object, IList, FrameworkElement, bool> addRows) => Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            var menu = Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w.GetType().Name == "GameMenuWindow" && w.IsVisible);
            if (menu == null)
            {
                if (tries > 0) FocusGameMenu(tries - 1, addRows);
                return;
            }

            if (!(menu.FindName("PART_ItemsHost") is ItemsControl items)) return;
            if (addRows != null && items.ItemsSource is IList rows && addRows(menu.DataContext, rows, menu))
            {
                CollectionViewSource.GetDefaultView(rows).Refresh();
                items.UpdateLayout();
            }
            GameMenuMotion.For(menu)?.WrapRows(items);
            AttachMenuInput(menu, items);
            void FocusFirst()
            {
                if (!menu.IsVisible || items.IsKeyboardFocusWithin) return;
                menu.UpdateLayout();
                var first = MenuRows(items).FirstOrDefault();
                if (first == null) return;
                FocusManager.SetFocusedElement(menu, first);
                Keyboard.Focus(first);
            }
            menu.Activated += (s, e) => FocusFirst();
            menu.Dispatcher.BeginInvoke(new Action(FocusFirst), DispatcherPriority.ContextIdle);
        }), DispatcherPriority.ApplicationIdle);

        private static IEnumerable<ButtonBase> MenuRows(ItemsControl items) =>
            VisualTree.Descendants(items).OfType<ButtonBase>()
                .Where(button => button.IsVisible && button.IsEnabled && button.Focusable && button.Command != null);

        private void AttachMenuInput(Window menu, ItemsControl items)
        {
            var input = GameMenuInput;
            if (input == null) return;
            var animation = GameMenuMotion.For(menu);
            var close = animation?.Dismiss ?? menu.DataContext?.GetType().GetProperty("CloseCommand")?.GetValue(menu.DataContext) as ICommand;
            input.Forget();
            input.InputWindow = menu;
            var subscription = input.Listen(press =>
            {
                if (!menu.IsActive) return false;
                if (press.Kind == InputKind.Release || animation?.Closing == true) return true;

                var rows = MenuRows(items).ToList();
                var index = rows.FindIndex(button => button.IsKeyboardFocusWithin);
                if (index < 0) index = rows.IndexOf(FocusManager.GetFocusedElement(menu) as ButtonBase);
                switch (press.Button)
                {
                    case PadButton.Up:
                        if (rows.Count > 0) Keyboard.Focus(rows[index < 0 ? 0 : Math.Max(0, index - 1)]);
                        break;
                    case PadButton.Down:
                        if (rows.Count > 0) Keyboard.Focus(rows[Math.Min(rows.Count - 1, index + 1)]);
                        break;
                    case PadButton.A when press.Kind == InputKind.Press:
                        if (index >= 0)
                        {
                            var row = rows[index];
                            menu.Dispatcher.BeginInvoke(new Action(() =>
                            {
                                if (menu.IsActive && row.Command.CanExecute(row.CommandParameter))
                                    row.Command.Execute(row.CommandParameter);
                            }), DispatcherPriority.Input);
                        }
                        else if (rows.Count > 0) Keyboard.Focus(rows[0]);
                        break;
                    case PadButton.B when press.Kind == InputKind.Press:
                        menu.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!menu.IsActive) return;
                            if (close != null && close.CanExecute(null)) close.Execute(null);
                            else menu.Close();
                        }), DispatcherPriority.Input);
                        break;
                }
                return true;
            }, _ => menu.IsActive);
            menu.Closed += (s, e) =>
            {
                subscription.Dispose();
                if (input.InputWindow == menu) input.InputWindow = null;
                input.Forget();
            };
        }

        internal static bool AddGameMenuRows(object model, IList rows, FrameworkElement resourceHost,
            Action requestEdit, Action requestAchievements, Action requestScreenshots = null, Action requestTrailer = null)
        {
            if (rows == null || rows.Count == 0 || rows.IsReadOnly || rows.IsFixedSize) return false;
            var close = model?.GetType().GetProperty("CloseCommand")?.GetValue(model) as ICommand;
            if (close == null) return false;
            var rowType = rows[0].GetType();
            var template = rowType.GetProperty("Template");

            int FindRow(string key)
            {
                var target = resourceHost.TryFindResource(key);
                if (target == null) return -1;
                for (var i = 0; i < rows.Count; i++)
                    if (ReferenceEquals(template?.GetValue(rows[i]), target)) return i;
                return -1;
            }

            bool Insert(string label, string key, Action request, int position, bool closeMenu = true)
            {
                try
                {
                    var command = new RelayCommand(() =>
                    {
                        request();
                        if (closeMenu) close.Execute(null);
                    });
                    var row = Activator.CreateInstance(rowType, command, label);
                    template?.SetValue(row, resourceHost.TryFindResource(key));
                    rows.Insert(position, row);
                    return true;
                }
                catch (Exception error)
                {
                    NagiLog.Info("Game menu: could not add " + key + " (" + error.GetType().Name + ")");
                    return false;
                }
            }

            var added = false;
            if (requestAchievements != null)
            {
                var play = FindRow("GameMenuPlayButtonTemplate");
                if (play < 0) play = FindRow("GameMenuInstallButtonTemplate");
                if (play >= 0)
                    added = Insert(Words.Say("NagiCoreTextAchievements"), "NagiGameMenuAchievementsTemplate", requestAchievements, play + 1);
            }

            if (requestEdit != null || requestScreenshots != null || requestTrailer != null)
            {
                var fields = FindRow("GameMenuSetFieldsTemplate");
                var extensions = FindRow("GameMenuExtensionsTemplate");
                var position = fields >= 0 ? fields + 1 : extensions >= 0 ? extensions : rows.Count;
                if (requestEdit != null && Insert(Words.Say("NagiCoreTextEditImages"), "NagiEditImagesMenuTemplate", requestEdit, position))
                {
                    added = true;
                    position++;
                }
                if (requestScreenshots != null && Insert(Words.Say("NagiCoreTextScreenshotSource"), ScreenshotSourceMenu.ParentRowTemplate, requestScreenshots, position, false))
                {
                    added = true;
                    position++;
                }
                if (requestTrailer != null)
                    added |= Insert(Words.Say("NagiCoreTextManageTrailer"), ManageTrailerMenu.ParentRowTemplate, requestTrailer, position, false);
            }

            return added;
        }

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
