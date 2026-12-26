using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace Nagi.Core
{
    public sealed class WebAsk
    {
        public string Method { get; set; } = "GET";
        public string Url { get; set; }
        public string Body { get; set; }
        public string ApiKey { get; set; }
    }

    public sealed class WebAnswer
    {
        public WebAnswer(int status, string body, IDictionary<string, string> headers = null)
        {
            Status = status;
            Body = body;
            Headers = new Dictionary<string, string>(headers ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
        }

        public int Status { get; }
        public string Body { get; }
        public IDictionary<string, string> Headers { get; }

        public bool Ok => Status >= 200 && Status < 300;

        public string Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;
    }

    // The price services over HTTPS, redirects not followed: an answer is whatever the asked host says. Addresses can hold
    // a key (GG.deals takes it in the query), so callers log only the answer's status or the failure's type.
    public static class PriceWeb
    {
        public static Func<WebAsk, Task<WebAnswer>> Http(string version)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Nagi/" + version);
            return async ask =>
            {
                if (!ask.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Only HTTPS addresses are asked.");
                using (var request = new HttpRequestMessage(new HttpMethod(ask.Method), ask.Url))
                {
                    request.Headers.Accept.ParseAdd("application/json");
                    if (ask.ApiKey != null) request.Headers.Add("ITAD-API-Key", ask.ApiKey);
                    if (ask.Body != null) request.Content = new StringContent(ask.Body, Encoding.UTF8, "application/json");
                    using (var answer = await http.SendAsync(request).ConfigureAwait(false))
                    {
                        var headers = answer.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
                        var body = await answer.Content.ReadAsStringAsync().ConfigureAwait(false);
                        return new WebAnswer((int)answer.StatusCode, body, headers);
                    }
                }
            };
        }

        // A reset or retry header: a Unix time, or seconds from now.
        public static DateTime? ResetTime(WebAnswer answer, DateTime now, params string[] names)
        {
            foreach (var name in names)
            {
                var text = answer?.Header(name);
                if (text != null && long.TryParse(text.Trim(), out var value) && value > 0)
                {
                    return value > 1000000000 ? DateTimeOffset.FromUnixTimeSeconds(value).UtcDateTime : now.AddSeconds(value);
                }
            }

            return null;
        }
    }

    public enum PricePriority { Page, Badge }

    // GG.deals' free limits: 100 games a minute and 1000 an hour, each id counting. Badges leave a fifth of each to pages.
    public sealed class PriceBudget
    {
        public const int PerMinute = 100;
        public const int PerHour = 1000;

        private readonly Func<DateTime> now;
        private readonly List<KeyValuePair<DateTime, int>> spent = new List<KeyValuePair<DateTime, int>>();
        private int headerRemaining = -1;
        private DateTime headerUntil;

        public PriceBudget(Func<DateTime> now)
        {
            this.now = now;
        }

        public DateTime PausedUntil { get; private set; }

        public bool Paused => now() < PausedUntil;

        public bool Allows(PricePriority priority, int games)
        {
            lock (spent)
            {
                var at = now();
                if (at < PausedUntil) return false;
                spent.RemoveAll(s => at - s.Key >= TimeSpan.FromHours(1));
                var leftMinute = PerMinute - spent.Where(s => at - s.Key < TimeSpan.FromMinutes(1)).Sum(s => s.Value);
                var leftHour = PerHour - spent.Sum(s => s.Value);
                if (headerRemaining >= 0 && at < headerUntil) leftMinute = Math.Min(leftMinute, headerRemaining);
                var marginMinute = priority == PricePriority.Page ? 0 : PerMinute / 5;
                var marginHour = priority == PricePriority.Page ? 0 : PerHour / 5;
                return leftMinute - games >= marginMinute && leftHour - games >= marginHour;
            }
        }

        public void Spend(int games)
        {
            lock (spent) spent.Add(new KeyValuePair<DateTime, int>(now(), games));
        }

        public void Read(WebAnswer answer)
        {
            var text = answer?.Header("x-ratelimit-remaining");
            if (text == null || !int.TryParse(text.Trim(), out var left)) return;
            lock (spent)
            {
                headerRemaining = left;
                headerUntil = PriceWeb.ResetTime(answer, now(), "x-ratelimit-reset") ?? now().AddMinutes(1);
            }
        }

        public void Pause(WebAnswer answer)
        {
            var at = now();
            var until = PriceWeb.ResetTime(answer, at, "x-ratelimit-reset", "Retry-After") ?? at.AddMinutes(1);
            lock (spent) PausedUntil = until > at.AddHours(1) ? at.AddHours(1) : until;
        }
    }

    // Answers kept an hour, in memory only: a key or a price never reaches the disk from here.
    public sealed class PriceCache<T> where T : class
    {
        public static readonly TimeSpan Keep = TimeSpan.FromMinutes(60);

        private readonly Func<DateTime> now;
        private readonly Dictionary<string, KeyValuePair<DateTime, T>> kept = new Dictionary<string, KeyValuePair<DateTime, T>>();

        public PriceCache(Func<DateTime> now)
        {
            this.now = now;
        }

        // Found: the answer, null meaning the source knows nothing for it.
        public bool TryGet(string key, out T value) => TryGet(key, out value, out _);

        internal bool TryGet(string key, out T value, out DateTime until)
        {
            until = default;
            lock (kept)
            {
                if (kept.TryGetValue(key, out var entry) && now() - entry.Key < Keep)
                {
                    until = entry.Key + Keep;
                    value = entry.Value;
                    return true;
                }
            }

            value = null;
            return false;
        }

        public void Put(string key, T value)
        {
            lock (kept) kept[key] = new KeyValuePair<DateTime, T>(now(), value);
        }

        public void Clear()
        {
            lock (kept) kept.Clear();
        }
    }
}
