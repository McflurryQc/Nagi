using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public static class PlatformBadge
    {
        public const string PcIcon = "NagiIconMonitor";

        private static readonly string[][] Consoles =
        {
            new[] { "sony_", "NagiPlatformPlaystation", "NagiCoreTextPlayStation" },
            new[] { "sega_", "NagiPlatformSega", "NagiCoreTextSega" }
        };

        private static readonly Regex SwitchSeparators = new Regex(@"[\s_-]+");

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

        public static string KeyFor(IEnumerable<Platform> gamePlatforms, string source, out string name)
        {
            var hasPlatformId = false;
            var storeKey = StoreKey(source);
            var storeName = string.IsNullOrEmpty(storeKey) ? null : source.Trim();
            foreach (var platform in gamePlatforms ?? Enumerable.Empty<Platform>())
            {
                if (platform == null) continue;
                var id = platform.SpecificationId ?? "";
                hasPlatformId |= id.Length > 0;

                var switchName = SwitchName(id) ?? SwitchName(platform.Name);
                if (switchName != null)
                {
                    name = switchName;
                    return "NagiPlatformSwitch";
                }

                if (id.StartsWith("pc_", StringComparison.Ordinal))
                {
                    if (storeKey != null)
                    {
                        name = storeName;
                        return name == null ? null : storeKey;
                    }
                    name = string.IsNullOrWhiteSpace(platform.Name) ? Words.Say("NagiCoreTextPC") : platform.Name.Trim();
                    return PcIcon;
                }

                var console = Consoles.FirstOrDefault(c => id.StartsWith(c[0], StringComparison.Ordinal));
                if (console != null)
                {
                    name = string.IsNullOrWhiteSpace(platform.Name) ? Words.Say(console[2]) : platform.Name.Trim();
                    return console[1];
                }
            }

            name = hasPlatformId ? null : storeName;
            return name == null ? null : storeKey;
        }

        private static string SwitchName(string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            switch (SwitchSeparators.Replace(value, "").ToLowerInvariant())
            {
                case "switch":
                case "nintendoswitch":
                    return Words.Say("NagiCoreTextNintendoSwitch");
                case "switch2":
                case "nintendoswitch2":
                    return Words.Say("NagiCoreTextNintendoSwitch2");
                default:
                    return null;
            }
        }

        private static string StoreKey(string source)
        {
            if (string.IsNullOrWhiteSpace(source)) return null;
            var name = source.Trim().ToLowerInvariant() + " ";
            return Stores.FirstOrDefault(s => name.StartsWith(s[0], StringComparison.Ordinal))?[1];
        }
    }
}
