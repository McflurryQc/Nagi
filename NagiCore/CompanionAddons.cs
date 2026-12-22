using System;
using System.Collections.Generic;
using System.Linq;
using Playnite.SDK;

namespace Nagi.Core
{
    internal enum CompanionAddonState { Ready, Missing, Disabled, NotLoaded }

    public sealed class CompanionAddonCheck : Observable
    {
        private bool isFocused;

        internal CompanionAddonCheck(string id, string name, string purposeKey, CompanionAddonState state)
        {
            Name = name;
            Purpose = Words.Say(purposeKey);
            IsReady = state == CompanionAddonState.Ready;
            switch (state)
            {
                case CompanionAddonState.Ready:
                    StatusLabel = Words.Say("NagiCoreTextCompanionAddonStatusReady");
                    break;
                case CompanionAddonState.Missing:
                    StatusLabel = Words.Say("NagiCoreTextCompanionAddonStatusMissing");
                    Instructions = Words.Say("NagiCoreTextCompanionAddonMissing", name);
                    InstallUri = "playnite://playnite/installaddon/" + id;
                    break;
                case CompanionAddonState.Disabled:
                    StatusLabel = Words.Say("NagiCoreTextCompanionAddonStatusDisabled");
                    Instructions = Words.Say("NagiCoreTextCompanionAddonDisabled", name);
                    break;
                default:
                    StatusLabel = Words.Say("NagiCoreTextCompanionAddonStatusNotLoaded");
                    Instructions = Words.Say("NagiCoreTextCompanionAddonNotLoaded", name);
                    break;
            }
        }

        public string Name { get; }
        public string Purpose { get; }
        public bool IsReady { get; }
        public string StatusLabel { get; }
        public string Instructions { get; }
        public string InstallUri { get; }
        public bool CanInstall => InstallUri != null;
        public System.Windows.Input.ICommand Install { get; internal set; }

        public bool IsFocused
        {
            get => isFocused;
            internal set => Set(ref isFocused, value);
        }
    }

    // The add-ons that add to Nagi without being needed: Nagi starts without them and recommends them.
    internal static class CompanionAddons
    {
        internal const string ExtraMetadataLoader = "Extra Metadata Loader";
        internal const string HowLongToBeat = "HowLongToBeat";
        internal const string GameActivity = "GameActivity";
        internal const string PlayniteAchievements = "Playnite Achievements";
        internal static readonly Guid PlayniteAchievementsId = Guid.Parse("e6aad2c9-6e06-4d8d-ac55-ac3b252b5f7b");

        internal static IReadOnlyList<CompanionAddonCheck> Check(IAddons addons) =>
            Check(addons.Addons, addons.DisabledAddons, addons.Plugins.Select(plugin => plugin.Id));

        internal static IReadOnlyList<CompanionAddonCheck> Check(IEnumerable<string> installedIds, IEnumerable<string> disabledIds, IEnumerable<Guid> loadedIds)
        {
            var installed = new HashSet<string>(installedIds, StringComparer.OrdinalIgnoreCase);
            var disabled = new HashSet<string>(disabledIds, StringComparer.OrdinalIgnoreCase);
            var loaded = new HashSet<Guid>(loadedIds);
            CompanionAddonCheck Result(string addonId, Guid pluginId, string name, string purposeKey) =>
                new CompanionAddonCheck(addonId, name, purposeKey,
                    Status(installed.Contains(addonId), disabled.Contains(addonId), loaded.Contains(pluginId)));

            return new[]
            {
                Result("ExtraMetadataLoader_" + GameScreenshotSources.ExtraMetadataLoader, Guid.Parse(GameScreenshotSources.ExtraMetadataLoader),
                    ExtraMetadataLoader, "NagiCoreTextExtraMetadataPurpose"),
                Result("playnite-howlongtobeat-plugin", HltbReader.AddonId, HowLongToBeat, "NagiCoreTextHowLongToBeatPurpose"),
                Result("playnite-gameactivity-plugin", PlaySessions.AddonId, GameActivity, "NagiCoreTextGameActivityPurpose"),
                Result("PlayniteAchievements", PlayniteAchievementsId, PlayniteAchievements, "NagiCoreTextPlayniteAchievementsPurpose"),
                Result(DiscordAccess.AddonId, DiscordAccess.PluginId, "DiscordBridge", "NagiCoreTextDiscordBridgePurpose")
            };
        }

        internal static CompanionAddonState Status(bool installed, bool disabled, bool loaded)
        {
            if (!installed && !loaded) return CompanionAddonState.Missing;
            if (disabled) return CompanionAddonState.Disabled;
            return loaded ? CompanionAddonState.Ready : CompanionAddonState.NotLoaded;
        }

        internal static int ReadyCount(IEnumerable<CompanionAddonCheck> checks) => checks.Count(check => check.IsReady);

        internal static bool IsReady(IEnumerable<CompanionAddonCheck> checks, string name) =>
            checks.Any(check => check.Name == name && check.IsReady);

        // Achievements needs Playnite Achievements and Activity needs GameActivity; without them the sections are hidden.
        internal static IEnumerable<NagiScreen> SectionsWithoutAddon(IEnumerable<CompanionAddonCheck> checks)
        {
            var list = checks.ToList();
            if (!IsReady(list, PlayniteAchievements)) yield return NagiScreen.Trophies;
            if (!IsReady(list, GameActivity)) yield return NagiScreen.Activity;
        }

        internal static string Summary(IReadOnlyCollection<CompanionAddonCheck> checks) =>
            Words.Say("NagiCoreTextCompanionAddonsReady", ReadyCount(checks), checks.Count);
    }
}
