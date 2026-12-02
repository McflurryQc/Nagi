using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public class ExtensionManifestTests
    {
        private static string ManifestValue(string key)
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "extension.yaml");
            var line = File.ReadAllLines(path).Single(l => l.StartsWith(key + ":"));
            return line.Substring(key.Length + 1).Trim();
        }

        [Fact]
        public void ManifestIdEndsWithPluginId()
        {
            Assert.Equal("NagiCore_" + NagiCorePlugin.PluginId, ManifestValue("Id"));
        }

        [Fact]
        public void ManifestNamesNagiCoreByMcflurryQc()
        {
            Assert.Equal("Nagi Core", ManifestValue("Name"));
            Assert.Equal("McflurryQc", ManifestValue("Author"));
        }
    }
}
