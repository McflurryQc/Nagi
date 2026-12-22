using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Xml.Linq;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Nagi.Core.Tests
{
    [Collection("Words")]
    public class TranslationTests : IDisposable
    {
        private static readonly Regex FormatIndex = new Regex(@"(?<!\{)(?:\{\{)*\{(\d+)(?:,[^}:]+)?(?::[^}]+)?\}");

        public void Dispose() => Words.Use("en");

        [Theory]
        [InlineData("NagiCore", "NagiCoreText", "*.cs")]
        [InlineData("theme", "NagiSay", "*.xaml")]
        public void CatalogsCoverEveryReferencedKey(string area, string prefix, string filePattern)
        {
            var root = Path.Combine(RepoFolder(), area);
            var english = Catalog(root, "en_US", prefix);
            var french = Catalog(root, "fr_FR", prefix);
            AssertSameKeys(english.Keys, french.Keys);

            var pattern = new Regex(area == "theme" ? @"\{(?:Dynamic|Static)Resource\s+(" + prefix + @"\w+)\s*\}"
                : (char)34 + "(" + prefix + @"\w+)" + (char)34);
            var references = Directory.EnumerateFiles(root, filePattern, SearchOption.AllDirectories)
                .Where(file => !file.Substring(root.Length + 1).Split(Path.DirectorySeparatorChar)
                    .Any(part => part == "bin" || part == "obj" || part == "Localization"))
                .SelectMany(file => pattern.Matches(File.ReadAllText(file)).Cast<Match>().Select(match => match.Groups[1].Value));
            if (area == "NagiCore")
                references = references.Concat(Directory.EnumerateFiles(Path.Combine(RepoFolder(), "theme"), "*.xaml", SearchOption.AllDirectories)
                    .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"\{(?:Dynamic|Static)Resource\s+(NagiCoreText\w+)\s*\}")
                        .Cast<Match>().Select(match => match.Groups[1].Value)));
            AssertSameKeys(english.Keys, references);

            foreach (var entry in english)
            {
                var source = FormatArguments(entry.Value);
                var localized = FormatArguments(french[entry.Key]);
                Assert.True(source.SequenceEqual(localized), "Placeholder indices differ for " + entry.Key);
                Assert.True(CanFormat(entry.Value, source) && CanFormat(french[entry.Key], source),
                    "Invalid format for " + entry.Key);
            }
        }

        [Theory]
        [InlineData("fr_FR", "fr")]
        [InlineData("FR_fr", "fr")]
        [InlineData("fr_CA", "en")]
        [InlineData("english", "en")]
        [InlineData("de_DE", "en")]
        [InlineData(null, "en")]
        public void FormattingFollowsTheLocalePlayniteLoads(string playniteLanguage, string expected) =>
            Assert.Equal(expected, Words.LanguageFor(playniteLanguage));

        [Fact]
        public void FrenchFactsCountsAndDates()
        {
            Words.Use("fr");
            var now = new DateTime(2026, 12, 3, 20, 0, 0);
            Assert.Equal("fr-CA", Words.Culture.Name);
            Assert.Equal("30 min de jeu · Dernière partie hier", MetaText.For(1800, now.AddDays(-1), null, now));
            Assert.Equal("48,7\u00a0k", PlayerCountText.Compact(48700));
            Assert.Equal("48\u00a0700,5", Words.Number(48700.5, "N1"));
            Assert.Equal("jeu. 3 décembre", QuickMenuText.DateText(now));
            Assert.Equal("Apparence", SettingsCatalog.Build(new Palette[0]).First().Name);
            Assert.Equal("Fermer", HintSets.For(HintPlace.LibrarySort, ButtonStyle.Xbox)[1].Label);
            Assert.Equal("0 jeu", Words.Count(0, "NagiCoreText0Game", "NagiCoreText0Games"));
            Assert.Equal("1 jeu", Words.Count(1, "NagiCoreText0Game", "NagiCoreText0Games"));
            Assert.Equal("332 jeux", Words.Count(332, "NagiCoreText0Game", "NagiCoreText0Games"));
            Assert.Equal("25\u00a0%", Words.Say("NagiCoreTextPercent", 25));
            Assert.Equal("8:00 PM", TopBar.ClockText(now, CultureInfo.GetCultureInfo("en-US")));
        }

        [Fact]
        public void MissingFrenchMessageUsesEnglishWhileOtherMessagesUseFrench()
        {
            var french = new Dictionary<string, string> { { "NagiCoreTextBack", "Retour" } };
            Words.Use("fr", key => french.TryGetValue(key, out var value) ? value : key);
            Assert.Equal("Retour", Words.Say("NagiCoreTextBack"));
            Assert.Equal("Play", Words.Say("NagiCoreTextPlay"));
            Assert.Equal("Hollow Knight", Words.Say("Hollow Knight"));

            Words.Use("en");
            Assert.Equal("Back", Words.Say("NagiCoreTextBack"));
            Assert.Equal("0 games", Words.Count(0, "NagiCoreText0Game", "NagiCoreText0Games"));
        }

        [Fact]
        public void MissingResourceMarkerUsesEnglish()
        {
            Words.Use("fr", key => "<!" + key + "!>");
            Assert.Equal("Back", Words.Say("NagiCoreTextBack"));
        }

        [Theory]
        [InlineData(typeof(InvalidOperationException))]
        [InlineData(typeof(ArgumentException))]
        public void ResourceLookupErrorsUseEnglish(Type errorType)
        {
            Words.Use("fr", _ => throw (Exception)Activator.CreateInstance(errorType));
            Assert.Equal("Back", Words.Say("NagiCoreTextBack"));
        }

        [Theory]
        [InlineData("theme", "NagiSayBack")]
        [InlineData("NagiCore", "NagiCoreTextBack")]
        public void WpfLoadsEnglishAndOverlaysFrench(string area, string key)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var folder = Path.Combine(RepoFolder(), area, "Localization");
                    var resources = new ResourceDictionary();
                    using (var english = File.OpenRead(Path.Combine(folder, "en_US.xaml")))
                        resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(english));
                    Assert.Equal("Back", resources[key]);
                    using (var french = File.OpenRead(Path.Combine(folder, "fr_FR.xaml")))
                        resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(french));
                    Assert.Equal("Retour", resources[key]);
                    resources.MergedDictionaries[1].Remove(key);
                    Assert.Equal("Back", resources[key]);
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        [Fact]
        public void FrenchPricesUseQuebecFormattingWhenSteamDoesNotSupplyAFormat()
        {
            Words.Use("fr");
            Assert.Equal("1\u00a0234,50 CAD", StorePriceView.Format(1234.5m, "CAD", null, true));
            Assert.Equal("C$ 8.77", StorePriceView.Format(8.77m, "CAD", "C$ 10.00", true));
        }

        private static Dictionary<string, string> Catalog(string root, string locale, string prefix)
        {
            var file = Path.Combine(root, "Localization", locale + ".xaml");
            var dictionary = XDocument.Load(file, LoadOptions.PreserveWhitespace).Root;
            XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
            XNamespace system = "clr-namespace:System;assembly=mscorlib";
            Assert.Equal(wpf + "ResourceDictionary", dictionary.Name);
            var entries = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in dictionary.Elements())
            {
                Assert.Equal(system + "String", entry.Name);
                var key = (string)entry.Attribute(xaml + "Key");
                Assert.StartsWith(prefix, key);
                Assert.False(entries.ContainsKey(key), "Duplicate " + key + " in " + file);
                Assert.False(string.IsNullOrWhiteSpace(entry.Value), "Blank " + key + " in " + file);
                entries.Add(key, entry.Value);
            }
            return entries;
        }

        private static void AssertSameKeys(IEnumerable<string> expected, IEnumerable<string> actual)
        {
            var missing = expected.Except(actual).OrderBy(key => key).ToArray();
            var extra = actual.Except(expected).OrderBy(key => key).ToArray();
            Assert.True(missing.Length + extra.Length == 0,
                "Missing or unused: " + string.Join(", ", missing) + "\nUnexpected or undefined: " + string.Join(", ", extra));
        }

        private static int[] FormatArguments(string value) => FormatIndex.Matches(value).Cast<Match>()
            .Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)).Distinct().OrderBy(index => index).ToArray();

        private static bool CanFormat(string value, int[] indexes)
        {
            if (indexes.Length == 0 && value.IndexOfAny(new[] { '{', '}' }) < 0) return true;
            if (indexes.Length == 0 || indexes.Last() > 20) return false;
            try
            {
                string.Format(CultureInfo.InvariantCulture, value, Enumerable.Repeat<object>(1, indexes.Last() + 1).ToArray());
                return true;
            }
            catch (FormatException) { return false; }
        }

        private static string RepoFolder()
        {
            for (var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "NagiCore")) && Directory.Exists(Path.Combine(dir.FullName, "theme"))) return dir.FullName;
            }
            throw new DirectoryNotFoundException("No repository above the test output.");
        }
    }
}
