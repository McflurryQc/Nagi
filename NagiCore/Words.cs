using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Nagi.Core
{
    public static class Words
    {
        private sealed class Locale
        {
            public readonly string FileName;
            public readonly CultureInfo Culture;
            public readonly Lazy<IReadOnlyDictionary<string, string>> Catalog;

            public Locale(string fileName, string culture)
            {
                FileName = fileName;
                Culture = CultureInfo.GetCultureInfo(culture);
                Catalog = new Lazy<IReadOnlyDictionary<string, string>>(() => ReadCatalog(fileName));
            }

            public string Find(string key) => Catalog.Value.TryGetValue(key, out var value) ? value : null;
        }

        private static readonly Dictionary<string, Locale> Locales = new Dictionary<string, Locale>
        {
            ["en"] = new Locale("en_US", "en-US"),
            ["fr"] = new Locale("fr_FR", "fr-CA"),
            ["es"] = new Locale("es_ES", "es-ES"),
            ["pt"] = new Locale("pt_BR", "pt-BR"),
            ["de"] = new Locale("de_DE", "de-DE"),
            ["zh"] = new Locale("zh_CN", "zh-CN"),
            ["ru"] = new Locale("ru_RU", "ru-RU"),
        };
        private static Func<string, string> lookup;

        public static string Language { get; private set; } = "en";
        public static CultureInfo Culture { get; private set; } = Locales["en"].Culture;

        public static string LanguageFor(string playniteLanguage)
        {
            foreach (var pair in Locales)
                if (string.Equals(pair.Value.FileName, playniteLanguage, StringComparison.OrdinalIgnoreCase))
                    return pair.Key;
            return "en";
        }

        internal static void Use(string language, Func<string, string> resourceLookup = null)
        {
            Language = language != null && Locales.ContainsKey(language) ? language : "en";
            var locale = Locales[Language];
            Culture = locale.Culture;
            lookup = resourceLookup ?? locale.Find;
        }

        internal static string English(string key) => IsKey(key) ? Locales["en"].Find(key) ?? key : key;

        public static string Say(string key) => Translate(key, key);

        private static string Translate(string key, string fallbackKey)
        {
            if (!IsKey(key)) return key;
            string value;
            try { value = lookup?.Invoke(key); }
            catch (Exception error) when (error is InvalidOperationException || error is ArgumentException)
            {
                return English(fallbackKey);
            }

            return string.IsNullOrWhiteSpace(value) || value == key || value == "<!" + key + "!>" ? English(fallbackKey) : value;
        }

        public static string Say(string key, params object[] args) => string.Format(Culture, Say(key), args);

        public static string Count(long count, string one, string many)
        {
            var english = count == 1 || count == -1 ? one : many;
            var key = english;
            if (Language == "ru") key = RussianCountKey(count, one, many);
            else if (count == 0 && (Language == "fr" || Language == "pt")) key = one;
            return string.Format(Culture, Translate(key, english), count.ToString("N0", Culture));
        }

        internal static string RussianCountKey(long count, string one, string many)
        {
            var lastTwo = Math.Abs(count % 100);
            if (lastTwo >= 11 && lastTwo <= 14) return many;
            var last = lastTwo % 10;
            if (last == 1) return one;
            return last >= 2 && last <= 4 ? many + "Few" : many;
        }

        public static string Number(double value, string format) => value.ToString(format, Culture);

        // A phrase that starts its own line: "yesterday" becomes "Yesterday" ("hier" becomes "Hier").
        public static string Capitalized(string text) =>
            string.IsNullOrEmpty(text) ? text : char.ToUpper(text[0], Culture) + text.Substring(1);

        internal static IEnumerable<string> InEveryLanguage(string key)
        {
            foreach (var locale in Locales.Values)
            {
                var value = locale.Find(key);
                if (value != null) yield return value;
            }
        }

        private static bool IsKey(string value) => value?.StartsWith("NagiCoreText", StringComparison.Ordinal) == true;

        private static IReadOnlyDictionary<string, string> ReadCatalog(string locale)
        {
            var directory = Path.GetDirectoryName(new Uri(typeof(Words).Assembly.CodeBase).LocalPath);
            var file = Path.Combine(directory, "Localization", locale + ".xaml");
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
            try
            {
                return XDocument.Load(file, LoadOptions.PreserveWhitespace).Root.Elements()
                    .ToDictionary(entry => (string)entry.Attribute(xaml + "Key"), entry => entry.Value, StringComparer.Ordinal);
            }
            catch (Exception error)
            {
                NagiLog.Error("Could not read Nagi Core localization " + locale, error);
                return new Dictionary<string, string>();
            }
        }
    }
}
