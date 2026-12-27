using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public static class PlayerCountText
    {
        private static readonly long[] Boundaries = { 999, 1000, 9999, 10000, 99999, 100000, 999999, 1000000, 9999999, 10000000 };

        public static string Compact(long count)
        {
            if (Words.Language == "zh") return ChineseCompact(count);
            if (count < 1000) return Words.Number(count, "0");
            if (count < 100000) return Words.Say("NagiCoreText0K", Words.Number(Math.Floor(count / 100.0) / 10, "0.#"));
            if (count < 1000000) return Words.Say("NagiCoreText0K", Words.Number(Math.Floor(count / 1000.0), "0"));
            return Words.Say("NagiCoreText0M", Words.Number(Math.Floor(count / 100000.0) / 10, "0.#"));
        }

        // Chinese groups large numbers by ten thousand (万), so 48 700 reads 4.8万 and 1 234 567 reads 123万.
        private static string ChineseCompact(long count)
        {
            if (count < 10000) return Words.Number(count, "0");
            if (count < 1000000) return Words.Number(Math.Floor(count / 1000.0) / 10, "0.#") + "万";
            return Words.Number(Math.Floor(count / 10000.0), "0") + "万";
        }

        // The widest text a count between a and b can show while it counts, with 8 standing for every digit.
        public static string Sizing(long a, long b)
        {
            var low = Math.Min(a, b);
            var high = Math.Max(a, b);
            var candidates = new List<long> { low, high, Math.Min(low + 100, high) };
            foreach (var edge in Boundaries.Where(v => v > low && v < high))
            {
                candidates.Add(edge);
                candidates.Add(Math.Min(edge + 100, high));
            }

            return candidates.Select(v => Regex.Replace(Compact(v), "[0-9]", "8")).OrderByDescending(s => s.Length).First();
        }
    }

    public static class SteamAppIds
    {
        public static readonly Guid SteamLibrary = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");

        private static readonly Regex StoreLink = new Regex(@"store\.steampowered\.com/app/(\d+)", RegexOptions.IgnoreCase);

        public static int? Known(Guid pluginId, string gameId, IEnumerable<string> links)
        {
            if (pluginId == SteamLibrary && int.TryParse(gameId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0) return id;
            foreach (var link in links ?? Enumerable.Empty<string>())
            {
                var match = link == null ? null : StoreLink.Match(link);
                if (match != null && match.Success && int.TryParse(match.Groups[1].Value, out var linked) && linked > 0) return linked;
            }

            return null;
        }

        public static int? Known(Game game) => Known(game.PluginId, game.GameId, game.Links?.Select(l => l.Url));

        // Only PC games are looked up by name: a console game's name would find its PC port's players.
        public static bool MaySearch(IEnumerable<string> platformSpecIds, IEnumerable<string> platformNames)
        {
            var ids = platformSpecIds?.Where(p => !string.IsNullOrEmpty(p)).ToList() ?? new List<string>();
            var names = platformNames?.Where(p => !string.IsNullOrEmpty(p)).ToList() ?? new List<string>();
            if (ids.Count == 0 && names.Count == 0) return true;
            return ids.Any(i => i == "pc_windows") || names.Any(n => n.IndexOf("PC", StringComparison.Ordinal) >= 0);
        }

        public static bool MaySearch(Game game) =>
            MaySearch(game.Platforms?.Select(p => p.SpecificationId), game.Platforms?.Select(p => p.Name));
    }

    public sealed class StoreResult
    {
        public StoreResult(int id, string name, string type)
        {
            Id = id;
            Name = name;
            Type = type;
        }

        public int Id { get; }
        public string Name { get; }
        public string Type { get; }
    }

    public static class StoreMatch
    {
        private static readonly Regex Edition = new Regex(
            @"^(.*?)\s+(?:(?:digital|deluxe|definitive|complete|ultimate|gold|goty|game of the year|standard|enhanced|special|collectors|collector s|anniversary|premium|legendary)\s+)+edition$");

        private static readonly string[] NotTheGame = { "demo", "soundtrack", "ost", "dlc", "season pass", "artbook", "playtest", "beta" };

        internal static string ExactName(string name)
        {
            var plain = Regex.Replace((name ?? "").ToLowerInvariant(), @"[\p{P}™®©]", "");
            return Regex.Replace(plain, @"\s+", " ").Trim();
        }

        internal static int? PickExact(string key, IEnumerable<StoreResult> results) =>
            results.FirstOrDefault(result => result != null && result.Id > 0 &&
                (result.Type == null || result.Type == "app") && ExactName(result.Name) == key)?.Id;

        public static int? Pick(string gameName, IEnumerable<StoreResult> results)
        {
            var wanted = Plain(WithoutEdition(gameName));
            if (wanted.Length == 0) return null;
            foreach (var result in results ?? Enumerable.Empty<StoreResult>())
            {
                if (result == null || (result.Type != null && result.Type != "app")) continue;
                var name = Plain(result.Name);
                if (NotTheGame.Any(w => Regex.IsMatch(name, @"\b" + w + @"\b"))) continue;
                if (Plain(WithoutEdition(result.Name)) == wanted) return result.Id;
            }

            return null;
        }

        // "Title Deluxe Edition" and "Title - Game of the Year Edition" are the title; "Title 2" is not.
        internal static string WithoutEdition(string name)
        {
            var plain = Plain(name);
            var edition = Edition.Match(plain);
            return edition.Success ? edition.Groups[1].Value : plain;
        }

        public static string Plain(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            var text = new StringBuilder();
            foreach (var ch in name.Normalize(NormalizationForm.FormD).ToLowerInvariant())
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
                if (char.IsLetterOrDigit(ch)) text.Append(ch);
                else if (char.IsWhiteSpace(ch) || ch == '-' || ch == ':' || ch == '_') text.Append(' ');
            }

            return Regex.Replace(text.ToString(), @"\s+", " ").Trim();
        }
    }
}
