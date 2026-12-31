using System;
using System.IO;
using System.Linq;

namespace Nagi.Core
{
    // Playnite installs and updates the Nagi theme and Nagi Core separately, so a newer Nagi Core can run with an older theme.
    internal static class ThemeCompatibility
    {
        // The first theme with a place for the Hub.
        internal static readonly Version HubTheme = new Version(2, 0, 0);

        internal static Version ReadVersion(string themeFolder)
        {
            try
            {
                var manifest = Path.Combine(themeFolder, "theme.yaml");
                if (!File.Exists(manifest)) return null;
                var line = File.ReadLines(manifest)
                    .FirstOrDefault(text => text.StartsWith("Version:", StringComparison.OrdinalIgnoreCase));
                return Parse(line?.Substring("Version:".Length));
            }
            // Read while Nagi Core starts: no failure here may stop it.
            catch (Exception error)
            {
                NagiLog.Error("Theme version", error);
                return null;
            }
        }

        internal static Version Parse(string text) =>
            Version.TryParse(text?.Trim().Trim('\'', '"'), out var version) ? version : null;

        // An unreadable version is taken as current: a missing Hub is worse than a working one hidden.
        internal static bool HasHub(Version theme) => theme == null || theme >= HubTheme;

        // Releases ship both at once; a patch of one alone is expected, a feature release is not.
        internal static bool IsOutdated(Version theme, Version core) =>
            theme != null && core != null && new Version(theme.Major, theme.Minor) < new Version(core.Major, core.Minor);
    }
}
