using System;
using System.Collections;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Input;

namespace Nagi.Core
{
    // Playnite's fullscreen view model, reached by reflection: Home opens Playnite's own details view and game menu for
    // its game by selecting it there first, and the shell steps aside while either is open.
    public sealed class PlayniteMain
    {
        private readonly object viewModel;
        private readonly PropertyInfo selectedGame;
        private readonly PropertyInfo detailsVisible;
        private readonly ICommand toggleDetails;
        private readonly ICommand openGameMenu;
        private readonly IEnumerable entries;

        private PlayniteMain(object viewModel)
        {
            this.viewModel = viewModel;
            var type = viewModel.GetType();
            selectedGame = type.GetProperty("SelectedGame");
            detailsVisible = type.GetProperty("GameDetailsVisible");
            toggleDetails = type.GetProperty("ToggleGameDetailsCommand")?.GetValue(viewModel, null) as ICommand;
            openGameMenu = type.GetProperty("OpenGameMenuCommand")?.GetValue(viewModel, null) as ICommand;
            var gamesView = type.GetProperty("GamesView")?.GetValue(viewModel, null);
            entries = gamesView?.GetType().GetProperty("Items")?.GetValue(gamesView, null) as IEnumerable;
            if (viewModel is INotifyPropertyChanged notifying)
            {
                notifying.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == "GameDetailsVisible" && !DetailsOpen) DetailsClosed?.Invoke();
                };
            }
        }

        public event Action DetailsClosed;

        public bool DetailsOpen => detailsVisible?.GetValue(viewModel, null) is bool open && open;

        public static PlayniteMain For(Window window)
        {
            var viewModel = window?.DataContext;
            if (viewModel == null) return null;
            var main = new PlayniteMain(viewModel);
            var missing = new[] { main.selectedGame == null ? "SelectedGame" : null, main.toggleDetails == null ? "ToggleGameDetailsCommand" : null,
                main.openGameMenu == null ? "OpenGameMenuCommand" : null, main.entries == null ? "GamesView" : null }.Where(n => n != null).ToList();
            if (missing.Count > 0) NagiLog.Info("Playnite: its fullscreen view has no " + string.Join(", ", missing) + "; Details and Game settings stay off");
            return main;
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
            openGameMenu.Execute(null);
            return true;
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
