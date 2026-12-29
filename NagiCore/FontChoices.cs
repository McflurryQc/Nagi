using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;

namespace Nagi.Core
{
    public enum FontChoice { Inter, Manrope, JetBrainsMono, Nunito, IbmPlexSans }

    // Each typeface ships in the theme's Fonts folder. YaHei covers the Chinese characters none of them have.
    public static class FontChoices
    {
        private const string Fallback = "Microsoft YaHei UI";

        private static readonly Dictionary<FontChoice, string> Names = new Dictionary<FontChoice, string>
        {
            [FontChoice.Inter] = "Inter",
            [FontChoice.Manrope] = "Manrope",
            [FontChoice.JetBrainsMono] = "JetBrains Mono",
            [FontChoice.Nunito] = "Nunito",
            [FontChoice.IbmPlexSans] = "IBM Plex Sans"
        };

        public static IEnumerable<FontChoice> All => Enum.GetValues(typeof(FontChoice)).Cast<FontChoice>();

        public static string Name(FontChoice font) => Names.TryGetValue(font, out var name) ? name : Names[FontChoice.Inter];

        public static string Family(FontChoice font) => "./Fonts/#" + Name(font) + ", " + Fallback;

        // Monospaced JetBrains Mono needs a wider Quick menu to fit its labels. The other fonts keep the narrower panel,
        // so short labels do not leave empty space on the right of every tile.
        public static double QuickMenuWidth(FontChoice font) => font == FontChoice.JetBrainsMono ? 608 : 552;

        // Inter has a display cut for large text, as SF Pro does on macOS. The other fonts use one cut everywhere.
        public static string DisplayFamily(FontChoice font) =>
            font == FontChoice.Inter ? "./Fonts/#Inter Display, " + Fallback : Family(font);

        public static FontFamily Create(string themeFolder, FontChoice font) => Load(themeFolder, Family(font));

        public static FontFamily CreateDisplay(string themeFolder, FontChoice font) => Load(themeFolder, DisplayFamily(font));

        private static FontFamily Load(string themeFolder, string family) =>
            new FontFamily(new Uri(themeFolder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar), family);
    }
}
