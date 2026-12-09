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
        private readonly Dictionary<Guid, Task<string[]>> pending = new Dictionary<Guid, Task<string[]>>();

        internal GameScreenshotSources(string dataDir, string extensionsData,
            Func<int, string, Task<StoreDetails>> steamDetails, Func<string, Task<int?>> steamByName,
            Func<string, string, Task<string>> igdbRequest, Func<DateTime> now = null)
        {
            cacheFolder = Path.Combine(dataDir, "GameScreenshots");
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
            lock (pending)
            {
                if (!pending.TryGetValue(id, out var task))
                    pending[id] = task = Task.Run(() => Resolve(id, name, appId, maySearch, country));
                return task;
            }
        }

        private async Task<string[]> Resolve(Guid id, string name, int? knownId, bool maySearch, string country)
        {
            try
            {
                var key = StoreMatch.ExactName(name);
                var path = Path.Combine(cacheFolder, id + ".json");
                var saved = Load(path);
                var age = now() - (saved?.SavedAt ?? DateTime.MinValue);
                if (saved?.Urls != null && saved.Name == key && age >= TimeSpan.Zero && age < Fresh)
                    return saved.Urls;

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

                Save(path, new SavedShots { Name = key, Source = urls.Length == 0 ? "none" : source, Urls = urls, SavedAt = now() });
                return urls;
            }
            finally
            {
                lock (pending) pending.Remove(id);
            }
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

                var data = IgdbData(await igdbRequest(IgdbApi + "game/" + id.ToString(CultureInfo.InvariantCulture), null).ConfigureAwait(false));
                var returnedName = SteamWeb.At(data, "name") as string;
                if (returnedName != null && StoreMatch.ExactName(returnedName) != key) return Array.Empty<string>();
                return Images(SteamWeb.At(data, "screenshots_expanded"), "image_id")
                    .Concat(Images(SteamWeb.At(data, "screenshots"), "image_id"))
                    .Where(image => Regex.IsMatch(image, @"\A[a-zA-Z0-9_]+\z"))
                    .Distinct().Take(12).Select(image => IgdbImages + image + ".jpg").ToArray();
            }
            catch (Exception)
            {
                return Array.Empty<string>();
            }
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
    }
}
