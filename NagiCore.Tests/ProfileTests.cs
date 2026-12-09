using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class ProfileTests : IDisposable
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 3, 18, 0, 0);

        private readonly string folder = Path.Combine(Path.GetTempPath(), "NagiProfileTests", Guid.NewGuid().ToString("N"));
        private readonly List<string> errors = new List<string>();

        public void Dispose()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        private ProfileStore NewStore() => new ProfileStore(folder, (message, error) => errors.Add(message));

        [Theory]
        [InlineData("", "Type a name")]
        [InlineData("   ", "Type a name")]
        [InlineData("A name far longer than twenty", "Up to 20 characters")]
        [InlineData("keven", "Keven is already a profile")]
        [InlineData("  KEVEN ", "Keven is already a profile")]
        [InlineData("Kev  en", null)]
        [InlineData("keven  gauthier", "Keven Gauthier is already a profile")]
        [InlineData("Mia", null)]
        [InlineData("  Mia  ", null)]
        public void NamesAreShortAndUnique(string typed, string problem)
        {
            Assert.Equal(problem, ProfileRules.NameProblem(typed, new[] { "Keven", "Keven Gauthier" }));
        }

        [Fact]
        public void AtMostEightProfiles()
        {
            Assert.True(ProfileRules.CanAdd(7));
            Assert.False(ProfileRules.CanAdd(8));
        }

        [Fact]
        public void DirectEditorOpensTheSignedInNameAndBackClosesIt()
        {
            var store = NewStore();
            store.Load(Now);
            store.Add("Ari", AvatarChoice.Color(0), Now);
            store.SignedInId = store.Add("Mia", AvatarChoice.Color(2), Now).Id;
            Assert.True(store.Save());

            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var keeper = new ProfileKeeper(null, folder, Path.Combine(folder, "settings.json"));
                    keeper.Begin();
                    var screen = new ProfilesScreen(null, new LiveState(), new MotionPublisher(new ResourceDictionary()), keeper);
                    var host = new ContentControl { Name = ProfilesScreen.HostName };
                    var window = new Window { Content = host, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                    window.Show();
                    Assert.True(screen.Attach(window));
                    var model = (ProfilesModel)host.Content;
                    screen.OpenEditor();
                    Assert.True(screen.IsOpen);
                    Assert.Equal(ProfileStep.Name, model.Step);
                    Assert.Equal("Mia", model.NameField.Label);
                    Assert.True(model.NameField.IsFocused);

                    var closed = false;
                    screen.Closed += () => closed = true;
                    screen.Handle(new NagiInput(PadButton.B, NagiAction.Back, InputKind.Press, InputSource.Controller));
                    Assert.True(closed);
                    Assert.False(screen.IsOpen);
                    window.Close();
                }
                catch (Exception e) { failure = e; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(failure);
        }

        [Fact]
        public void TheSignedInAndTheLastProfileStay()
        {
            var keven = Guid.NewGuid();
            var mia = Guid.NewGuid();

            Assert.True(ProfileRules.CanRemove(mia, keven, 2));
            Assert.False(ProfileRules.CanRemove(keven, keven, 2));
            Assert.False(ProfileRules.CanRemove(mia, Guid.Empty, 1));
        }

        [Fact]
        public void FirstNameIsCutToTwentyCharacters()
        {
            Assert.Equal("Keven", ProfileRules.FirstName(" Keven "));
            Assert.Equal("Player", ProfileRules.FirstName(""));
            Assert.Equal("Someone With A Very", ProfileRules.FirstName("Someone With A Very Long Display Name"));
        }

        [Theory]
        [InlineData("color:3", 3, null)]
        [InlineData("color:12", 7, null)]
        [InlineData("picture:mia.png", 0, "mia.png")]
        [InlineData("picture:", 0, null)]
        [InlineData(null, 0, null)]
        [InlineData("nonsense", 0, null)]
        public void AvatarsParse(string text, int color, string picture)
        {
            var avatar = AvatarChoice.Parse(text);

            Assert.Equal(color, avatar.ColorIndex);
            Assert.Equal(picture, avatar.Picture);
        }

        [Fact]
        public void LastPlayedLine()
        {
            Assert.Equal("Hades II · 2 h ago", ProfileText.LastPlayed("Hades II", Now.AddHours(-2), Now));
            Assert.Equal("Stardew Valley · yesterday", ProfileText.LastPlayed("Stardew Valley", Now.AddDays(-1), Now));
            Assert.Equal("Not played yet", ProfileText.LastPlayed(null, Now, Now));
            Assert.Equal("Not played yet", ProfileText.LastPlayed("Hades II", null, Now));
        }

        [Theory]
        [InlineData(ButtonStyle.Xbox, "A", "B", "X")]
        [InlineData(ButtonStyle.PlayStation, "✕", "◯", "▢")]
        public void ProfileHints(ButtonStyle style, string a, string b, string x)
        {
            string Read(HintPlace place) => string.Join(" · ", HintSets.For(place, style).Select(h => h.Key + " " + h.Label));

            Assert.Equal(a + " Sign in · " + x + " Edit", Read(HintPlace.WhoIsPlaying));
            Assert.Equal(a + " Add profile", Read(HintPlace.WhoIsPlayingAdd));
            Assert.Equal(a + " Select · " + b + " Back", Read(HintPlace.ProfileName));
            Assert.Equal(a + " Select · " + b + " Back", Read(HintPlace.ProfileAvatar));
            Assert.Equal(a + " Switch profile · " + b + " Close", Read(HintPlace.QuickMenuProfile));
        }

        [Fact]
        public void OnlyDifferingFavoriteFlagsFlip()
        {
            var hollow = Guid.NewGuid();
            var zelda = Guid.NewGuid();
            var hades = Guid.NewGuid();
            var flags = new Dictionary<Guid, bool> { [hollow] = true, [zelda] = false, [hades] = true };

            var flip = ProfileFavorites.ToFlip(flags, new HashSet<Guid> { hollow, zelda, Guid.NewGuid() });

            Assert.Equal(new[] { zelda, hades }, flip);
        }

        [Fact]
        public void NagisOwnWritesAreNotFollowed()
        {
            var hollow = Guid.NewGuid();
            var favorites = new List<Guid> { hollow };

            Assert.False(ProfileFavorites.Follow(favorites, hollow, true));
            Assert.True(ProfileFavorites.Follow(favorites, hollow, false));
            Assert.True(ProfileFavorites.Follow(favorites, Guid.NewGuid(), true));
        }

        [Fact]
        public void MissingFileMeansNoProfiles()
        {
            var store = NewStore();

            Assert.Equal(ProfilesLoad.Missing, store.Load(Now));
            Assert.Empty(store.Profiles);
        }

        [Fact]
        public void ProfilesRoundTrip()
        {
            var store = NewStore();
            store.Load(Now);
            var game = Guid.NewGuid();
            var keven = store.Add("Keven", AvatarChoice.Color(0), Now);
            keven.Favorites.Add(game);
            keven.LastGameId = game;
            keven.LastPlayedAt = Now.AddHours(-2);
            var mia = store.Add("Mia", AvatarChoice.OfPicture(@"C:\x\mia.png"), Now);
            store.SignedInId = mia.Id;
            Assert.True(store.Save());

            var again = NewStore();
            Assert.Equal(ProfilesLoad.Loaded, again.Load(Now));
            Assert.Equal(new[] { "Keven", "Mia" }, again.Profiles.Select(p => p.Name));
            Assert.Equal(mia.Id, again.SignedInId);
            Assert.Equal(new[] { game }, again.Profiles[0].Favorites);
            Assert.Equal(game, again.Profiles[0].LastGameId);
            Assert.Equal(Now.AddHours(-2), again.Profiles[0].LastPlayedAt);
            Assert.Equal("picture:mia.png", again.Profiles[1].Avatar);
            Assert.Empty(errors);
        }

        [Fact]
        public void DamagedFileIsSetAside()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, ProfileStore.FileName), "{ not json");
            var store = NewStore();

            Assert.Equal(ProfilesLoad.Damaged, store.Load(Now));
            Assert.Empty(store.Profiles);
            Assert.False(File.Exists(store.FilePath));
            Assert.True(File.Exists(Path.Combine(folder, "profiles.json.unreadable-20261203-180000")));
            Assert.True(store.Save());
        }

        [Fact]
        public void RemovingDeletesTheProfileFolder()
        {
            var store = NewStore();
            store.Load(Now);
            var mia = store.Add("Mia", AvatarChoice.Color(2), Now);
            var settings = store.SettingsPath(mia.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(settings));
            File.WriteAllText(settings, "{}");

            store.Remove(mia.Id);

            Assert.Empty(store.Profiles);
            Assert.False(Directory.Exists(Path.GetDirectoryName(settings)));
        }
    }
}
