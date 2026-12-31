using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed class SquareRecord
    {
        public string Source { get; set; }

        // When SteamGridDB last had nothing for the game.
        public DateTime? NoMatch { get; set; }
    }

    // square.json: which games SteamGridDB had no square for and when, and where each saved square came from.
    public static class SquareIndex
    {
        public static readonly TimeSpan AskAgain = TimeSpan.FromDays(7);

        public static bool IsDue(SquareRecord record, bool hasFile, DateTime now) =>
            !hasFile && (record?.NoMatch == null || now - record.NoMatch.Value >= AskAgain);

        public static Dictionary<Guid, SquareRecord> Parse(string json)
        {
            var records = new Dictionary<Guid, SquareRecord>();
            try
            {
                if (!(new JavaScriptSerializer().DeserializeObject(json ?? "") is Dictionary<string, object> root)) return records;
                foreach (var entry in root)
                {
                    if (!Guid.TryParse(entry.Key, out var id) || !(entry.Value is Dictionary<string, object> fields)) continue;
                    var record = new SquareRecord { Source = fields.TryGetValue("source", out var source) ? source as string : null };
                    if (fields.TryGetValue("none", out var none) && none is string day &&
                        DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) record.NoMatch = date;
                    records[id] = record;
                }
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
            {
            }

            return records;
        }

        public static string Write(IDictionary<Guid, SquareRecord> records)
        {
            var root = records.OrderBy(r => r.Key).ToDictionary(r => r.Key.ToString(), r =>
            {
                var fields = new Dictionary<string, object>();
                if (r.Value.Source != null) fields["source"] = r.Value.Source;
                if (r.Value.NoMatch != null) fields["none"] = r.Value.NoMatch.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return fields;
            });
            return new JavaScriptSerializer().Serialize(root);
        }
    }

    // Square art from SteamGridDB, kept in Square\<GameId>.jpg|png. While Square tiles is on and a key is known, two
    // requests at a time work through Home's shelf games first, then the rest of the library; a refused key, a full
    // queue on SteamGridDB's side or no network stop or pause it, and each kind of failure is logged once.
    public sealed class SquareArt
    {
        public const int AtOnce = 2;
        public const int MaxSide = 1024;
        internal const int DecodeWidth = 560;
        private static readonly TimeSpan Pause = TimeSpan.FromMinutes(1);
        private static readonly Guid SteamPlugin = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private const string Grids = "?dimensions=1024x1024,512x512&types=static&nsfw=false&humor=false&epilepsy=false";

        private enum Outcome { Saved, NoMatch, Later, Refused, Dropped }

        private readonly object gate = new object();
        private readonly string folder;
        private readonly string indexFile;
        private readonly SteamGridDb web;
        private readonly Func<IEnumerable<Game>> library;
        private readonly LinkedList<Game> queue = new LinkedList<Game>();
        private readonly Dictionary<Guid, LinkedListNode<Game>> queued = new Dictionary<Guid, LinkedListNode<Game>>();
        private readonly HashSet<Guid> fetching = new HashSet<Guid>();
        private readonly HashSet<string> logged = new HashSet<string>();
        // Home and Library share these on the UI thread. Keep portraits used as tiles out of the shelf's eviction cycle.
        private readonly PictureCache<FallbackCover> fallbacks = new PictureCache<FallbackCover>(16);
        private Dictionary<Guid, SquareRecord> index;
        private bool on;
        private string key;
        private bool refused;
        private int running;
        private int generation;
        private DateTime pausedUntil = DateTime.MinValue;
        private int saved;

        public SquareArt(string folder, SteamGridDb web, Func<IEnumerable<Game>> library)
        {
            this.folder = folder;
            this.web = web;
            this.library = library;
            indexFile = Path.Combine(folder, "square.json");
        }

        // Raised with the game's id after a download or a manual save.
        public event Action<Guid> Arrived;

        private bool Active => on && key != null && !refused;

        internal string ManualPath(Guid id) => Path.Combine(folder, "Picked", id + ".png");

        internal void ManualChanged(Guid id) => Arrived?.Invoke(id);

        internal BitmapSource CachedFallback(string path, string key = null, int width = DecodeWidth, bool cropTop = false)
        {
            var cover = fallbacks.Get(path);
            if (cover == null) return null;
            key = key ?? ArtLoader.CoverKey(path, width);
            // A full portrait works for either layout, but Home must never receive a cropped cover.
            return cover.Key == key || (cropTop && cover.Key == CropKey(key)) ? cover.Picture : null;
        }

        internal static string CropKey(string key) => key == null ? null : key + "|top";

        internal void RememberFallback(string path, string key, BitmapSource picture)
        {
            if (key != null && picture != null) fallbacks.Add(path, new FallbackCover(key, picture));
        }

        private sealed class FallbackCover
        {
            public FallbackCover(string key, BitmapSource picture)
            {
                Key = key;
                Picture = picture;
            }

            public string Key { get; }
            public BitmapSource Picture { get; }
        }

        public string FileFor(Guid id)
        {
            var picked = ManualPath(id);
            if (File.Exists(picked)) return picked;
            foreach (var extension in new[] { ".jpg", ".png" })
            {
                var path = Path.Combine(folder, id + extension);
                if (File.Exists(path)) return path;
            }

            return null;
        }

        // Give the screen's games priority over the background queue.
        public void Apply(bool enabled, string newKey, IEnumerable<Game> first)
        {
            lock (gate)
            {
                var wasActive = Active;
                on = enabled;
                if (newKey != key)
                {
                    key = newKey;
                    refused = false;
                }

                if (!Active)
                {
                    if (wasActive) NagiLog.Info(on ? "Square art: no key, nothing is asked" : "Square art: off, nothing is asked");
                    Clear();
                    return;
                }

                if (!wasActive) QueueLibrary();
                PutFirst(first);
            }

            Pump();
        }

        public void Prefer(IEnumerable<Game> games)
        {
            lock (gate)
            {
                if (!Active) return;
                PutFirst(games);
            }

            Pump();
        }

        private void PutFirst(IEnumerable<Game> games)
        {
            var now = DateTime.Now;
            foreach (var game in (games ?? Enumerable.Empty<Game>()).Reverse())
            {
                if (fetching.Contains(game.Id)) continue;
                if (queued.TryGetValue(game.Id, out var node)) queue.Remove(node);
                else if (!IsDue(game.Id, now)) continue;
                queued[game.Id] = queue.AddFirst(game);
            }
        }

        private void QueueLibrary()
        {
            EnsureIndex();
            var now = DateTime.Now;
            var games = library().ToList();
            foreach (var game in games)
            {
                if (!queued.ContainsKey(game.Id) && !fetching.Contains(game.Id) && IsDue(game.Id, now)) queued[game.Id] = queue.AddLast(game);
            }

            NagiLog.Info($"Square art: {queue.Count} of {games.Count} games to ask SteamGridDB for");
        }

        private bool IsDue(Guid id, DateTime now)
        {
            EnsureIndex();
            index.TryGetValue(id, out var record);
            return SquareIndex.IsDue(record, FileFor(id) != null, now);
        }

        private void Clear()
        {
            queue.Clear();
            queued.Clear();
            generation++;
        }

        private void Pump()
        {
            lock (gate)
            {
                while (Active && running < AtOnce && queue.Count > 0 && DateTime.UtcNow >= pausedUntil)
                {
                    var game = queue.First.Value;
                    queue.RemoveFirst();
                    queued.Remove(game.Id);
                    fetching.Add(game.Id);
                    running++;
                    var askedWith = key;
                    var round = generation;
                    Task.Run(() => Fetch(game, askedWith, round)).ContinueWith(t => Done(game, round, t.IsFaulted ? Outcome.Later : t.Result, t.Exception));
                }
            }
        }

        private void Done(Game game, int round, Outcome outcome, Exception error)
        {
            if (error != null) Once("error", "Square art: " + game.Name + " failed: " + error.GetBaseException().Message);
            var arrived = false;
            lock (gate)
            {
                running--;
                fetching.Remove(game.Id);
                switch (outcome)
                {
                    case Outcome.Saved:
                        arrived = true;
                        saved++;
                        break;
                    case Outcome.NoMatch:
                        Record(game.Id, r => r.NoMatch = DateTime.Today);
                        break;
                    case Outcome.Refused:
                        refused = true;
                        Once("refused", "Square art: SteamGridDB refused the key; nothing more is asked until it changes");
                        Clear();
                        break;
                    case Outcome.Later:
                        if (round == generation && Active && !queued.ContainsKey(game.Id)) queued[game.Id] = queue.AddFirst(game);
                        if (DateTime.UtcNow >= pausedUntil)
                        {
                            pausedUntil = DateTime.UtcNow + Pause;
                            Task.Delay(Pause).ContinueWith(t => Pump());
                        }

                        break;
                }

                if (running == 0 && queue.Count == 0 && Active && saved > 0)
                {
                    NagiLog.Info($"Square art: queue done, {saved} squares saved");
                    saved = 0;
                }
            }

            if (arrived) Arrived?.Invoke(game.Id);
            Pump();
        }

        private async Task<Outcome> Fetch(Game game, string askedWith, int round)
        {
            try
            {
                string grids, source;
                if (game.PluginId == SteamPlugin && int.TryParse(game.GameId, out var appId))
                {
                    grids = "grids/steam/" + appId;
                    source = "steam:" + appId;
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(game.Name)) return Outcome.NoMatch;
                    var search = await web.Ask("search/autocomplete/" + Uri.EscapeDataString(game.Name.Trim()), askedWith).ConfigureAwait(false);
                    if (Failed(search.Status) is Outcome stop) return stop;
                    var id = SquareMatch.GameId(search.Body, game.Name);
                    if (id == null) return NoMatch(game, "no game with that exact name");
                    grids = "grids/game/" + id;
                    source = "game:" + id;
                }

                if (!Still(round)) return Outcome.Dropped;
                var answer = await web.Ask(grids + Grids, askedWith).ConfigureAwait(false);
                if (Failed(answer.Status) is Outcome failed) return failed;
                var choice = SquareMatch.Best(answer.Body);
                if (choice == null) return NoMatch(game, "no static square");
                if (!Still(round)) return Outcome.Dropped;
                var bytes = await web.Download(choice.Url).ConfigureAwait(false);
                var path = Save(game.Id, bytes);
                lock (gate) Record(game.Id, r =>
                {
                    r.Source = source;
                    r.NoMatch = null;
                });
                NagiLog.Info($"Square art: {game.Name} from {source} ({Path.GetExtension(path)})");
                return Outcome.Saved;
            }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException)
            {
                Once("unreachable", "Square art: SteamGridDB could not be reached; asking again in a minute (" + e.GetBaseException().Message + ")");
                return Outcome.Later;
            }
            catch (Exception e) when (e is NotSupportedException || e is FileFormatException || e is ArgumentException)
            {
                return NoMatch(game, "its picture could not be read");
            }
        }

        // Turned off, or the key changed, while this game was being asked for: no further request.
        private bool Still(int round)
        {
            lock (gate) return round == generation && Active;
        }

        private static Outcome? Failed(int status)
        {
            if (status == 200) return null;
            if (status == 401 || status == 403) return Outcome.Refused;
            if (status == 429 || status >= 500) return Outcome.Later;
            return Outcome.NoMatch;
        }

        private static Outcome NoMatch(Game game, string why)
        {
            NagiLog.Info($"Square art: none for {game.Name}, {why}");
            return Outcome.NoMatch;
        }

        private void Once(string kind, string message)
        {
            lock (gate)
            {
                if (!logged.Add(kind)) return;
            }

            NagiLog.Info(message);
        }

        // A JPEG, or a PNG with see-through parts, at most 1024 pixels wide; anything else becomes a JPEG.
        private string Save(Guid id, byte[] bytes)
        {
            BitmapSource picture;
            using (var stream = new MemoryStream(bytes))
                picture = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            if (picture.PixelWidth > MaxSide)
            {
                var scale = (double)MaxSide / picture.PixelWidth;
                picture = new TransformedBitmap(picture, new ScaleTransform(scale, scale));
            }

            var seeThrough = HasAlpha(picture.Format);
            BitmapEncoder encoder;
            if (seeThrough) encoder = new PngBitmapEncoder();
            else
            {
                if (picture.Format != PixelFormats.Bgr24) picture = new FormatConvertedBitmap(picture, PixelFormats.Bgr24, null, 0);
                encoder = new JpegBitmapEncoder { QualityLevel = 90 };
            }

            encoder.Frames.Add(BitmapFrame.Create(picture));
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, id + (seeThrough ? ".png" : ".jpg"));
            var part = path + ".part";
            using (var file = File.Create(part)) encoder.Save(file);
            if (File.Exists(path)) File.Delete(path);
            File.Move(part, path);
            var other = Path.Combine(folder, id + (seeThrough ? ".jpg" : ".png"));
            if (File.Exists(other)) File.Delete(other);
            return path;
        }

        private static bool HasAlpha(PixelFormat format) =>
            format == PixelFormats.Bgra32 || format == PixelFormats.Pbgra32 || format == PixelFormats.Rgba64 || format == PixelFormats.Prgba64 ||
            format == PixelFormats.Rgba128Float || format == PixelFormats.Prgba128Float;

        private void EnsureIndex()
        {
            if (index != null) return;
            try
            {
                index = File.Exists(indexFile) ? SquareIndex.Parse(File.ReadAllText(indexFile)) : new Dictionary<Guid, SquareRecord>();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Error("Square art: square.json could not be read", e);
                index = new Dictionary<Guid, SquareRecord>();
            }
        }

        private void Record(Guid id, Action<SquareRecord> change)
        {
            EnsureIndex();
            if (!index.TryGetValue(id, out var record)) index[id] = record = new SquareRecord();
            change(record);
            try
            {
                Directory.CreateDirectory(folder);
                var part = indexFile + ".part";
                File.WriteAllText(part, SquareIndex.Write(index), new UTF8Encoding(false));
                if (File.Exists(indexFile)) File.Replace(part, indexFile, null);
                else File.Move(part, indexFile);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Once("index", "Square art: square.json could not be saved (" + e.Message + ")");
            }
        }
    }
}
