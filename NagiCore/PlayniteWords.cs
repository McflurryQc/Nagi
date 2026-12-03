using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using Playnite.SDK;

namespace Nagi.Core
{
    // Playnite's own words for a few resource keys, in its current language and in every translation it ships.
    public static class PlayniteWords
    {
        private static readonly Regex Entry = new Regex("x:Key=\"(?<key>LOC\\w+)\"\\s*>(?<text>[^<]*)<", RegexOptions.Compiled);
        private static readonly object Gate = new object();
        private static Dictionary<string, List<string>> shipped;

        public static Func<string, IEnumerable<string>> For(IPlayniteAPI api)
        {
            var translations = Shipped(api);
            return resource =>
            {
                var words = new List<string> { api.Resources.GetString(resource) };
                if (translations.TryGetValue(resource, out var more)) words.AddRange(more);
                return words;
            };
        }

        public static Dictionary<string, List<string>> In(IEnumerable<string> dictionaries, IEnumerable<string> keys)
        {
            var wanted = new HashSet<string>(keys);
            var words = new Dictionary<string, List<string>>();
            foreach (var text in dictionaries)
            {
                foreach (Match match in Entry.Matches(text ?? ""))
                {
                    var key = match.Groups["key"].Value;
                    if (!wanted.Contains(key)) continue;
                    var word = WebUtility.HtmlDecode(match.Groups["text"].Value).Trim();
                    if (word.Length == 0) continue;
                    if (!words.TryGetValue(key, out var list)) words[key] = list = new List<string>();
                    if (!list.Contains(word)) list.Add(word);
                }
            }

            return words;
        }

        private static Dictionary<string, List<string>> Shipped(IPlayniteAPI api)
        {
            lock (Gate)
            {
                if (shipped != null) return shipped;
                try
                {
                    var folder = Path.Combine(api.Paths.ApplicationPath, "Localization");
                    var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.xaml") : new string[0];
                    shipped = In(files.Select(File.ReadAllText), LibraryFilters.PlayniteResourceKeys);
                    NagiLog.Info($"Playnite words: {files.Length} translations, {shipped.Values.Sum(w => w.Count)} names for built-in tabs");
                }
                catch (Exception e)
                {
                    NagiLog.Error("Playnite's translations could not be read", e);
                    shipped = new Dictionary<string, List<string>>();
                }

                return shipped;
            }
        }
    }
}
