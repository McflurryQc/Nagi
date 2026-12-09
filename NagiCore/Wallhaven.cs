using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    public sealed class WallhavenPicture
    {
        public string Id { get; set; }
        public string Thumbnail { get; set; }
        public string Full { get; set; }
        public int Number { get; set; }
        internal string Label(string palette) => Words.Say("{0} {1}", palette, Number);
    }

    public sealed class Wallhaven
    {
        private sealed class SearchResponse { public Result[] data { get; set; } }
        private sealed class Result
        {
            public string id { get; set; }
            public string path { get; set; }
            public string purity { get; set; }
            public Dictionary<string, string> thumbs { get; set; }
        }

        private readonly string folder;
        private readonly Func<string, Task<byte[]>> download;
        private readonly Func<DateTime> now;
        private readonly ConcurrentDictionary<string, SemaphoreSlim> gates = new ConcurrentDictionary<string, SemaphoreSlim>();
        private readonly ConcurrentDictionary<string, bool> logged = new ConcurrentDictionary<string, bool>();

        public Wallhaven(string data, Func<string, Task<byte[]>> download, Func<DateTime> now = null)
        {
            folder = Path.Combine(data, "Cache", "Wallpapers");
            this.download = download;
            this.now = now ?? (() => DateTime.UtcNow);
        }

        private static bool Id(string value) => value != null && Regex.IsMatch(value, @"\A[a-zA-Z0-9_-]+\z");
        private static bool PictureUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            uri.Scheme == Uri.UriSchemeHttps && uri.Host.EndsWith(".wallhaven.cc", StringComparison.OrdinalIgnoreCase);
        private static bool Valid(WallhavenPicture picture) => Id(picture?.Id) && PictureUrl(picture.Full) && PictureUrl(picture.Thumbnail);

        private T Read<T>(string path) where T : class
        {
            try { return File.Exists(path) ? new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(path)) : null; }
            catch (Exception e) { Log(path, e); return null; }
        }

        private void Log(string key, Exception error)
        {
            if (logged.TryAdd(key, true)) NagiLog.Error("Wallhaven: " + key, error);
        }

        private static void Write(string path, byte[] bytes, bool image = false)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var part = path + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                File.WriteAllBytes(part, bytes);
                if (image && WallpaperPictures.Width(part) == 0) throw new IOException("Unreadable wallpaper image");
                if (File.Exists(path)) File.Replace(part, path, null);
                else File.Move(part, path);
            }
            finally { if (File.Exists(part)) File.Delete(part); }
        }

        public Task<WallhavenPicture[]> Search(Palette palette) => Task.Run(async () =>
        {
            if (!Id(palette.Id)) return new WallhavenPicture[0];
            var gate = gates.GetOrAdd(palette.Id, _ => new SemaphoreSlim(1));
            await gate.WaitAsync().ConfigureAwait(false);
            var path = Path.Combine(folder, palette.Id + ".json");
            var cached = Read<WallhavenPicture[]>(path)?.Where(Valid).Take(3).ToArray();
            try
            {
                if (cached != null && now() - File.GetLastWriteTimeUtc(path) < TimeSpan.FromDays(30)) return cached;
                var url = "https://wallhaven.cc/api/v1/search?q=" + Uri.EscapeDataString(palette.WallpaperSearch) +
                    "&categories=110&purity=100&atleast=3840x2160&ratios=16x9&sorting=favorites&order=desc";
                var serializer = new JavaScriptSerializer();
                var json = Encoding.UTF8.GetString(await download(url).ConfigureAwait(false));
                var data = serializer.Deserialize<SearchResponse>(json)?.data ?? throw new FormatException("Missing results");
                var results = data.Where(r => r?.purity == "sfw" && r.thumbs != null && r.thumbs.ContainsKey("large"))
                    .Select(r => new WallhavenPicture { Id = r.id, Full = r.path, Thumbnail = r.thumbs["large"] })
                    .Where(Valid).Take(3).ToArray();
                for (int i = 0; i < results.Length; i++) results[i].Number = i + 1;
                if (results.Length == 0) return cached ?? results;
                Write(path, Encoding.UTF8.GetBytes(serializer.Serialize(results)));
                File.SetLastWriteTimeUtc(path, now());
                return results;
            }
            catch (Exception e) { Log(palette.Id, e); return cached ?? new WallhavenPicture[0]; }
            finally { gate.Release(); }
        });

        // Keep the chosen entry even after it drops out of the palette's top three.
        public WallhavenPicture Saved(string palette, string id)
        {
            if (!Id(palette) || !Id(id)) return null;
            var saved = Read<WallhavenPicture>(Path.Combine(folder, "choices", palette + "." + id + ".json"));
            if (Valid(saved) && saved.Id == id) return saved;
            return Read<WallhavenPicture[]>(Path.Combine(folder, palette + ".json"))?.FirstOrDefault(p => Valid(p) && p.Id == id);
        }

        public Task<string> FileFor(string palette, WallhavenPicture picture, bool full) => Task.Run(async () =>
        {
            if (!Id(palette) || !Valid(picture)) return null;
            var extension = Path.GetExtension(new Uri(picture.Full).AbsolutePath).ToLowerInvariant();
            if (extension != ".jpg" && extension != ".jpeg" && extension != ".png") return null;
            var path = Path.Combine(folder, full ? "full" : "thumbs", picture.Id + (full ? extension : ".jpg"));
            var gate = gates.GetOrAdd(path, _ => new SemaphoreSlim(1));
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!File.Exists(path))
                {
                    var request = gates.GetOrAdd(palette, _ => new SemaphoreSlim(1));
                    await request.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        Write(path, await download(full ? picture.Full : picture.Thumbnail).ConfigureAwait(false), image: true);
                    }
                    finally { request.Release(); }
                }
                if (full)
                {
                    var choice = Path.Combine(folder, "choices", palette + "." + picture.Id + ".json");
                    var metadata = new JavaScriptSerializer().Serialize(picture);
                    if (!File.Exists(choice) || File.ReadAllText(choice) != metadata) Write(choice, Encoding.UTF8.GetBytes(metadata));
                }
                return path;
            }
            catch (Exception e)
            {
                Log(path, e);
                var cachedFull = Path.Combine(folder, "full", picture.Id + extension);
                return !full && File.Exists(cachedFull) ? cachedFull : null;
            }
            finally { gate.Release(); }
        });
    }
}
