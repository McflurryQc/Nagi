using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    internal sealed class GameScreenshotSources
    {
        internal const string ExtraMetadataLoader = "705fdbca-e1fc-4004-b839-1d040b8b4429";
        internal const string IgdbApi = "https://api2.playnite.link/api/igdb/";
        private const string IgdbImages = "https://images.igdb.com/igdb/image/upload/t_1080p/";
        private static readonly TimeSpan Fresh = TimeSpan.FromDays(30);

        private readonly Func<int, string, Task<StoreDetails>> steamDetails;
        private readonly Func<string, Task<int?>> steamByName;
        private readonly Func<string, string, Task<string>> igdbRequest;
        private readonly string extensionsData;
        private readonly string cacheFolder;
        private readonly Func<DateTime> now;
        private readonly ScreenshotChoices choices;
        private readonly object gate = new object();
        private readonly Dictionary<Guid, Request> pending = new Dictionary<Guid, Request>();
        private readonly Dictionary<Guid, long> generations = new Dictionary<Guid, long>();

        internal GameScreenshotSources(string dataDir, string extensionsData,
            Func<int, string, Task<StoreDetails>> steamDetails, Func<string, Task<int?>> steamByName,
            Func<string, string, Task<string>> igdbRequest, Func<DateTime> now = null)
        {
            cacheFolder = Path.Combine(dataDir, "GameScreenshots");
            choices = new ScreenshotChoices(dataDir);
            this.extensionsData = extensionsData;
            this.steamDetails = steamDetails;
            this.steamByName = steamByName;
            this.igdbRequest = igdbRequest;
            this.now = now ?? (() => DateTime.UtcNow);
        }

        internal static Func<string, string, Task<string>> Web(string version)
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Nagi/" + version);
            return async (url, json) =>
            {
                if (json == null) return await http.GetStringAsync(url).ConfigureAwait(false);
                using (var content = new StringContent(json, Encoding.UTF8, "application/json"))
                using (var response = await http.PostAsync(url, content).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            };
        }

        internal Task<string[]> Read(Game game, string country) =>
            Read(game.Id, game.Name, SteamAppIds.Known(game), SteamAppIds.MaySearch(game), country);

        internal Task<string[]> Read(Guid id, string name, int? appId, bool maySearch, string country)
        {
            lock (gate) return Start(id, name, appId, maySearch, country).Images;
        }

        internal ScreenshotChoice Choice(Guid id)
        {
            lock (gate) return choices.Get(id);
        }

        internal Request RequestFor(Game game, string country, bool refresh = false, ScreenshotChoice choice = null)
        {
            lock (gate)
            {
                if (choice != null && !choices.Save(game.Id, choice)) return null;
                return Start(game.Id, game.Name, SteamAppIds.Known(game), SteamAppIds.MaySearch(game), country, refresh || choice != null);
            }
        }

        internal bool IsCurrent(Request request)
        {
            lock (gate) return request.Generation == Generation(request.GameId);
        }

        private long Generation(Guid id) => generations.TryGetValue(id, out var generation) ? generation : 0;

        private Request Start(Guid id, string name, int? knownId, bool maySearch, string country, bool refresh = false)
        {
            var choice = choices.Get(id);
            var generation = Generation(id);
            var automatic = choice.Source == ScreenshotSource.Automatic;
            var path = Path.Combine(cacheFolder, id + (automatic ? ".json" : ".pinned.json"));
            if (refresh)
            {
                generations[id] = ++generation;
                pending.Remove(id);
                if (choice.Source != ScreenshotSource.Hidden)
                {
                    try { File.Delete(path); }
                    catch (Exception e) { NagiLog.Error("Could not clear screenshot results", e); }
                }
            }

            if (choice.Source == ScreenshotSource.Hidden)
                return new Request(id, generation, choice, Task.FromResult(Array.Empty<string>()));
            if (pending.TryGetValue(id, out var request)) return request;

            var images = Task.Run(async () =>
            {
                try { return await Resolve(id, generation, path, choice, name, knownId, maySearch, country, refresh).ConfigureAwait(false); }
                finally
                {
                    lock (gate)
                    {
                        if (generation == Generation(id)) pending.Remove(id);
                    }
                }
            });
            return pending[id] = new Request(id, generation, choice, images);
        }

        private async Task<string[]> Resolve(Guid id, long generation, string path, ScreenshotChoice choice,
            string name, int? knownId, bool maySearch, string country, bool refresh)
        {
            var automatic = choice.Source == ScreenshotSource.Automatic;
            var key = automatic ? StoreMatch.ExactName(name) : choice.Key;
            var saved = refresh ? null : Load(path);
            var age = now() - (saved?.SavedAt ?? DateTime.MinValue);
            if (saved?.Urls != null && saved.Name == key && age >= TimeSpan.Zero && age < Fresh)
                return saved.Urls;

            string[] urls;
            string source;
            if (choice.Source == ScreenshotSource.Steam)
            {
                urls = await Steam(choice.Id, country).ConfigureAwait(false);
                source = "steam";
            }
            else if (choice.Source == ScreenshotSource.Igdb)
            {
                try { urls = await IgdbGame(choice.Id, null).ConfigureAwait(false); }
                catch (Exception e)
                {
                    NagiLog.Error("Game page: pinned IGDB screenshots failed", e);
                    urls = Array.Empty<string>();
                }
                source = "igdb";
            }
            else
            {
                var result = await Automatic(id, name, key, knownId, maySearch, country).ConfigureAwait(false);
                urls = result.Urls;
                source = result.Source;
            }

            lock (gate)
            {
                if (generation == Generation(id) && (automatic || urls.Length > 0))
                    Save(path, new SavedShots { Name = key, Source = urls.Length == 0 ? "none" : source, Urls = urls, SavedAt = now() });
            }
            return urls;
        }

        private async Task<SavedShots> Automatic(Guid id, string name, string key,
            int? knownId, bool maySearch, string country)
        {
            var urls = await Steam(knownId, country).ConfigureAwait(false);
            var source = "steam";
            if (urls.Length == 0)
            {
                urls = ExtraMetadata(id, key);
                source = "extra-metadata-loader";
            }

            if (urls.Length == 0 && maySearch && key.Length > 0)
            {
                urls = await SearchSteam(name, knownId, country).ConfigureAwait(false);
                source = "steam-search";
            }

            if (urls.Length == 0 && key.Length > 0)
            {
                urls = await Igdb(name, key).ConfigureAwait(false);
                source = "igdb";
            }

            return new SavedShots { Urls = urls, Source = source };
        }

        private async Task<string[]> Steam(int? appId, string country)
        {
            if (!appId.HasValue) return Array.Empty<string>();
            try
            {
                var details = await steamDetails(appId.Value, country).ConfigureAwait(false);
                return (details?.Screenshots ?? Array.Empty<string>()).Where(IsWebUrl).Take(12).ToArray();
            }
            catch (Exception e)
            {
                NagiLog.Info("Game page: Steam screenshot details failed: " + e.Message);
                return Array.Empty<string>();
            }
        }

        private async Task<string[]> SearchSteam(string name, int? knownId, string country)
        {
            try
            {
                var match = await steamByName(name).ConfigureAwait(false);
                return match == knownId ? Array.Empty<string>() : await Steam(match, country).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                NagiLog.Info("Game page: Steam name search failed: " + e.Message);
                return Array.Empty<string>();
            }
        }

        private string[] ExtraMetadata(Guid id, string key)
        {
            if (key.Length == 0) return Array.Empty<string>();
            var path = Path.Combine(extensionsData, ExtraMetadataLoader, id + "_SteamAppDetails.json");
            try
            {
                if (!File.Exists(path)) return Array.Empty<string>();
                var apps = SteamWeb.Parse(File.ReadAllText(path)) as Dictionary<string, object>;
                if (apps?.Count != 1) return Array.Empty<string>();
                var app = apps.Values.First();
                if (!Equals(SteamWeb.At(app, "success"), true)) return Array.Empty<string>();
                var data = SteamWeb.At(app, "data");
                if (StoreMatch.ExactName(SteamWeb.At(data, "name") as string) != key) return Array.Empty<string>();
                return Images(SteamWeb.At(data, "screenshots"), "path_full").Where(IsWebUrl).Take(12).ToArray();
            }
            catch (Exception e)
            {
                NagiLog.Info("Game page: could not read Extra Metadata Loader details: " + e.Message);
                return Array.Empty<string>();
            }
        }

        private async Task<string[]> Igdb(string name, string key)
        {
            try
            {
                var body = new JavaScriptSerializer().Serialize(new { SearchTerm = name });
                var games = IgdbData(await igdbRequest(IgdbApi + "search", body).ConfigureAwait(false)) as object[];
                var match = games?.FirstOrDefault(game => StoreMatch.ExactName(SteamWeb.At(game, "name") as string) == key);
                var id = SteamWeb.Number(SteamWeb.At(match, "id"));
                if (id <= 0) return Array.Empty<string>();

                return await IgdbGame(id, key).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return Array.Empty<string>();
            }
        }

        private async Task<string[]> IgdbGame(long id, string key)
        {
            var data = IgdbData(await igdbRequest(IgdbApi + "game/" + id.ToString(CultureInfo.InvariantCulture), null).ConfigureAwait(false));
            var returnedName = SteamWeb.At(data, "name") as string;
            if (key != null && returnedName != null && StoreMatch.ExactName(returnedName) != key) return Array.Empty<string>();
            return Images(SteamWeb.At(data, "screenshots_expanded"), "image_id")
                .Concat(Images(SteamWeb.At(data, "screenshots"), "image_id"))
                .Where(image => Regex.IsMatch(image, @"\A[a-zA-Z0-9_]+\z"))
                .Distinct().Take(12).Select(image => IgdbImages + image + ".jpg").ToArray();
        }

        private static object IgdbData(string json)
        {
            var root = SteamWeb.Parse(json);
            var error = (SteamWeb.At(root, "Error") ?? SteamWeb.At(root, "error")) as string;
            return string.IsNullOrEmpty(error) ? SteamWeb.At(root, "Data") ?? SteamWeb.At(root, "data") : null;
        }

        private static IEnumerable<string> Images(object list, string field) =>
            (list as object[] ?? Array.Empty<object>()).Select(item => SteamWeb.At(item, field) as string)
                .Where(image => !string.IsNullOrWhiteSpace(image));

        private static bool IsWebUrl(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var parsed) && (parsed.Scheme == "https" || parsed.Scheme == "http");

        private static SavedShots Load(string path)
        {
            try
            {
                return File.Exists(path) ? new JavaScriptSerializer().Deserialize<SavedShots>(File.ReadAllText(path)) : null;
            }
            catch (Exception e)
            {
                NagiLog.Info("Game page: could not read remembered screenshots: " + e.Message);
                return null;
            }
        }

        private void Save(string path, SavedShots found)
        {
            try
            {
                Directory.CreateDirectory(cacheFolder);
                var part = path + ".tmp";
                File.WriteAllText(part, new JavaScriptSerializer().Serialize(found));
                if (File.Exists(path)) File.Replace(part, path, null);
                else File.Move(part, path);
            }
            catch (Exception e)
            {
                NagiLog.Info("Game page: could not remember screenshots: " + e.Message);
            }
        }

        private sealed class SavedShots
        {
            public string Name { get; set; }
            public string Source { get; set; }
            public string[] Urls { get; set; }
            public DateTime SavedAt { get; set; }
        }

        internal sealed class Request
        {
            internal Request(Guid gameId, long generation, ScreenshotChoice choice, Task<string[]> images)
            {
                GameId = gameId;
                Generation = generation;
                Choice = choice;
                Images = images;
            }

            internal Guid GameId { get; }
            internal long Generation { get; }
            internal ScreenshotChoice Choice { get; }
            internal Task<string[]> Images { get; }
        }
    }
}
