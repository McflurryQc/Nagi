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
using System.Windows.Media;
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
        // The game whose menu window is loading, while its rows are complete before the window binds them.
        private Guid gameMenuLoadingId;
        // Coming back to Game settings: the row to start on, and the Edit fields field whose list opens straight away.
        private GameMenuRow gameMenuFocus;
        private string gameMenuThroughField;
        private bool gameMenuPassing;
        private GameMenuEntry nativeSelection;
        // The row A last opened, which may be what closed the window. B in the menu clears it.
        private GameMenuRow gameMenuChoice;
        private Border heldDim;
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
            // Passing through to Edit fields, Playnite's own dimmer takes over once the field list opens.
            NativeFullscreenDialogs.PlayniteWindowLoaded += opened =>
            {
                if (opened.GetType().Name != "GameMenuWindow") ReleaseDim();
            };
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

        public event Action GameMenuClosed;

        // A request to open Game settings was taken, by a press or by coming back from one of its follow-ups.
        internal event Action GameMenuOpening;

        internal Grid GameMenuHost { get; set; }

        // The game, then what to run once the picker has closed.
        internal Action<Guid, Action> EditImages { get; set; }
        internal Action<Guid, Window> OpenScreenshotSource { get; set; }
        internal Action<Guid, Window> OpenManageTrailer { get; set; }
        internal Func<bool> CanOpenAchievements { get; set; }
        internal Action<Guid, Action> OpenAchievements { get; set; }
        internal GameMenuServices GameMenuServices { get; set; }
        internal bool GameMenuPending => gameMenuPending || heldDim != null;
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

        public void OpenGameMenu(Guid gameId, Action afterClose) => OpenGameMenu(gameId, afterClose, null, null);

        // focus is the row to start on when coming back to Game settings. With field, the menu is never shown and Edit
        // fields opens at once on that field, which is how B on a field's picker goes back to the field list.
        private void OpenGameMenu(Guid gameId, Action afterClose, GameMenuRow focus, string field)
        {
            if (gameMenuPending)
            {
                ReleaseDim();
                return;
            }
            gameMenuPending = true;
            GameMenuOpening?.Invoke();
            // Finish processing the opening press before changing focus or entering a modal loop.
            window.Dispatcher.BeginInvoke(new Action(async () =>
            {
                var editFields = new EditFieldsWatch(field);
                try
                {
                    gameMenuFocus = focus;
                    gameMenuThroughField = field;
                    gameMenuPassing = false;
                    gameMenuChoice = null;
                    // A recommendation can be outside the current filter. Keep the native Library selection intact.
                    var nested = DetailsOpen && SelectedGameId != gameId;
                    var entry = nested ? null : SelectedGameId == gameId ? selectedGame.GetValue(viewModel) : Select(gameId);
                    var game = nested ? GameMenuServices?.Api.Database.Games.Get(gameId)
                        : entry?.GetType().GetProperty("Game")?.GetValue(entry) as Game;
                    if (nested ? game == null || game.Hidden : entry == null || openGameMenu == null || !openGameMenu.CanExecute(null))
                    {
                        // Coming back failed, so the screen takes focus back as it would have.
                        ReleaseDim();
                        if (focus != null) afterClose?.Invoke();
                        return;
                    }
                    Action afterMenu = null;
                    Action openCollections = null;
                    var restoreFocus = true;
                    var editRow = new GameMenuRow(GameMenuRole.EditImages, Words.Say("NagiCoreTextEditImages"));
                    Action requestEdit = EditImages == null ? (Action)null : () =>
                        afterMenu = () => EditImages?.Invoke(gameId, () => ComeBack(gameId, afterClose, editRow));
                    Action InGameMenu(Action<Guid, Window> request)
                    {
                        if (request == null) return null;
                        return () =>
                        {
                            var menu = GameSettingsLayout.For(window) != null ? window : Application.Current.Windows.OfType<Window>()
                                .FirstOrDefault(candidate => candidate.IsActive && candidate.GetType().Name == "GameMenuWindow");
                            if (menu != null) request(gameId, menu);
                        };
                    }

                    // Hand off after both the native dialog and the in-window overlay release input.
                    if (GameMenuServices?.ManageCollections != null)
                    {
                        GameMenuServices.RequestCollections = () =>
                        {
                            restoreFocus = false;
                            var row = new GameMenuRow(GameMenuRole.ManageCollections, null);
                            openCollections = () => GameMenuServices.ManageCollections(() =>
                            {
                                if (GameMenuServices.Api.Database.Games.Get(gameId) == null) afterClose?.Invoke();
                                else ComeBack(gameId, afterClose, row);
                            });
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
                        extraRows = (model, list, resourceHost) => AddGameMenuRows(model, list, resourceHost,
                            requestEdit, requestAchievements, requestScreenshots, requestTrailer);
                    IList rows = null;
                    var openPrepared = extraRows == null ? null : PrepareGameMenu(game, extraRows, out rows);
                    if (nested && openPrepared == null)
                    {
                        ReleaseDim();
                        afterClose?.Invoke();
                        return;
                    }
                    var overlay = openPrepared != null && !DetailsOpen && field == null && GameMenuServices != null && GameMenuInput != null
                        ? GameMenuMotion.OpenOverlay(window, GameMenuHost, rows, gameId, GameMenuServices, focus, heldDim != null)
                        : null;
                    if (overlay != null)
                    {
                        ReleaseDim();
                        GameMenuServices.MenuHints(true);
                        var subscription = AttachMenuInput(window, null);
                        GameMenuEntry selected;
                        try
                        {
                            selected = await overlay.Selection;
                        }
                        finally
                        {
                            subscription.Dispose();
                            overlay.DetachOverlay();
                            GameMenuServices.MenuHints(false);
                        }

                        gameMenuChoice = selected == null ? null : new GameMenuRow(selected.Role, selected.Label);
                        if (selected?.Role == GameMenuRole.EditImages) requestEdit();
                        else if (selected?.Role == GameMenuRole.Achievements) requestAchievements();
                        else if (selected?.Role == GameMenuRole.MusicInfoCard)
                            afterMenu = () => selected.RowCommand.Execute(selected.CommandParameter);
                        else if (selected != null)
                        {
                            HoldDim();
                            nativeSelection = selected;
                            NativeFullscreenDialogs.PlayniteWindowLoaded += editFields.Loaded;
                            try { openPrepared(); }
                            finally { ReleaseDim(); }
                        }
                    }
                    else
                    {
                        if (openPrepared != null || extraRows == null || field != null) gameMenuLoadingId = gameId;
                        FocusGameMenu(5, gameId, openPrepared == null ? extraRows : null);
                        NativeFullscreenDialogs.PlayniteWindowLoaded += editFields.Loaded;
                        if (openPrepared == null) openGameMenu.Execute(null);
                        else openPrepared();
                    }
                    GameMenuClosed?.Invoke();

                    // Playnite runs a follow-up such as Edit fields within the menu's command, so by now it is over.
                    var choice = gameMenuChoice;
                    var back = choice != null && choice.Role != GameMenuRole.EditImages &&
                        GameMenuReturns.Reopens(choice.Role) && GameMenuServices?.Api.Database.Games.Get(gameId) != null;
                    if (back) ComeBack(gameId, afterClose, choice, choice.Role == GameMenuRole.EditFields ? editFields.PickerField : null);
                    else if (restoreFocus) afterClose?.Invoke();
                    // Claim input before gameMenuPending clears. Waiting for ContextIdle lets a second A launch the game.
                    if (openCollections != null) openCollections();
                    else if (afterMenu != null) _ = window.Dispatcher.BeginInvoke(afterMenu, DispatcherPriority.ContextIdle);
                }
                finally
                {
                    if (GameMenuServices != null) GameMenuServices.RequestCollections = null;
                    NativeFullscreenDialogs.PlayniteWindowLoaded -= editFields.Loaded;
                    nativeSelection = null;
                    gameMenuPending = false;
                    gameMenuLoadingId = Guid.Empty;
                    gameMenuFocus = null;
                    gameMenuThroughField = null;
                    gameMenuPassing = false;
                    gameMenuChoice = null;
                }
            }), DispatcherPriority.Background);
        }

        // Once no other window is open: an action picked in Extensions can leave its add-on's window open, and then
        // Game settings waits until Playnite's window is in front again.
        private void ComeBack(Guid gameId, Action afterClose, GameMenuRow row, string field = null)
        {
            void Open() => OpenGameMenu(gameId, afterClose, row, field);
            // Playnite's window is not active again yet as a modal closes, so look for a window still open instead.
            var otherOpen = Application.Current.Windows.OfType<Window>()
                .Any(other => !ReferenceEquals(other, window) && other.IsVisible && other.GetType().Name != "GameMenuWindow");
            // Some add-ons keep an offscreen window visible. If Playnite is already active
            // there will be no further activation to bring Game settings back.
            if (window.IsActive || !otherOpen)
            {
                HoldDim();
                window.Dispatcher.BeginInvoke(new Action(Open), DispatcherPriority.ContextIdle);
                return;
            }
            EventHandler activated = null;
            activated = (sender, args) =>
            {
                window.Activated -= activated;
                window.Dispatcher.BeginInvoke(new Action(Open), DispatcherPriority.ContextIdle);
            };
            window.Activated += activated;
        }

        // Between a follow-up closing and Game settings coming back, Playnite's own dimmer has gone and the menu's window
        // is not up yet. The page stays dimmed through that gap, as it does between two of Playnite's windows.
        private void HoldDim()
        {
            if (heldDim != null) return;
            // The theme's main view sits inside wrappers such as a Viewbox: the dim goes in its first panel.
            var node = window.Content;
            for (var depth = 0; depth < 8 && !(node is Panel); depth++)
                node = (node as Decorator)?.Child ?? (node as ContentControl)?.Content ??
                    (node is FrameworkElement element && VisualTreeHelper.GetChildrenCount(element) == 1 ? VisualTreeHelper.GetChild(element, 0) : null);
            var root = node as Panel;
            if (root == null)
            {
                NagiLog.Info("Game menu: the main window has no panel to hold the dim");
                return;
            }
            heldDim = new Border { IsHitTestVisible = false, Focusable = false };
            heldDim.SetResourceReference(Border.BackgroundProperty, DialogBackdrop.ShadeResource);
            if (root is Grid grid)
            {
                Grid.SetRowSpan(heldDim, Math.Max(1, grid.RowDefinitions.Count));
                Grid.SetColumnSpan(heldDim, Math.Max(1, grid.ColumnDefinitions.Count));
            }
            Panel.SetZIndex(heldDim, int.MaxValue);
            root.Children.Add(heldDim);
        }

        private void ReleaseDim()
        {
            if (heldDim == null) return;
            (heldDim.Parent as Panel)?.Children.Remove(heldDim);
            heldDim = null;
        }

        // Edit fields is one of Playnite's commands: its field list, then the chosen field's picker. Knowing whether the
        // picker opened tells B on the picker from B on the list. Both are Playnite's selection windows.
        private sealed class EditFieldsWatch
        {
            private readonly string focusField;
            private int lists;
            private string listedField;

            public EditFieldsWatch(string focusField) => this.focusField = focusField;

            // The field whose picker opened, to go back to the field list on it.
            public string PickerField { get; private set; }

            public void Loaded(Window opened)
            {
                var name = opened.GetType().Name;
                if (name != "SingleItemSelectionWindow" && name != "MultiItemSelectionWindow") return;
                lists++;
                if (lists == 2) PickerField = listedField;
                if (lists != 1) return;
                if (focusField != null) FocusItem(opened, focusField);
                opened.Closing += (sender, args) => listedField = ItemName(Keyboard.FocusedElement as ButtonBase);
            }

            private static string ItemName(ButtonBase item) =>
                item?.Content as string ?? item?.DataContext?.GetType().GetProperty("Name")?.GetValue(item.DataContext) as string;

            // After Playnite's own first focus.
            private static void FocusItem(Window list, string field) => list.Dispatcher.BeginInvoke(new Action(() =>
            {
                var item = VisualTree.Descendants(list).OfType<ButtonBase>()
                    .FirstOrDefault(button => button.IsVisible && button.Focusable && ItemName(button) == field);
                if (item == null) return;
                FocusManager.SetFocusedElement(list, item);
                Keyboard.Focus(item);
                item.BringIntoView();
            }), DispatcherPriority.ContextIdle);
        }

        private Action PrepareGameMenu(Game game, Func<object, IList, FrameworkElement, bool> addRows, out IList rows)
        {
            rows = null;
            try
            {
                var type = viewModel.GetType();
                var assembly = type.Assembly;
                // Prepare Playnite's ordinary menu view model before its window binds the rows.
                var modelType = assembly.GetType("Playnite.FullscreenApp.ViewModels.GameMenuViewModel");
                var factoryType = assembly.GetType("Playnite.FullscreenApp.Windows.GameMenuWindowFactory");
                var editor = type.GetProperty("GamesEditor")?.GetValue(viewModel);
                if (modelType == null || factoryType == null || game == null || editor == null) return null;
                var factory = Activator.CreateInstance(factoryType);
                var model = Activator.CreateInstance(modelType, factory, viewModel, game, editor);
                var open = modelType.GetMethod("OpenView", Type.EmptyTypes);
                rows = modelType.GetProperty("GameItems")?.GetValue(model) as IList;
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

        // From the menu window's Loaded handler: the grouped layout goes in before the first frame and the entrance.
        internal void ShowGameMenuLayout(Window menu, ItemsControl items)
        {
            var gameId = gameMenuLoadingId;
            gameMenuLoadingId = Guid.Empty;
            if (!gameMenuPending) return;
            if (nativeSelection != null)
            {
                var selected = nativeSelection;
                nativeSelection = null;
                PassToCommand(menu, selected.RowCommand, selected.CommandParameter);
                return;
            }
            if (gameId != Guid.Empty && gameMenuThroughField != null && PassToEditFields(menu, items)) return;
            gameMenuThroughField = null;
            // Coming back, the entrance takes over the held dim, even when the layout itself is built later.
            var motion = GameMenuMotion.For(menu);
            if (motion != null && heldDim != null)
            {
                motion.Return();
                motion.Shown += ReleaseDim;
                menu.Closed += (sender, args) => ReleaseDim();
            }
            if (gameId != Guid.Empty && GameMenuServices != null) GameSettingsLayout.Show(menu, items, gameId, GameMenuServices, gameMenuFocus);
        }

        // Back from a field's picker: the menu stays hidden and Playnite's Edit fields command runs as its window opens.
        private bool PassToEditFields(Window menu, ItemsControl items)
        {
            var key = menu.TryFindResource("GameMenuSetFieldsTemplate");
            var row = key == null ? null : (items.ItemsSource as IEnumerable)?.Cast<object>()
                .FirstOrDefault(candidate => ReferenceEquals(candidate.GetType().GetProperty("Template")?.GetValue(candidate), key));
            var command = row?.GetType().GetProperty("Command")?.GetValue(row) as ICommand;
            var parameter = row?.GetType().GetProperty("CommandParameter")?.GetValue(row);
            if (command == null) return false;
            gameMenuChoice = new GameMenuRow(GameMenuRole.EditFields, null);
            PassToCommand(menu, command, parameter);
            return true;
        }

        private void PassToCommand(Window menu, ICommand command, object parameter)
        {
            gameMenuPassing = true;
            GameMenuMotion.For(menu).PassThrough(() =>
            {
                // A disabled command must not leave the hidden native menu open.
                if (command.CanExecute(parameter)) command.Execute(parameter);
                else menu.Close();
            });
        }

        private void FocusGameMenu(int tries, Guid gameId, Func<object, IList, FrameworkElement, bool> addRows) => Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            var menu = Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w.GetType().Name == "GameMenuWindow" && w.IsVisible);
            if (menu == null)
            {
                if (tries > 0) FocusGameMenu(tries - 1, gameId, addRows);
                return;
            }

            // Without Nagi Core's entrance nothing takes the held dim over, and the menu is showing by now.
            if (GameMenuMotion.For(menu) == null) ReleaseDim();
            if (!(menu.FindName("PART_ItemsHost") is ItemsControl items)) return;
            // Hidden native menus take no presses and need no layout.
            if (gameMenuPassing) return;
            if (addRows != null && items.ItemsSource is IList rows && addRows(menu.DataContext, rows, menu))
            {
                CollectionViewSource.GetDefaultView(rows).Refresh();
                items.UpdateLayout();
            }
            GameMenuMotion.For(menu)?.WrapRows(items);
            if (GameMenuServices != null)
            {
                items.UpdateLayout();
                GameSettingsLayout.Show(menu, items, gameId, GameMenuServices, gameMenuFocus);
            }
            var subscription = AttachMenuInput(menu, items);
            menu.Closed += (s, e) =>
            {
                subscription?.Dispose();
                if (GameMenuInput?.InputWindow == menu) GameMenuInput.InputWindow = null;
                GameMenuInput?.Forget();
            };
            var focus = gameMenuFocus;
            void FocusFirst()
            {
                var layout = GameSettingsLayout.For(menu);
                if (layout?.IsShown == true)
                {
                    if (!menu.IsVisible || layout.Buttons.Any(button => button.IsKeyboardFocusWithin)) return;
                    menu.UpdateLayout();
                    layout.FocusFirst();
                    return;
                }
                if (!menu.IsVisible || items.IsKeyboardFocusWithin) return;
                menu.UpdateLayout();
                var shown = MenuRows(items).ToList();
                var first = shown.FirstOrDefault(row => focus != null && Matches(focus, RowOf(menu, row))) ?? shown.FirstOrDefault();
                if (first == null) return;
                FocusManager.SetFocusedElement(menu, first);
                Keyboard.Focus(first);
            }
            menu.Activated += (s, e) => FocusFirst();
            menu.Dispatcher.BeginInvoke(new Action(FocusFirst), DispatcherPriority.ContextIdle);
        }), DispatcherPriority.ApplicationIdle);

        // The row a button opens, in the grouped layout or in Playnite's own list.
        private static GameMenuRow RowOf(Window menu, ButtonBase button)
        {
            var grouped = GameSettingsLayout.RowOf(button);
            if (grouped != null || button == null) return grouped;
            var item = button.DataContext;
            var template = item?.GetType().GetProperty("Template")?.GetValue(item) ?? button.ContentTemplate;
            var key = template == null ? null : GameMenuRoles.TemplateKeys.FirstOrDefault(candidate => ReferenceEquals(menu.TryFindResource(candidate), template));
            var label = item?.GetType().GetProperty("Title")?.GetValue(item) as string;
            return new GameMenuRow(GameMenuRoles.Of(key), label);
        }

        private static bool Matches(GameMenuRow wanted, GameMenuRow row) => row != null && wanted.Matches(row.Role, row.Label);

        private static IEnumerable<ButtonBase> MenuRows(ItemsControl items) =>
            VisualTree.Descendants(items).OfType<ButtonBase>()
                .Where(button => button.IsVisible && button.IsEnabled && button.Focusable && button.Command != null);

        private IDisposable AttachMenuInput(Window menu, ItemsControl items)
        {
            var input = GameMenuInput;
            if (input == null) return null;
            var animation = GameMenuMotion.For(menu);
            var close = animation?.Dismiss ?? menu.DataContext?.GetType().GetProperty("CloseCommand")?.GetValue(menu.DataContext) as ICommand;
            input.Forget();
            if (items != null) input.InputWindow = menu;
            return input.Listen(press =>
            {
                if (!menu.IsActive) return false;
                if (press.Kind == InputKind.Release || animation?.Closing == true) return true;

                var layout = GameSettingsLayout.For(menu);
                var grouped = layout?.IsShown == true;
                if (items == null && !grouped) return true;
                if (grouped && layout.Move(press.Button)) return true;
                var rows = grouped ? layout.Buttons.ToList() : MenuRows(items).ToList();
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
                                if (!menu.IsActive || !row.IsVisible || !row.Command.CanExecute(row.CommandParameter)) return;
                                gameMenuChoice = RowOf(menu, row);
                                row.Command.Execute(row.CommandParameter);
                            }), DispatcherPriority.Input);
                        }
                        else if (rows.Count > 0) Keyboard.Focus(rows[0]);
                        break;
                    case PadButton.B when press.Kind == InputKind.Press:
                        menu.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!menu.IsActive || animation != GameMenuMotion.For(menu)) return;
                            gameMenuChoice = null;
                            if (close != null && close.CanExecute(null)) close.Execute(null);
                            else if (items != null) menu.Close();
                        }), DispatcherPriority.Input);
                        break;
                }
                return true;
            }, _ => menu.IsActive);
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

        internal void RestoreSelection(Guid? gameId)
        {
            if (gameId.HasValue && SelectedGameId != gameId) Select(gameId.Value);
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
