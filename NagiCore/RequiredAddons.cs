using System;
using System.Collections.Generic;
using System.Linq;
using Playnite.SDK;

namespace Nagi.Core
{
    internal enum RequiredAddonState { Ready, Missing, Disabled, NotLoaded }

    public sealed class RequiredAddonCheck
    {
        internal RequiredAddonCheck(string id, string name, string purposeKey, RequiredAddonState state)
        {
            Name = name;
            Purpose = Words.Say(purposeKey);
            IsReady = state == RequiredAddonState.Ready;
            switch (state)
            {
                case RequiredAddonState.Ready:
                    StatusLabel = Words.Say("NagiCoreTextRequiredAddonStatusReady");
                    break;
                case RequiredAddonState.Missing:
                    StatusLabel = Words.Say("NagiCoreTextRequiredAddonStatusMissing");
                    Instructions = Words.Say("NagiCoreTextRequiredAddonMissing", name);
                    InstallUri = "playnite://playnite/installaddon/" + id;
                    break;
                case RequiredAddonState.Disabled:
                    StatusLabel = Words.Say("NagiCoreTextRequiredAddonStatusDisabled");
                    Instructions = Words.Say("NagiCoreTextRequiredAddonDisabled", name);
                    break;
                default:
                    StatusLabel = Words.Say("NagiCoreTextRequiredAddonStatusNotLoaded");
                    Instructions = Words.Say("NagiCoreTextRequiredAddonNotLoaded", name);
                    break;
            }
        }

        public string Name { get; }
        public string Purpose { get; }
        public bool IsReady { get; }
        public string StatusLabel { get; }
        public string Instructions { get; }
        public string InstallUri { get; }
    }

    internal static class RequiredAddons
    {
        internal static IReadOnlyList<RequiredAddonCheck> Check(IAddons addons) =>
            Check(addons.Addons, addons.DisabledAddons, addons.Plugins.Select(plugin => plugin.Id));

        internal static IReadOnlyList<RequiredAddonCheck> Check(IEnumerable<string> installedIds, IEnumerable<string> disabledIds, IEnumerable<Guid> loadedIds)
        {
            var installed = new HashSet<string>(installedIds, StringComparer.OrdinalIgnoreCase);
            var disabled = new HashSet<string>(disabledIds, StringComparer.OrdinalIgnoreCase);
            var loaded = new HashSet<Guid>(loadedIds);
            RequiredAddonCheck Result(string addonId, Guid pluginId, string name, string purposeKey) =>
                new RequiredAddonCheck(addonId, name, purposeKey,
                    Status(installed.Contains(addonId), disabled.Contains(addonId), loaded.Contains(pluginId)));

            return new[]
            {
                Result("ExtraMetadataLoader_" + GameScreenshotSources.ExtraMetadataLoader, Guid.Parse(GameScreenshotSources.ExtraMetadataLoader),
                    "Extra Metadata Loader", "NagiCoreTextExtraMetadataPurpose"),
                Result("playnite-howlongtobeat-plugin", HltbReader.AddonId, "HowLongToBeat", "NagiCoreTextHowLongToBeatPurpose"),
                Result("playnite-gameactivity-plugin", PlaySessions.AddonId, "GameActivity", "NagiCoreTextGameActivityPurpose")
            };
        }

        internal static RequiredAddonState Status(bool installed, bool disabled, bool loaded)
        {
            if (!installed && !loaded) return RequiredAddonState.Missing;
            if (disabled) return RequiredAddonState.Disabled;
            return loaded ? RequiredAddonState.Ready : RequiredAddonState.NotLoaded;
        }
    }
}
