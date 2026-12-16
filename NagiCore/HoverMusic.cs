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
    [Flags]
    internal enum GameMusicLocation { None = 0, Home = 1, Library = 2, GameInformation = 4 }

    internal enum GameMusicAction { Silence, Keep, Play }

    internal readonly struct GameMusicTarget
    {
        public GameMusicTarget(GameMusicLocation location, Guid game, bool opening = false)
        {
            Location = location;
            Game = game;
            Opening = opening;
        }

        public GameMusicLocation Location { get; }
        public Guid Game { get; }
        public bool Opening { get; }
    }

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
        private Func<DependencyObject, GameMusicTarget?> musicTargetAt;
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

        public void Attach(Window mainWindow, InputRouter router,
            Func<DependencyObject, GameMusicTarget?> findTarget)
        {
            window = mainWindow;
            musicTargetAt = findTarget;
            window.PreviewMouseMove += MouseMoved;
            window.PreviewKeyDown += KeyPressed;
            window.Deactivated += Deactivated;
            input = router;
            input.Delivering += PadPressed;
            watch.Start();
        }

        public void Apply(NagiSettings settings)
        {
            var wasEnabled = selection.Enabled;
            var locationsChanged = selection.Apply(settings);
            var volume = settings.GameMusicVolume;
            if (wasEnabled != selection.Enabled || volume != musicVolume)
            {
                musicVolume = volume;
                songs.Apply(selection.Enabled, volume);
            }

            if (locationsChanged && window != null) CheckFocus();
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
            var target = selection.Enabled && !gameActive && runningGames.Count == 0 ? musicTargetAt(element) : null;
            switch (selection.Update(target, clock.Elapsed))
            {
                case GameMusicAction.Silence:
                    songs.Silence();
                    break;
                case GameMusicAction.Play:
                    var game = api.Database.Games.Get(target.Value.Game);
                    if (game != null) songs.Play(game);
                    else Silence();
                    break;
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
        private GameMusicLocation locations;

        public bool Enabled => locations != GameMusicLocation.None;

        public bool Apply(NagiSettings settings)
        {
            var allowed = GameMusicLocation.None;
            if (settings.GameMusic && settings.GameMusicVolume > 0)
            {
                if (settings.GameMusicOnHome) allowed |= GameMusicLocation.Home;
                if (settings.GameMusicInLibrary) allowed |= GameMusicLocation.Library;
                if (settings.GameMusicInGameInformation) allowed |= GameMusicLocation.GameInformation;
            }

            if (locations == allowed) return false;
            locations = allowed;
            return true;
        }

        public GameMusicAction Update(GameMusicTarget? target, TimeSpan now)
        {
            if (target == null || (locations & target.Value.Location) == GameMusicLocation.None
                || (target.Value.Opening && played != target.Value.Game))
            {
                Clear();
                return GameMusicAction.Silence;
            }

            var game = target.Value.Game;
            if (game != pending)
            {
                pending = game;
                since = now;
            }

            if (game == played || now - since < SettleDelay) return GameMusicAction.Keep;
            played = game;
            return GameMusicAction.Play;
        }

        public void Clear() => played = pending = null;
    }
}
