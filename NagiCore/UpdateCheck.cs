using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    public sealed class ReleaseAsset
    {
        public ReleaseAsset(string name, string url, string sha256)
        {
            Name = name;
            Url = url;
            Sha256 = sha256;
        }

        public string Name { get; }
        public string Url { get; }

        // Lowercase hex, or null when GitHub published no digest.
        public string Sha256 { get; }
    }

    public sealed class Release
    {
        public Release(Version version, string pageUrl, string notes, IReadOnlyList<ReleaseAsset> assets)
        {
            Version = version;
            PageUrl = pageUrl;
            Notes = notes ?? "";
            Assets = assets;
        }

        public Version Version { get; }
        public string PageUrl { get; }
        public string Notes { get; }
        public IReadOnlyList<ReleaseAsset> Assets { get; }
        public string VersionText => UpdateCheck.Text(Version);
    }

    public enum UpdatePackageKind { Core, Theme }

    public sealed class UpdatePackage
    {
        public UpdatePackage(UpdatePackageKind kind, string id, Version version, ReleaseAsset asset)
        {
            Kind = kind;
            Id = id;
            Version = version;
            Asset = asset;
        }

        public UpdatePackageKind Kind { get; }

        // The add-on id Playnite reads from the package's manifest.
        public string Id { get; }
        public Version Version { get; }
        public ReleaseAsset Asset { get; }
    }

    // GitHub's newest release of Nagi and what Nagi decides from it; nothing here talks to the network or Playnite.
    public static class UpdateCheck
    {
        public const string LatestReleaseUrl = "https://api.github.com/repos/McflurryQc/Nagi/releases/latest";
        public const string DownloadPrefix = "https://github.com/McflurryQc/Nagi/releases/download/";
        public const string PagePrefix = "https://github.com/McflurryQc/Nagi/releases/";
        public const string CoreId = "NagiCore_9b9f6bd5-3100-4149-837e-981c786bdd10";
        // The update dialog scrolls, so this only guards against an unusually long release body.
        public const int NotesLength = 6000;
        public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

        public static Release Parse(string json)
        {
            try
            {
                if (!(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) is Dictionary<string, object> root)) return null;
                if (Flag(root, "draft") || Flag(root, "prerelease")) return null;
                var version = ParseVersion(Text(root, "tag_name"));
                if (version == null) return null;
                var page = Text(root, "html_url");
                if (page == null || !page.StartsWith(PagePrefix, StringComparison.Ordinal)) page = PagePrefix + "tag/v" + Text(version);
                var assets = (root.TryGetValue("assets", out var list) ? list as object[] : null) ?? new object[0];
                return new Release(version, page, Text(root, "body"), assets.OfType<Dictionary<string, object>>()
                    .Select(a => new ReleaseAsset(Text(a, "name"), Text(a, "browser_download_url"), Digest(Text(a, "digest"))))
                    .Where(a => a.Name != null)
                    .ToList());
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        // "v1.2.0" or "1.2.0"; anything else is not a version.
        public static Version ParseVersion(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return null;
            var match = Regex.Match(tag.Trim(), @"^v?(\d+)\.(\d+)\.(\d+)$");
            if (!match.Success) return null;
            try
            {
                return new Version(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
                    int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture));
            }
            catch (OverflowException) { return null; }
        }

        public static string Text(Version version) => version == null ? "" : version.ToString(3);

        public static bool IsNewer(Release release, Version installed) =>
            release?.Version != null && installed != null && release.Version > new Version(installed.Major, installed.Minor, Math.Max(0, installed.Build));

        // Both packages, each from Nagi's own release downloads with a published checksum; null when either is unusable.
        public static IReadOnlyList<UpdatePackage> Packages(Release release, string themeId)
        {
            var version = Text(release.Version);
            var core = Find(release, "NagiCore_" + version + ".pext");
            var theme = Find(release, "Nagi_" + version + ".pthm");
            if (core == null || theme == null) return null;
            return new[]
            {
                new UpdatePackage(UpdatePackageKind.Core, CoreId, release.Version, core),
                new UpdatePackage(UpdatePackageKind.Theme, themeId, release.Version, theme)
            };
        }

        public static string Sha256Of(Stream stream)
        {
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(stream).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
        }

        public static bool Matches(string file, string sha256)
        {
            if (string.IsNullOrEmpty(sha256) || !File.Exists(file)) return false;
            using (var stream = File.OpenRead(file))
                return string.Equals(Sha256Of(stream), sha256, StringComparison.OrdinalIgnoreCase);
        }

        // Release notes as plain text: Markdown links keep their words, emphasis and heading marks go, bullets stay.
        public static string PlainNotes(string body, int length = NotesLength)
        {
            if (string.IsNullOrWhiteSpace(body)) return "";
            var text = body.Replace("\r\n", "\n");
            text = Regex.Replace(text, @"<!--.*?-->", "", RegexOptions.Singleline);
            text = Regex.Replace(text, @"<[^>\n]+>", "");
            text = Regex.Replace(text, @"!\[([^\]]*)\]\([^)]*\)", "$1");
            text = Regex.Replace(text, @"\[([^\]]+)\]\([^)]*\)", "$1");
            text = Regex.Replace(text, @"(\*\*|__)(.+?)\1", "$2");
            text = Regex.Replace(text, @"(?<![\w*])\*(?!\s)(.+?)(?<!\s)\*(?![\w*])", "$1");
            text = Regex.Replace(text, @"`([^`]*)`", "$1");
            text = Regex.Replace(text, @"^[ \t]{0,3}#{1,6}[ \t]*", "", RegexOptions.Multiline);
            text = Regex.Replace(text, @"^([ \t]*)[-*+][ \t]+", "$1• ", RegexOptions.Multiline);
            text = Regex.Replace(text, @"^[ \t]*>[ \t]?", "", RegexOptions.Multiline);
            text = Regex.Replace(text, @"[ \t]+\n", "\n");
            text = Regex.Replace(text, @"\n{3,}", "\n\n").Trim();
            if (text.Length <= length) return text;
            var cut = text.LastIndexOfAny(new[] { ' ', '\n' }, length);
            return text.Substring(0, cut > length / 2 ? cut : length).TrimEnd('.', ',', ';', ':', ' ', '\n') + "…";
        }

        private static ReleaseAsset Find(Release release, string name)
        {
            var asset = release.Assets.FirstOrDefault(a => a.Name == name);
            if (asset?.Url == null || asset.Sha256 == null) return null;
            return asset.Url == DownloadPrefix + "v" + Text(release.Version) + "/" + name ? asset : null;
        }

        private static string Digest(string value)
        {
            if (value == null || !value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return null;
            var hex = value.Substring(7).Trim().ToLowerInvariant();
            return Regex.IsMatch(hex, "^[0-9a-f]{64}$") ? hex : null;
        }

        private static string Text(Dictionary<string, object> values, string key) =>
            values.TryGetValue(key, out var value) ? value as string : null;

        private static bool Flag(Dictionary<string, object> values, string key) =>
            values.TryGetValue(key, out var value) && value is bool flag && flag;
    }

    // When Nagi last asked GitHub and which version it last told the player about, kept in update-check.json.
    public sealed class UpdateCheckState
    {
        private readonly string path;

        public UpdateCheckState(string path)
        {
            this.path = path;
            try
            {
                if (path == null || !File.Exists(path)) return;
                var values = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
                if (values == null) return;
                if (values.TryGetValue("checked", out var at) && DateTime.TryParse(at, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var when))
                    LastChecked = when;
                if (values.TryGetValue("told", out var told)) Told = UpdateCheck.ParseVersion(told);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                NagiLog.Info("Updates: " + path + " unreadable: " + e.Message);
            }
        }

        public DateTime? LastChecked { get; private set; }
        public Version Told { get; private set; }

        // A clock set back counts as due, so a wrong date cannot stop the checks for good.
        public bool IsDue(DateTime now) => LastChecked == null || now - LastChecked.Value >= UpdateCheck.Interval || LastChecked.Value > now;

        public bool ShouldTell(Version found) => found != null && (Told == null || found > Told);

        public void Checked(DateTime now)
        {
            LastChecked = now;
            Save();
        }

        public void Tell(Version version)
        {
            Told = version;
            Save();
        }

        private void Save()
        {
            if (path == null) return;
            try
            {
                var values = new Dictionary<string, string>();
                if (LastChecked != null) values["checked"] = LastChecked.Value.ToString("o", CultureInfo.InvariantCulture);
                if (Told != null) values["told"] = UpdateCheck.Text(Told);
                File.WriteAllText(path, new JavaScriptSerializer().Serialize(values), new UTF8Encoding(false));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Info("Updates: could not save " + path + ": " + e.Message);
            }
        }
    }

    public interface IPackageInstaller
    {
        // Throws when Playnite would not install the file as this package.
        void Check(UpdatePackage package, string file);

        void Schedule(string file);
    }

    public static class UpdateInstall
    {
        // Every package is checked before any is scheduled, so a refused theme never leaves Nagi Core half updated.
        public static void Schedule(IPackageInstaller installer, IReadOnlyList<KeyValuePair<UpdatePackage, string>> files)
        {
            foreach (var file in files) installer.Check(file.Key, file.Value);
            foreach (var file in files.OrderBy(f => f.Key.Kind)) installer.Schedule(file.Value);
        }
    }
}
