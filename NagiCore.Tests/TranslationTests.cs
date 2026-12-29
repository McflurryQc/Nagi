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

        private static readonly string[] RussianCountFamilies =
        {
            "NagiCoreText0Badges",
            "NagiCoreText0Captures",
            "NagiCoreText0Games",
            "NagiCoreText0DaysAway",
            "NagiCoreText0Sessions",
            "NagiCoreText0SessionsToday",
            "NagiCoreText0Updates",
            "NagiCoreTextReplayDays",
            "NagiCoreText0WeeksLater",
            "NagiCoreText0MonthsLater",
            "NagiCoreText0YearsLater",
            "NagiCoreTextUnlocked0Achievements",
            "NagiCoreText0AchievementsUnlocked",
            "NagiCoreText0SoundPacksInstalled",
            "NagiCoreTextPickerAddGames",
            "NagiCoreTextDiscordFriendMany",
            "NagiCoreTextDiscordChatMany",
            "NagiCoreTextDiscordServerMany",
            "NagiCoreTextDiscordChannelMany",
            "NagiCoreTextHubMany",
            "NagiCoreTextAlertActiveMany",
            "NagiCoreTextAlertReachedMany",
        };

        [Fact]
        public void RussianCountsHandleTeensAndLastDigits()
        {
            foreach (var count in new[] { 1, 21, 101, -21 })
                Assert.Equal("one", Words.RussianCountKey(count, "one", "many"));
            foreach (var count in new[] { 2, 3, 4, 22, 23, 24, -22 })
                Assert.Equal("manyFew", Words.RussianCountKey(count, "one", "many"));
            foreach (var count in new long[] { 0, 5, 11, 12, 13, 14, 25, 111, 112, long.MinValue })
                Assert.Equal("many", Words.RussianCountKey(count, "one", "many"));
        }

        [Fact]
        public void MissingCountUsesEnglishGrammar()
        {
            Words.Use("fr", _ => null);
            Assert.Equal("0 games", Words.Count(0, "NagiCoreText0Game", "NagiCoreText0Games"));
        }

        public void Dispose() => Words.Use("en");

        [Theory]
        [InlineData("NagiCore", "NagiCoreText", "*.cs")]
        [InlineData("theme", "NagiSay", "*.xaml")]
        public void CatalogsCoverEveryReferencedKey(string area, string prefix, string filePattern)
        {
            var root = Path.Combine(RepoFolder(), area);
            var english = Catalog(root, "en_US", prefix);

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

            var files = Directory.GetFiles(Path.Combine(root, "Localization"), "*.xaml");
            AssertSameKeys(new[] { "en_US", "fr_FR", "es_ES", "pt_BR", "de_DE", "zh_CN", "ru_RU" }, files.Select(Path.GetFileNameWithoutExtension));
            foreach (var file in files)
            {
                var locale = Path.GetFileNameWithoutExtension(file);
                var translations = Catalog(root, locale, prefix);
                if (area == "NagiCore" && locale == "ru_RU")
                {
                    foreach (var family in RussianCountFamilies)
                    {
                        var key = family + "Few";
                        Assert.True(translations.TryGetValue(key, out var variant), "Missing " + key);
                        var arguments = FormatArguments(english[family]);
                        Assert.Equal(arguments, FormatArguments(variant));
                        Assert.True(CanFormat(variant, arguments), "Invalid format for " + key);
                        translations.Remove(key);
                    }
                }
                AssertSameKeys(english.Keys, translations.Keys);
                foreach (var entry in english)
                {
                    var source = FormatArguments(entry.Value);
                    var translation = translations[entry.Key];
                    Assert.True(source.SequenceEqual(FormatArguments(translation)),
                        $"Placeholder indices differ for {locale} {entry.Key}");
                    Assert.True(CanFormat(translation, source), $"Invalid format for {locale} {entry.Key}");
                }
            }
        }

        [Theory]
        [InlineData("fr_FR", "fr")]
        [InlineData("FR_fr", "fr")]
        [InlineData("fr_CA", "en")]
        [InlineData("english", "en")]
        [InlineData("it_IT", "en")]
        [InlineData("pt_PT", "en")]
        [InlineData("zh_TW", "en")]
        [InlineData(null, "en")]
        public void FormattingFollowsTheLocalePlayniteLoads(string playniteLanguage, string expected) =>
            Assert.Equal(expected, Words.LanguageFor(playniteLanguage));

        [Theory]
        [InlineData("es_ES", "es-ES", "Volver", "0 juegos", "3 de diciembre", "8,75\u00a0\u20ac")]
        [InlineData("pt_BR", "pt-BR", "Voltar", "0 jogo", "3 de dezembro", "EUR\u00a08,75")]
        [InlineData("de_DE", "de-DE", "Zur\u00fcck", "0 Spiele", "3. Dezember", "8,75\u00a0\u20ac")]
        public void LocalizedCatalogAndFormatting(string locale, string culture, string back, string zero, string month, string price)
        {
            Words.Use(Words.LanguageFor(locale));
            Assert.Equal(culture, Words.Culture.Name);
            Assert.Equal(back, Words.Say("NagiCoreTextBack"));
            Assert.Equal(zero, Words.Count(0, "NagiCoreText0Game", "NagiCoreText0Games"));
            Assert.Equal(Words.Say("NagiCoreText0Game", 1), Words.Count(1, "NagiCoreText0Game", "NagiCoreText0Games"));
            Assert.Equal(Words.Say("NagiCoreText0Games", 2), Words.Count(2, "NagiCoreText0Game", "NagiCoreText0Games"));
            Assert.NotEqual(Words.Say("NagiCoreTextPlay"), Words.Say("NagiCoreTextMediaPlay"));
            Assert.Equal(month, new DateTime(2026, 12, 3).ToString(Words.Say("NagiCoreTextMonthAndDay"), Words.Culture));
            Assert.Equal(price, AlertMoney.Format(8.75m, "EUR"));
            Words.Use(Words.LanguageFor(locale), _ => null);
            Assert.Equal("Back", Words.Say("NagiCoreTextBack"));
        }

        [Fact]
        public void SimplifiedChineseCountsAndDates()
        {
            Words.Use(Words.LanguageFor("zh_CN"));
            Assert.Equal("zh-CN", Words.Culture.Name);
            Assert.Equal("1 个游戏", Words.Count(1, "NagiCoreText0Game", "NagiCoreText0Games"));
            Assert.Equal("2 个游戏", Words.Count(2, "NagiCoreText0Game", "NagiCoreText0Games"));
            var day = new DateTime(2025, 12, 3);
            Assert.Equal("2025年12月3日", Dates.Day(day, day.AddYears(1)));
            Assert.StartsWith("12月3日 ", QuickMenuText.DateText(day));
            Assert.StartsWith("12月3日 ", Dates.WeekdayAndDate(day, false));
            Assert.Equal("¥8.75", AlertMoney.Format(8.75m, "CNY"));
            Assert.Equal("9800", PlayerCountText.Compact(9800));
            Assert.Equal("4.8万", PlayerCountText.Compact(48700));
            Assert.Equal("99.9万", PlayerCountText.Compact(999999));
            Assert.Equal("123万", PlayerCountText.Compact(1234567));
            Assert.Equal("88万", PlayerCountText.Sizing(120000, 300000));
        }

        [Fact]
        public void RussianCatalogCoversCountsDatesAndPrices()
        {
            Words.Use(Words.LanguageFor("ru_RU"));
            Assert.Equal("ru-RU", Words.Culture.Name);
            Assert.Equal("21 игра", Words.Count(21, "NagiCoreText0Game", "NagiCoreText0Games"));
            Assert.Equal("22 игры", Words.Count(22, "NagiCoreText0Game", "NagiCoreText0Games"));
            Assert.Equal("25 игр", Words.Count(25, "NagiCoreText0Game", "NagiCoreText0Games"));
            Assert.Equal("Добавить 21 игру", Words.Count(21, "NagiCoreTextPickerAddGame", "NagiCoreTextPickerAddGames"));
            Assert.Equal("Получено 22 достижения", Words.Count(22, "NagiCoreTextUnlocked0Achievement", "NagiCoreTextUnlocked0Achievements"));
            Assert.Equal("Игр со скидкой в желаемом: 21", StoreText.WishlistSummary(21));
            var day = new DateTime(2025, 12, 3);
            Assert.Equal("3 декабря 2025 г.", Dates.Day(day, day.AddYears(1)));
            Assert.Equal("3 дн. назад", MetaText.DaysAgo(day, day.AddDays(3)));
            Assert.Equal("48,7 тыс.", PlayerCountText.Compact(48700));
            Assert.Equal("8,75\u00a0₽", AlertMoney.Format(8.75m, "RUB"));
            Assert.Equal("8,75\u00a0USD", AlertMoney.Format(8.75m, "USD"));
        }

        [Fact]
        public void MissingRussianFormsUseEnglishForTheActualCount()
        {
            Words.Use("ru", key => "<!" + key + "!>");
            Assert.Equal("1 game", Words.Count(1, "NagiCoreText0Game", "NagiCoreText0Games"));
            Assert.Equal("21 games", Words.Count(21, "NagiCoreText0Game", "NagiCoreText0Games"));
            Assert.Equal("22 games", Words.Count(22, "NagiCoreText0Game", "NagiCoreText0Games"));
        }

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
        public void WpfLoadsEnglishAndOverlaysTranslations(string area, string key)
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
                    foreach (var file in Directory.GetFiles(folder, "*.xaml"))
                    {
                        if (Path.GetFileName(file) == "en_US.xaml") continue;
                        using (var translation = File.OpenRead(file))
                            resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(translation));
                        Assert.NotEqual("Back", resources[key]);
                        resources.MergedDictionaries[1].Remove(key);
                        Assert.Equal("Back", resources[key]);
                        resources.MergedDictionaries.RemoveAt(1);
                    }
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        [Fact]
        public void FrenchPricesUseLocalFormattingWhenSteamDoesNotSupplyAFormat()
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
