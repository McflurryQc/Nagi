using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public enum NewsKind { News, PatchNotes }

    public enum NewsBlockKind { Heading, Paragraph, Item, Picture, Video }

    public sealed class NewsBlock
    {
        public NewsBlock(NewsBlockKind kind, string text = null, string pictureUrl = null)
        {
            Kind = kind;
            Text = text;
            PictureUrl = pictureUrl;
        }

        public NewsBlockKind Kind { get; }
        public string Text { get; }
        public string PictureUrl { get; }
    }

    public sealed class NewsPost
    {
        public NewsPost(string id, string title, string url, DateTime date, NewsKind kind, IReadOnlyList<NewsBlock> blocks, string pictureUrl, string summary,
            string headerUrl = null)
        {
            HeaderUrl = headerUrl;
            Id = id;
            Title = title;
            Url = url;
            Date = date;
            Kind = kind;
            Blocks = blocks;
            PictureUrl = pictureUrl;
            Summary = summary;
        }

        public string Id { get; }
        public string Title { get; }
        public string Url { get; }
        public DateTime Date { get; }
        public NewsKind Kind { get; }
        public IReadOnlyList<NewsBlock> Blocks { get; }
        public string PictureUrl { get; }
        public string Summary { get; }

        // The game's header art, shown instead when the post's own picture can't be loaded.
        public string HeaderUrl { get; }
    }

    // Steam's public news for an app, only the developer's own posts (the community announcements feed), no key.
    public sealed class NewsClient
    {
        public const int Count = 20;
        private const string Feed = "steam_community_announcements";
        private readonly HttpClient http;

        public NewsClient(string version)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Nagi/" + version);
        }

        public async Task<IReadOnlyList<NewsPost>> Fetch(int appId)
        {
            try
            {
                var json = await http.GetStringAsync(
                    $"https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid={appId}&count={Count}&maxlength=0&feeds={Feed}&format=json").ConfigureAwait(false);
                var posts = Parse(json);
                if (posts == null)
                {
                    NagiLog.Info("Steam news: unusable answer for " + appId);
                    return null;
                }
                if (posts.Count == 0) return posts;
                var header = await Header(appId).ConfigureAwait(false);
                return header == null ? posts : WithHeader(posts, header);
            }
            catch (Exception e)
            {
                NagiLog.Info("Steam news: request failed for " + appId + ": " + e.GetBaseException().Message);
                return null;
            }
        }

        // Newer games keep their header art under a hashed folder, so its address comes from the store's details.
        private async Task<string> Header(int appId)
        {
            try
            {
                var json = await http.GetStringAsync($"https://store.steampowered.com/api/appdetails?appids={appId}&filters=basic").ConfigureAwait(false);
                return SteamAppDetails.ParseStore(json, (uint)appId)?.Header;
            }
            catch (Exception e)
            {
                NagiLog.Info("Steam news: header art unavailable for " + appId + ": " + e.GetBaseException().Message);
                return null;
            }
        }

        // A post without a picture of its own shows the game's header art, when there is one.
        public static IReadOnlyList<NewsPost> Parse(string json, string headerArt = null)
        {
            Dictionary<string, object> root;
            try { root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as Dictionary<string, object>; }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException) { return null; }
            if (root == null || !(root.TryGetValue("appnews", out var a) && a is Dictionary<string, object> news)
                || !(news.TryGetValue("newsitems", out var i) && i is object[] items)) return null;

            var posts = new List<NewsPost>();
            foreach (var entry in items)
            {
                if (!(entry is Dictionary<string, object> item) || string.IsNullOrEmpty(Text(item, "feedname"))) return null;
                if (Text(item, "feedname") != Feed) continue;
                var title = WebUtility.HtmlDecode(Text(item, "title") ?? "").Trim();
                var url = Text(item, "url");
                if (title.Length == 0 || !item.TryGetValue("date", out var rawDate)
                    || !long.TryParse(Convert.ToString(rawDate, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
                    return null;
                DateTime date;
                try { date = DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime; }
                catch (ArgumentOutOfRangeException) { return null; }
                var tags = item.TryGetValue("tags", out var t) && t is object[] list ? list.OfType<string>() : Enumerable.Empty<string>();
                var kind = tags.Contains("patchnotes", StringComparer.OrdinalIgnoreCase) ? NewsKind.PatchNotes : NewsKind.News;
                var blocks = NewsText.Blocks(Text(item, "contents") ?? "");
                posts.Add(new NewsPost(Text(item, "gid") ?? url, title, url, date, kind, blocks,
                    NewsText.Picture(blocks) ?? headerArt, NewsText.Summary(blocks), headerArt));
            }

            return posts.OrderByDescending(p => p.Date).Take(Count).ToList();
        }

        private static IReadOnlyList<NewsPost> WithHeader(IReadOnlyList<NewsPost> posts, string header) =>
            posts.Select(post => new NewsPost(post.Id, post.Title, post.Url, post.Date, post.Kind, post.Blocks,
                post.PictureUrl ?? header, post.Summary, header)).ToList();

        private static string Text(Dictionary<string, object> item, string key) => item.TryGetValue(key, out var value) ? value as string : null;
    }

    // Steam's post markup (BBCode) as plain blocks: headings, paragraphs, list items, pictures and video thumbnails.
    public static class NewsText
    {
        private const string ClanImages = "https://clan.akamai.steamstatic.com/images/";
        private const int SummaryLength = 280;
        private const string EndMarks = ".!?:;…)";
        private static readonly Regex Tag = new Regex(@"\[(/?)([a-zA-Z0-9*]+)(?:([= ])([^\]]*))?\]", RegexOptions.Compiled);
        private static readonly Regex Attribute = new Regex(@"(\w+)=""([^""]*)""", RegexOptions.Compiled);
        private static readonly Regex Spaces = new Regex(@"[ \t ]+", RegexOptions.Compiled);
        private static readonly Regex HtmlTag = new Regex(@"<[^>]+>", RegexOptions.Compiled);

        // Older posts point at retired hosts (steamcdn-a, cdn.edgecast, cdn.akamai/steamcommunity); the same pictures live on the clan host.
        private static readonly Regex OldClanImage = new Regex(@"^https?://[^/]+/steamcommunity/public/images/clans/(.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static string Picture(IEnumerable<NewsBlock> blocks) =>
            blocks.FirstOrDefault(b => b.Kind == NewsBlockKind.Picture || b.Kind == NewsBlockKind.Video)?.PictureUrl;

        // Lines without their own end mark (list items, patch notes) are kept apart with a dot so they don't read as one sentence.
        public static string Summary(IEnumerable<NewsBlock> blocks)
        {
            var text = new StringBuilder();
            foreach (var block in blocks.Where(b => b.Kind == NewsBlockKind.Paragraph || b.Kind == NewsBlockKind.Item))
            {
                if (text.Length > 0) text.Append(EndMarks.IndexOf(text[text.Length - 1]) >= 0 ? " " : " · ");
                text.Append(block.Text);
                if (text.Length > SummaryLength) break;
            }

            var summary = text.ToString();
            return summary.Length <= SummaryLength ? summary : summary.Substring(0, SummaryLength).TrimEnd() + "…";
        }

        public static IReadOnlyList<NewsBlock> Blocks(string markup)
        {
            var reader = new BlockReader();
            var text = markup.Replace("{STEAM_CLAN_IMAGE}", ClanImages).Replace("{STEAM_CLAN_LOC_IMAGE}", ClanImages).Replace("\r", "");
            var at = 0;
            foreach (Match tag in Tag.Matches(text))
            {
                if (tag.Index < at) continue;
                reader.Text(text.Substring(at, tag.Index - at));
                at = tag.Index + tag.Length;
                var name = tag.Groups[2].Value.ToLowerInvariant();
                var closing = tag.Groups[1].Value == "/";
                var value = tag.Groups[4].Value;
                switch (name)
                {
                    case "h1":
                    case "h2":
                    case "h3":
                    case "h4":
                    case "h5":
                        reader.Start(closing ? NewsBlockKind.Paragraph : NewsBlockKind.Heading);
                        break;
                    case "*":
                        reader.Start(NewsBlockKind.Item);
                        break;
                    case "list":
                    case "olist":
                    case "p":
                    case "tr":
                    case "table":
                    case "quote":
                    case "code":
                    case "hr":
                    case "br":
                        reader.Start(NewsBlockKind.Paragraph);
                        break;
                    case "td":
                    case "th":
                        if (!closing) reader.Separate(" · ");
                        break;
                    case "img":
                        if (closing) break;
                        var source = Attribute.Matches(value).Cast<Match>().FirstOrDefault(m => m.Groups[1].Value == "src")?.Groups[2].Value;
                        if (source == null)
                        {
                            var end = text.IndexOf("[/img]", at, StringComparison.OrdinalIgnoreCase);
                            if (end < 0) break;
                            source = text.Substring(at, end - at);
                            at = end + "[/img]".Length;
                        }
                        reader.Picture(NewsBlockKind.Picture, source.Trim());
                        break;
                    case "previewyoutube":
                        if (closing) break;
                        var video = value.Trim('"', ' ').Split(';')[0].Trim('"', ' ');
                        if (video.Length > 0) reader.Picture(NewsBlockKind.Video, "https://img.youtube.com/vi/" + Uri.EscapeDataString(video) + "/hqdefault.jpg");
                        break;
                    case "video":
                        if (closing) break;
                        var poster = Attribute.Matches(value).Cast<Match>().FirstOrDefault(m => m.Groups[1].Value == "poster")?.Groups[2].Value;
                        reader.Picture(NewsBlockKind.Video, poster);
                        break;
                }
            }

            reader.Text(text.Substring(at));
            return reader.Finish();
        }

        private sealed class BlockReader
        {
            private readonly List<NewsBlock> blocks = new List<NewsBlock>();
            private readonly StringBuilder current = new StringBuilder();
            private NewsBlockKind kind = NewsBlockKind.Paragraph;

            public void Text(string text)
            {
                var lines = WebUtility.HtmlDecode(HtmlTag.Replace(text, "")).Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    if (i > 0) Start(kind == NewsBlockKind.Heading ? NewsBlockKind.Heading : NewsBlockKind.Paragraph);
                    current.Append(lines[i]);
                }
            }

            public void Separate(string separator)
            {
                if (Spaces.Replace(current.ToString(), " ").Trim().Length > 0) current.Append(separator);
            }

            public void Start(NewsBlockKind next)
            {
                Flush();
                kind = next;
            }

            public void Picture(NewsBlockKind pictureKind, string url)
            {
                Flush();
                if (Uri.TryCreate(OldClanImage.Replace(url ?? "", ClanImages + "$1"), UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                    blocks.Add(new NewsBlock(pictureKind, pictureUrl: uri.AbsoluteUri));
            }

            public IReadOnlyList<NewsBlock> Finish()
            {
                Flush();
                return blocks;
            }

            private void Flush()
            {
                var text = Spaces.Replace(current.ToString(), " ").Trim().Trim('·').Trim();
                current.Clear();
                if (text.Length > 0) blocks.Add(new NewsBlock(kind, text));
            }
        }
    }

    public enum NewsState { Loading, Posts, Empty, Offline }

    public sealed class NewsRead
    {
        public NewsRead(NewsState state, IReadOnlyList<NewsPost> posts = null)
        {
            State = state;
            Posts = posts ?? new NewsPost[0];
        }

        public NewsState State { get; }
        public IReadOnlyList<NewsPost> Posts { get; }
    }

    public sealed class GameNews
    {
        public static readonly TimeSpan Recent = TimeSpan.FromDays(30);

        private readonly Func<int, Task<IReadOnlyList<NewsPost>>> fetch;
        private readonly Func<string, Task<int?>> search;
        private readonly Func<string, int?> remembered;
        private readonly Func<bool> online;
        private readonly NewsCache cache;
        private readonly Dictionary<int, Task<NewsRead>> pending = new Dictionary<int, Task<NewsRead>>();

        public GameNews(Func<int, Task<IReadOnlyList<NewsPost>>> fetch, Func<string, Task<int?>> search, Func<bool> online,
            string cacheFolder = null, Func<string, int?> remembered = null, Func<DateTime> utcNow = null)
        {
            this.fetch = fetch;
            this.search = search;
            this.remembered = remembered;
            this.online = online;
            cache = new NewsCache(cacheFolder, utcNow);
        }

        public static bool Eligible(Game game) => game != null && (SteamAppIds.Known(game) != null || SteamAppIds.MaySearch(game));

        public static NewsPost Latest(IReadOnlyList<NewsPost> posts, DateTime now)
        {
            var newest = posts?.FirstOrDefault();
            return newest != null && now - newest.Date < Recent ? newest : null;
        }

        public Task<NewsRead> For(Game game, Func<NewsRead, Task> showSaved) =>
            For(SteamAppIds.Known(game), SteamAppIds.MaySearch(game), game.Name, showSaved);

        public async Task<NewsRead> For(int? knownAppId, bool maySearch, string name, Func<NewsRead, Task> showSaved = null)
        {
            var appId = knownAppId;
            if (appId == null && maySearch && !string.IsNullOrWhiteSpace(name))
            {
                appId = remembered?.Invoke(name);
                if (appId == null)
                {
                    if (!online()) return new NewsRead(NewsState.Offline);
                    appId = await search(name).ConfigureAwait(false);
                }
            }

            if (appId == null) return new NewsRead(NewsState.Empty);
            var id = appId.Value;
            return await Task.Run(() => ReadApp(id, showSaved)).ConfigureAwait(false);
        }

        private async Task<NewsRead> ReadApp(int appId, Func<NewsRead, Task> showSaved)
        {
            cache.TryGet(appId, out var kept, out var fresh);
            if (fresh) return kept;
            if (!online()) return kept ?? new NewsRead(NewsState.Offline);
            if (kept != null && showSaved != null) await showSaved(kept).ConfigureAwait(false);

            Task<NewsRead> request;
            lock (pending)
            {
                if (!pending.TryGetValue(appId, out request))
                    pending.Add(appId, request = Task.Run(() => Refresh(appId)));
            }
            return await request.ConfigureAwait(false) ?? kept ?? new NewsRead(NewsState.Empty);
        }

        private async Task<NewsRead> Refresh(int appId)
        {
            try
            {
                // Another request may have finished while the page was showing the saved result.
                if (cache.TryGet(appId, out var kept, out var fresh) && fresh) return kept;
                if (!online()) return kept ?? new NewsRead(NewsState.Offline);
                var posts = await fetch(appId).ConfigureAwait(false);
                if (posts == null) return null;
                var read = new NewsRead(posts.Count == 0 ? NewsState.Empty : NewsState.Posts, posts);
                cache.Keep(appId, read);
                return read;
            }
            finally
            {
                lock (pending) pending.Remove(appId);
            }
        }
    }
}
