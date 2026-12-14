using System;
using System.Collections.Concurrent;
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
        private static readonly Regex Address = new Regex(@"\Ahttps://w\.wallhaven\.cc/full/([a-z0-9]{2})/wallhaven-(\1[a-z0-9]+)\.(?:jpg|jpeg|png)\z");

        internal static WallhavenPicture Parse(string url)
        {
            var match = Address.Match(url ?? "");
            if (!match.Success) return null;
            var id = match.Groups[2].Value;
            return new WallhavenPicture { Id = id, Full = url, Thumbnail = "https://th.wallhaven.cc/lg/" + match.Groups[1].Value + "/" + id + ".jpg" };
        }

        internal string Label(string palette) => Words.Say("NagiCoreText012", palette, Number);
    }

    public sealed class Wallhaven
    {
        private readonly string folder;
        private readonly Func<string, Task<byte[]>> download;
        private readonly ConcurrentDictionary<string, SemaphoreSlim> gates = new ConcurrentDictionary<string, SemaphoreSlim>();
        private readonly ConcurrentDictionary<string, bool> logged = new ConcurrentDictionary<string, bool>();

        public Wallhaven(string data, Func<string, Task<byte[]>> download)
        {
            folder = Path.Combine(data, "Cache", "Wallpapers");
            this.download = download;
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

        public WallhavenPicture Saved(string palette, string id, Palette listed)
        {
            if (!Id(palette) || !Id(id)) return null;
            var picture = listed?.Wallpapers.FirstOrDefault(p => p.Id == id);
            if (picture != null) return picture;
            var saved = Read<WallhavenPicture>(Path.Combine(folder, "choices", palette + "." + id + ".json"));
            return Valid(saved) && saved.Id == id ? saved : null;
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
