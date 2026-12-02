using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nagi.Core.Tests
{
    public class ThemeXamlTests
    {
        private static string ThemeFolder()
        {
            for (var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var theme = Path.Combine(dir.FullName, "theme");
                if (File.Exists(Path.Combine(theme, "theme.yaml"))) return theme;
            }

            throw new DirectoryNotFoundException("No theme folder above the test output.");
        }

        private static string[] Keys(string xaml) =>
            Regex.Matches(xaml, @"x:Key=""([^""]+)""").Cast<Match>().Select(m => m.Groups[1].Value).ToArray();

        // Playnite parses each theme file on its own, after its default theme. A StaticResource therefore finds keys of
        // the same file or of the default theme, never a Nagi key from another file: that makes Playnite drop the theme.
        [Fact]
        public void NagiStaticResourcesStayInsideTheirFile()
        {
            var theme = ThemeFolder();
            var files = Directory.GetFiles(theme, "*.xaml", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                            && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar));

            foreach (var file in files)
            {
                var xaml = File.ReadAllText(file);
                var own = Keys(xaml);
                var missing = Regex.Matches(xaml, @"\{StaticResource\s+(Nagi[^\s}]*)\s*\}").Cast<Match>()
                    .Select(m => m.Groups[1].Value)
                    .Where(key => !own.Contains(key))
                    .Distinct()
                    .ToList();
                Assert.True(missing.Count == 0, $"{file.Substring(theme.Length + 1)} uses StaticResource {string.Join(", ", missing)} from another file");
            }
        }
    }
}
