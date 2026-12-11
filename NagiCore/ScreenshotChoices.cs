using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    internal enum ScreenshotSource { Automatic, Steam, Igdb, Hidden }

    internal sealed class ScreenshotChoice
    {
        internal static readonly ScreenshotChoice Automatic = new ScreenshotChoice(ScreenshotSource.Automatic, 0);
        internal static readonly ScreenshotChoice Hidden = new ScreenshotChoice(ScreenshotSource.Hidden, 0);

        private ScreenshotChoice(ScreenshotSource source, int id)
        {
            Source = source;
            Id = id;
        }

        internal ScreenshotSource Source { get; }
        internal int Id { get; }

        internal static ScreenshotChoice Pin(ScreenshotSource source, string input)
        {
            if (source != ScreenshotSource.Steam && source != ScreenshotSource.Igdb) return null;
            return int.TryParse(input?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
                ? new ScreenshotChoice(source, id) : null;
        }

        internal string Key => Source.ToString().ToLowerInvariant() + ":" + Id.ToString(CultureInfo.InvariantCulture);

        internal static ScreenshotChoice Parse(string key)
        {
            if (key == Hidden.Key) return Hidden;
            var parts = key?.Split(':');
            if (parts?.Length != 2) return null;
            if (parts[0] == "steam") return Pin(ScreenshotSource.Steam, parts[1]);
            if (parts[0] == "igdb") return Pin(ScreenshotSource.Igdb, parts[1]);
            return null;
        }
    }

    internal sealed class ScreenshotChoices
    {
        private readonly string path;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private Dictionary<string, string> entries;

        internal ScreenshotChoices(string dataDir) => path = Path.Combine(dataDir, "screenshot-sources.json");

        internal ScreenshotChoice Get(Guid game)
        {
            var saved = Entries();
            if (!saved.TryGetValue(game.ToString(), out var key)) return ScreenshotChoice.Automatic;
            var choice = ScreenshotChoice.Parse(key);
            if (choice == null) NagiLog.Info("Invalid screenshot source for game " + game);
            return choice ?? ScreenshotChoice.Automatic;
        }

        internal bool Save(Guid game, ScreenshotChoice choice)
        {
            var next = new Dictionary<string, string>(Entries());
            if (choice.Source == ScreenshotSource.Automatic) next.Remove(game.ToString());
            else next[game.ToString()] = choice.Key;
            var temp = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(temp, json.Serialize(next));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                entries = next;
                return true;
            }
            catch (Exception e)
            {
                NagiLog.Error("Could not save screenshot source", e);
                return false;
            }
        }

        private Dictionary<string, string> Entries()
        {
            if (entries != null) return entries;
            try
            {
                if (File.Exists(path))
                {
                    var saved = json.DeserializeObject(File.ReadAllText(path)) as Dictionary<string, object>;
                    if (saved != null) return entries = saved.ToDictionary(entry => entry.Key, entry => entry.Value as string);
                    NagiLog.Info("Invalid screenshot source settings");
                }
            }
            catch (Exception e) { NagiLog.Error("Could not read screenshot sources", e); }
            return entries = new Dictionary<string, string>();
        }
    }
}
