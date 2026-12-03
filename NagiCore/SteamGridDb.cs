using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    public enum KeySource { None, Own, Addon }

    public enum KeyCheck { Accepted, Refused, Unreachable }

    // The key added in Nagi settings, else the one the SteamGridDB metadata add-on keeps (read only).
    public sealed class SquareKeys
    {
        public const string AddonId = "f9a763e1-1ccb-4d7d-b955-d59e708f71c1";

        private static readonly Regex KeyShape = new Regex("^[0-9a-fA-F]{32}$");
        private readonly string addonConfig;

        public SquareKeys(string extensionsDataPath)
        {
            addonConfig = extensionsDataPath == null ? null : Path.Combine(extensionsDataPath, AddonId, "config.json");
        }

        public static bool LooksLikeKey(string key) => key != null && KeyShape.IsMatch(key.Trim());

        public static string KeyInAddonConfig(string json)
        {
            try
            {
                var root = new JavaScriptSerializer().DeserializeObject(json ?? "") as Dictionary<string, object>;
                return root != null && root.TryGetValue("ApiKey", out var key) && key is string text && LooksLikeKey(text) ? text.Trim() : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        public static string OwnKey(NagiSettings settings)
        {
            var key = Secret.Unprotect(settings.SteamGridDbKey);
            return LooksLikeKey(key) ? key.Trim() : null;
        }

        public string AddonKey()
        {
            try
            {
                return addonConfig != null && File.Exists(addonConfig) ? KeyInAddonConfig(File.ReadAllText(addonConfig)) : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }

        public string KeyFor(NagiSettings settings) => OwnKey(settings) ?? AddonKey();

        public KeySource SourceFor(NagiSettings settings) =>
            OwnKey(settings) != null ? KeySource.Own : AddonKey() != null ? KeySource.Addon : KeySource.None;
    }

    public sealed class SquareChoice
    {
        public SquareChoice(string url, string mime)
        {
            Url = url;
            Mime = mime;
        }

        public string Url { get; }

        public string Mime { get; }
    }

    // Reads SteamGridDB's answers: which of its games is ours, and which of its squares to show.
    public static class SquareMatch
    {
        private static readonly int[] Sides = { 1024, 512 };

        // Only the exact name: a near match was often another game (Hades for Hades II).
        public static int? GameId(string autocompleteJson, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var wanted = name.Trim();
            foreach (var hit in Data(autocompleteJson))
            {
                if (string.Equals(Text(hit, "name")?.Trim(), wanted, StringComparison.OrdinalIgnoreCase) && Number(hit, "id") is double id) return (int)id;
            }

            return null;
        }

        // A static square without NSFW, humor or epilepsy marks, the best scored first; SteamGridDB's order breaks ties.
        public static SquareChoice Best(string gridsJson)
        {
            var pick = Data(gridsJson)
                .Select((grid, at) => new { grid, at })
                .Where(x => IsStaticImage(Text(x.grid, "mime")) && IsSquare(x.grid) && !Flag(x.grid, "nsfw") && !Flag(x.grid, "humor") && !Flag(x.grid, "epilepsy"))
                .Where(x => IsHttps(Text(x.grid, "url")))
                .OrderByDescending(x => Score(x.grid))
                .ThenBy(x => x.at)
                .FirstOrDefault();
            return pick == null ? null : new SquareChoice(Text(pick.grid, "url"), Text(pick.grid, "mime"));
        }

        private static bool IsStaticImage(string mime) => mime == "image/png" || mime == "image/jpeg";

        private static bool IsSquare(Dictionary<string, object> grid) =>
            Number(grid, "width") is double width && Number(grid, "height") is double height && width == height && Sides.Contains((int)width);

        private static bool IsHttps(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

        private static double Score(Dictionary<string, object> grid) =>
            Number(grid, "score") ?? (Number(grid, "upvotes") ?? 0) - (Number(grid, "downvotes") ?? 0);

        private static IEnumerable<Dictionary<string, object>> Data(string json)
        {
            try
            {
                var root = new JavaScriptSerializer().DeserializeObject(json ?? "") as Dictionary<string, object>;
                return root != null && root.TryGetValue("data", out var data) && data is object[] items
                    ? items.OfType<Dictionary<string, object>>().ToList()
                    : new List<Dictionary<string, object>>();
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
            {
                return new List<Dictionary<string, object>>();
            }
        }

        private static string Text(Dictionary<string, object> item, string name) => item.TryGetValue(name, out var value) ? value as string : null;

        private static bool Flag(Dictionary<string, object> item, string name) => item.TryGetValue(name, out var value) && value is bool on && on;

        private static double? Number(Dictionary<string, object> item, string name)
        {
            if (!item.TryGetValue(name, out var value)) return null;
            switch (value)
            {
                case int i: return i;
                case long l: return l;
                case decimal m: return (double)m;
                case double d: return d;
                default: return null;
            }
        }
    }

    public sealed class WebAnswer
    {
        public WebAnswer(int status, string body)
        {
            Status = status;
            Body = body;
        }

        public int Status { get; }

        public string Body { get; }
    }

    // Requests carry the key and the path only; the picture itself comes from SteamGridDB's CDN without the key.
    public sealed class SteamGridDb
    {
        private const string Api = "https://www.steamgriddb.com/api/v2/";
        private readonly HttpClient http;

        public SteamGridDb(string version)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Nagi/" + version);
        }

        public async Task<WebAnswer> Ask(string path, string key)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, Api + path))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                using (var response = await http.SendAsync(request).ConfigureAwait(false))
                {
                    return new WebAnswer((int)response.StatusCode, await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                }
            }
        }

        public async Task<byte[]> Download(string url)
        {
            using (var response = await http.GetAsync(url).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            }
        }

        public async Task<KeyCheck> Check(string key)
        {
            try
            {
                var answer = await Ask("games/steam/730", key).ConfigureAwait(false);
                if (answer.Status == 200) return KeyCheck.Accepted;
                return answer.Status == 401 || answer.Status == 403 ? KeyCheck.Refused : KeyCheck.Unreachable;
            }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException)
            {
                return KeyCheck.Unreachable;
            }
        }
    }
}
