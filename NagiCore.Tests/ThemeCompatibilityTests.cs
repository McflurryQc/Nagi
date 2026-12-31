using System;
using System.IO;
using Xunit;

namespace Nagi.Core.Tests
{
    public class ThemeCompatibilityTests
    {
        [Fact]
        public void ReadsTheVersionFromTheThemeManifest()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nagi-theme-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                Assert.Null(ThemeCompatibility.ReadVersion(folder));
                File.WriteAllLines(Path.Combine(folder, "theme.yaml"),
                    new[] { "ThemeApiVersion: 2.10.0", "Mode: Fullscreen", "Name: Nagi", "Version: 1.2.1" });
                Assert.Equal(new Version(1, 2, 1), ThemeCompatibility.ReadVersion(folder));
            }
            finally { Directory.Delete(folder, true); }
            Assert.Null(ThemeCompatibility.ReadVersion(folder));
        }

        [Fact]
        public void ParsesQuotedAndBrokenVersions()
        {
            Assert.Equal(new Version(2, 0, 0), ThemeCompatibility.Parse(" '2.0.0' "));
            Assert.Null(ThemeCompatibility.Parse("two"));
            Assert.Null(ThemeCompatibility.Parse(null));
        }

        [Fact]
        public void AnOlderThemeHasNoHubAndIsReportedOnlyAcrossFeatureReleases()
        {
            Assert.False(ThemeCompatibility.HasHub(new Version(1, 2, 1)));
            Assert.True(ThemeCompatibility.HasHub(new Version(2, 0, 0)));
            // An unreadable manifest keeps the Hub rather than hiding it.
            Assert.True(ThemeCompatibility.HasHub(null));

            var core = new Version(2, 0, 1, 0);
            Assert.True(ThemeCompatibility.IsOutdated(new Version(1, 2, 1), core));
            Assert.False(ThemeCompatibility.IsOutdated(new Version(2, 0, 0), core));
            Assert.False(ThemeCompatibility.IsOutdated(new Version(2, 1, 0), core));
            Assert.False(ThemeCompatibility.IsOutdated(null, core));
        }

        [Fact]
        public void WithoutTheHubNagiStartsOnHome()
        {
            var settings = new NagiSettings { ShowHubSection = true, StartupSection = HubStart.Hub };
            var visible = TopBar.VisibleOrder(settings, new[] { NagiScreen.Hub });
            Assert.DoesNotContain(NagiScreen.Hub, visible);
            Assert.Equal(NagiScreen.Home, HubLayout.Destination(settings, visible, false, true));
            Assert.False(HubLayout.CanStart(HubStart.Hub, settings, new[] { NagiScreen.Hub }));
        }
    }
}
