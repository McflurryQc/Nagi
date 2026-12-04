using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    // Steam's public endpoints, no key: the current players of an app, and the store's search by name.
    public sealed class PlayerCountClient
    {
        private readonly HttpClient http;
        private readonly HashSet<string> logged = new HashSet<string>();

        public PlayerCountClient(string version)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Nagi/" + version);
        }

        public async Task<int?> Fetch(int appId)
        {
            try
            {
                var json = await http.GetStringAsync($"https://api.steampowered.com/ISteamUserStats/GetNumberOfCurrentPlayers/v1/?appid={appId}").ConfigureAwait(false);
                return ParseCount(json);
            }
            catch (Exception e)
            {
                LogOnce("Players online: count request failed: " + e.GetBaseException().Message);
                return null;
            }
        }

        public async Task<IList<StoreResult>> Search(string name)
        {
            try
            {
                var json = await http.GetStringAsync("https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(name)).ConfigureAwait(false);
                return ParseSearch(json);
            }
            catch (Exception e)
            {
                LogOnce("Players online: store search failed: " + e.GetBaseException().Message);
                return null;
            }
        }

        public static int? ParseCount(string json)
        {
            var root = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            if (root == null || !(root.TryGetValue("response", out var r) && r is Dictionary<string, object> response)) return null;
            if (!response.TryGetValue("result", out var result) || Convert.ToInt32(result) != 1) return null;
            if (!response.TryGetValue("player_count", out var count)) return null;
            var players = Convert.ToInt32(count);
            return players > 0 ? players : (int?)null;
        }

        public static IList<StoreResult> ParseSearch(string json)
        {
            var root = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            if (root == null || !(root.TryGetValue("items", out var i) && i is object[] items)) return new List<StoreResult>();
            return items.OfType<Dictionary<string, object>>()
                .Where(item => item.ContainsKey("id") && item.ContainsKey("name"))
                .Select(item => new StoreResult(Convert.ToInt32(item["id"]), item["name"] as string, item.TryGetValue("type", out var t) ? t as string : null))
                .ToList();
        }

        private void LogOnce(string message)
        {
            lock (logged)
            {
                if (!logged.Add(message)) return;
            }

            NagiLog.Info(message);
        }
    }

    public sealed class PlayerCountCache
    {
        public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);

        private readonly Dictionary<int, KeyValuePair<int?, DateTime>> answers = new Dictionary<int, KeyValuePair<int?, DateTime>>();
        private readonly Func<DateTime> now;

        public PlayerCountCache(Func<DateTime> now = null) => this.now = now ?? (() => DateTime.UtcNow);

        public bool TryGet(int appId, out int? count)
        {
            count = null;
            if (!answers.TryGetValue(appId, out var answer) || now() - answer.Value >= Fresh) return false;
            count = answer.Key;
            return true;
        }

        public void Put(int appId, int? count) => answers[appId] = new KeyValuePair<int?, DateTime>(count, now());
    }

    // Name searches already made, found (an app id) or not (0), kept in steam-app-ids.json across sessions.
    public sealed class SteamSearchMemory
    {
        private readonly string path;
        private readonly Dictionary<string, int> searched;

        public SteamSearchMemory(string path)
        {
            this.path = path;
            searched = Load(path);
        }

        public bool TryGet(string gameName, out int? appId)
        {
            appId = null;
            if (!searched.TryGetValue(StoreMatch.Plain(gameName), out var id)) return false;
            appId = id > 0 ? id : (int?)null;
            return true;
        }

        public void Remember(string gameName, int? appId)
        {
            searched[StoreMatch.Plain(gameName)] = appId ?? 0;
            try { File.WriteAllText(path, new JavaScriptSerializer().Serialize(searched)); }
            catch (Exception e) { NagiLog.Info("Players online: could not save " + path + ": " + e.Message); }
        }

        private static Dictionary<string, int> Load(string path)
        {
            try
            {
                if (File.Exists(path)) return new JavaScriptSerializer().Deserialize<Dictionary<string, int>>(File.ReadAllText(path)) ?? new Dictionary<string, int>();
            }
            catch (Exception e)
            {
                NagiLog.Info("Players online: " + path + " unreadable: " + e.Message);
            }

            return new Dictionary<string, int>();
        }
    }
}
