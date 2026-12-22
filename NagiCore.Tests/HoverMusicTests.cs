using System;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class HoverMusicTests
    {
        [Fact]
        public void OnlyTheCoverThatSettlesStartsMusic()
        {
            var selection = new HoverMusicSelection();
            selection.Apply(new NagiSettings());
            var first = new GameMusicTarget(GameMusicLocation.Home, Guid.NewGuid());
            var next = new GameMusicTarget(GameMusicLocation.Home, Guid.NewGuid());

            Assert.Equal(GameMusicAction.Keep, selection.Update(first, TimeSpan.Zero));
            Assert.Equal(GameMusicAction.Keep, selection.Update(next, TimeSpan.FromMilliseconds(150)));
            Assert.Equal(GameMusicAction.Keep, selection.Update(next, TimeSpan.FromMilliseconds(300)));
            Assert.Equal(GameMusicAction.Play, selection.Update(next, TimeSpan.FromMilliseconds(350)));
            Assert.Equal(GameMusicAction.Keep, selection.Update(next, TimeSpan.FromMilliseconds(400)));
        }

        [Fact]
        public void ALaunchOrLeavingTheShelfClearsThePendingSong()
        {
            var selection = new HoverMusicSelection();
            selection.Apply(new NagiSettings());
            var cover = new GameMusicTarget(GameMusicLocation.Home, Guid.NewGuid());

            Assert.Equal(GameMusicAction.Keep, selection.Update(cover, TimeSpan.Zero));
            Assert.Equal(GameMusicAction.Silence, selection.Update(null, TimeSpan.FromMilliseconds(100)));
            Assert.Equal(GameMusicAction.Keep, selection.Update(cover, TimeSpan.FromMilliseconds(500)));
            Assert.Equal(GameMusicAction.Play, selection.Update(cover, TimeSpan.FromMilliseconds(700)));
            selection.Clear();
            Assert.Equal(GameMusicAction.Keep, selection.Update(cover, TimeSpan.FromMilliseconds(800)));
            Assert.Equal(GameMusicAction.Play, selection.Update(cover, TimeSpan.FromSeconds(1)));
        }

        [Fact]
        public void LocationChangesSilencePlayingAndPendingSongsWithoutChangingVolume()
        {
            var settings = new NagiSettings();
            var selection = new HoverMusicSelection();
            selection.Apply(settings);
            var game = Guid.NewGuid();
            var home = new GameMusicTarget(GameMusicLocation.Home, game);
            var library = new GameMusicTarget(GameMusicLocation.Library, game);
            var information = new GameMusicTarget(GameMusicLocation.GameInformation, game);

            Assert.Equal(GameMusicAction.Keep, selection.Update(home, TimeSpan.Zero));
            settings.GameMusicOnHome = false;
            Assert.True(selection.Apply(settings));
            Assert.Equal(GameMusicAction.Silence, selection.Update(home, TimeSpan.FromMilliseconds(250)));
            Assert.Equal(GameMusicAction.Keep, selection.Update(library, TimeSpan.FromMilliseconds(300)));
            Assert.Equal(GameMusicAction.Play, selection.Update(library, TimeSpan.FromMilliseconds(500)));

            settings.GameMusicInLibrary = false;
            settings.GameMusicInGameInformation = true;
            Assert.True(selection.Apply(settings));
            Assert.Equal(GameMusicAction.Silence, selection.Update(library, TimeSpan.FromMilliseconds(550)));
            Assert.Equal(GameMusicAction.Keep, selection.Update(information, TimeSpan.FromMilliseconds(600)));
            Assert.Equal(GameMusicAction.Play, selection.Update(information, TimeSpan.FromMilliseconds(800)));
        }

        [Theory]
        [InlineData(false, 50, true)]
        [InlineData(true, 0, true)]
        [InlineData(true, 50, false)]
        public void MasterSwitchZeroVolumeOrNoLocationsSilencesPlayback(bool enabled, int volume, bool locationEnabled)
        {
            var selection = new HoverMusicSelection();
            selection.Apply(new NagiSettings());
            var cover = new GameMusicTarget(GameMusicLocation.Home, Guid.NewGuid());
            selection.Update(cover, TimeSpan.Zero);
            Assert.Equal(GameMusicAction.Play, selection.Update(cover, TimeSpan.FromMilliseconds(200)));

            selection.Apply(new NagiSettings
            {
                GameMusic = enabled,
                GameMusicVolume = volume,
                GameMusicOnHome = locationEnabled,
                GameMusicInLibrary = locationEnabled,
                GameMusicInGameInformation = locationEnabled
            });
            Assert.False(selection.Enabled);
            Assert.Equal(GameMusicAction.Silence, selection.Update(cover, TimeSpan.FromMilliseconds(250)));
        }

        [Fact]
        public void AnOpeningPageCanKeepTheSameSongButCannotStartAnotherOne()
        {
            var selection = new HoverMusicSelection();
            selection.Apply(new NagiSettings { GameMusicInGameInformation = true });
            var game = Guid.NewGuid();
            var cover = new GameMusicTarget(GameMusicLocation.Home, game);
            var opening = new GameMusicTarget(GameMusicLocation.GameInformation, game, opening: true);
            var information = new GameMusicTarget(GameMusicLocation.GameInformation, game);

            Assert.Equal(GameMusicAction.Silence, selection.Update(opening, TimeSpan.Zero));
            Assert.Equal(GameMusicAction.Keep, selection.Update(cover, TimeSpan.FromMilliseconds(50)));
            Assert.Equal(GameMusicAction.Play, selection.Update(cover, TimeSpan.FromMilliseconds(250)));
            Assert.Equal(GameMusicAction.Keep, selection.Update(opening, TimeSpan.FromMilliseconds(300)));
            Assert.Equal(GameMusicAction.Keep, selection.Update(information, TimeSpan.FromMilliseconds(550)));
            Assert.Equal(GameMusicAction.Silence,
                selection.Update(new GameMusicTarget(GameMusicLocation.GameInformation, Guid.NewGuid(), opening: true), TimeSpan.FromMilliseconds(600)));
        }

        [Fact]
        public void ProfilePreferencesSetThePlaybackVolumeAndRestoreAddonValuesOnExit()
        {
            var plugin = new MusicAddon();
            using (var songs = UniPlaySong.Connect(plugin))
            {
                Assert.NotNull(songs);
                songs.Apply(false, 35);
                Assert.False(plugin.Settings.EnableMusic);
                Assert.Equal(35, plugin.Settings.MusicVolume);
                Assert.Equal(0.35, plugin.Player.Volume);

                songs.Apply(true, 75);
                songs.Play(new Game("Game with a song"));
                Assert.True(plugin.Settings.EnableMusic);
                Assert.Equal(75, plugin.Player.PreviewVolume);
                Assert.Equal(0.75, plugin.Player.Volume);
            }

            Assert.True(plugin.Settings.EnableMusic);
            Assert.Equal(65, plugin.Settings.MusicVolume);
            Assert.Equal(0.65, plugin.Player.Volume);
        }

        [Fact]
        public void MusicCardUsesTheGameMenuOptionAndTheSelectedGamesSongs()
        {
            var game = new Game("With music");
            var plugin = new MusicAddon { GameWithMusic = game };
            plugin.Settings.EnableMusic = false;
            Assert.Null(UniPlaySong.MusicInfoCard(plugin, game));

            plugin.Settings.FullscreenMenuMusicInfoCardGameMenu = true;
            Assert.Null(UniPlaySong.MusicInfoCard(plugin, new Game("No songs")));
            var show = UniPlaySong.MusicInfoCard(plugin, game);
            Assert.NotNull(show);
            Assert.Null(plugin.ShownGame);
            show();
            Assert.Same(game, plugin.ShownGame);

            plugin.Settings.FullscreenMenuMusicInfoCardGameMenu = false;
            Assert.Null(UniPlaySong.MusicInfoCard(plugin, game));
        }

        [Fact]
        public void MissingOrIncompatibleMusicCardsLeaveTheMenuAvailable()
        {
            var game = new Game("Game");
            var plugin = new MusicAddon { FailLookup = true };
            plugin.Settings.FullscreenMenuMusicInfoCardGameMenu = true;
            Assert.Null(UniPlaySong.MusicInfoCard(null, game));
            Assert.Null(UniPlaySong.MusicInfoCard(new { plugin.Settings }, game));
            Assert.Null(UniPlaySong.MusicInfoCard(plugin, game));
        }

        private sealed class MusicAddon
        {
            private readonly MusicCard _musicInfoCardHandler = new MusicCard();
            public Game ShownGame => _musicInfoCardHandler.Game;
            public Game GameWithMusic { get; set; }
            public bool FailLookup { get; set; }
            public MusicAddon GetFileService() => this;
            public bool HasMusic(Game game) => FailLookup ? throw new InvalidOperationException() : game == GameWithMusic;

            public MusicSettings Settings { get; } = new MusicSettings();
            public MusicPlayer Player { get; } = new MusicPlayer();
            public MusicPlayer GetPlaybackService() => Player;
            public object GetCoordinator() => new object();
        }

        private sealed class MusicCard
        {
            public Game Game { get; private set; }
            public void Show(Game game) => Game = game;
        }

        private enum MusicMode { Never, Fullscreen, Always }

        private sealed class MusicSettings
        {
            public bool FullscreenMenuMusicInfoCardGameMenu { get; set; }
            public bool EnableMusic { get; set; } = true;
            public int MusicVolume { get; set; } = 65;
            public MusicMode MusicState { get; set; } = MusicMode.Always;
            public bool ThemeOverlayActive { get; set; }
            public bool EnableDefaultMusic { get; set; }
            public bool RadioModeEnabled { get; set; }
            public bool PlayOnlyOnGameSelect { get; set; }
        }

        private sealed class MusicPlayer
        {
            public bool IsLoaded { get; private set; }
            public double Volume { get; private set; }
            public int PreviewVolume { get; private set; }

            public void SetVolume(double volume) => Volume = volume;
            public void Stop() => IsLoaded = false;

            public void PlayGameMusic(Game game, MusicSettings settings, bool force)
            {
                IsLoaded = game != null;
                if (IsLoaded) PreviewVolume = settings.MusicVolume;
            }
        }
    }
}
