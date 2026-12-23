using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Nagi.Core.Tests
{
    public class MediaSessionTests
    {
        private sealed class Session : IMediaSession
        {
            public MediaTrack Track;
            public bool Refuses, Fails;
            public List<Transport> Requests = new List<Transport>();

            public Task<MediaTrack> Read() => Fails
                ? Task.FromException<MediaTrack>(new InvalidOperationException()) : Task.FromResult(Track);

            public Task<bool> TryControl(Transport control)
            {
                Requests.Add(control);
                if (Fails) throw new InvalidOperationException();
                return Task.FromResult(Track != null && !Refuses);
            }
        }

        [Theory]
        [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
        [InlineData("Vendor.Player_xyz!App", "Player")]
        [InlineData(@"C:\Apps\Player.exe", "Player")]
        [InlineData("Chrome", "Chrome")]
        [InlineData("F0DC299D809B9700", null)]
        [InlineData("{96B17C13-1649-48F7-A62B-B143F2381898}", null)]
        public void UnregisteredPlayersGetAReadableName(string id, string name) =>
            Assert.Equal(name, WindowsMediaSession.NameFromId(id));

        [Fact]
        public void RegisteredNamesHideOpaqueIdsAndIdentifyZen()
        {
            Assert.Equal("Zen Browser", WindowsMediaSession.FriendlyName("Zen"));
            Assert.Equal("Spotify", WindowsMediaSession.FriendlyName("Spotify"));
            Assert.Null(WindowsMediaSession.FriendlyName("F0DC299D809B9700"));
            Assert.Null(WindowsMediaSession.FriendlyName(null));
        }

        [Fact]
        public async Task MusicFollowsTheSessionAndDiscardsAClosedPanelsRead()
        {
            var session = new Session();
            var music = new QuickMusic(session, _ => { });
            await music.Refresh(() => true);
            Assert.Equal("Nothing playing", music.Line1);
            Assert.Equal("Your music player", music.PlayerName);
            session.Track = new MediaTrack { Title = "Midnight City", Artist = "M83", Player = "Spotify", Playing = true };
            await music.Refresh(() => false);
            Assert.Equal("Nothing playing", music.Line1);
            await music.Refresh(() => true);
            Assert.Equal("Midnight City — M83", music.Line1);
            Assert.Equal("Spotify", music.PlayerName);
            Assert.True(music.Playing);
            session.Track = new MediaTrack { Title = "Intro", Player = "Spotify" };
            await music.Refresh(() => true);
            Assert.Equal("Intro", music.Line1);
            Assert.False(music.Playing);
            session.Fails = true;
            await music.Refresh(() => true);
            Assert.Equal("Nothing playing", music.Line1);
        }

        [Theory]
        [InlineData(true, false, false, false)]
        [InlineData(false, false, false, true)]
        [InlineData(true, true, false, true)]
        [InlineData(true, false, true, true)]
        public async Task EachControlUsesTheMatchingKeyOnlyWhenNeeded(bool hasTrack, bool refuses, bool fails, bool fallback)
        {
            var session = new Session { Track = hasTrack ? new MediaTrack() : null, Refuses = refuses, Fails = fails };
            var keys = new List<Transport>();
            var music = new QuickMusic(session, keys.Add);
            var actions = new[] { Transport.Toggle, Transport.Next, Transport.Previous };
            foreach (var action in actions) await music.Control(action);
            Assert.Equal(actions, session.Requests);
            Assert.Equal(fallback ? actions : new Transport[0], keys);
        }

        [Theory]
        [InlineData("Play")]
        [InlineData("Pause")]
        public void MusicHintsFollowPlayback(string action)
        {
            var hints = HintSets.For(HintPlace.QuickMusic, ButtonStyle.Xbox, false, action);
            Assert.Equal(new[] { action, "Track", "Close" }, hints.Select(h => h.Label));
            Assert.Equal(new[] { "A", HintSets.LeftRight, "B" }, hints.Select(h => h.Key));
        }
    }
}
