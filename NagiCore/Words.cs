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

        public static string Say(string key)
        {
            if (!IsKey(key)) return key;
            string value;
            try { value = lookup?.Invoke(key); }
            catch (Exception error) when (error is InvalidOperationException || error is ArgumentException)
            {
                return English(key);
            }

            return string.IsNullOrWhiteSpace(value) || value == key || value == "<!" + key + "!>" ? English(key) : value;
        }

        public static string Say(string key, params object[] args) => string.Format(Culture, Say(key), args);

        public static string Count(long count, string one, string many)
        {
            var singular = (Language == "fr" || Language == "pt") ? count >= -1 && count <= 1 : count == 1 || count == -1;
            return Say(singular ? one : many, count.ToString("N0", Culture));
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
