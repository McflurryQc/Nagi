using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed class GameSessionsCard
    {
        private GameSessionsCard(IReadOnlyList<GameFact> rows, string week, string played, string lastPlayed)
        {
            Rows = rows;
            Lines = rows.Select(row => row.Label + " · " + row.Value).ToArray();
            Week = week;
            Played = played;
            LastPlayed = lastPlayed;
        }

        public string Title => Words.Say("YOUR SESSIONS");
        public IReadOnlyList<string> Lines { get; }
        public IReadOnlyList<GameFact> Rows { get; }
        public string Week { get; }
        public string Played { get; }
        public string LastPlayed { get; }

        public static GameSessionsCard For(GameActivityHistory history, ulong playtime, DateTime? lastPlayed, DateTime now)
        {
            if (history?.Sessions.Count > 0)
            {
                var lines = history.Sessions.Select(s => new GameFact(ActivitySession.When(s.Start, now), MetaText.Duration(s.Seconds)));
                var week = history.Week > 0 ? Words.Say("{0} this week", MetaText.Duration(history.Week)) : null;
                return new GameSessionsCard(lines.ToArray(), week, null, null);
            }

            if (playtime == 0) return null;
            var played = MetaText.PlayedTime(playtime) ?? Words.Say("{0} s played", playtime);
            return new GameSessionsCard(Array.Empty<GameFact>(), null, played, MetaText.LastPlayed(lastPlayed, now));
        }
    }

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
            if (!installed) return Words.Say("Not installed");
            var size = Size(sizeBytes);
            return size == null ? Words.Mean("Installed", "game") : Words.Say("Installed · {0}", size);
        }

        public static string Size(ulong? bytes)
        {
            if (!(bytes > 0)) return null;
            var gigabytes = bytes.Value / Gigabyte;
            if (gigabytes < 1) return Words.Say("{0} MB", Words.Number(Math.Max(1, Math.Round(bytes.Value / Megabyte, MidpointRounding.AwayFromZero)), "0"));
            if (gigabytes < 10) return Words.Say("{0} GB", Words.Number(Math.Round(gigabytes, 1, MidpointRounding.AwayFromZero), "0.#"));
            return Words.Say("{0} GB", Words.Number(Math.Round(gigabytes, MidpointRounding.AwayFromZero), "0"));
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
            Add(facts, "Developer", Join(source.Developers, 2, ", "));
            Add(facts, "Publisher", Join(source.Publishers, 2, ", "));
            Add(facts, "Released", Date(source.Released));
            Add(facts, "Genres", Join(source.Genres, 3, " · "));
            return facts;
        }

        // About: everything Playnite knows of the game.
        public static List<GameFact> About(GameFactSource source)
        {
            var facts = new List<GameFact>();
            Add(facts, "Developers", Join(source.Developers, int.MaxValue, ", "));
            Add(facts, "Publishers", Join(source.Publishers, int.MaxValue, ", "));
            Add(facts, "Released", Date(source.Released));
            Add(facts, "Genres", Join(source.Genres, int.MaxValue, " · "));
            Add(facts, "Features", Join(source.Features, int.MaxValue, " · "));
            Add(facts, "Platforms", Join(source.Platforms, int.MaxValue, ", "));
            Add(facts, "Library", source.Library);
            return facts;
        }

        public static string Date(ReleaseDate? date)
        {
            if (!(date is ReleaseDate known) || known.Year <= 0) return null;
            if (known.Month is int month && month >= 1 && month <= 12)
            {
                var first = new DateTime(known.Year, month, 1);
                if (known.Day is int day && day >= 1 && day <= DateTime.DaysInMonth(known.Year, month))
                    return new DateTime(known.Year, month, day).ToString(Words.Say("MMMM d, yyyy"), Words.Culture);
                return first.ToString("MMMM yyyy", Words.Culture);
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
                new { Seconds = times.MainStory, Label = "Main story", Passed = "main", Goal = "finish the main story" },
                new { Seconds = times.MainExtras, Label = "+ Extras", Passed = "extras", Goal = "finish Extras" },
                new { Seconds = times.Completionist, Label = "Completionist", Passed = "completionist", Goal = "100%" }
            }.Where(p => p.Seconds > 0).OrderBy(p => p.Seconds).ToList();
            if (parts.Count == 0) return null;

            double largest = parts[parts.Count - 1].Seconds;
            var shown = parts.Select(p => new BeatTime(Words.Say("{0} h", HltbText.Number(p.Seconds)), Words.Say(p.Label), p.Seconds / largest)).ToList();
            if (playedSeconds == 0) return new BeatCard(shown, 0, null, null);

            var passed = parts.LastOrDefault(p => (ulong)p.Seconds <= playedSeconds);
            var played = HltbText.Number((long)playedSeconds);
            var you = passed == null ? Words.Say("You: {0} h", played) : Words.Say("You: {0} h · past {1}", played, Words.Say(passed.Passed));
            var ahead = parts.FirstOrDefault(p => (ulong)p.Seconds > playedSeconds);
            var next = ahead == null ? Words.Say("Past every time") : Words.Say("≈ {0} h to {1}", HltbText.Number(ahead.Seconds - (long)playedSeconds), Words.Say(ahead.Goal));
            return new BeatCard(shown, Math.Min(1.0, playedSeconds / largest), you, next);
        }
    }

    public enum GamePageTab { Overview, About, Trophies, Captures, Timeline }

    public static class PageTabs
    {
        public static IReadOnlyList<GamePageTab> For(bool timeline) =>
            timeline
                ? new[] { GamePageTab.Overview, GamePageTab.About, GamePageTab.Trophies, GamePageTab.Captures, GamePageTab.Timeline }
                : new[] { GamePageTab.Overview, GamePageTab.About, GamePageTab.Trophies, GamePageTab.Captures };

        public static string Label(GamePageTab tab)
        {
            switch (tab)
            {
                case GamePageTab.Overview: return Words.Say("Overview");
                case GamePageTab.About: return Words.Say("About");
                case GamePageTab.Trophies: return Words.Say("Achievements");
                case GamePageTab.Captures: return Words.Say("Captures");
                case GamePageTab.Timeline: return Words.Say("Timeline");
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
