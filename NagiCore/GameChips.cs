using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Nagi.Core
{
    // The players chip, from Playnite's feature names. Stores name the kind of play but rarely the number of players,
    // so a count shows only when a feature states one ("up to 4 players", "2-8 players").
    public static class PlayersText
    {
        public static IEnumerable<string> ModeLabels => Modes.Select(m => m.Key);

        private static readonly KeyValuePair<string, string[]>[] Modes =
        {
            Mode("Online co-op", "onlinecoop"),
            Mode("Local co-op", "localcoop", "sharedsplitscreencoop"),
            Mode("LAN co-op", "lancoop"),
            Mode("Co-op", "coop", "cooperative"),
            Mode("Split screen", "splitscreen", "sharedsplitscreen"),
            Mode("Local multiplayer", "localmultiplayer"),
            Mode("Online", "onlinepvp", "onlinemultiplayer"),
            Mode("MMO", "mmo", "massivelymultiplayeronline"),
            Mode("Multiplayer", "multiplayer", "pvp", "lanpvp", "crossplatformmultiplayer", "battleroyale"),
            Mode("Single-player", "singleplayer")
        };

        private static readonly Regex Range = new Regex(@"(\d+)\s*[-–]\s*(\d+)\s*players?", RegexOptions.IgnoreCase);
        private static readonly Regex UpTo = new Regex(@"(?:up\s*to\s*)?(\d+)\s*players?", RegexOptions.IgnoreCase);
        private static readonly Regex Bracketed = new Regex(@"\(.*?\)");
        private static readonly Regex NotLetters = new Regex(@"[^a-z0-9]");

        public static string For(IEnumerable<string> featureNames)
        {
            var names = (featureNames ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
            var keys = new HashSet<string>(names.SelectMany(KeysOf));
            var mode = Modes.FirstOrDefault(m => m.Value.Any(keys.Contains)).Key;
            if (mode == null) return null;
            if (mode == "Single-player") return Words.Say(mode);
            var count = CountIn(names);
            return count == null ? Words.Say(mode) : count + " · " + Words.Say(mode);
        }

        private static KeyValuePair<string, string[]> Mode(string label, params string[] features) =>
            new KeyValuePair<string, string[]>(label, features);

        private static IEnumerable<string> KeysOf(string name)
        {
            var lower = name.ToLowerInvariant();
            yield return NotLetters.Replace(Bracketed.Replace(lower, ""), "");
            yield return NotLetters.Replace(lower, "");
        }

        private static string CountIn(IEnumerable<string> names)
        {
            foreach (var name in names)
            {
                var range = Range.Match(name);
                if (range.Success) return range.Groups[1].Value + "–" + range.Groups[2].Value;
                var upTo = UpTo.Match(name);
                if (upTo.Success && int.Parse(upTo.Groups[1].Value, CultureInfo.InvariantCulture) > 1) return "1–" + upTo.Groups[1].Value;
            }

            return null;
        }
    }

    // Which icon the platform badge shows: the console's for console platforms, the store's for PC games, the PC icon for
    // PC games from no known store. Simple Icons no longer carries Xbox, Windows or Nintendo, so those games show no badge
    // and the PC icon is Lucide's monitor.
    public static class PlatformBadge
    {
        public const string PcIcon = "NagiIconMonitor";

        private static readonly string[][] Consoles =
        {
            new[] { "sony_", "NagiPlatformPlaystation" },
            new[] { "sega_", "NagiPlatformSega" }
        };

        // An empty key is a store Nagi knows but has no icon for.
        private static readonly string[][] Stores =
        {
            new[] { "steam", "NagiPlatformSteam" },
            new[] { "epic", "NagiPlatformEpicGames" },
            new[] { "gog", "NagiPlatformGog" },
            new[] { "ea ", "NagiPlatformEa" },
            new[] { "origin", "NagiPlatformEa" },
            new[] { "ubisoft", "NagiPlatformUbisoft" },
            new[] { "uplay", "NagiPlatformUbisoft" },
            new[] { "battle.net", "NagiPlatformBattlenet" },
            new[] { "blizzard", "NagiPlatformBattlenet" },
            new[] { "itch", "NagiPlatformItchio" },
            new[] { "xbox", "" },
            new[] { "microsoft store", "" }
        };

        public static string KeyFor(IEnumerable<string> platformSpecIds, string source)
        {
            var platforms = (platformSpecIds ?? Enumerable.Empty<string>()).Where(p => !string.IsNullOrEmpty(p)).ToList();
            var store = StoreKey(source);
            if (platforms.Count == 0) return NullIfEmpty(store);
            foreach (var platform in platforms)
            {
                if (platform.StartsWith("pc_", StringComparison.Ordinal)) return store == null ? PcIcon : NullIfEmpty(store);
                var console = Consoles.FirstOrDefault(c => platform.StartsWith(c[0], StringComparison.Ordinal));
                if (console != null) return console[1];
            }

            return null;
        }

        private static string StoreKey(string source)
        {
            if (string.IsNullOrWhiteSpace(source)) return null;
            var name = source.Trim().ToLowerInvariant() + " ";
            return Stores.FirstOrDefault(s => name.StartsWith(s[0], StringComparison.Ordinal))?[1];
        }

        private static string NullIfEmpty(string key) => string.IsNullOrEmpty(key) ? null : key;
    }
}