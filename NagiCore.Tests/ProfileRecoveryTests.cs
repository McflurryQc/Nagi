using System;
using System.Collections.Generic;
using System.IO;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class ProfileRecoveryTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "NagiProfileTests", Guid.NewGuid().ToString("N"));
        private readonly List<string> errors = new List<string>();
        private readonly ProfileStore store;
        private readonly ProfileRecord player;
        private readonly Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid();
        private string Recovery => ProfileRecovery.PathFor(store.SettingsPath(player.Id));

        public ProfileRecoveryTests()
        {
            store = new ProfileStore(folder, (message, error) => errors.Add(message));
            player = store.Add("Alex", AvatarChoice.Color(0), DateTime.Now);
            player.Personal.Lists.Add(new GameCollection { Id = Guid.NewGuid(), Name = "Old", Members = { a } });
            player.Favorites.AddRange(new[] { b, c, a });
            store.SignedInId = player.Id;
            Assert.True(store.Save());
        }

        public void Dispose() => Directory.Delete(folder, true);

        private ProfileRecord Reload(string extra = "")
        {
            File.WriteAllText(store.FilePath, "{\"Profiles\":[{\"Id\":\"" + player.Id +
                "\",\"Name\":\"Renamed\",\"Favorites\":[\"" + a + "\",\"" + b + "\"]" + extra + "}]}");
            Assert.Equal(ProfilesLoad.Loaded, store.Load(DateTime.Now));
            return Assert.Single(store.Profiles);
        }

        [Fact]
        public void RestoresPersonalDataWithoutUndoingLegacyChanges()
        {
            var time = DateTime.UtcNow.AddDays(-1);
            player.Personal.RecapDismissals[c.ToString()] = time.Ticks;
            player.Personal.Lists.Add(new GameCollection { Id = Guid.NewGuid(), Name = "Smart", Smart = SmartDefinition.Template(1) });
            player.Personal.Lists.Add(new GameCollection { Id = Guid.NewGuid(), Name = "Future", Smart = new { Version = 99 } });
            player.SteamAvatarUrl = "private";
            Assert.True(store.Save());
            Assert.DoesNotContain("private", File.ReadAllText(Recovery));
            File.WriteAllText(Recovery + ".tmp", "interrupted");
            var current = Reload();
            Assert.Equal("Renamed", current.Name);
            Assert.Equal(new[] { b, a }, current.Favorites);
            Assert.True(current.Personal.Dismissed(c, time));
            Assert.Equal(a, Assert.Single(current.Personal.Lists[0].Members));
            Assert.NotNull(current.Personal.Lists[1].Definition);
            Assert.NotNull(current.Personal.Lists[2].Smart);
            Assert.Empty(errors);
        }

        [Theory]
        [InlineData("null")]
        [InlineData("{}")]
        [InlineData("{\"Lists\":[]}")]
        public void ExplicitPersonalBlockWins(string data)
        {
            var current = Reload(",\"Personal\":" + data);
            Assert.Empty(current.Personal.Lists);
            Assert.Equal(new[] { a, b }, current.Favorites);
        }

        [Fact]
        public void RecoveryRequiresMatchingIdentityAndVersion()
        {
            var original = File.ReadAllText(Recovery);
            foreach (var text in new[] { original.Replace(player.Id.ToString(), Guid.NewGuid().ToString()),
                original.Replace("\"Version\":1", "\"Version\":2"), "{", null })
            {
                if (text == null) File.Delete(Recovery);
                else File.WriteAllText(Recovery, text);
                var current = Reload();
                Assert.Empty(current.Personal.Lists);
                Assert.Equal(new[] { a, b }, current.Favorites);
            }
        }

        [Fact]
        public void RecoveryFailureDoesNotRollBackThePrimaryOrRestoreStaleLists()
        {
            Directory.CreateDirectory(Recovery + ".tmp");
            player.Personal.Lists.Clear();
            Assert.True(store.Save());
            Assert.Single(errors);
            Assert.False(File.Exists(Recovery));
            Directory.Delete(Recovery + ".tmp");
            Assert.True(store.Save());
            Assert.True(File.Exists(Recovery));
            Assert.Empty(Reload().Personal.Lists);
        }

        [Fact]
        public void PrimaryFailureLeavesPreviousRecoveryUntouched()
        {
            var original = File.ReadAllText(Recovery);
            Directory.CreateDirectory(store.FilePath + ".tmp");
            player.Personal.Lists.Clear();
            Assert.False(store.Save());
            Assert.Equal(original, File.ReadAllText(Recovery));
        }

        [Fact]
        public void DeletedProfileCannotReturnUnderTheSameName()
        {
            var other = store.Add("Other", AvatarChoice.Color(1), DateTime.Now);
            store.SignedInId = other.Id;
            Assert.True(store.Remove(player.Id));
            Assert.False(File.Exists(Recovery));
            var replacement = store.Add(player.Name, AvatarChoice.Color(0), DateTime.Now);
            Assert.True(store.Save());
            Assert.Equal(ProfilesLoad.Loaded, store.Load(DateTime.Now));
            Assert.Empty(store.Find(replacement.Id).Personal.Lists);
            Assert.Null(store.Find(player.Id));
        }
    }
}
