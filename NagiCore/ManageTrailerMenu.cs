using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    internal sealed class ManageTrailerMenu
    {
        internal const string ParentRowTemplate = "NagiManageTrailerMenuTemplate";
        private static readonly Guid ExtraMetadataLoaderId = Guid.Parse(GameScreenshotSources.ExtraMetadataLoader);

        private readonly Window menu;
        private readonly GameSettingsSubmenu submenu;
        private readonly InputRouter input;
        private readonly IPlayniteAPI api;
        private readonly Game game;
        private readonly Action<Guid> changed;
        private readonly ButtonBase add;
        private readonly ButtonBase replace;
        private readonly ButtonBase remove;
        private readonly ButtonBase browse;
        private readonly ButtonBase youTube;
        private readonly ButtonBase local;
        private readonly TextBlock activeSource;
        private readonly TextBlock status;
        private readonly string configurationPath;
        private CancellationTokenSource work;

        internal static void Open(Window menu, InputRouter input, IPlayniteAPI api, Game game,
            StoreClient client, Func<string> country, string browserFolder, Action<Guid> changed, MotionPublisher motion)
        {
            if (game == null) return;
            var submenu = GameSettingsSubmenu.Create(menu, input, Words.Say("NagiCoreTextManageTrailer"), ParentRowTemplate, wide: true);
            if (submenu != null) new ManageTrailerMenu(menu, submenu, input, api, game, client, country, browserFolder, changed, motion);
        }

        private ManageTrailerMenu(Window menu, GameSettingsSubmenu submenu, InputRouter input, IPlayniteAPI api,
            Game game, StoreClient client, Func<string> country, string browserFolder, Action<Guid> changed, MotionPublisher motion)
        {
            this.menu = menu;
            this.submenu = submenu;
            this.input = input;
            this.api = api;
            this.game = game;
            this.changed = changed;
            configurationPath = api.Paths.ConfigurationPath;

            submenu.AddText().Text = Words.Say("NagiCoreTextTrailerDesktopDownloads");
            activeSource = submenu.AddText();
            status = submenu.AddText();
            SetStatus("");
            var appId = SteamAppIds.Known(game);
            if (appId.HasValue)
            {
                var picker = new SteamTrailerPicker(submenu, client, country, browserFolder, appId.Value, UseSteam, ReturnFromPicker);
                browse = submenu.AddRow(Words.Say("NagiCoreTextBrowseSteamTrailers"), picker.Show);
            }
            var extensionsData = api.Paths.ExtensionsDataPath;
            var youTubePicker = new YouTubeTrailerPicker(submenu, game.Name,
                () => FindYouTubeTools(api, extensionsData), ConfirmYouTubeReplace, SaveYouTube,
                () => ReturnTo(youTube), submenu.CloseMenu);
            youTube = submenu.AddRow(Words.Say("NagiCoreTextBrowseYouTubeTrailers"), youTubePicker.Show);
            local = submenu.AddRow(Words.Say("NagiCoreTextUseLocalTrailer"), UseLocal);
            add = submenu.AddRow(Words.Say("NagiCoreTextAddTrailer"), () => Import(replacing: false));
            replace = submenu.AddRow(Words.Say("NagiCoreTextReplaceTrailer"), () => Import(replacing: true));
            remove = submenu.AddRow(Words.Say("NagiCoreTextRemoveTrailer"), Remove);
            submenu.Closed += () => work?.Cancel();
            UpdateRows();
            submenu.Show(motion, browse ?? youTube);
        }

        private ButtonBase UpdateRows()
        {
            var exists = GameTrailer.PathFor(configurationPath, game.Id) != null;
            var steam = GameTrailer.SteamFor(configurationPath, game.Id);
            local.Visibility = activeSource.Visibility = steam == null ? Visibility.Collapsed : Visibility.Visible;
            activeSource.Text = steam == null ? "" : Words.Say("NagiCoreTextUsingSteamTrailer", steam.Title ?? Words.Say("NagiCoreTextTrailer"));
            local.Content = Words.Say(exists ? "NagiCoreTextUseLocalTrailer" : "NagiCoreTextClearSteamTrailer");
            local.IsEnabled = work == null;
            if (browse != null) browse.IsEnabled = work == null;
            youTube.IsEnabled = work == null;
            add.Visibility = exists ? Visibility.Collapsed : Visibility.Visible;
            replace.Visibility = remove.Visibility = exists ? Visibility.Visible : Visibility.Collapsed;
            add.IsEnabled = replace.IsEnabled = remove.IsEnabled = work == null;
            return exists ? replace : add;
        }

        private void ReturnFromPicker() => ReturnTo(browse);

        private void ReturnTo(ButtonBase row)
        {
            submenu.ShowNormal();
            UpdateRows();
            submenu.Focus(row);
        }

        private YouTubeTools FindYouTubeTools(IPlayniteAPI api, string extensionsData)
        {
            if (!api.Addons.Plugins.Any(plugin => plugin.Id == ExtraMetadataLoaderId)) return null;
            return YouTubeTrailers.Tools(extensionsData, path => api.ExpandGameVariables(game, path));
        }

        private bool ConfirmYouTubeReplace() =>
            GameTrailer.PathFor(configurationPath, game.Id) == null || Confirm("NagiCoreTextConfirmReplaceTrailer");

        private async Task SaveYouTube(string file, CancellationToken cancellation)
        {
            var replacing = GameTrailer.PathFor(configurationPath, game.Id) != null;
            await GameTrailer.Import(configurationPath, game.Id, file, replacing, CanPlay, cancellation);
            try { GameTrailer.SelectLocal(configurationPath, game.Id); }
            catch (Exception error) when (IsFileError(error))
            {
                NagiLog.Error("Could not clear the selected Steam trailer", error);
            }
            changed(game.Id);
        }

        private bool UseSteam(int appId, SteamTrailerOption option)
        {
            try { GameTrailer.SelectSteam(configurationPath, game.Id, appId, option); }
            catch (Exception error) when (IsFileError(error))
            {
                NagiLog.Error("Could not save the Steam trailer", error);
                return false;
            }

            changed(game.Id);
            submenu.CloseMenu();
            return true;
        }

        private void UseLocal()
        {
            try { GameTrailer.SelectLocal(configurationPath, game.Id); }
            catch (Exception error) when (IsFileError(error))
            {
                NagiLog.Error("Could not clear the selected Steam trailer", error);
                SetStatus(Words.Say("NagiCoreTextSteamTrailerSaveFailed"));
                return;
            }

            changed(game.Id);
            submenu.CloseMenu();
        }

        private void SetStatus(string message)
        {
            status.Text = message;
            status.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private bool Confirm(string messageKey)
        {
            var result = api.Dialogs.ShowMessage(Words.Say(messageKey, game.Name),
                Words.Say("NagiCoreTextManageTrailer"), MessageBoxButton.YesNo);
            input.Forget();
            return submenu.IsOpen && result == MessageBoxResult.Yes;
        }

        private async void Import(bool replacing)
        {
            if (work != null || !submenu.IsOpen) return;
            var row = replacing ? replace : add;
            var picker = new OpenFileDialog
            {
                Title = Words.Say(replacing ? "NagiCoreTextReplaceTrailer" : "NagiCoreTextAddTrailer"),
                Filter = Words.Say("NagiCoreTextTrailerMp4Files") + "|*.mp4",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
            };

            var selected = picker.ShowDialog(menu) == true;
            input.Forget();
            if (!selected || !submenu.IsOpen ||
                (replacing && !Confirm("NagiCoreTextConfirmReplaceTrailer")))
            {
                if (submenu.IsOpen) submenu.Focus(row);
                return;
            }

            work = new CancellationTokenSource();
            UpdateRows();
            SetStatus(Words.Say("NagiCoreTextImportingTrailer"));
            var imported = false;
            try
            {
                imported = await GameTrailer.Import(configurationPath, game.Id, picker.FileName, replacing, CanPlay, work.Token);
                if (!imported) SetStatus(Words.Say("NagiCoreTextTrailerAlreadySaved"));
            }
            catch (OperationCanceledException) when (work.IsCancellationRequested) { }
            catch (Exception error) when (IsFileError(error))
            {
                NagiLog.Error("Could not import the trailer", error);
                SetStatus(Words.Say("NagiCoreTextTrailerImportFailed"));
            }
            finally
            {
                work.Dispose();
                work = null;
            }

            if (imported)
            {
                changed(game.Id);
                if (submenu.IsOpen) submenu.CloseMenu();
            }
            else if (submenu.IsOpen) submenu.Focus(UpdateRows());
        }

        private void Remove()
        {
            if (work != null || !submenu.IsOpen) return;
            if (!Confirm("NagiCoreTextConfirmRemoveTrailer"))
            {
                if (submenu.IsOpen) submenu.Focus(remove);
                return;
            }

            try { GameTrailer.Remove(configurationPath, game.Id); }
            catch (Exception error) when (IsFileError(error))
            {
                NagiLog.Error("Could not remove the trailer", error);
                SetStatus(Words.Say("NagiCoreTextTrailerRemoveFailed"));
                submenu.Focus(UpdateRows());
                return;
            }

            changed(game.Id);
            SetStatus(Words.Say("NagiCoreTextTrailerRemoved"));
            submenu.Focus(UpdateRows());
        }

        private static bool IsFileError(Exception error) => error is InvalidDataException || error is IOException || error is UnauthorizedAccessException ||
            error is ArgumentException || error is NotSupportedException || error is InvalidOperationException;

        private static async Task<bool> CanPlay(string path, CancellationToken cancellation)
        {
            var player = new MediaPlayer { IsMuted = true, Volume = 0 };
            var opened = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            player.MediaOpened += (s, e) => opened.TrySetResult(player.HasVideo);
            player.MediaFailed += (s, e) => opened.TrySetResult(false);
            try
            {
                player.Open(new Uri(path, UriKind.Absolute));
                var timeout = Task.Delay(TimeSpan.FromSeconds(5), cancellation);
                var finished = await Task.WhenAny(opened.Task, timeout);
                cancellation.ThrowIfCancellationRequested();
                return finished == opened.Task && await opened.Task;
            }
            finally { player.Close(); }
        }
    }
}
