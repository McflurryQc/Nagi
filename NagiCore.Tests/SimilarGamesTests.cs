using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using Xunit;

namespace Nagi.Core.Tests
{
    public class SimilarGamesTests
    {
        private readonly Guid series = Guid.NewGuid();
        private readonly Guid dev = Guid.NewGuid();
        private readonly Guid action = Guid.NewGuid();
        private readonly Guid puzzle = Guid.NewGuid();
        private readonly SimilarGames query = new SimilarGames { Current = Guid.NewGuid(), Name = "Nova" };

        public SimilarGamesTests()
        {
            query.Series.Add(series);
            query.Developers.Add(dev, "Studio");
            query.Genres.Add(action, "Action");
            query.Genres.Add(puzzle, "Puzzle");
            query.Genres.Add(Guid.Empty, "Invalid");
        }

        private LibraryCandidate Game(string name, bool sequel = true, bool studio = false, params Guid[] genres) =>
            new LibraryCandidate
            {
                Id = Guid.NewGuid(), Name = name, Series = sequel ? new[] { series } : null,
                Developers = studio ? new[] { dev } : null, Genres = genres
            };

        [Fact]
        public void EvidenceDeterminesOrderAndReason()
        {
            var matches = query.Rank(new[]
            {
                Game("Bare", false), Game("Only studio", false, true), Game("Only genre", false, false, action, action, Guid.Empty),
                Game("A", false, false, puzzle, action), Game("B", false, true, puzzle),
                Game("C"), Game("D", true, true), Game("E", true, true, action)
            });
            Assert.Equal(new[] { "E", "D", "C", "B", "A" }, matches.Select(m => m.Name));
            Assert.Equal(new[] { "Same series · Studio", "Same series · Studio", "Same series", "Studio · Puzzle", "Action · Puzzle" },
                matches.Select(m => m.Reason));
        }

        [Fact]
        public void GroupBeforeLimitingAndUseInstallOnlyToBreakEqualEvidence()
        {
            var hidden = Game("Hidden");
            hidden.Hidden = true;
            var self = Game("Other");
            self.Id = query.Current;
            var installed = Game("Arc™: Deluxe Edition");
            installed.Installed = true;
            var weak = Game("Echo", false, true, action);
            weak.Installed = true;
            var games = new[]
            {
                Game("Arc"), hidden, self, Game(null), Game(" "), Game("NOVA® - Ultimate Edition"), Game("Nova"),
                Game("Nova 2"), Game("Nova Remake"), Game("Nova: Dawn"), Game("Z"), installed, weak, Game("Echo Gold Edition")
            };
            var ranked = query.Rank(games);
            Assert.Equal(new[] { installed.Name, "Echo Gold Edition", "Nova 2", "Nova: Dawn", "Nova Remake" }, ranked.Select(m => m.Name));
            Assert.Equal(ranked.Select(m => m.Id), query.Rank(games.Reverse()).Select(m => m.Id));
        }

        [Fact]
        public void TenThousandRecordsHaveStableTieBreaks()
        {
            var games = Enumerable.Range(0, 10000).Select(i => Game("Title " + (i % 5000).ToString("D4"))).ToArray();
            var expected = Enumerable.Range(0, 5).Select(i => new[] { games[i].Id, games[i + 5000].Id }.Min());
            Assert.Equal(expected, query.Rank(games.Reverse()).Select(m => m.Id));
        }

        [Fact]
        public async Task OnlyCurrentResultsReadLocalArtAndStaleDecodesAreDropped()
        {
            var matches = query.Rank(Enumerable.Range(1, 10).Select(i => Game("Game " + i)));
            var item = new Playnite.SDK.Models.Game { BackgroundImage = "https://example.org/game", CoverImage = "cover", Icon = "icon" };
            var reads = 0;
            var image = new DrawingImage();
            await GamePage.LoadSimilarArt(matches, () => true, id => id == matches[0].Id ? null : item,
                path => path, file =>
                {
                    reads++;
                    return Task.FromResult<ImageSource>(file == "icon" ? image : null);
                });
            Assert.Equal(8, reads);
            Assert.Null(matches[0].Picture);
            Assert.All(matches.Skip(1), match => Assert.True(match.Contain && match.Picture == image));

            var revision = 1;
            await GamePage.LoadSimilarArt(matches, () => revision == 1, id => item, path => path, file =>
            {
                revision++;
                return Task.FromResult<ImageSource>(image);
            });
            Assert.Equal(2, revision);
            Assert.Null(matches[0].Picture);
        }

        [Fact]
        public async Task UnreadableArtworkFallsBackWithoutSkippingLaterGames()
        {
            var matches = query.Rank(new[] { Game("First"), Game("Second") });
            var item = new Playnite.SDK.Models.Game { BackgroundImage = "invalid", CoverImage = "missing", Icon = "icon" };
            var icon = new DrawingImage();
            await GamePage.LoadSimilarArt(matches, () => true, id => item,
                path => path == "invalid" ? throw new ArgumentException() : path,
                file => file == "missing" ? Task.FromException<ImageSource>(new System.IO.IOException()) : Task.FromResult<ImageSource>(icon));
            Assert.Equal(2, matches.Length);
            Assert.All(matches, match => Assert.Same(icon, match.Picture));
        }

        [Fact]
        public void HistorySkipsRemovedGamesAndProfileChangeInvalidatesBothLookupsAndStoreReturns()
        {
            var trail = new GamePage.GameHistory();
            var root = new GamePage.GameVisit { Parent = Guid.NewGuid(), Name = "Root", Index = 2 };
            var removed = new GamePage.GameVisit { Parent = Guid.NewGuid() };
            trail.Push(root);
            trail.Push(removed);
            var snapshot = trail.Snapshot();
            Assert.Same(root, trail.Previous(id => id != removed.Parent));
            Assert.Null(trail.Previous(id => true));
            foreach (var visit in snapshot) trail.Push(visit);
            var profile = trail.Profile;
            var lookup = trail.Invalidate();
            trail.ChangeProfile();
            Assert.NotEqual(profile, trail.Profile);
            Assert.NotEqual(lookup, trail.Revision);
            Assert.Empty(trail.Snapshot());
        }

        [Theory]
        [InlineData("https://example.org/art.jpg", false)]
        [InlineData(@"\\server\share\cover.png", false)]
        [InlineData("file://server/share/photo", false)]
        [InlineData("game/cover.jpg", true)]
        [InlineData(@"C:\Games\icon.png", true)]
        public void ShelfArtIsLocal(string path, bool accepted) => Assert.Equal(accepted, GamePage.LocalArt(path));
    }
}
