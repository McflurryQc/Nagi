using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class GameScreenshotSourcesTests : IDisposable
    {
        private const string Image = "https://example.com/shot.jpg";
        private const string IgdbImage = "https://images.igdb.com/igdb/image/upload/t_1080p/sc42.jpg";
        private readonly string folder = Path.Combine(Path.GetTempPath(), "nagi-shots-" + Guid.NewGuid());
        private readonly List<string> calls = new List<string>();
        private readonly Game game = new Game("Game:  Title\u2122") { Id = Guid.NewGuid() };
        private DateTime now = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

        [Fact]
        public async Task KnownSteamDetailsWinAndAreLimitedToTwelve()
        {
            KnownSteam();
            WriteExtraMetadata("Game Title");
            var urls = Enumerable.Range(1, 13).Select(i => Image + "?" + i).ToArray();
            var sources = Sources(_ => new StoreDetails { Screenshots = urls });

            Assert.Equal(urls.Take(12), await sources.Read(game, "ca"));
            Assert.Equal(new[] { "steam:42:ca" }, calls);
            Assert.Contains("\"Source\":\"steam\"", Saved());
        }

        [Fact]
        public async Task ExtraMetadataWinsWhenKnownSteamDetailsHaveNoScreenshots()
        {
            KnownSteam();
            WriteExtraMetadata("GAME\u00ae TITLE\u00a9!");
            var sources = Sources(_ => new StoreDetails { Background = "https://example.com/background.jpg" });

            Assert.Equal(new[] { Image }, await sources.Read(game, "ca"));
            Assert.Equal(new[] { "steam:42:ca" }, calls);
            Assert.Contains("\"Source\":\"extra-metadata-loader\"", Saved());
        }

        [Fact]
        public async Task WrongExtraMetadataNameFallsThroughToSteamSearch()
        {
            WriteExtraMetadata("Game Title 2");
            var sources = Sources(_ => new StoreDetails { Screenshots = new[] { Image + "?steam" } }, _ => 88);

            Assert.Equal(new[] { Image + "?steam" }, await sources.Read(game, "ca"));
            Assert.Equal(new[] { "name:" + game.Name, "steam:88:ca" }, calls);
            Assert.Contains("\"Source\":\"steam-search\"", Saved());
        }

        [Fact]
        public async Task IgdbIsTriedAfterEmptySteamSearchDetails()
        {
            var sources = Sources(search: _ => 88, igdb: IgdbMatch);

            Assert.Equal(new[] { IgdbImage }, await sources.Read(game, "ca"));
            Assert.Equal(new[] { "name:" + game.Name, "steam:88:ca", "search", "game/42" }, calls);
            Assert.Contains("\"Source\":\"igdb\"", Saved());
        }

        [Fact]
        public async Task ConsoleGamesSkipSteamNameSearchAndUseFirstExactIgdbMatch()
        {
            var sources = Sources(search: _ => 88, igdb: IgdbMatch);
            var maySearch = SteamAppIds.MaySearch(new[] { "nintendo_switch" }, new[] { "Nintendo Switch" });

            Assert.Equal(new[] { IgdbImage }, await sources.Read(game.Id, game.Name, null, maySearch, "ca"));
            Assert.Equal(new[] { "search", "game/42" }, calls);
        }

        [Theory]
        [InlineData("{\"Data\":[{\"id\":42,\"name\":\"Game Title Deluxe Edition\"}]}")]
        [InlineData("{\"Error\":\"unavailable\",\"Data\":[{\"id\":42,\"name\":\"Game Title\"}]}")]
        [InlineData("unreadable")]
        public async Task IgdbWithoutAnExactMatchOrWithAnErrorMakesNoGameRequest(string reply)
        {
            Assert.Empty(await Sources(igdb: (_, __) => reply).Read(game, "ca"));
            Assert.Equal(new[] { "name:" + game.Name, "search" }, calls);
        }

        [Fact]
        public async Task IgdbGameResponseCanHaveInlineScreenshots()
        {
            var sources = Sources(igdb: (url, body) => body != null
                ? IgdbMatch(url, body)
                : "{\"data\":{\"screenshots\":[{\"image_id\":\"sc42\"}]}}");

            Assert.Equal(new[] { IgdbImage }, await sources.Read(game, "ca"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task PositiveAndNegativeResultsSurviveReopeningAndExpireAfterThirtyDays(bool found)
        {
            KnownSteam();
            var original = found ? new[] { Image } : Array.Empty<string>();
            Assert.Equal(original, await Sources(_ => new StoreDetails { Screenshots = original }).Read(game, "ca"));
            Assert.Contains(found ? "\"Source\":\"steam\"" : "\"Source\":\"none\"", Saved());
            calls.Clear();

            now = now.AddDays(30).AddSeconds(-1);
            var reopened = Sources(_ => new StoreDetails { Screenshots = new[] { Image + "?fresh" } });
            Assert.Equal(original, await reopened.Read(game, "ca"));
            Assert.Empty(calls);

            now = now.AddSeconds(1);
            Assert.Equal(new[] { Image + "?fresh" }, await reopened.Read(game, "ca"));
            Assert.Equal(new[] { "steam:42:ca" }, calls);
        }

        [Fact]
        public async Task SteamSharesTheChipSearchWithoutAcceptingItsEditionFallback()
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "steam-app-ids.json");
            new SteamSearchMemory(path).Remember(game.Name, 99);
            var memory = new SteamSearchMemory(path);
            var searches = 0;
            Func<string, Task<IList<StoreResult>>> search = _ =>
            {
                searches++;
                return Task.FromResult<IList<StoreResult>>(new[] { new StoreResult(99, "Game Title Deluxe Edition", "app") });
            };

            Assert.Equal(99, await memory.Find(game.Name, search));
            Assert.Equal(0, searches);
            Assert.Null(await memory.Find(game.Name, search, exact: true));
            Assert.Null(await memory.Find(game.Name, search, exact: true));
            Assert.Equal(1, searches);
        }

        [Fact]
        public async Task ScreenshotsAndTheChipShareAnInFlightSteamSearch()
        {
            Directory.CreateDirectory(folder);
            var memory = new SteamSearchMemory(Path.Combine(folder, "steam-app-ids.json"));
            var response = new TaskCompletionSource<IList<StoreResult>>();
            var searches = 0;
            Func<string, Task<IList<StoreResult>>> search = _ =>
            {
                System.Threading.Interlocked.Increment(ref searches);
                return response.Task;
            };

            var players = memory.Find(game.Name, search);
            var screenshots = memory.Find(game.Name, search, exact: true);
            response.SetResult(new[]
            {
                new StoreResult(99, "Game Title Deluxe Edition", "app"),
                new StoreResult(42, "Game Title!", "app")
            });

            Assert.Equal(99, await players);
            Assert.Equal(42, await screenshots);
            Assert.Equal(1, searches);
        }

        [Fact]
        public async Task SteamPinBypassesAutomaticAndUsesItsOwnCache()
        {
            KnownSteam();
            var source = Sources(_ => new StoreDetails { Screenshots = new[] { Image } });
            await source.Read(game, "ca");
            var choice = ScreenshotChoice.Pin(ScreenshotSource.Steam, "99");

            Assert.Equal(new[] { Image }, await source.RequestFor(game, "ca", choice: choice).Images);
            Assert.Equal(new[] { Image }, await Sources().Read(game, "ca"));
            Assert.Equal(new[] { "steam:42:ca", "steam:99:ca" }, calls);
            Assert.Contains("\"Source\":\"steam\"", Saved());
        }

        [Fact]
        public async Task IgdbPinUsesTheExactEntryEvenWhenTheTitleDiffers()
        {
            KnownSteam();
            var source = Sources(igdb: (_, __) =>
                "{\"Data\":{\"name\":\"Remake\",\"screenshots\":[{\"image_id\":\"sc42\"}]}}");
            var choice = ScreenshotChoice.Pin(ScreenshotSource.Igdb, "88");

            Assert.Equal(new[] { IgdbImage }, await source.RequestFor(game, "ca", choice: choice).Images);
            Assert.Equal(new[] { "game/88" }, calls);
        }

        [Fact]
        public async Task UnavailablePinCanRetryAndHiddenSkipsProviders()
        {
            KnownSteam();
            var source = Sources();
            var choice = ScreenshotChoice.Pin(ScreenshotSource.Steam, "99");

            Assert.Empty(await source.RequestFor(game, "ca", choice: choice).Images);
            Assert.Empty(await source.RequestFor(game, "ca", refresh: true).Images);
            Assert.Empty(await source.RequestFor(game, "ca", choice: ScreenshotChoice.Hidden).Images);
            Assert.Empty(await source.Read(game, "ca"));
            Assert.Equal(new[] { "steam:99:ca", "steam:99:ca" }, calls);
        }

        [Fact]
        public async Task LateResultsCannotReplaceARefreshedCache()
        {
            KnownSteam();
            var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var late = new TaskCompletionSource<StoreDetails>(TaskCreationOptions.RunContinuationsAsynchronously);
            var count = 0;
            var source = new GameScreenshotSources(folder, folder, (_, __) =>
            {
                if (System.Threading.Interlocked.Increment(ref count) != 1)
                    return Task.FromResult(new StoreDetails { Screenshots = new[] { Image + "?new" } });
                started.SetResult(true);
                return late.Task;
            }, _ => Task.FromResult<int?>(null), (_, __) => Task.FromResult("{}"), () => now);

            var first = source.RequestFor(game, "ca");
            await started.Task;
            Assert.Same(first, source.RequestFor(game, "ca"));
            var refreshed = source.RequestFor(game, "ca", refresh: true);
            Assert.Equal(new[] { Image + "?new" }, await refreshed.Images);
            late.SetResult(new StoreDetails { Screenshots = new[] { Image } });
            await first.Images;

            Assert.False(source.IsCurrent(first));
            Assert.True(source.IsCurrent(refreshed));
            Assert.Equal(new[] { Image + "?new" }, await source.Read(game, "ca"));
            Assert.Equal(2, count);
        }

        private void KnownSteam()
        {
            game.PluginId = SteamAppIds.SteamLibrary;
            game.GameId = "42";
        }

        private GameScreenshotSources Sources(Func<int, StoreDetails> details = null,
            Func<string, int?> search = null, Func<string, string, string> igdb = null) =>
            new GameScreenshotSources(folder, Path.Combine(folder, "ExtensionsData"), (id, country) =>
            {
                calls.Add($"steam:{id}:{country}");
                return Task.FromResult(details?.Invoke(id));
            }, name =>
            {
                calls.Add("name:" + name);
                return Task.FromResult(search?.Invoke(name));
            }, (url, body) =>
            {
                calls.Add(url.Replace(GameScreenshotSources.IgdbApi, ""));
                return Task.FromResult(igdb?.Invoke(url, body));
            }, () => now);

        private string IgdbMatch(string url, string body)
        {
            if (url == GameScreenshotSources.IgdbApi + "search" && body == "{\"SearchTerm\":\"" + game.Name + "\"}")
                return "{\"Data\":[{\"id\":5,\"name\":\"Game Title 2\"},{\"id\":42,\"name\":\"game title\"},{\"id\":44,\"name\":\"Game Title\"}]}";
            if (url == GameScreenshotSources.IgdbApi + "game/42" && body == null)
                return "{\"Data\":{\"name\":\"Game Title\",\"screenshots\":[18],\"screenshots_expanded\":[{\"id\":18,\"image_id\":\"sc42\"}]}}";
            return "{}";
        }

        private void WriteExtraMetadata(string name)
        {
            var eml = Path.Combine(folder, "ExtensionsData", "705fdbca-e1fc-4004-b839-1d040b8b4429");
            Directory.CreateDirectory(eml);
            File.WriteAllText(Path.Combine(eml, game.Id + "_SteamAppDetails.json"),
                "{\"66\":{\"success\":true,\"data\":{\"name\":\"" + name + "\",\"screenshots\":[{\"path_full\":\"" + Image + "\"}]}}}");
        }

        private string Saved() => File.ReadAllText(Path.Combine(folder, "GameScreenshots", game.Id + ".json"));

        public void Dispose()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
