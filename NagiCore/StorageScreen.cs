using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed partial class StorageScreen
    {
        private readonly IPlayniteAPI api;
        private readonly Func<CancellationToken, Task<List<StorageVolume>>> load;
        private readonly Func<Window> window;
        private readonly Func<bool> canShowDetails;
        private readonly Func<Guid, bool> details;
        private readonly MotionPublisher motion;
        private Window owner;
        private Grid host, canvas;
        private List<StorageVolume> drives = new List<StorageVolume>();
        private StorageVolume Disk => drives.ElementAtOrDefault(driveIndex);
        private StorageGame Game => Disk?.Games.ElementAtOrDefault(gameIndex);
        private int driveIndex, gameIndex, driveStart, gameStart, option;
        private StorageSort sort;
        private enum Layer { Drives, Games, Sort, Manage, Confirm }
        private Layer layer, beforeSort;
        private CancellationTokenSource lifetime, scan;
        private bool loading, checking, probingFolder, verified, returning;
        private string notice;
        private readonly StorageRequest request = new StorageRequest();

        public Action Changed;
        public bool IsOpen => lifetime != null;
        public bool InDetails { get; private set; }
        public HintPlace Hints => layer == Layer.Drives ? HintPlace.StorageDrives :
            layer == Layer.Games ? HintPlace.StorageGames : HintPlace.LibraryFiltersList;

        public StorageScreen(IPlayniteAPI api, Func<Window> window, Func<bool> canShowDetails, Func<Guid, bool> details, MotionPublisher motion,
            Func<CancellationToken, Task<List<StorageVolume>>> load = null)
        {
            this.api = api;
            this.window = window;
            this.canShowDetails = canShowDetails;
            this.details = details;
            this.motion = motion;
            this.load = load ?? Read;
        }

        private string initialDrive;
        public bool FromHub { get; private set; }

        public void Open() => Open(null);

        internal void Open(string driveId)
        {
            if (IsOpen) return;
            owner = window();
            if (owner == null) return;
            host = VisualTree.Named<Grid>(owner, "NagiStorageHost");
            canvas = VisualTree.Named<Grid>(owner, "NagiStorageCanvas");
            if (host == null || canvas == null) return;
            initialDrive = driveId;
            FromHub = driveId != null;
            lifetime = new CancellationTokenSource();
            sort = StorageSort.Largest;
            driveIndex = gameIndex = driveStart = gameStart = 0;
            layer = Layer.Drives;
            notice = null;
            drawn = null;
            host.Visibility = Visibility.Visible;
            host.PreviewMouseWheel += Wheel;
            owner.Activated += Activated;
            if (api != null) api.Database.Games.ItemUpdated += Updated;
            new OverlayMotion(motion, host, () => { }).Show();
            Refresh();
        }

        public void Close()
        {
            if (!IsOpen) return;
            lifetime.Cancel();
            lifetime.Dispose();
            lifetime = null;
            scan?.Cancel();
            request.Cancel();
            checking = verified = returning = InDetails = false;
            if (api != null) api.Database.Games.ItemUpdated -= Updated;
            owner.Activated -= Activated;
            host.PreviewMouseWheel -= Wheel;
            host.Visibility = Visibility.Collapsed;
            canvas.Children.Clear();
            updateDrawer = dismissDrawer = null;
            drives.Clear();
            choices.Clear();
            active = null;
            art.Clear();
            Changed();
            FromHub = false;
        }

        private void Updated(object sender, ItemUpdatedEventArgs<Game> e)
        {
            if (e.UpdatedItems == null || !e.UpdatedItems.Any(u => u.OldData == null || u.NewData == null ||
                u.OldData.IsInstalled != u.NewData.IsInstalled || u.OldData.Hidden != u.NewData.Hidden ||
                u.OldData.IsUninstalling != u.NewData.IsUninstalling || u.OldData.InstallDirectory != u.NewData.InstallDirectory ||
                u.OldData.InstallSize != u.NewData.InstallSize || u.OldData.IsRunning != u.NewData.IsRunning)) return;
            var session = lifetime;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsOpen && session == lifetime && !InDetails && layer != Layer.Confirm && !checking) Refresh();
            }));
        }

        private void Activated(object sender, EventArgs e)
        {
            if (!IsOpen || InDetails || checking) return;
            if (returning) Refresh();
            else FocusCurrent();
        }

        public void ReturnFromDetails()
        {
            InDetails = false;
            host.Visibility = Visibility.Visible;
            Refresh();
        }

        private StorageGame Snapshot(Game game)
        {
            var item = StorageGame.Read(game, (g, path) => api.ExpandGameVariables(g, path));
            if (item != null) item.Provider = game.Source?.Name;
            return item;
        }

        private async Task<List<StorageVolume>> Read(CancellationToken token)
        {
            var records = api.Database.Games.Where(g => g.IsInstalled && !g.Hidden).ToArray();
            var games = new List<StorageGame>();
            for (var i = 0; i < records.Length; i++)
            {
                if (i % 128 == 0) await Dispatcher.Yield(DispatcherPriority.Background);
                if (token.IsCancellationRequested) return null;
                var item = Snapshot(records[i]);
                if (item != null) games.Add(item);
            }
            return await Task.Run(() => StorageReader.Load(games, token));
        }

        private async void Refresh()
        {
            if (!IsOpen || InDetails || checking || layer == Layer.Confirm) return;
            scan?.Cancel();
            var current = scan = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token = current.Token;
            var drive = Disk?.Id ?? initialDrive;
            var selected = Game?.Id;
            loading = true;
            returning = false;
            if (layer == Layer.Sort) layer = beforeSort;
            Render();
            try
            {
                var result = await load(token);
                if (token.IsCancellationRequested) return;
                drives = result ?? new List<StorageVolume>();
                if (result == null) notice = Words.Say("NagiCoreTextStorageUnavailable");
                driveIndex = Math.Max(0, drives.FindIndex(d => d.Id == drive));
                if (initialDrive != null && Disk?.Id != initialDrive) notice = Words.Say("NagiCoreTextStorageChanged");
                initialDrive = null;
                gameIndex = Disk?.Sort(sort, selected, gameIndex) ?? 0;
                if (Game == null || Disk.Id != drive) layer = Layer.Drives;
                else if (Game.Id != selected && layer == Layer.Manage) layer = Layer.Games;
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested) return;
                NagiLog.Error("Storage refresh", e);
                drives.Clear();
                layer = Layer.Drives;
                notice = Words.Say("NagiCoreTextStorageUnavailable");
            }
            finally
            {
                if (current == scan) scan = null;
                current.Dispose();
            }
            loading = false;
            if (layer == Layer.Manage) CheckFolder();
            else Render();
        }

        private void Wheel(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            if (loading || checking || layer == Layer.Confirm) return;
            if (layer == Layer.Games || layer == Layer.Drives)
                layer = e.GetPosition(canvas).X < Edge + SidebarWidth + PanelGap / 2 || Game == null ? Layer.Drives : Layer.Games;
            Move(e.Delta < 0 ? 1 : -1);
        }

        private void SelectDrive(int index)
        {
            if (index != driveIndex)
            {
                driveIndex = index;
                gameIndex = gameStart = 0;
                Disk.Sort(sort, null, 0);
            }
            layer = Layer.Drives;
            Render();
        }

        private void Move(int by)
        {
            if (layer == Layer.Drives)
            {
                if (drives.Count > 0) SelectDrive(Clamp(driveIndex + by, drives.Count));
                return;
            }
            if (layer == Layer.Games) gameIndex = Clamp(gameIndex + by, Disk.Games.Count);
            else option = Clamp(option + by, layer == Layer.Confirm ? 2 : 3);
            if (layer == Layer.Games && (gameIndex < gameStart || gameIndex >= gameStart + Page)) Render();
            else FocusCurrent();
        }

        private static int Clamp(int index, int count) => Math.Max(0, Math.Min(index, count - 1));

        public bool Handle(NagiInput input)
        {
            bool press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            var key = input.Button;
            if (checking) return true;
            if (press && key == PadButton.B) Back();
            else if (press && key == PadButton.Y && (layer == Layer.Drives || layer == Layer.Games))
            {
                notice = null;
                Refresh();
            }
            else if (!loading)
            {
                if (press && key == PadButton.View && (layer == Layer.Drives || layer == Layer.Games)) OpenSort();
                else if (press && key == PadButton.A) Accept();
                else if (layer == Layer.Confirm)
                {
                    if (key == PadButton.Left || key == PadButton.Right) Move(key == PadButton.Left ? -1 : 1);
                }
                else if (key == PadButton.Up || key == PadButton.Down) Move(key == PadButton.Up ? -1 : 1);
                else if (key == PadButton.Right && layer == Layer.Drives) Accept();
                else if (key == PadButton.Left && layer == Layer.Games) Back();
            }
            return true;
        }

        private void Back()
        {
            if (checking) return;
            if (loading || layer == Layer.Drives) { Close(); return; }
            var dismiss = layer == Layer.Manage ? dismissDrawer : null;
            if (layer == Layer.Confirm) { request.Cancel(); layer = Layer.Manage; option = 2; }
            else if (layer == Layer.Sort) layer = beforeSort;
            else layer = layer == Layer.Manage ? Layer.Games : Layer.Drives;
            Render();
            dismiss?.Invoke();
        }

        private void OpenSort()
        {
            beforeSort = layer;
            layer = Layer.Sort;
            option = (int)sort;
            Render();
        }

        private void Accept()
        {
            if (checking || loading) return;
            if (layer == Layer.Confirm)
            {
                if (option == 0) Back();
                else VerifyAction(true);
                return;
            }
            if (layer == Layer.Sort)
            {
                sort = (StorageSort)option;
                gameIndex = Disk?.Sort(sort, Game?.Id, gameIndex) ?? 0;
                layer = beforeSort;
            }
            else if (layer == Layer.Drives)
            {
                if (Game != null) layer = Layer.Games;
            }
            else if (layer == Layer.Games)
            {
                layer = Layer.Manage;
                option = 0;
                CheckFolder();
                return;
            }
            else
            {
                if (option == 0) { if (canShowDetails()) ShowDetails(); }
                else if (verified && (option == 1 || !Game.Busy)) VerifyAction(false);
                return;
            }
            Render();
        }
    }
}
