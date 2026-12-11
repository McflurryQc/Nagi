using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    internal enum GameImageKind { Cover, Square, Background, Icon, Logo }

    internal sealed class GameImageChoice
    {
        public string Url { get; set; }
        public string Thumb { get; set; }
        public string Size { get; set; }
        public BitmapSource Preview { get; set; }
    }

    internal sealed class GameImagePage
    {
        internal GameImagePage(GameImageChoice[] choices, bool more)
        {
            Choices = choices;
            More = more;
        }

        internal GameImageChoice[] Choices { get; }
        internal bool More { get; }
    }

    internal sealed class GameImageSource
    {
        private static readonly Guid SteamPlugin = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private readonly SteamGridDb web;
        private readonly string key;

        internal GameImageSource(SteamGridDb web, string key)
        {
            this.web = web;
            this.key = key;
        }

        internal async Task<KeyValuePair<int, string>[]> Find(Game game, CancellationToken cancel)
        {
            if (game.PluginId == SteamPlugin && int.TryParse(game.GameId, out var appId))
            {
                var match = await Request("games/steam/" + appId, cancel).ConfigureAwait(false);
                if (match.TryGetValue("data", out var data) && data is Dictionary<string, object> item && Id(item) > 0)
                    return new[] { new KeyValuePair<int, string>(Id(item), Read(item, "name") ?? game.Name) };
            }

            if (string.IsNullOrWhiteSpace(game.Name)) return Array.Empty<KeyValuePair<int, string>>();
            var results = Rows(await Request("search/autocomplete/" + Uri.EscapeDataString(game.Name.Trim()), cancel)
                .ConfigureAwait(false))
                .Where(row => Id(row) > 0 && !string.IsNullOrWhiteSpace(Read(row, "name")))
                .Select(row => new KeyValuePair<int, string>(Id(row), Read(row, "name"))).ToArray();
            var exact = results.Where(match => string.Equals(match.Value, game.Name.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
            return exact.Length == 1 ? exact : results;
        }

        internal async Task<GameImagePage> FindImages(int gameId, GameImageKind kind, int page, CancellationToken cancel)
        {
            string endpoint;
            switch (kind)
            {
                case GameImageKind.Cover:
                case GameImageKind.Square: endpoint = "grids"; break;
                case GameImageKind.Background: endpoint = "heroes"; break;
                case GameImageKind.Icon: endpoint = "icons"; break;
                default: endpoint = "logos"; break;
            }

            var filters = kind == GameImageKind.Cover ? "&dimensions=600x900,342x482,660x930" :
                kind == GameImageKind.Square ? "&dimensions=1024x1024,512x512" : "";
            var mimes = kind == GameImageKind.Icon ? "image/png,image/vnd.microsoft.icon" :
                kind == GameImageKind.Logo ? "image/png" : "image/png,image/jpeg";
            var pageSize = kind == GameImageKind.Background ? 5 : 7;
            var answer = await Request(endpoint + "/game/" + gameId +
                "?types=static&nsfw=false&humor=false&epilepsy=false&limit=" + pageSize + "&page=" + page +
                "&mimes=" + mimes + filters, cancel).ConfigureAwait(false);
            var rows = Rows(answer).ToArray();
            var choices = rows.Where(row => IsHttps(Read(row, "url")) && !Flag(row, "nsfw") && !Flag(row, "humor") && !Flag(row, "epilepsy"))
                .Select(row => new GameImageChoice
                {
                    Url = Read(row, "url"),
                    Thumb = IsHttps(Read(row, "thumb")) ? Read(row, "thumb") : Read(row, "url"),
                    Size = SizeOf(row)
                }).ToArray();
            var more = answer.TryGetValue("total", out var total) && total is int count
                ? (page + 1) * pageSize < count
                : rows.Length >= pageSize;
            return new GameImagePage(choices, more);
        }

        internal async Task<BitmapSource> Preview(GameImageChoice choice, GameImageKind kind, CancellationToken cancel)
        {
            var landscape = kind == GameImageKind.Background;
            var first = landscape ? choice.Url : choice.Thumb;
            var fallback = landscape ? choice.Thumb : choice.Url;
            var width = landscape ? 768 : 400;
            var preview = await TryPreview(first, width, cancel).ConfigureAwait(false);
            if (preview == null && fallback != first)
                preview = await TryPreview(fallback, width, cancel).ConfigureAwait(false);
            return preview;
        }

        private async Task<BitmapSource> TryPreview(string url, int width, CancellationToken cancel)
        {
            try
            {
                var bytes = await web.Download(url, cancel).ConfigureAwait(false);
                return await Task.Run(() => DecodePreview(bytes, width), cancel).ConfigureAwait(false);
            }
            catch (Exception e) when (!cancel.IsCancellationRequested && (e is System.Net.Http.HttpRequestException ||
                e is OperationCanceledException || e is NotSupportedException || e is FileFormatException || e is ArgumentException || e is IOException))
            {
                return null;
            }
        }

        internal Task<byte[]> Download(GameImageChoice choice, CancellationToken cancel) => web.Download(choice.Url, cancel);

        private async Task<Dictionary<string, object>> Request(string path, CancellationToken cancel)
        {
            var answer = await web.Ask(path, key, cancel).ConfigureAwait(false);
            if (answer.Status == 404) return new Dictionary<string, object>();
            if (!answer.Ok) throw new ArtworkRequestFailed(answer.Status);
            var json = new JavaScriptSerializer().DeserializeObject(answer.Body) as Dictionary<string, object>;
            if (json == null || !Flag(json, "success") || !json.ContainsKey("data")) throw new ArtworkRequestFailed(answer.Status);
            return json;
        }

        private static BitmapSource DecodePreview(byte[] bytes, int width)
        {
            using (var stream = new MemoryStream(bytes))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = width;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }

        private static string SizeOf(Dictionary<string, object> row) => Resolution(Number(row, "width"), Number(row, "height"));

        internal static string Resolution(int width, int height) =>
            width > 0 && height > 0 ? string.Format(CultureInfo.InvariantCulture, "{0} × {1}", width, height) : "";

        private static int Id(Dictionary<string, object> row) => Number(row, "id");
        private static int Number(Dictionary<string, object> row, string key) => row.TryGetValue(key, out var value) && value is int number ? number : 0;
        private static string Read(Dictionary<string, object> row, string key) => row.TryGetValue(key, out var value) ? value as string : null;
        private static bool Flag(Dictionary<string, object> row, string key) => row.TryGetValue(key, out var value) && value is bool flag && flag;
        private static IEnumerable<Dictionary<string, object>> Rows(Dictionary<string, object> json) =>
            json.TryGetValue("data", out var data) && data is object[] rows
                ? rows.OfType<Dictionary<string, object>>() : Enumerable.Empty<Dictionary<string, object>>();
        private static bool IsHttps(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
    }

    internal sealed class ArtworkRequestFailed : IOException
    {
        internal ArtworkRequestFailed(int status) : base("SteamGridDB returned HTTP " + status) => Status = status;
        internal int Status { get; }
    }
}
