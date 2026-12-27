using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    internal static class GameTrophyText
    {
        public static string Grades(TrophySet set)
        {
            if (set == null) return null;
            var grades = TrophyText.Grades(new[] { set });
            return grades.Count == 0 ? null : string.Join(" · ", grades.Select(g =>
                g.Text + " " + TrophyListing.GradeName(g.Grade).ToLower(Words.Culture)));
        }
    }

    public static class InstallText
    {
        private const double Megabyte = 1024.0 * 1024;
        private const double Gigabyte = Megabyte * 1024;

        public static string For(bool installed, ulong? sizeBytes)
        {
            if (!installed) return Words.Say("NagiCoreTextNotInstalled");
            var size = Size(sizeBytes);
            return size == null ? Words.Say("NagiCoreTextGameStatusInstalled") : Words.Say("NagiCoreTextInstalled0", size);
        }

        public static string Size(ulong? bytes)
        {
            if (!(bytes > 0)) return null;
            var gigabytes = bytes.Value / Gigabyte;
            if (gigabytes < 1) return Words.Say("NagiCoreText0MB", Words.Number(Math.Max(1, Math.Round(bytes.Value / Megabyte, MidpointRounding.AwayFromZero)), "0"));
            if (gigabytes < 10) return Words.Say("NagiCoreText0GB", Words.Number(Math.Round(gigabytes, 1, MidpointRounding.AwayFromZero), "0.#"));
            return Words.Say("NagiCoreText0GB", Words.Number(Math.Round(gigabytes, MidpointRounding.AwayFromZero), "0"));
        }
    }

    public sealed class GameFact
    {
        public GameFact(string label, string value)
        {
            Label = label;
            Value = value;
        }

        public string Label { get; }
        public string Value { get; }
    }

    public enum AgeBand { All, Teen, Mature, Unknown }

    // A rating name saved by Playnite ("PEGI 16", "ESRB Mature 17+") read into what About's badge draws.
    public sealed class AgeRatingBadge
    {
        private static readonly Regex Named = new Regex(@"^(PEGI|ESRB|USK|CERO|ACB|GRAC|CLASS[ _-]?IND)[ _-]+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Each system's levels as "<level> <minimum age> <keys...>"; a key is the level in lower case without spaces,
        // dashes or underscores.
        private static readonly Dictionary<string, Dictionary<string, AgeRatingBadge>> Levels = new Dictionary<string, Dictionary<string, AgeRatingBadge>>
        {
            ["PEGI"] = Table("PEGI", "3 3 3", "7 7 7", "12 12 12", "16 16 16", "18 18 18"),
            ["ESRB"] = Table("ESRB", "EC 3 ec earlychildhood", "E 6 e everyone", "E10+ 10 e10 e10+ everyone10 everyone10+", "T 13 t teen",
                "M 17 m m17+ mature mature17+", "AO 18 ao adultsonly adultsonly18+"),
            ["USK"] = Table("USK", "0 0 0", "6 6 6", "12 12 12", "16 16 16", "18 18 18"),
            ["CERO"] = Table("CERO", "A 0 a", "B 12 b", "C 15 c", "D 17 d", "Z 18 z"),
            ["ACB"] = Table("ACB", "G 0 g", "PG 7 pg", "M 15 m", "MA15+ 15 ma15 ma15+", "R18+ 18 r18 r18+", "X18+ 18 x18 x18+"),
            ["GRAC"] = Table("GRAC", "ALL 0 all", "12 12 12 twelve", "15 15 15 fifteen", "18 18 18 eighteen"),
            ["CLASSIND"] = Table("CLASSIND", "L 0 l", "10 10 10 ten", "12 12 12 twelve", "14 14 14 fourteen", "16 16 16 sixteen",
                "18 18 18 eighteen")
        };

        private AgeRatingBadge(string system, string level, AgeBand band)
        {
            System = system;
            Level = level;
            Band = band;
        }

        // Null when the rating could not be read.
        public string System { get; }
        public string Level { get; }
        public AgeBand Band { get; }

        public static AgeRatingBadge From(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var trimmed = name.Trim();
            var match = Named.Match(trimmed);
            if (match.Success)
            {
                var system = Compact(match.Groups[1].Value).ToUpperInvariant();
                if (Levels[system].TryGetValue(Compact(match.Groups[2].Value), out var known)) return known;
            }

            return new AgeRatingBadge(null, trimmed, AgeBand.Unknown);
        }

        private static AgeBand BandFor(int age) => age <= 7 ? AgeBand.All : age <= 16 ? AgeBand.Teen : AgeBand.Mature;

        private static string Compact(string text) => Regex.Replace(text, @"[\s_-]", "").ToLowerInvariant();

        private static Dictionary<string, AgeRatingBadge> Table(string system, params string[] levels)
        {
            var table = new Dictionary<string, AgeRatingBadge>();
            foreach (var parts in levels.Select(level => level.Split(' ')))
            {
                var badge = new AgeRatingBadge(system, parts[0], BandFor(int.Parse(parts[1], CultureInfo.InvariantCulture)));
                foreach (var key in parts.Skip(2)) table[key] = badge;
            }

            return table;
        }
    }

    // The game's names and dates as plain values, so the facts can be worked out without Playnite's database.
    public sealed class GameFactSource
    {
        public IList<string> Developers { get; set; } = new string[0];
        public IList<string> Publishers { get; set; } = new string[0];
        public ReleaseDate? Released { get; set; }
        public IList<string> Genres { get; set; } = new string[0];
        public IList<string> Features { get; set; } = new string[0];
        public IList<string> Platforms { get; set; } = new string[0];
        public string Library { get; set; }

        public static GameFactSource From(Game game) => new GameFactSource
        {
            Developers = Names(game.Developers?.Select(d => d.Name)),
            Publishers = Names(game.Publishers?.Select(p => p.Name)),
            Released = game.ReleaseDate,
            Genres = Names(game.Genres?.Select(g => g.Name)),
            Features = Names(game.Features?.Select(f => f.Name)),
            Platforms = Names(game.Platforms?.Select(p => p.Name)),
            Library = string.IsNullOrWhiteSpace(game.Source?.Name) ? null : game.Source.Name.Trim()
        };

        private static IList<string> Names(IEnumerable<string> names) =>
            names?.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct().ToList() ?? new List<string>();
    }

    public static class GameFacts
    {

        // Overview's card: the essentials, short.
        public static List<GameFact> Card(GameFactSource source)
        {
            var facts = new List<GameFact>();
            Add(facts, "NagiCoreTextDeveloper", Join(source.Developers, 2, ", "));
            Add(facts, "NagiCoreTextPublisher", Join(source.Publishers, 2, ", "));
            Add(facts, "NagiCoreTextReleased", Date(source.Released));
            Add(facts, "NagiCoreTextGenres", Join(source.Genres, 3, " · "));
            return facts;
        }

        // About: everything Playnite knows of the game.
        public static List<GameFact> About(GameFactSource source)
        {
            var facts = new List<GameFact>();
            Add(facts, "NagiCoreTextDevelopers", Join(source.Developers, int.MaxValue, ", "));
            Add(facts, "NagiCoreTextPublishers", Join(source.Publishers, int.MaxValue, ", "));
            Add(facts, "NagiCoreTextReleased", Date(source.Released));
            Add(facts, "NagiCoreTextGenres", Join(source.Genres, int.MaxValue, " · "));
            Add(facts, "NagiCoreTextFeatures", Join(source.Features, int.MaxValue, " · "));
            Add(facts, "NagiCoreTextPlatforms", Join(source.Platforms, int.MaxValue, ", "));
            Add(facts, "NagiCoreTextLibrary", source.Library);
            return facts;
        }

        public static string Date(ReleaseDate? date)
        {
            if (!(date is ReleaseDate known) || known.Year <= 0) return null;
            if (known.Month is int month && month >= 1 && month <= 12)
            {
                var first = new DateTime(known.Year, month, 1);
                if (known.Day is int day && day >= 1 && day <= DateTime.DaysInMonth(known.Year, month))
                    return Dates.Day(new DateTime(known.Year, month, day), DateTime.Now);
                return first.ToString(Words.Language == "zh" ? Words.Culture.DateTimeFormat.YearMonthPattern : "MMMM yyyy", Words.Culture);
            }

            return known.Year.ToString(CultureInfo.InvariantCulture);
        }

        private static string Join(IList<string> names, int most, string separator) =>
            names == null || names.Count == 0 ? null : string.Join(separator, names.Take(most));

        private static void Add(List<GameFact> facts, string label, string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) facts.Add(new GameFact(Words.Say(label), value));
        }
    }
}

namespace Nagi.Core
{
    public sealed class BeatTime
    {
        public BeatTime(string value, string label, double at)
        {
            Value = value;
            Label = label;
            At = at;
        }

        public string Value { get; }
        public string Label { get; }

        // Where the time sits along the card's bar, from 0 to 1.
        public double At { get; }
    }

    // The game page's HowLongToBeat card: each time, a bar of time played against the largest, and how far the player is.
    public sealed class BeatCard
    {
        private BeatCard(IList<BeatTime> times, double fill, string you, string next)
        {
            Times = times;
            Fill = fill;
            You = you;
            Next = next;
        }

        public IList<BeatTime> Times { get; }

        // The smaller times, drawn as marks on the bar.
        public IEnumerable<double> Marks => Times.Take(Times.Count - 1).Select(t => t.At);

        public double Fill { get; }
        public string You { get; }
        public string Next { get; }

        public static BeatCard For(BeatTimes times, HltbTimes mode, ulong playedSeconds)
        {
            if (times == null || mode == HltbTimes.Off) return null;
            var parts = new[]
            {
                new { Seconds = times.MainStory, Label = "NagiCoreTextMainStoryLabel", Passed = "NagiCoreTextMain", Goal = "NagiCoreTextFinishTheMainStory" },
                new { Seconds = times.MainExtras, Label = "NagiCoreTextExtras", Passed = "NagiCoreTextExtrasPart", Goal = "NagiCoreTextFinishExtras" },
                new { Seconds = times.Completionist, Label = "NagiCoreTextCompletionist", Passed = "NagiCoreTextCompletionistPart", Goal = "100%" }
            }.Where(p => p.Seconds > 0).OrderBy(p => p.Seconds).ToList();
            if (parts.Count == 0) return null;

            double largest = parts[parts.Count - 1].Seconds;
            var shown = parts.Select(p => new BeatTime(Words.Say("NagiCoreTextHours", HltbText.Number(p.Seconds)), Words.Say(p.Label), p.Seconds / largest)).ToList();
            if (playedSeconds == 0) return new BeatCard(shown, 0, null, null);

            var passed = parts.LastOrDefault(p => (ulong)p.Seconds <= playedSeconds);
            var played = MetaText.Duration(playedSeconds);
            var you = passed == null ? Words.Say("NagiCoreTextYouPlayed0", played) : Words.Say("NagiCoreTextYouPlayed0Past1", played, Words.Say(passed.Passed));
            var ahead = parts.FirstOrDefault(p => (ulong)p.Seconds > playedSeconds);
            var next = ahead == null ? Words.Say("NagiCoreTextPastEveryTime") : Words.Say("NagiCoreTextAboutHoursToGoal", HltbText.Number(ahead.Seconds - (long)playedSeconds), Words.Say(ahead.Goal));
            return new BeatCard(shown, Math.Min(1.0, playedSeconds / largest), you, next);
        }
    }

    public static class OverviewCardRules
    {
        public const int MaxCards = 4;

        public static bool ShowsFriends(bool highlight, bool times, bool trophies, bool friends, bool news) =>
            friends && new[] { highlight, times, trophies, friends, news }.Count(shown => shown) <= MaxCards;
    }

    public enum GamePageTab { Overview, About, Trophies, Captures, Timeline, News }

    public static class PageTabs
    {
        public static IReadOnlyList<GamePageTab> For(bool timeline, bool news = false)
        {
            var tabs = new List<GamePageTab> { GamePageTab.Overview, GamePageTab.About, GamePageTab.Trophies, GamePageTab.Captures };
            if (timeline) tabs.Add(GamePageTab.Timeline);
            if (news) tabs.Add(GamePageTab.News);
            return tabs;
        }

        // The candidates with something to show, in their order. Overview and the current tab always stay.
        public static IReadOnlyList<GamePageTab> Shown(IEnumerable<GamePageTab> candidates, Func<GamePageTab, bool> has, GamePageTab current) =>
            candidates.Where(tab => tab == GamePageTab.Overview || tab == current || has(tab)).ToList();

        public static string Label(GamePageTab tab)
        {
            switch (tab)
            {
                case GamePageTab.Overview: return Words.Say("NagiCoreTextOverview");
                case GamePageTab.About: return Words.Say("NagiCoreTextAbout");
                case GamePageTab.Trophies: return Words.Say("NagiCoreTextAchievements");
                case GamePageTab.Captures: return Words.Say("NagiCoreTextCaptures");
                case GamePageTab.Timeline: return Words.Say("NagiCoreTextTimeline");
                case GamePageTab.News: return Words.Say("NagiCoreTextNews");
                default: throw new ArgumentOutOfRangeException(nameof(tab));
            }
        }

        public static GamePageTab Step(IReadOnlyList<GamePageTab> tabs, GamePageTab current, int by)
        {
            var at = Math.Max(0, tabs.ToList().IndexOf(current)) + by;
            return tabs[Math.Max(0, Math.Min(tabs.Count - 1, at))];
        }
    }
}
