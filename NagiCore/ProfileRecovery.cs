using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    // v1.2.1 rewrites profiles.json without Personal and in Playnite's Favorites order.
    internal static class ProfileRecovery
    {
        private const int Version = 1;

        internal static string PathFor(string settingsPath) =>
            Path.Combine(Path.GetDirectoryName(settingsPath), "personal-recovery.json");

        internal static void Save(string path, ProfileRecord profile, Action<string, Exception> onError)
        {
            try
            {
                var json = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
                var text = json.Serialize(new
                {
                    Version,
                    Id = profile.Id.ToString(),
                    profile.Personal,
                    Favorites = profile.Favorites.Select(id => id.ToString()).ToList()
                });
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                ProfileFile.Write(path, text, File.Replace, checkExisting: true);
            }
            catch (Exception error) when (Recoverable(error))
            {
                onError("Profile saved, but downgrade protection could not be refreshed", error);
                // A stale copy could bring back a deliberately deleted list after a downgrade.
                try { File.Delete(path); }
                catch (Exception failure) when (Recoverable(failure))
                {
                    onError("Could not discard stale profile recovery data", failure);
                }
            }
        }

        internal static PersonalGames Read(string path, Guid id, List<Guid> favorites, Action<string, Exception> onError)
        {
            if (!File.Exists(path)) return null;
            try
            {
                var json = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
                var copy = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                if (copy == null || !copy.TryGetValue("Version", out var version) || !Equals(version, Version) ||
                    !copy.TryGetValue("Id", out var key) || !Guid.TryParse(key as string, out var owner) || owner != id ||
                    !copy.TryGetValue("Personal", out var raw) || !(raw is Dictionary<string, object>) ||
                    !copy.TryGetValue("Favorites", out var order) || !(order is System.Collections.ArrayList)) return null;

                var personal = PersonalGames.Read(copy);
                personal.Favorites = ProfileFavorites.Reconcile(PersonalGames.Ids(copy, "Favorites"), favorites);
                return personal;
            }
            catch (Exception error) when (Recoverable(error))
            {
                onError("Could not read profile recovery data", error);
                return null;
            }
        }

        private static bool Recoverable(Exception error) =>
            error is IOException || error is UnauthorizedAccessException || error is InvalidOperationException ||
            error is ArgumentException || error is FormatException || error is OverflowException;
    }
}
