using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Nagi.Core
{
    // Nagi's own words in Playnite's language. The English phrase is the key, so a phrase with no translation shows in
    // English. Phrases are whole, with placeholders, so each language keeps its word order.
    public static class Words
    {
        private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");
        private static readonly CultureInfo FrenchCulture = CultureInfo.GetCultureInfo("fr-FR");
        private static Dictionary<string, string> table = new Dictionary<string, string>();
        private static Dictionary<string, string> french;

        public static string Language { get; private set; } = "en";

        public static CultureInfo Culture => Language == "fr" ? FrenchCulture : EnglishCulture;

        public static bool French => Language == "fr";

        // Playnite names its languages "english", "fr_FR", "de_DE" and so on.
        public static string LanguageFor(string playniteLanguage) =>
            (playniteLanguage ?? "").StartsWith("fr", StringComparison.OrdinalIgnoreCase) ? "fr" : "en";

        public static void Use(string language)
        {
            Language = language == "fr" ? "fr" : "en";
            table = Language == "en" ? new Dictionary<string, string>() : Load(Read(Language));
        }

        // A name the player typed may be in any language Nagi speaks, not only the one it speaks today.
        public static IEnumerable<string> InEveryLanguage(string english)
        {
            yield return english;
            if (french == null) french = Load(Read("fr"));
            if (french.TryGetValue(english, out var said)) yield return said;
        }

        public static string Say(string english)
        {
            if (english == null) return null;
            return table.TryGetValue(english, out var said) ? said : english;
        }

        // For a phrase whose translation depends on where it shows: the table may hold "english [context]".
        public static string Mean(string english, string context) =>
            table.TryGetValue(english + " [" + context + "]", out var said) ? said : Say(english);

        public static string Say(string english, params object[] args) => string.Format(Culture, Say(english), args);

        // English uses the singular for 1 only; French for 0 and 1.
        public static string Count(long count, string one, string many)
        {
            var singular = French ? count <= 1 && count >= -1 : count == 1 || count == -1;
            return Say(singular ? one : many, count.ToString("N0", Culture));
        }

        public static string Number(double value, string format) => value.ToString(format, Culture);

        // The theme's NagiSay* strings sit in its merged dictionaries in English; the translation goes on top.
        public static int TranslateTheme(System.Windows.ResourceDictionary resources)
        {
            var said = 0;
            foreach (var dictionary in resources.MergedDictionaries) said += TranslateMerged(resources, dictionary);
            return said;
        }

        public static Dictionary<string, string> Load(string text)
        {
            var pairs = new Dictionary<string, string>();
            var lines = new List<string>();
            foreach (var raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                if (raw.StartsWith("#")) continue;
                if (raw.Trim().Length == 0)
                {
                    Add(pairs, lines);
                    continue;
                }

                lines.Add(raw.Replace("\\n", "\n"));
            }

            Add(pairs, lines);
            return pairs;
        }

        public static string Read(string language)
        {
            var stream = typeof(Words).Assembly.GetManifestResourceStream("Nagi.Core.Localization." + language + ".txt");
            if (stream == null) return "";
            using (var reader = new StreamReader(stream, Encoding.UTF8)) return reader.ReadToEnd();
        }

        private static int TranslateMerged(System.Windows.ResourceDictionary top, System.Windows.ResourceDictionary dictionary)
        {
            var said = 0;
            foreach (var key in dictionary.Keys)
            {
                if (!(key is string name) || !name.StartsWith("NagiSay", StringComparison.Ordinal) || !(dictionary[key] is string english)) continue;
                var text = Say(english);
                if (text == english) continue;
                ResourceWriter.Set(top, name, text);
                said++;
            }

            foreach (var inner in dictionary.MergedDictionaries) said += TranslateMerged(top, inner);
            return said;
        }

        private static void Add(Dictionary<string, string> pairs, List<string> lines)
        {
            if (lines.Count == 2) pairs[lines[0]] = lines[1];
            lines.Clear();
        }
    }
}
