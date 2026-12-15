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
            var first = Guid.NewGuid();
            var next = Guid.NewGuid();

            Assert.False(selection.Settle(first, TimeSpan.Zero));
            Assert.False(selection.Settle(next, TimeSpan.FromMilliseconds(150)));
            Assert.False(selection.Settle(next, TimeSpan.FromMilliseconds(300)));
            Assert.True(selection.Settle(next, TimeSpan.FromMilliseconds(350)));
            Assert.False(selection.Settle(next, TimeSpan.FromMilliseconds(400)));
        }

        [Fact]
        public void ALaunchOrLeavingTheShelfClearsThePendingSong()
        {
            var selection = new HoverMusicSelection();
            var cover = Guid.NewGuid();

            Assert.False(selection.Settle(cover, TimeSpan.Zero));
            selection.Clear();
            Assert.False(selection.Settle(cover, TimeSpan.FromMilliseconds(500)));
            Assert.True(selection.Settle(cover, TimeSpan.FromMilliseconds(700)));
            selection.Clear();
            Assert.False(selection.Settle(cover, TimeSpan.FromMilliseconds(800)));
            Assert.True(selection.Settle(cover, TimeSpan.FromSeconds(1)));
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

        private sealed class MusicAddon
        {
            public MusicSettings Settings { get; } = new MusicSettings();
            public MusicPlayer Player { get; } = new MusicPlayer();
            public MusicPlayer GetPlaybackService() => Player;
            public object GetCoordinator() => new object();
        }

        private enum MusicMode { Never, Fullscreen, Always }

        private sealed class MusicSettings
        {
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
