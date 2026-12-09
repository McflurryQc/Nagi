using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Media;

namespace Nagi.Core
{
    public class Palette
    {
        public const string DefaultId = "nagi";

        public static readonly string[] Roles =
        {
            "Background", "Surface", "Ink", "MutedInk", "Accent", "Focus", "OnFocus",
            "Scrim", "ScrimSoft", "Glass", "GlassBorder", "Success", "Warning"
        };

        public string Id { get; }
        public string Name { get; }
        public IReadOnlyList<WallhavenPicture> Wallpapers { get; private set; }
        public bool IsLight { get; }
        public IReadOnlyDictionary<string, Color> Colors { get; }
        public IReadOnlyList<string> MissingRoles { get; }

        private Palette(string id, string name, bool isLight, Dictionary<string, Color> colors, List<string> missingRoles)
        {
            Id = id;
            Name = name;
            IsLight = isLight;
            Colors = colors;
            MissingRoles = missingRoles;
        }

        public static string ResourceKey(string role) => "Nagi" + role + "Color";

        public static Palette Parse(string id, string json, Palette fallback)
        {
            var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json)
                ?? throw new FormatException("The palette file is empty.");
            var name = root.TryGetValue("Name", out var rawName) && rawName is string text && text.Trim().Length > 0
                ? text.Trim()
                : id;
            var isLight = root.TryGetValue("Light", out var rawLight) && rawLight is bool light && light;
            var values = root.TryGetValue("Colors", out var rawColors) ? rawColors as Dictionary<string, object> : null;

            var colors = new Dictionary<string, Color>();
            var missing = new List<string>();
            foreach (var role in Roles)
            {
                if (values != null && values.TryGetValue(role, out var raw) && TryParseColor(raw as string, out var color))
                {
                    colors[role] = color;
                    continue;
                }

                missing.Add(role);
                if (fallback != null && fallback.Colors.TryGetValue(role, out var fallbackColor))
                {
                    colors[role] = fallbackColor;
                }
            }

            var wallpapers = new List<WallhavenPicture>();
            if (root.TryGetValue("Wallpapers", out var addresses) && addresses is System.Collections.IList list)
            {
                foreach (var entry in list)
                {
                    var picture = WallhavenPicture.Parse(entry as string);
                    if (picture == null) continue;
                    picture.Number = wallpapers.Count + 1;
                    wallpapers.Add(picture);
                }
            }
            return new Palette(id, name, isLight, colors, missing)
            {
                Wallpapers = wallpapers
            };
        }

        public static IReadOnlyList<Palette> LoadFolder(string folder)
        {
            var files = Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.json")
                : new string[0];
            var defaultFile = files.FirstOrDefault(f => IdOf(f) == DefaultId);
            var fallback = defaultFile == null ? null : TryLoad(defaultFile, null);

            var palettes = files
                .Where(f => f != defaultFile)
                .Select(f => TryLoad(f, fallback))
                .Where(p => p != null)
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (fallback != null)
            {
                palettes.Insert(0, fallback);
            }

            return palettes;
        }

        private static Palette TryLoad(string file, Palette fallback)
        {
            try
            {
                var palette = Parse(IdOf(file), File.ReadAllText(file), fallback);
                if (palette.MissingRoles.Count > 0)
                {
                    NagiLog.Info($"Palette {palette.Id} has no valid {string.Join(", ", palette.MissingRoles)}; using Nagi's");
                }

                return palette;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException || e is FormatException)
            {
                NagiLog.Error($"Palette {file} skipped", e);
                return null;
            }
        }

        private static string IdOf(string file) => Path.GetFileNameWithoutExtension(file).ToLowerInvariant();

        public static bool TryParseColor(string value, out Color color)
        {
            color = default(Color);
            if (string.IsNullOrWhiteSpace(value) || !value.Trim().StartsWith("#", StringComparison.Ordinal))
            {
                return false;
            }

            try
            {
                color = (Color)ColorConverter.ConvertFromString(value.Trim());
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }
}
