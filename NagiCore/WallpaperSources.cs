using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed class WallpaperSource
    {
        public string Key { get; }
        public string Label { get; }
        public string Path { get; }

        public WallpaperSource(string key, string label, string path)
        {
            Key = key;
            Label = label;
            Path = path;
        }
    }

    public sealed partial class WallpaperSources
    {
        private readonly Func<IEnumerable<Game>> games;
        private readonly Func<string, string> gamePath;
        private readonly Func<string, Task<string>> downloadGame;
        private static readonly HashSet<string> Types = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".jpg", ".jpeg", ".png", ".bmp" };

        internal static bool Accepts(string extension, bool? video) =>
            (video != true && Types.Contains(extension)) ||
            (video != false && string.Equals(extension, ".mp4", StringComparison.OrdinalIgnoreCase));

        public WallpaperSources(string data, Func<IEnumerable<Game>> games, Func<string, string> gamePath, Func<string, Task<string>> downloadGame = null)
        {
            Folder = Path.Combine(data, "Wallpapers");
            Clips = new WallpaperClips(Path.Combine(data, "WallpaperPosters"));
            this.games = games;
            this.gamePath = gamePath;
            this.downloadGame = downloadGame;
            EnsureFolder();
        }

        public string Folder { get; }
        internal WallpaperClips Clips { get; }
        internal LiveWallpaper Playback { get; set; }
        internal WallpaperPictures Pictures { get; } = new WallpaperPictures();

        private void EnsureFolder()
        {
            try { Directory.CreateDirectory(Folder); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            { NagiLog.Error("Wallpapers folder is unavailable", e); }
        }

        internal FileSystemWatcher WatchOwn(Action<string> changed)
        {
            try
            {
                var watcher = new FileSystemWatcher(Folder)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
                };
                FileSystemEventHandler update = (s, e) => changed("file:" + e.Name);
                watcher.Created += update;
                watcher.Deleted += update;
                watcher.Changed += update;
                watcher.Renamed += (s, e) =>
                {
                    changed("file:" + e.OldName);
                    changed("file:" + e.Name);
                };
                watcher.EnableRaisingEvents = true;
                return watcher;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                NagiLog.Error("Wallpaper folder cannot be watched", e);
                return null;
            }
        }

        public List<WallpaperSource> Own() => Files(false);
        internal List<WallpaperSource> Videos() => Files(true);

        private List<WallpaperSource> Files(bool video)
        {
            var result = new List<WallpaperSource>();
            if (!Directory.Exists(Folder)) EnsureFolder();
            Scan(new DirectoryInfo(Folder), result, video);
            return result.OrderBy(s => s.Label, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(s => s.Key, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private void Scan(DirectoryInfo directory, List<WallpaperSource> result, bool video)
        {
            try
            {
                if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) return;
                foreach (var file in directory.GetFiles())
                {
                    if (video)
                    {
                        if (file.Extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
                        {
                            var source = Resolve("live:" + file.FullName.Substring(Folder.Length + 1));
                            if (source != null) result.Add(source);
                        }
                        continue;
                    }
                    if (!Types.Contains(file.Extension) || WallpaperPictures.Width(file.FullName) == 0) continue;
                    result.Add(new WallpaperSource("file:" + file.FullName.Substring(Folder.Length + 1),
                        Path.GetFileNameWithoutExtension(file.Name), file.FullName));
                }
                foreach (var sub in directory.GetDirectories())
                    if ((sub.Attributes & FileAttributes.ReparsePoint) == 0) Scan(sub, result, video);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Error("Wallpaper directory skipped", e);
            }
        }

        private WallpaperSource Background(Game game)
        {
            if (string.IsNullOrWhiteSpace(game?.BackgroundImage)) return null;
            if (Remote(game.BackgroundImage) && downloadGame != null)
                return new WallpaperSource("game:" + game.Id, game.Name, game.BackgroundImage);
            var path = gamePath(game.BackgroundImage);
            return File.Exists(path) ? new WallpaperSource("game:" + game.Id, game.Name, path) : null;
        }

        private static bool Remote(string path) => Uri.TryCreate(path, UriKind.Absolute, out var address) &&
            (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp);

        internal Task<string> LocalPath(string path) => Remote(path) && downloadGame != null ? downloadGame(path) : Task.FromResult(path);

        public List<WallpaperSource> Games() => games().OrderByDescending(g => g.LastActivity)
            .ThenBy(g => g.Name).Select(Background).Where(s => s != null).Take(24).ToList();

        public WallpaperSource Resolve(string key)
        {
            if (key == null) return null;
            if (key.StartsWith("game:", StringComparison.Ordinal) && Guid.TryParse(key.Substring(5), out var id))
                return Background(games().FirstOrDefault(g => g.Id == id));
            var video = key.StartsWith("live:", StringComparison.Ordinal);
            if (!video && !key.StartsWith("file:", StringComparison.Ordinal)) return null;
            var relative = key.Substring(5);
            if (relative.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || relative.Contains(":") ||
                relative.Split('/', '\\').Contains("..") || Path.IsPathRooted(relative)) return null;
            var path = Path.Combine(Folder, relative);
            if (video)
            {
                if (!relative.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return null;
                try
                {
                    if (!DirectFile(relative)) return null;
                    return new WallpaperSource(key, Path.GetFileNameWithoutExtension(path), path);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
            }
            return Types.Contains(Path.GetExtension(path)) && File.Exists(path)
                ? new WallpaperSource(key, Path.GetFileNameWithoutExtension(path), path) : null;
        }

        private bool DirectFile(string relative)
        {
            var entry = Folder;
            if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0) return false;
            foreach (var part in relative.Split('/', '\\'))
            {
                if (part.Length == 0 || part.EndsWith(".") || part.EndsWith(" ")) return false;
                entry = Path.Combine(entry, part);
                if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0) return false;
            }
            return true;
        }

        internal bool Delete(string key, string version)
        {
            try
            {
                var source = Resolve(key);
                if (version == null || source == null || !(key.StartsWith("file:", StringComparison.Ordinal) ||
                    key.StartsWith("live:", StringComparison.Ordinal))) return false;
                if (!DirectFile(key.Substring(5)) || WallpaperClips.Version(source.Path) != version) return false;
                File.Delete(source.Path);
                if (key.StartsWith("live:", StringComparison.Ordinal)) Clips.Forget(key);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                NagiLog.Error("Wallpaper deletion failed", e);
                return false;
            }
        }

        public void Shuffle(SettingsStore store, Random random)
        {
            if (!store.Current.ShuffleWallpapers) return;
            var own = Own();
            if (own.Count < 2) return;
            var other = own.Where(s => !string.Equals(s.Key, store.Current.Wallpaper, StringComparison.OrdinalIgnoreCase)).ToList();
            var chosen = other[random.Next(other.Count)].Key;
            store.Update(s => s.Wallpaper = chosen);
        }
    }
}
