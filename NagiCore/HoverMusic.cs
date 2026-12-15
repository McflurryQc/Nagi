using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    internal sealed class HoverMusic : IDisposable
    {
        private readonly IPlayniteAPI api;
        private readonly UniPlaySong songs;
        private readonly HoverMusicSelection selection = new HoverMusicSelection();
        private readonly HashSet<Guid> runningGames = new HashSet<Guid>();
        private readonly DispatcherTimer watch;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private InputRouter input;
        private Window window;
        private Func<DependencyObject, Guid?> coverAt;
        private bool previewsEnabled;
        private int? musicVolume;
        private bool gameActive;
        private bool usingMouse;
        private Point? pointer;

        private HoverMusic(IPlayniteAPI api, UniPlaySong songs, Dispatcher dispatcher)
        {
            this.api = api;
            this.songs = songs;
            watch = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = TimeSpan.FromMilliseconds(50) };
            watch.Tick += (s, e) => CheckFocus();
            api.Database.Games.ItemUpdated += GamesChanged;
            RefreshGameState();
            songs.Silence();
        }

        public static HoverMusic Connect(IPlayniteAPI api, Dispatcher dispatcher)
        {
            var songs = UniPlaySong.Connect(api);
            return songs == null ? null : new HoverMusic(api, songs, dispatcher);
        }

        public void Attach(Window mainWindow, InputRouter router, Func<DependencyObject, Guid?> findCover)
        {
            window = mainWindow;
            coverAt = findCover;
            window.PreviewMouseMove += MouseMoved;
            window.PreviewKeyDown += KeyPressed;
            window.Deactivated += Deactivated;
            input = router;
            input.Delivering += PadPressed;
            watch.Start();
        }

        public void Apply(NagiSettings settings)
        {
            var enabled = settings.GameMusic && settings.GameMusicVolume > 0;
            var volume = settings.GameMusicVolume;
            if (enabled == previewsEnabled && volume == musicVolume) return;

            previewsEnabled = enabled;
            musicVolume = volume;
            if (!enabled) Silence();
            songs.Apply(enabled, volume);
        }

        private void MouseMoved(object sender, MouseEventArgs args)
        {
            var position = args.GetPosition(window);
            if (position == pointer) return;
            pointer = position;
            usingMouse = true;
        }

        private void KeyPressed(object sender, KeyEventArgs args) => usingMouse = false;

        private void PadPressed(NagiInput inputEvent) => usingMouse = false;

        private void Deactivated(object sender, EventArgs args) => Silence();

        private void GamesChanged(object sender, ItemUpdatedEventArgs<Game> args)
        {
            if (!args.UpdatedItems.Any(item => item.OldData.IsLaunching != item.NewData.IsLaunching
                || item.OldData.IsRunning != item.NewData.IsRunning)) return;
            if (watch.Dispatcher.CheckAccess()) RefreshGameState();
            else watch.Dispatcher.BeginInvoke(new Action(RefreshGameState));
        }

        private void RefreshGameState()
        {
            gameActive = api.Database.Games.Any(game => game.IsLaunching || game.IsRunning);
            if (gameActive) Silence();
        }

        public void Silence()
        {
            selection.Clear();
            songs.Silence();
        }

        public void GameStarted(Guid game)
        {
            runningGames.Add(game);
            Silence();
        }

        public void GameStopped(Guid game) => runningGames.Remove(game);

        private void CheckFocus()
        {
            var element = (usingMouse && Mouse.OverrideCursor != Cursors.None
                ? Mouse.DirectlyOver : Keyboard.FocusedElement) as DependencyObject;
            var cover = previewsEnabled && !gameActive && runningGames.Count == 0 && element != null ? coverAt(element) : null;
            if (cover == null)
            {
                Silence();
                return;
            }

            if (selection.Settle(cover.Value, clock.Elapsed))
            {
                var game = api.Database.Games.Get(cover.Value);
                if (game != null) songs.Play(game);
            }
        }

        public void Dispose()
        {
            watch.Stop();
            if (input != null) input.Delivering -= PadPressed;
            api.Database.Games.ItemUpdated -= GamesChanged;
            if (window != null)
            {
                window.PreviewMouseMove -= MouseMoved;
                window.PreviewKeyDown -= KeyPressed;
                window.Deactivated -= Deactivated;
            }
            songs.Dispose();
        }
    }

    internal sealed class HoverMusicSelection
    {
        private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(200);
        private Guid? pending;
        private Guid? played;
        private TimeSpan since;

        public bool Settle(Guid cover, TimeSpan now)
        {
            if (cover != pending)
            {
                pending = cover;
                since = now;
            }

            if (cover == played || now - since < SettleDelay) return false;
            played = cover;
            return true;
        }

        public void Clear() => played = pending = null;
    }
}
