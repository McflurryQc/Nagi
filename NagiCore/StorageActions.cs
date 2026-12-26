using System;
using System.Diagnostics;
using System.Windows;

namespace Nagi.Core
{
    internal sealed class StorageRequest
    {
        private StorageGame target;
        private string volume;

        public void Cancel() { target = null; volume = null; }

        internal static bool OpenFolder(StorageGame original, StorageGame current, string verified, Action<string> open)
        {
            if (verified == null || !original.Matches(current) || current.Folder != verified) return false;
            open(verified);
            return true;
        }

        public bool Begin(StorageGame game, string drive, string verifiedFolder)
        {
            Cancel();
            if (game == null || game.Busy || game.Folder == null ||
                game.Folder != verifiedFolder || string.IsNullOrEmpty(drive)) return false;
            target = game;
            volume = drive;
            return true;
        }

        public bool Submit(StorageGame current, string drive, string verifiedFolder, Action<Guid> uninstall)
        {
            var original = target;
            var matches = original != null && volume == drive && original.Matches(current) &&
                !current.Busy && current.Folder == verifiedFolder;
            Cancel();
            if (!matches) return false;
            uninstall(original.Id);
            return true;
        }
    }

    internal sealed partial class StorageScreen
    {
        private void ShowDetails()
        {
            try
            {
                InDetails = true;
                host.Visibility = Visibility.Collapsed;
                Changed();
                if (details(Game.Id)) return;
            }
            catch (Exception e) { NagiLog.Error("Storage details", e); }
            InDetails = false;
            host.Visibility = Visibility.Visible;
            notice = Words.Say("NagiCoreTextStorageUnavailable");
            Render();
        }

        private async void CheckFolder()
        {
            var item = Game;
            var token = lifetime.Token;
            string drive = Disk.Id;
            verified = false;
            probingFolder = Disk.Known && item.Folder != null;
            Render();
            if (!probingFolder) return;
            var drawer = updateDrawer;
            var folder = await StorageReader.Probe(() => StorageReader.Verify(item.Folder, drive), token);
            if (token.IsCancellationRequested || item != Game || drawer != updateDrawer || layer != Layer.Manage) return;
            probingFolder = false;
            verified = folder != null;
            drawer();
        }

        private async void VerifyAction(bool confirming)
        {
            var token = lifetime.Token;
            var item = Game;
            var drive = Disk.Id;
            var openFolder = !confirming && option == 1;
            checking = true;
            bool refresh = false;
            try
            {
                var folder = await StorageReader.Probe(() => StorageReader.Verify(item.Folder, drive), token);
                if (token.IsCancellationRequested) return;
                var current = Snapshot(api.Database.Games.Get(item.Id));
                if (folder == null || !item.Matches(current) || !owner.IsActive)
                {
                    notice = Words.Say("NagiCoreTextStorageChanged");
                    refresh = true;
                }
                else if (confirming)
                {
                    if (!request.Submit(current, drive, folder, id => api.UninstallGame(id)))
                        notice = Words.Say("NagiCoreTextStorageChanged");
                    else notice = Words.Say("NagiCoreTextStorageRequested");
                    refresh = true;
                }
                else if (openFolder)
                {
                    returning = StorageRequest.OpenFolder(item, current, folder, path =>
                        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "open" }));
                }
                else if (request.Begin(current, drive, folder))
                {
                    layer = Layer.Confirm;
                    option = 0;
                }
                else
                {
                    notice = Words.Say("NagiCoreTextStorageChanged");
                    refresh = true;
                }
            }
            catch (Exception e)
            {
                NagiLog.Error("Storage action", e);
                notice = Words.Say("NagiCoreTextStorageError");
                refresh = true;
            }
            finally
            {
                if (!token.IsCancellationRequested) checking = false;
            }
            if (token.IsCancellationRequested) return;
            if (refresh)
            {
                request.Cancel();
                layer = Layer.Games;
                Refresh();
                returning = confirming;
            }
            else Render();
        }
    }
}
