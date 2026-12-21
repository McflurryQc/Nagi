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
        private const string SwitchIcon = "NagiPlatformSwitch";

        private static readonly string[][] Consoles =
        {
            new[] { "sony_", "NagiPlatformPlaystation", "NagiCoreTextPlayStation", "playstation" },
            new[] { "sega_", "NagiPlatformSega", "NagiCoreTextSega", "sega" }
        };

        private static readonly Regex SwitchSeparators = new Regex(@"[\s_-]+");
        private static readonly Regex NotLetterOrDigit = new Regex(@"[^\p{L}\p{N}]+");

        // Source prefix, icon key (empty for stores without one), then exact normalized preset names.
        private static readonly string[][] Stores =
        {
            new[] { "steam", "NagiPlatformSteam", "steam" },
            new[] { "epic", "NagiPlatformEpicGames", "epic", "epicgames", "epicgamesstore" },
            new[] { "gog", "NagiPlatformGog", "gog", "goggalaxy" },
            new[] { "ea ", "NagiPlatformEa", "ea", "eaapp" },
            new[] { "origin", "NagiPlatformEa", "origin" },
            new[] { "ubisoft", "NagiPlatformUbisoft", "ubisoft", "ubisoftconnect" },
            new[] { "uplay", "NagiPlatformUbisoft", "uplay" },
            new[] { "battle.net", "NagiPlatformBattlenet", "battlenet" },
            new[] { "blizzard", "NagiPlatformBattlenet", "blizzard" },
            new[] { "itch", "NagiPlatformItchio", "itch", "itchio" },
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
                hasPlatformId |= !string.IsNullOrEmpty(platform.SpecificationId);

                var platformKey = PlatformKey(platform, out var nameKey);
                if (platformKey == null) continue;
                if (platformKey == SwitchIcon)
                {
                    name = Words.Say(nameKey);
                    return platformKey;
                }

                if (platformKey == PcIcon && storeKey != null)
                {
                    name = storeName;
                    return name == null ? null : storeKey;
                }

                name = string.IsNullOrWhiteSpace(platform.Name) ? Words.Say(nameKey) : platform.Name.Trim();
                return platformKey;
            }

            name = hasPlatformId ? null : storeName;
            return name == null ? null : storeKey;
        }

        private static string SwitchNameKey(string normalizedName)
        {
            switch (normalizedName)
            {
                case "switch":
                case "nintendoswitch":
                    return "NagiCoreTextNintendoSwitch";
                case "switch2":
                case "nintendoswitch2":
                    return "NagiCoreTextNintendoSwitch2";
                default:
                    return null;
            }
        }

        internal static string StoreKey(string source)
        {
            if (string.IsNullOrWhiteSpace(source)) return null;
            var name = source.Trim().ToLowerInvariant() + " ";
            return Stores.FirstOrDefault(s => name.StartsWith(s[0], StringComparison.Ordinal))?[1];
        }

        internal static string PlatformKey(Platform platform, out string nameKey)
        {
            nameKey = null;
            if (platform == null) return null;
            var id = platform.SpecificationId ?? "";
            nameKey = SwitchNameKey(SwitchSeparators.Replace(id, "").ToLowerInvariant())
                ?? SwitchNameKey(SwitchSeparators.Replace(platform.Name ?? "", "").ToLowerInvariant());
            if (nameKey != null) return SwitchIcon;
            if (id.StartsWith("pc_", StringComparison.Ordinal))
            {
                nameKey = "NagiCoreTextPC";
                return PcIcon;
            }

            var console = Consoles.FirstOrDefault(c => id.StartsWith(c[0], StringComparison.Ordinal));
            nameKey = console?[2];
            return console?[1];
        }

        internal static string ExactNameKey(string value)
        {
            var name = NotLetterOrDigit.Replace(value ?? "", "").ToLowerInvariant();
            if (name == "pc") return PcIcon;
            if (SwitchNameKey(name) != null) return SwitchIcon;
            return Stores.FirstOrDefault(store => store.Skip(2).Contains(name))?[1]
                ?? Consoles.FirstOrDefault(console => console[3] == name)?[1];
        }
    }

    // The icon a Playnite filter preset stands for: what it filters on first, then its name.
    public static class PresetBadge
    {
        public static string KeyFor(FilterPreset preset, Func<Guid, string> libraryName, Func<Guid, string> sourceName,
            Func<Guid, Platform> platform)
        {
            if (preset == null) return null;
            var settings = preset.Settings;
            if (settings != null)
            {
                var key = Known(PlatformBadge.StoreKey(Only(settings.Library, libraryName)))
                    ?? Known(PlatformBadge.StoreKey(Only(settings.Source, sourceName)))
                    ?? PlatformBadge.PlatformKey(Only(settings.Platform, platform), out _);
                if (key != null) return key;
            }

            return PlatformBadge.ExactNameKey(preset.Name);
        }

        private static T Only<T>(IdItemFilterItemProperties filter, Func<Guid, T> lookup) where T : class =>
            filter?.Ids?.Count == 1 ? lookup?.Invoke(filter.Ids[0]) : null;

        // The store table names some stores it has no icon for.
        private static string Known(string key) => string.IsNullOrEmpty(key) ? null : key;
    }
}
