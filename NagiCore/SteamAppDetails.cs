using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    public sealed class SteamAppDetail
    {
        public string Name { get; set; }
        public string Header { get; set; }
    }

    // What the Steam store says about an app friends play: its name, for games nothing else names, and its header
    // picture's address, for friends' recent games. Asked once per app and kept in steam-app-details.json; an app the
    // store has nothing for is asked again an hour later. The plain CDN address of a header is a 404 for newer games,
    // which keep it in a hashed folder, so the address comes from the store's answer.
    public sealed class SteamAppDetails
    {
        public const string FileName = "steam-app-details.json";
        public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

        private static readonly Lazy<HttpClient> Http = new Lazy<HttpClient>(() =>
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Nagi/" + typeof(SteamAppDetails).Assembly.GetName().Version.ToString(3));
            return http;
        });

        private readonly string path;
        private readonly Func<uint, Task<SteamAppDetail>> ask;
        private readonly Func<DateTime> now;
        private readonly object gate = new object();
        private readonly object saving = new object();
        private readonly Dictionary<uint, SteamAppDetail> details;
        private readonly Dictionary<uint, DateTime> missed = new Dictionary<uint, DateTime>();
        private readonly Dictionary<uint, Task<SteamAppDetail>> asking = new Dictionary<uint, Task<SteamAppDetail>>();

        public SteamAppDetails(string path, Func<uint, Task<SteamAppDetail>> ask = null, Func<DateTime> now = null)
        {
            this.path = path;
            this.ask = ask ?? AskStore;
            this.now = now ?? (() => DateTime.UtcNow);
            details = Load(path);
        }

        public event Action Changed;

        public string Name(uint appId) => Known(appId)?.Name;

        public string Header(uint appId) => Known(appId)?.Header;

        public SteamAppDetail Known(uint appId)
        {
            var detail = DetailAsync(appId);
            return detail.IsCompleted ? detail.Result : null;
        }

        public Task<SteamAppDetail> DetailAsync(uint appId)
        {
            if (appId == 0) return Task.FromResult<SteamAppDetail>(null);
            lock (gate)
            {
                if (details.TryGetValue(appId, out var detail)) return Task.FromResult(detail);
                if (asking.TryGetValue(appId, out var pending)) return pending;
                if (missed.TryGetValue(appId, out var at) && now() - at < RetryAfter) return Task.FromResult<SteamAppDetail>(null);
                var asked = AskAsync(appId);
                if (!asked.IsCompleted) asking[appId] = asked;
                return asked;
            }
        }

        public static SteamAppDetail ParseStore(string json, uint appId)
        {
            var data = SteamWeb.At(SteamWeb.Parse(json), appId.ToString(CultureInfo.InvariantCulture), "data");
            var name = SteamWeb.At(data, "name") as string;
            if (string.IsNullOrWhiteSpace(name)) return null;
            var header = SteamWeb.At(data, "header_image") as string;
            return new SteamAppDetail { Name = name.Trim(), Header = SteamPictures.HeaderFileName(header) != null ? header : null };
        }

        private async Task<SteamAppDetail> AskAsync(uint appId)
        {
            var detail = await ask(appId).ConfigureAwait(false);
            lock (gate)
            {
                asking.Remove(appId);
                if (detail == null) missed[appId] = now();
                else details[appId] = detail;
            }

            if (detail == null) return null;
            Save();
            Changed?.Invoke();
            return detail;
        }

        private static async Task<SteamAppDetail> AskStore(uint appId)
        {
            NagiLog.Info("Steam app details: asking the store for app " + appId);
            try
            {
                var json = await Http.Value.GetStringAsync("https://store.steampowered.com/api/appdetails?filters=basic&l=english&appids="
                    + appId.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
                var detail = ParseStore(json, appId);
                if (detail == null) NagiLog.Info("Steam app details: the store has nothing for app " + appId);
                return detail;
            }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException)
            {
                NagiLog.Info("Steam app details: the store did not answer for app " + appId + " (" + e.GetType().Name + ")");
                return null;
            }
        }

        // Answers arrive together, so one save at a time, each writing everything known by then.
        private void Save()
        {
            lock (saving)
            {
                Dictionary<string, SteamAppDetail> toSave;
                lock (gate) toSave = details.ToDictionary(p => p.Key.ToString(CultureInfo.InvariantCulture), p => p.Value);
                try
                {
                    File.WriteAllText(path, new JavaScriptSerializer().Serialize(toSave));
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    NagiLog.Info("Steam app details: could not save " + FileName + " (" + e.GetType().Name + ")");
                }
            }
        }

        private static Dictionary<uint, SteamAppDetail> Load(string path)
        {
            var details = new Dictionary<uint, SteamAppDetail>();
            try
            {
                if (!File.Exists(path)) return details;
                var saved = new JavaScriptSerializer().Deserialize<Dictionary<string, SteamAppDetail>>(File.ReadAllText(path));
                foreach (var pair in saved ?? new Dictionary<string, SteamAppDetail>())
                {
                    if (!uint.TryParse(pair.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || string.IsNullOrWhiteSpace(pair.Value?.Name)) continue;
                    if (SteamPictures.HeaderFileName(pair.Value.Header) == null) pair.Value.Header = null;
                    details[id] = pair.Value;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                NagiLog.Info("Steam app details: " + FileName + " unreadable (" + e.GetType().Name + ")");
            }

            return details;
        }
    }
}
