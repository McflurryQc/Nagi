using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    internal sealed class DescriptionImages
    {
        // Consume whole tags so quoted markup, comments and script text remain part of the description.
        private static readonly Regex Tags = new Regex(
            @"<!--[\s\S]*?-->|<(?<raw>script|style)\b(?:[^>""']|""[^""]*""|'[^']*')*>[\s\S]*?</\k<raw>\s*>|<(?<name>[a-z][\w:-]*)(?=[\s/>])(?:[^>""']|""[^""]*""|'[^']*')*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex Attributes = new Regex(
            @"\s+(?<key>[^\s=/>]+)(?:\s*=\s*(?<value>""[^""]*""|'[^']*'|[^\s>]+))?");

        // Playnite's HTML view cannot play these; it draws an empty black box in their place.
        private static readonly Regex Media = new Regex(
            @"<(?<media>video|iframe|object|audio)\b[\s\S]*?</\k<media>\s*>|<(?:video|iframe|object|audio|embed|source)\b[^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);


        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        private readonly Func<string, Task<byte[]>> download;
        private readonly string pictureFolder;
        private readonly Dictionary<string, Task<string>> checkedSources = new Dictionary<string, Task<string>>();

        public DescriptionImages(Func<string, Task<byte[]>> download = null, string pictureFolder = null)
        {
            this.download = download ?? Http.GetByteArrayAsync;
            this.pictureFolder = pictureFolder;
        }

        private static bool IsImage(Match tag) =>
            string.Equals(tag.Groups["name"].Value, "img", StringComparison.OrdinalIgnoreCase);

        public static string WithoutImages(string html) =>
            html == null ? null : Tags.Replace(WithoutMedia(html), tag => IsImage(tag) ? "" : tag.Value);

        private static string WithoutMedia(string html) => Media.Replace(html, "");

        public async Task<string> WithLoadedImages(string html)
        {
            html = WithoutMedia(html);
            var replacements = new Dictionary<int, Task<string>>();
            foreach (Match tag in Tags.Matches(html))
            {
                if (IsImage(tag)) replacements.Add(tag.Index, LoadTag(tag.Value));
            }

            await Task.WhenAll(replacements.Values).ConfigureAwait(false);
            return Tags.Replace(html, tag => replacements.TryGetValue(tag.Index, out var checkedTag) ? checkedTag.Result : tag.Value);
        }

        private async Task<string> LoadTag(string tag)
        {
            var src = Attributes.Matches(tag).Cast<Match>().FirstOrDefault(a =>
                string.Equals(a.Groups["key"].Value, "src", StringComparison.OrdinalIgnoreCase));
            var value = src?.Groups["value"];
            if (value == null || !value.Success) return "";
            var source = WebUtility.HtmlDecode(value.Value.Trim('"', '\'')).Trim();
            if (source.Length == 0) return "";

            Task<string> check;
            lock (checkedSources)
            {
                if (!checkedSources.TryGetValue(source, out check))
                    checkedSources[source] = check = Task.Run(() => ReadImage(source));
            }

            var image = await check.ConfigureAwait(false);
            return image == null ? "" : tag.Remove(value.Index, value.Length).Insert(value.Index, "\"" + WebUtility.HtmlEncode(image) + "\"");
        }

        private async Task<string> ReadImage(string source)
        {
            try
            {
                byte[] bytes;
                if (source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
                {
                    var comma = source.IndexOf(',');
                    if (comma < 0 || !source.Substring(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase)) return null;
                    bytes = Convert.FromBase64String(source.Substring(comma + 1));
                }
                else
                {
                    if (source.StartsWith("//", StringComparison.Ordinal)) source = "https:" + source;
                    if (!Uri.TryCreate(source, UriKind.Absolute, out var uri))
                        bytes = File.ReadAllBytes(source);
                    else if (uri.IsFile) bytes = File.ReadAllBytes(uri.LocalPath);
                    else if (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
                        bytes = await download(uri.AbsoluteUri).ConfigureAwait(false);
                    else return null;
                }

                // Windows decodes Steam's animated AVIF as an empty frame, which Playnite's HTML view draws as a black box.
                using (var stream = new MemoryStream(bytes))
                {
                    var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                    if (decoder.Frames.Count == 0 || IsBlank(decoder.Frames[0])) return null;
                    return CachePicture(bytes, decoder.CodecInfo.MimeTypes.Split(',')[0].Trim());
                }
            }
            catch (Exception e) when (e is IOException || e is HttpRequestException || e is OperationCanceledException ||
                e is NotSupportedException || e is FormatException || e is ArgumentException || e is UnauthorizedAccessException ||
                e is InvalidOperationException || e is System.Runtime.InteropServices.COMException || e is System.Security.SecurityException)
            {
                return null;
            }
        }

        private string CachePicture(byte[] bytes, string mime)
        {
            if (pictureFolder != null)
            {
                try
                {
                    string key;
                    using (var hash = SHA256.Create()) key = BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
                    Directory.CreateDirectory(pictureFolder);
                    var path = Path.Combine(pictureFolder, key + ".img");
                    if (!File.Exists(path))
                    {
                        var pending = path + "." + Guid.NewGuid().ToString("N");
                        try
                        {
                            File.WriteAllBytes(pending, bytes);
                            try { File.Move(pending, path); }
                            catch (IOException) when (File.Exists(path)) { }
                        }
                        finally { File.Delete(pending); }
                    }

                    // Playnite loads local pictures on a worker, while data URIs are decoded inside its HTML render.
                    return path;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    NagiLog.Error("Game page: could not cache a description picture", error);
                }
            }

            return "data:" + mime + ";base64," + Convert.ToBase64String(bytes);
        }

        internal static bool IsBlank(BitmapSource frame)
        {
            var pixels = new FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            var stride = pixels.PixelWidth * 4;
            var data = new byte[stride * pixels.PixelHeight];
            pixels.CopyPixels(data, stride, 0);
            for (var i = 0; i < data.Length; i += 4)
                if (data[i + 3] > 16 && data[i] + data[i + 1] + data[i + 2] > 24) return false;
            return true;
        }
    }
}
