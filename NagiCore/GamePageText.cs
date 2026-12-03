using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public static class InstallText
    {
        private const double Megabyte = 1024.0 * 1024;
        private const double Gigabyte = Megabyte * 1024;

        public static string For(bool installed, ulong? sizeBytes)
        {
            if (!installed) return "Not installed";
            var size = Size(sizeBytes);
            return size == null ? "Installed" : "Installed · " + size;
        }

        public static string Size(ulong? bytes)
        {
            if (!(bytes > 0)) return null;
            var gigabytes = bytes.Value / Gigabyte;
            var invariant = CultureInfo.InvariantCulture;
            if (gigabytes < 1) return Math.Max(1, Math.Round(bytes.Value / Megabyte, MidpointRounding.AwayFromZero)).ToString("0", invariant) + " MB";
            if (gigabytes < 10) return Math.Round(gigabytes, 1, MidpointRounding.AwayFromZero).ToString("0.#", invariant) + " GB";
            return Math.Round(gigabytes, MidpointRounding.AwayFromZero).ToString("0", invariant) + " GB";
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
        private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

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
                    return new DateTime(known.Year, month, day).ToString("MMMM d, yyyy", English);
                return first.ToString("MMMM yyyy", English);
            }

            return known.Year.ToString(CultureInfo.InvariantCulture);
        }

        private static string Join(IList<string> names, int most, string separator) =>
            names == null || names.Count == 0 ? null : string.Join(separator, names.Take(most));

        private static void Add(List<GameFact> facts, string label, string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) facts.Add(new GameFact(label, value));
        }
    }
}
