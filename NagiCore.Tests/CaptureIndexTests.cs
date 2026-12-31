using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class CaptureIndexTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "nagi-captures-" + Guid.NewGuid());

        public void Dispose()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        private string Steam => Path.Combine(root, "Steam");
        private string GameBar => Path.Combine(root, "Captures");

        private string Write(params string[] parts)
        {
            var file = Path.Combine(new[] { root }.Concat(parts).ToArray());
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "x");
            return file;
        }

        private static CaptureGame Game(string name, string appId = null, DateTime? played = null) =>
            new CaptureGame { Id = Guid.NewGuid(), Name = name, SteamAppId = appId, LastPlayed = played };

        [Fact]
        public void GalleryScansBothSourcesAndKeepsOriginals()
        {
            var steamGame = Game("Night", "42");
            var duplicate = Game("Night");
            var file = Write("Captures", "Night 2026-12-24 20-45-00.mp4");
            var time = File.GetLastWriteTimeUtc(file);
            var bytes = File.ReadAllBytes(file);
            foreach (var account in new[] { "11", "22" })
                Write("Steam", "userdata", account, "760", "remote", "42", "screenshots", "undated.jpg");
            Write("Captures", "Unknown.png");
            var games = new[] { duplicate, steamGame, Game("Other", "42") };
            var files = CaptureIndex.Gallery(Steam, GameBar, games);
            Assert.Equal(3, files.Count);
            Assert.Equal(2, files.Count(f => f.Steam));
            Assert.Equal(steamGame.Id, files.Single(f => f.Media.IsClip).Game.Id);
            Assert.All(files.Where(f => f.Steam), f => Assert.Equal(File.GetCreationTime(f.Media.Path), f.Media.Taken));
            Assert.Equal(time, File.GetLastWriteTimeUtc(file));
            Assert.Equal(bytes, File.ReadAllBytes(file));
            steamGame.Hidden = true;
            Assert.Empty(CaptureIndex.Gallery(Steam, GameBar, games));
            Assert.Empty(CaptureIndex.Gallery(null, null, games));
            Assert.Empty(CaptureIndex.Gallery(Steam, GameBar, new CaptureGame[0]));
        }

        [Fact]
        public void GalleryReadsOnlyTheSignedInSteamAccount()
        {
            var mine = Write("Steam", "userdata", "11", "760", "remote", "42", "screenshots", "mine.jpg");
            Write("Steam", "userdata", "22", "760", "remote", "42", "screenshots", "theirs.jpg");
            var clip = Write("Captures", "Night 2026-12-24 20-45-00.mp4");
            var games = new[] { Game("Night", "42") };
            Assert.Equal(new[] { clip, mine }.OrderBy(p => p),
                CaptureIndex.Gallery(Steam, GameBar, games, default, 11).Select(f => f.Media.Path).OrderBy(p => p));
            Assert.Equal(new[] { clip }, CaptureIndex.Gallery(Steam, GameBar, games, default, 0).Select(f => f.Media.Path));
        }

        [Fact]
        public void GalleryCanCancelBeforeEnumeratingFiles()
        {
            var canceled = new System.Threading.CancellationToken(true);
            Assert.Throws<OperationCanceledException>(() => CaptureIndex.Gallery(Steam, GameBar, new[] { Game("A") }, canceled));
        }

        [Fact]
        public void ReadsSteamScreenshotsOfTheGamesApp()
        {
            var shot = Write("Steam", "userdata", "40953429", "760", "remote", "3513350", "screenshots", "20260310123605_1.jpg");
            Write("Steam", "userdata", "40953429", "760", "remote", "3513350", "screenshots", "thumbnails", "20260310123605_1.jpg");
            Write("Steam", "userdata", "40953429", "760", "remote", "999", "screenshots", "20260310123605_1.jpg");
            var game = Game("Phantom Blade Zero", "3513350");

            var found = CaptureIndex.Find(Steam, GameBar, game, new[] { game });

            var capture = Assert.Single(found);
            Assert.Equal(shot, capture.Path);
            Assert.Equal(CaptureKind.Screenshot, capture.Kind);
            Assert.Equal(new DateTime(2026, 3, 10, 12, 36, 5), capture.Taken);
        }

        [Fact]
        public void GuideRequiresCurrentSteamAccountGameAndExistingFile()
        {
            var shot = Write("Steam", "userdata", "1", "760", "remote", "10", "screenshots", "20260101000000_1.jpg");
            Write("Steam", "userdata", "2", "760", "remote", "10", "screenshots", "20260102000000_1.png");
            Write("Steam", "userdata", "1", "760", "remote", "11", "screenshots", "20260102000000_1.png");
            var game = Game("A", "10");
            Assert.Empty(CaptureIndex.Find(Steam, GameBar, game, new[] { game }, 0));
            Assert.Equal(shot, Assert.Single(CaptureIndex.Find(Steam, GameBar, game, new[] { game }, 1)).Path);
            File.Delete(shot);
            Assert.Empty(CaptureIndex.Find(Steam, GameBar, game, new[] { game }, 1));
        }

        [Fact]
        public void ReadsEverySteamAccount()
        {
            Write("Steam", "userdata", "1", "760", "remote", "10", "screenshots", "20260101000000_1.jpg");
            Write("Steam", "userdata", "2", "760", "remote", "10", "screenshots", "20260102000000_1.png");
            var game = Game("A", "10");

            var found = CaptureIndex.Find(Steam, GameBar, game, new[] { game });

            Assert.Equal(2, found.Count);
            Assert.True(found[0].Taken > found[1].Taken);
        }

        [Fact]
        public void ReadsGameBarScreenshotsAndClipsByName()
        {
            Write("Captures", "Hollow Knight 2026-10-23 15-39-06.mp4");
            Write("Captures", "Hollow Knight 2026-10-24 10-00-00.png");
            Write("Captures", "Hollow Knight Silksong 2026-10-24 10-00-00.png");
            Write("Captures", "desktop.ini");
            var game = Game("Hollow Knight");

            var found = CaptureIndex.Find(Steam, GameBar, game, new[] { game, Game("Hollow Knight: Silksong") });

            Assert.Equal(2, found.Count);
            Assert.Equal(CaptureKind.Screenshot, found[0].Kind);
            Assert.Equal(CaptureKind.Clip, found[1].Kind);
            Assert.Equal(new DateTime(2026, 10, 23, 15, 39, 6), found[1].Taken);
        }

        [Fact]
        public void MatchesNamesWithForbiddenCharacters()
        {
            Write("Captures", "Onimusha_ Way of the Sword 2026-10-23 15-39-06.png");
            Write("Captures", "DOOM™ Eternal 2026-10-23 15-39-06.png");
            var onimusha = Game("Onimusha: Way of the Sword");
            var doom = Game("DOOM Eternal®");
            var library = new[] { onimusha, doom };

            Assert.Single(CaptureIndex.Find(Steam, GameBar, onimusha, library));
            Assert.Single(CaptureIndex.Find(Steam, GameBar, doom, library));
        }

        [Fact]
        public void AFileBelongsToOneGameOnly()
        {
            Write("Captures", "Tetris 2026-10-23 15-39-06.png");
            var other = Game("Tetris", played: new DateTime(2026, 12, 1));
            var steam = Game("TETRIS", "123", new DateTime(2020, 1, 1));
            var library = new[] { other, steam };

            Assert.Single(CaptureIndex.Find(Steam, GameBar, steam, library));
            Assert.Empty(CaptureIndex.Find(Steam, GameBar, other, library));
        }

        [Fact]
        public void LastPlayedWinsBetweenTwoNamesakesOutsideSteam()
        {
            var older = Game("Celeste", played: new DateTime(2025, 1, 1));
            var newer = Game("Celeste", played: new DateTime(2026, 1, 1));
            Assert.Same(newer, CaptureIndex.Owner(new[] { older, newer }));
        }

        [Fact]
        public void WithoutSteamGameBarStillShows()
        {
            Write("Captures", "Hollow Knight 2026-10-23 15-39-06.png");
            var game = Game("Hollow Knight", "367520");

            Assert.Single(CaptureIndex.Find(null, GameBar, game, new[] { game }));
            Assert.Single(CaptureIndex.Find(Path.Combine(root, "missing"), GameBar, game, new[] { game }));
        }

        [Fact]
        public void MissingFoldersGiveNothing()
        {
            var game = Game("A", "10");
            Assert.Empty(CaptureIndex.Find(Path.Combine(root, "no"), Path.Combine(root, "none"), game, new[] { game }));
            Assert.Empty(CaptureIndex.Find(null, null, game, null));
        }

        [Fact]
        public void UnknownNamesFallBackToTheFileTime()
        {
            var file = Write("Steam", "userdata", "1", "760", "remote", "10", "screenshots", "shot.jpg");
            var made = new DateTime(2025, 5, 5, 5, 5, 5);
            File.SetCreationTime(file, made);
            var game = Game("A", "10");

            Assert.Equal(made, CaptureIndex.Find(Steam, GameBar, game, new[] { game }).Single().Taken);
        }

        [Theory]
        [InlineData("Game 2026-10-23 15-39-06", "en-US", 2026, 10, 23, 15, 39, 6)]
        [InlineData("Desktop 2026.10.23 - 15.39.06.47", "en-US", 2026, 10, 23, 15, 39, 6)]
        [InlineData("Game 10_25_2026 9_45_56 PM", "en-US", 2026, 10, 25, 21, 45, 56)]
        [InlineData("Game 10_25_2026 12_05_00 AM", "en-US", 2026, 10, 25, 0, 5, 0)]
        [InlineData("Game 25_10_2026 21_45_56", "fr-FR", 2026, 10, 25, 21, 45, 56)]
        [InlineData("Game 2026-10-25 21_45_56", "fr-CA", 2026, 10, 25, 21, 45, 56)]
        public void ReadsGameBarDates(string name, string culture, int year, int month, int day, int hour, int minute, int second)
        {
            var taken = CaptureIndex.GameBarDate(name, new CultureInfo(culture), out var prefix);
            Assert.Equal(new DateTime(year, month, day, hour, minute, second), taken);
            Assert.Equal(name.Split(' ')[0], prefix);
        }

        [Fact]
        public void NamesWithoutADateHaveNone()
        {
            Assert.Null(CaptureIndex.GameBarDate("Just a name", CultureInfo.InvariantCulture, out var prefix));
            Assert.Null(prefix);
            Assert.Null(CaptureIndex.SteamDate("shot"));
            Assert.Equal(new DateTime(2025, 11, 14, 18, 39, 19), CaptureIndex.SteamDate("20251114183919_1"));
        }

        [Theory]
        [InlineData("Onimusha: Way of the Sword", "onimusha way of the sword")]
        [InlineData("Onimusha_ Way of the Sword", "onimusha way of the sword")]
        [InlineData("  DOOM™  Eternal® ", "doom eternal")]
        [InlineData("Pokémon", "pokémon")]
        public void NormalisesNames(string name, string expected) => Assert.Equal(expected, CaptureIndex.Normalised(name));
    }
}
