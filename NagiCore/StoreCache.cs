using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    public sealed class StoreListsFile
    {
        public string Country { get; set; }
        public DateTime SavedAt { get; set; }
        public Dictionary<string, List<StoreGame>> Rows { get; set; } = new Dictionary<string, List<StoreGame>>();
    }

    // The last good first page of every row, for when Steam can't be reached. Prices from another country are no use and
    // are dropped.
    public sealed class StoreLists
    {
        public const string FileName = "store-lists.json";

        private readonly string path;
        private readonly object gate = new object();
        private StoreListsFile file;
        private Task writes = Task.CompletedTask;

        public StoreLists(string folder)
        {
            path = Path.Combine(folder, FileName);
        }

        public StoreListsFile Read(string country)
        {
            lock (gate)
            {
                if (file == null)
                {
                    try
                    {
                        file = File.Exists(path) ? new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<StoreListsFile>(File.ReadAllText(path)) : null;
                    }
                    catch (Exception error) when (error is IOException || error is ArgumentException || error is InvalidOperationException || error is UnauthorizedAccessException)
                    {
                        NagiLog.Info("Store: kept lists unreadable (" + error.GetType().Name + ")");
                    }

                    file = file ?? new StoreListsFile();
                    file.SavedAt = file.SavedAt.ToLocalTime();
                    foreach (var game in file.Rows.Values.SelectMany(r => r).Where(g => g.SaleEnds != null)) game.SaleEnds = game.SaleEnds.Value.ToLocalTime();
                }

                return string.Equals(file.Country, country, StringComparison.OrdinalIgnoreCase) ? file : null;
            }
        }

        public void Keep(string country, string key, IEnumerable<StoreGame> games, DateTime now)
            => KeepAsync(country, key, games, now).GetAwaiter().GetResult();

        internal Task KeepAsync(string country, string key, IEnumerable<StoreGame> games, DateTime now)
        {
            lock (gate)
            {
                var previous = Read(country);
                var snapshot = new StoreListsFile
                {
                    Country = country,
                    SavedAt = now,
                    Rows = previous == null ? new Dictionary<string, List<StoreGame>>()
                        : new Dictionary<string, List<StoreGame>>(previous.Rows)
                };
                snapshot.Rows[key] = games.Take(key == "wish" || key == "wishsale" ? int.MaxValue : StoreClient.PageSize).Select(g => g.Copy()).ToList();
                file = snapshot;
                writes = writes.ContinueWith(_ => Save(snapshot), TaskScheduler.Default);
                return writes;
            }
        }

        private void Save(StoreListsFile snapshot)
        {
            lock (gate)
            {
                if (snapshot != file) return;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var part = path + ".part";
                File.WriteAllText(part, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(snapshot));
                if (File.Exists(path)) File.Replace(part, path, null);
                else File.Move(part, path);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                NagiLog.Info("Store: lists not kept (" + error.GetType().Name + ")");
            }
        }
    }

    // Store pictures downloaded once into the data folder, the oldest removed past the cap.
    public sealed class StorePictures
    {
        public const long Cap = 300L * 1024 * 1024;

        private readonly string folder;
        private readonly Func<string, Task<byte[]>> download;
        private readonly long cap;
        private readonly Dictionary<string, Task<string>> pending = new Dictionary<string, Task<string>>();

        public StorePictures(string folder, Func<string, Task<byte[]>> download, long cap = Cap)
        {
            this.folder = folder;
            this.download = download;
            this.cap = cap;
        }

        public static StorePictures Web(string folder, string version)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Nagi/" + version);
            return new StorePictures(folder, url => http.GetByteArrayAsync(url));
        }

        internal Task<byte[]> Download(string url) => download(url);

        public string PathFor(string url)
        {
            using (var sha = SHA1.Create())
            {
                var hash = string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(url)).Select(b => b.ToString("x2")));
                var extension = Path.GetExtension(new Uri(url).AbsolutePath);
                return Path.Combine(folder, hash + (string.IsNullOrEmpty(extension) || extension.Length > 5 ? ".jpg" : extension));
            }
        }

        // The picture's file, downloaded if needed; null when it can't be had.
        public Task<string> Get(string url)
        {
            if (string.IsNullOrEmpty(url) || !Uri.IsWellFormedUriString(url, UriKind.Absolute)) return Task.FromResult<string>(null);
            var file = PathFor(url);
            if (File.Exists(file))
            {
                try
                {
                    File.SetLastAccessTimeUtc(file, DateTime.UtcNow);
                }
                catch (IOException)
                {
                }

                return Task.FromResult(file);
            }

            lock (pending)
            {
                if (pending.TryGetValue(file, out var running)) return running;
                var task = Fetch(url, file);
                pending[file] = task;
                return task;
            }
        }

        internal Task<BitmapSource> Decode(string url, int width) => Task.Run(async () =>
        {
            var file = await Get(url).ConfigureAwait(false);
            return file == null ? null : ArtLoader.Decode(file, width);
        });

        private async Task<string> Fetch(string url, string file)
        {
            try
            {
                var bytes = await download(url).ConfigureAwait(false);
                Directory.CreateDirectory(folder);
                var part = file + ".part";
                File.WriteAllBytes(part, bytes);
                if (File.Exists(file)) File.Delete(part);
                else File.Move(part, file);
                Trim();
                return file;
            }
            catch (Exception error) when (error is IOException || error is HttpRequestException || error is TaskCanceledException || error is UnauthorizedAccessException || error is WebException)
            {
                return null;
            }
            finally
            {
                lock (pending) pending.Remove(file);
            }
        }

        public void Trim()
        {
            var files = new DirectoryInfo(folder).GetFiles().Where(f => f.Extension != ".part").OrderBy(f => f.LastAccessTimeUtc).ThenBy(f => f.Name).ToList();
            var total = files.Sum(f => f.Length);
            foreach (var old in files)
            {
                if (total <= cap) break;
                total -= old.Length;
                try
                {
                    old.Delete();
                }
                catch (IOException)
                {
                }
            }
        }
    }
}
