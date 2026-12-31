using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public enum CaptureKind { Screenshot, Clip }

    public sealed class Capture
    {
        public Capture(string path, CaptureKind kind, DateTime taken)
        {
            Path = path;
            Kind = kind;
            Taken = taken;
        }

        public string Path { get; }
        public CaptureKind Kind { get; }
        public DateTime Taken { get; }
        public bool IsClip => Kind == CaptureKind.Clip;
    }

    public sealed class CaptureGame
    {
        public Guid Id { get; set; }
        public string Name { get; set; }
        public string SteamAppId { get; set; }
        public DateTime? LastPlayed { get; set; }
        public bool Hidden { get; set; }

        public static CaptureGame Of(Game game) => new CaptureGame
        {
            Id = game.Id,
            Name = game.Name,
            SteamAppId = game.PluginId == SteamAppIds.SteamLibrary ? game.GameId : null,
            Hidden = game.Hidden,
            LastPlayed = game.LastActivity
        };
    }

    public static class CaptureIndex
    {
        private static readonly string[] Pictures = { ".png", ".jpg", ".jpeg" };
        private const string ClipExtension = ".mp4";
        private static readonly object Gate = new object();
        private static string cachedFolder;
        private static DateTime cachedWrite;
        private static List<string> cachedFiles;
        private static readonly HashSet<string> Logged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Reads what it needs from Playnite now, on its thread; the returned search runs anywhere.
        public static Func<IReadOnlyList<Capture>> Reader(IPlayniteAPI api, Game game, uint? accountId = null)
        {
            if (api == null || game == null) return () => new Capture[0];
            var who = CaptureGame.Of(game);
            var library = api.Database.Games.Select(CaptureGame.Of).ToList();
            var steam = BigPicture.SteamPath();
            var gameBar = GameBarFolder();
            return () => Find(steam, gameBar, who, library, accountId);
        }

        // Steam screenshots come only from the player signed in to this profile, as on the Hub and in the Guide.
        internal static Func<List<GalleryFile>> GalleryReader(IPlayniteAPI api, SteamAccount player, CancellationToken token)
        {
            var games = api.Database.Games.Select(CaptureGame.Of).ToArray();
            var steam = BigPicture.SteamPath();
            var bar = GameBarFolder();
            var account = player?.SignedIn == true ? SteamRules.AccountId(player.Connection.SteamId) : 0;
            return () => Gallery(steam, bar, games, token, account);
        }

        // A null account reads every Steam account on the PC; 0 reads none.
        internal static List<GalleryFile> Gallery(string steam, string bar, IEnumerable<CaptureGame> games,
            CancellationToken token = default, uint? accountId = null)
        {
            token.ThrowIfCancellationRequested();
            var library = games.ToList();
            var apps = library.Where(g => !string.IsNullOrEmpty(g.SteamAppId) && g.SteamAppId.All(char.IsDigit))
                .GroupBy(g => g.SteamAppId).ToDictionary(g => g.Key, g => Owner(g.ToList()));
            var names = library.Where(g => !string.IsNullOrWhiteSpace(g.Name)).GroupBy(g => Normalised(g.Name))
                .Where(g => g.Key.Length > 0).ToDictionary(g => g.Key, g => Owner(g.ToList()));
            var result = new List<GalleryFile>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(CaptureGame game, string file, bool fromSteam, DateTime? date, CaptureKind kind)
            {
                if (game.Hidden || string.IsNullOrWhiteSpace(game.Name)) return;
                try
                {
                    if (!seen.Add(Path.GetFullPath(file))) return;
                }
                catch (Exception e) when (Unreadable(e))
                {
                    LogOnce(file, e);
                    return;
                }
                result.Add(new GalleryFile(game, new Capture(file, kind, date ?? Created(file)), fromSteam));
            }

            var accounts = string.IsNullOrEmpty(steam) || accountId == 0 ? Array.Empty<string>() : Folders(Path.Combine(steam, "userdata"));
            foreach (var account in accounts)
            {
                if (accountId.HasValue && Path.GetFileName(account) != accountId.Value.ToString(CultureInfo.InvariantCulture)) continue;
                foreach (var app in Folders(Path.Combine(account, "760", "remote")))
                {
                    token.ThrowIfCancellationRequested();
                    if (!apps.TryGetValue(Path.GetFileName(app), out var owner)) continue;
                    foreach (var path in Files(Path.Combine(app, "screenshots")))
                    {
                        token.ThrowIfCancellationRequested();
                        if (Pictures.Contains(Path.GetExtension(path).ToLowerInvariant()))
                            Add(owner, path, true, SteamDate(Path.GetFileNameWithoutExtension(path)), CaptureKind.Screenshot);
                    }
                }
            }
            foreach (var path in Files(bar))
            {
                token.ThrowIfCancellationRequested();
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext != ClipExtension && !Pictures.Contains(ext)) continue;
                var name = Path.GetFileNameWithoutExtension(path);
                var date = GameBarDate(name, out var prefix);
                if (names.TryGetValue(Normalised(prefix ?? name), out var game))
                    Add(game, path, false, date, ext == ClipExtension ? CaptureKind.Clip : CaptureKind.Screenshot);
            }
            return result;
        }

        public static string GameBarFolder()
        {
            var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            return string.IsNullOrEmpty(videos) ? null : Path.Combine(videos, "Captures");
        }

        public static List<Capture> Find(string steamPath, string gameBarFolder, CaptureGame game, IEnumerable<CaptureGame> library, uint? accountId = null)
        {
            var found = new List<Capture>();
            if (game == null) return found;
            if (accountId != 0) found.AddRange(Steam(steamPath, game.SteamAppId, accountId));
            found.AddRange(GameBar(gameBarFolder, game, library ?? new[] { game }));
            return found.OrderByDescending(capture => capture.Taken).ToList();
        }

        internal static Capture[] Recent(string steam, string folder, CaptureGame[] games, ulong steamId = 0)
        {
            var ids = new HashSet<string>(games.Select(g => g.SteamAppId).Where(id => id != null));
            var names = new HashSet<string>(games.Select(g => Normalised(g.Name)).Where(n => n.Length > 0));
            var captures = new List<Capture>();
            var user = SteamRules.AccountId(steamId);
            if (user != 0 && !string.IsNullOrEmpty(steam))
            {
                var account = Path.Combine(steam, "userdata", user.ToString(CultureInfo.InvariantCulture));
                foreach (var app in Folders(Path.Combine(account, "760", "remote")))
                {
                    if (!ids.Contains(Path.GetFileName(app))) continue;
                    foreach (var file in Files(Path.Combine(app, "screenshots")))
                        if (Pictures.Contains(Path.GetExtension(file).ToLowerInvariant()))
                            captures.Add(new Capture(file, CaptureKind.Screenshot,
                                SteamDate(Path.GetFileNameWithoutExtension(file)) ?? Created(file)));
                }
            }
            foreach (var file in GameBarFiles(folder))
            {
                var extension = Path.GetExtension(file).ToLowerInvariant();
                if (extension != ClipExtension && !Pictures.Contains(extension)) continue;
                var name = Path.GetFileNameWithoutExtension(file);
                var date = GameBarDate(name, out var prefix);
                if (names.Contains(Normalised(prefix ?? name)))
                    captures.Add(new Capture(file, extension == ClipExtension ? CaptureKind.Clip : CaptureKind.Screenshot, date ?? Created(file)));
            }
            return captures.OrderByDescending(c => c.Taken).Take(3).ToArray();
        }

        private static IEnumerable<Capture> Steam(string steamPath, string appId, uint? accountId)
        {
            if (string.IsNullOrEmpty(steamPath) || string.IsNullOrEmpty(appId) || !appId.All(char.IsDigit)) yield break;
            var userdata = Path.Combine(steamPath, "userdata");
            foreach (var account in Folders(userdata))
            {
                if (accountId.HasValue && Path.GetFileName(account) != accountId.Value.ToString(CultureInfo.InvariantCulture)) continue;
                var shots = Path.Combine(account, "760", "remote", appId, "screenshots");
                foreach (var file in Files(shots))
                {
                    if (!Pictures.Contains(Path.GetExtension(file).ToLowerInvariant())) continue;
                    yield return new Capture(file, CaptureKind.Screenshot, SteamDate(Path.GetFileNameWithoutExtension(file)) ?? Created(file));
                }
            }
        }

        private static IEnumerable<Capture> GameBar(string folder, CaptureGame game, IEnumerable<CaptureGame> library)
        {
            var wanted = Normalised(game.Name);
            if (wanted.Length == 0) yield break;
            var namesakes = library.Where(other => Normalised(other.Name) == wanted).ToList();
            if (namesakes.Count > 0 && Owner(namesakes).Id != game.Id) yield break;
            foreach (var file in GameBarFiles(folder))
            {
                var extension = Path.GetExtension(file).ToLowerInvariant();
                var kind = extension == ClipExtension ? CaptureKind.Clip : CaptureKind.Screenshot;
                if (kind == CaptureKind.Screenshot && !Pictures.Contains(extension)) continue;
                var name = Path.GetFileNameWithoutExtension(file);
                var date = GameBarDate(name, out var prefix);
                if (Normalised(prefix ?? name) != wanted) continue;
                yield return new Capture(file, kind, date ?? Created(file));
            }
        }

        internal static CaptureGame Owner(IReadOnlyList<CaptureGame> namesakes) =>
            namesakes.OrderByDescending(other => other.SteamAppId != null).ThenByDescending(other => other.LastPlayed ?? DateTime.MinValue).First();

        private static List<string> GameBarFiles(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return new List<string>();
            try
            {
                if (!Directory.Exists(folder)) return new List<string>();
                var written = Directory.GetLastWriteTimeUtc(folder);
                lock (Gate)
                {
                    if (cachedFiles != null && string.Equals(cachedFolder, folder, StringComparison.OrdinalIgnoreCase) && cachedWrite == written)
                        return cachedFiles;
                }
                var files = Files(folder).ToList();
                lock (Gate)
                {
                    cachedFolder = folder;
                    cachedWrite = written;
                    cachedFiles = files;
                }
                return files;
            }
            catch (Exception e) when (Unreadable(e))
            {
                LogOnce(folder, e);
                return new List<string>();
            }
        }

        private static IEnumerable<string> Folders(string folder) => List(folder, () => Directory.GetDirectories(folder));

        private static IEnumerable<string> Files(string folder) => List(folder, () => Directory.GetFiles(folder));

        private static IEnumerable<string> List(string folder, Func<string[]> list)
        {
            try
            {
                return Directory.Exists(folder) ? list() : new string[0];
            }
            catch (Exception e) when (Unreadable(e))
            {
                LogOnce(folder, e);
                return new string[0];
            }
        }

        private static bool Unreadable(Exception e) => e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is System.Security.SecurityException;

        private static void LogOnce(string folder, Exception e)
        {
            lock (Gate)
            {
                if (!Logged.Add(folder)) return;
            }
            NagiLog.Info($"Captures: can't read {folder}: {e.Message}");
        }

        private static DateTime Created(string file)
        {
            try
            {
                return File.GetCreationTime(file);
            }
            catch (Exception e) when (Unreadable(e))
            {
                return DateTime.MinValue;
            }
        }

        private static readonly Regex SteamName = new Regex(@"^(\d{14})_\d+$");

        internal static DateTime? SteamDate(string name)
        {
            var match = SteamName.Match(name ?? "");
            return match.Success && DateTime.TryParseExact(match.Groups[1].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var taken)
                ? taken
                : (DateTime?)null;
        }

        private static readonly Regex GameBarName = new Regex(
            @"(?<a>\d{1,4})[_\-.](?<b>\d{1,2})[_\-.](?<c>\d{1,4})\s*-?\s*(?<h>\d{1,2})[_\-.](?<m>\d{2})[_\-.](?<s>\d{2})(?:\.\d+)?(?:\s*(?<ap>[AaPp])\.?\s?[Mm]\.?)?$");

        // Game Bar writes the date in the system's own short format, with "/" and ":" turned into "_".
        internal static DateTime? GameBarDate(string name, out string prefix) => GameBarDate(name, CultureInfo.CurrentCulture, out prefix);

        internal static DateTime? GameBarDate(string name, CultureInfo culture, out string prefix)
        {
            prefix = null;
            var match = GameBarName.Match(name ?? "");
            if (!match.Success) return null;
            prefix = name.Substring(0, match.Index).Trim();
            int Part(string group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
            var a = Part("a");
            var b = Part("b");
            var c = Part("c");
            int year, month, day;
            if (match.Groups["a"].Value.Length == 4)
            {
                year = a; month = b; day = c;
            }
            else
            {
                year = c;
                if (DayFirst(culture)) { day = a; month = b; }
                else { month = a; day = b; }
            }
            var hour = Part("h");
            if (match.Groups["ap"].Success)
            {
                var afternoon = char.ToUpperInvariant(match.Groups["ap"].Value[0]) == 'P';
                hour = hour % 12 + (afternoon ? 12 : 0);
            }
            try
            {
                return new DateTime(year, month, day, hour, Part("m"), Part("s"));
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        private static bool DayFirst(CultureInfo culture)
        {
            var pattern = (culture ?? CultureInfo.InvariantCulture).DateTimeFormat.ShortDatePattern;
            var day = pattern.IndexOf('d');
            var month = pattern.IndexOf('M');
            return day >= 0 && month >= 0 && day < month;
        }

        // Lower case, trademark marks dropped, and every run of other characters one space: Game Bar writes "_" for ":".
        public static string Normalised(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var text = new StringBuilder(name.Length);
            var space = false;
            foreach (var character in name.ToLowerInvariant())
            {
                if (character == '™' || character == '®' || character == '©') continue;
                if (char.IsLetterOrDigit(character))
                {
                    if (space && text.Length > 0) text.Append(' ');
                    text.Append(character);
                    space = false;
                }
                else space = true;
            }
            return text.ToString();
        }
    }
}
