using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    public sealed class ProfileRecord
    {
        public Guid Id { get; set; }
        public string Name { get; set; }
        public string Avatar { get; set; }
        public DateTime Created { get; set; }
        public PersonalGames Personal { get; set; } = new PersonalGames();
        // Ordered, and shown as the Favorites collection.
        public List<Guid> Favorites
        {
            get => Personal.Favorites;
            set => Personal.Favorites = value;
        }
        public Guid LastGameId { get; set; }
        public DateTime? LastPlayedAt { get; set; }
        internal bool NeedsSetup { get; set; }
        internal bool NeedsAppearanceSetup { get; set; }
        internal bool NeedsPreferencesSetup { get; set; }
        internal ulong SteamAvatarAccount { get; set; }
        internal string SteamAvatarUrl { get; set; }

        internal string SteamAvatarFor(ulong signedInAccount, bool useSteamProfile) =>
            useSteamProfile && signedInAccount != 0 && signedInAccount == SteamAvatarAccount ? SteamAvatarUrl : null;
    }

    public enum ProfilesLoad { Missing, Loaded, Damaged, Unreadable }

    public struct AvatarChoice
    {
        public const int Colors = 8;

        private const string ColorPrefix = "color:";
        private const string PicturePrefix = "picture:";

        private AvatarChoice(int color, string picture)
        {
            ColorIndex = color;
            Picture = picture;
        }

        public int ColorIndex { get; }

        public string Picture { get; }

        public bool IsPicture => Picture != null;

        public static AvatarChoice Color(int index) => new AvatarChoice(Math.Max(0, Math.Min(Colors - 1, index)), null);

        public static AvatarChoice OfPicture(string fileName) => new AvatarChoice(0, Path.GetFileName(fileName));

        public static AvatarChoice Parse(string text)
        {
            if (text != null && text.StartsWith(PicturePrefix, StringComparison.Ordinal) && text.Length > PicturePrefix.Length)
                return OfPicture(text.Substring(PicturePrefix.Length));
            if (text != null && text.StartsWith(ColorPrefix, StringComparison.Ordinal)
                && int.TryParse(text.Substring(ColorPrefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                return Color(index);
            return Color(0);
        }

        public override string ToString() => IsPicture ? PicturePrefix + Picture : ColorPrefix + ColorIndex.ToString(CultureInfo.InvariantCulture);
    }

    public static class ProfileRules
    {
        public const int MaxName = 20;
        public const int MaxProfiles = 8;

        public static string Clean(string typed) => Regex.Replace((typed ?? "").Trim(), @"\s+", " ");

        // Null when the name can be used; otherwise what the name step says.
        public static string NameProblem(string typed, IEnumerable<string> otherNames)
        {
            var name = Clean(typed);
            if (name.Length == 0) return Words.Say("NagiCoreTextTypeAName");
            if (name.Length > MaxName) return Words.Say("NagiCoreTextUpTo0Characters", MaxName);
            var same = otherNames.FirstOrDefault(n => string.Equals(Clean(n), name, StringComparison.CurrentCultureIgnoreCase));
            return same == null ? null : Words.Say("NagiCoreText0IsAlreadyAProfile", Clean(same));
        }

        public static bool CanAdd(int count) => count < MaxProfiles;

        public static bool CanRemove(Guid id, Guid signedIn, int count) => id != signedIn && count > 1;

        public static string Initial(string name) => TopBar.InitialOf(name);

        public static string FirstName(string playerName)
        {
            var name = Clean(playerName);
            if (name.Length == 0) name = Words.Say("NagiCoreTextPlayer");
            return name.Length > MaxName ? name.Substring(0, MaxName).TrimEnd() : name;
        }
    }

    // A profile's Favorites are written into Playnite's own favorite flags: only the games that differ change.
    public static class ProfileFavorites
    {
        public static List<Guid> ToFlip(IEnumerable<KeyValuePair<Guid, bool>> flags, ICollection<Guid> favorites) =>
            flags.Where(f => f.Value != favorites.Contains(f.Key)).Select(f => f.Key).ToList();

        // Playnite's flags decide which games are favorites; the profile's order decides where they sit. Flagged games
        // the order does not know yet join the end in the order given.
        public static List<Guid> Reconcile(IEnumerable<Guid> order, IEnumerable<Guid> flagged)
        {
            var marked = new HashSet<Guid>(flagged);
            var result = order.Where(marked.Remove).ToList();
            result.AddRange(flagged.Where(marked.Remove));
            return result;
        }

        // A flag changed in Playnite, by Nagi's own write or by the player: true when the profile has to follow it.
        public static bool Follow(ICollection<Guid> favorites, Guid gameId, bool favorite) => favorites.Contains(gameId) != favorite;
    }

    public static class ProfileText
    {
        public const string NotPlayed = "NagiCoreTextNotPlayedYet";

        public static string LastPlayed(string gameName, DateTime? at, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(gameName) || at == null) return Words.Say(NotPlayed);
            return gameName.Trim() + " · " + MetaText.Ago(at.Value, now);
        }
    }

    // profiles.json in Nagi Core's data folder: the profiles in the order they were made and the one signed in last.
    // Each profile's Nagi settings live in profiles\<id>\settings.json.
    internal sealed class ProfileDraft
    {
        internal ProfileRecord Profile { get; } = new ProfileRecord { Id = Guid.NewGuid() };
        internal NagiSettings Settings { get; } = CreateSettings();

        internal static NagiSettings CreateSettings(NagiSettings seed = null)
        {
            var settings = seed?.Clone() ?? new NagiSettings();
            settings.IdleScreenAfter = IdleDelay.FiveMinutes;
            return settings;
        }
    }

    internal static class ProfileFile
    {
        internal static void Write(string path, string content, Action<string, string, string> replace, bool checkExisting = false)
        {
            var temp = path + ".tmp";
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    // Attaching favorites and picking the current profile often leave the file unchanged.
                    var exists = File.Exists(path);
                    if (checkExisting && exists && File.ReadAllText(path) == content) return;
                    File.WriteAllText(temp, content, new UTF8Encoding(false));
                    if (exists) replace(temp, path, null);
                    else File.Move(temp, path);
                    return;
                }
                catch (IOException e) when (attempt < 2 && IsTransientFileError(e))
                {
                    // A reader can briefly prevent replacement. Keep the old file in place on failure.
                    System.Threading.Thread.Sleep(1);
                }
            }
        }

        private static bool IsTransientFileError(IOException error)
        {
            const int sharingViolation = 32, lockViolation = 33, unableToRemoveReplaced = 1175;
            var code = error.HResult & 0xffff;
            return code == sharingViolation || code == lockViolation || code == unableToRemoveReplaced;
        }
    }

    public sealed class ProfileStore
    {
        public const string FileName = "profiles.json";

        private readonly string folder;
        private readonly Action<string, Exception> onError;
        private bool saving = true;

        public ProfileStore(string dataFolder, Action<string, Exception> onError = null)
        {
            folder = dataFolder;
            this.onError = onError ?? NagiLog.Error;
        }

        public string FilePath => Path.Combine(folder, FileName);

        public string AvatarsFolder => Path.Combine(folder, "avatars");

        public List<ProfileRecord> Profiles { get; private set; } = new List<ProfileRecord>();

        public Guid SignedInId { get; set; }

        public ProfileRecord SignedIn => Find(SignedInId);

        // Where a damaged file was moved, for the log.
        public string SetAside { get; private set; }

        public ProfileRecord Find(Guid id) => Profiles.FirstOrDefault(p => p.Id == id);

        public string SettingsPath(Guid id) => Path.Combine(folder, "profiles", id.ToString("N"), "settings.json");

        public ProfilesLoad Load(DateTime now)
        {
            Profiles = new List<ProfileRecord>();
            SignedInId = Guid.Empty;
            if (!File.Exists(FilePath)) return ProfilesLoad.Missing;
            string text;
            try
            {
                text = File.ReadAllText(FilePath);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                saving = false;
                onError("Profiles could not be read; they are off until the next start and nothing is saved", e);
                return ProfilesLoad.Unreadable;
            }

            if (Parse(text)) return ProfilesLoad.Loaded;
            SetAside = FilePath + ".unreadable-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            try
            {
                File.Move(FilePath, SetAside);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                saving = false;
                onError("Profiles are damaged and could not be set aside; nothing is saved this session", e);
                return ProfilesLoad.Unreadable;
            }

            Profiles = new List<ProfileRecord>();
            SignedInId = Guid.Empty;
            return ProfilesLoad.Damaged;
        }

        public ProfileRecord Add(string name, AvatarChoice avatar, DateTime now)
        {
            var profile = new ProfileRecord { Id = Guid.NewGuid(), Name = ProfileRules.Clean(name), Avatar = avatar.ToString(), Created = now };
            Profiles.Add(profile);
            return profile;
        }

        internal bool AddCompleted(ProfileDraft draft)
        {
            var profile = draft.Profile;
            if (!saving || !ProfileRules.CanAdd(Profiles.Count) || Find(profile.Id) != null ||
                ProfileRules.NameProblem(profile.Name, Profiles.Select(p => p.Name)) != null) return false;

            var path = SettingsPath(profile.Id);
            var settings = new SettingsStore(path, onError);
            if (!settings.SaveNewProfile(draft.Settings))
            {
                ClearDraftSettings(path);
                return false;
            }

            Profiles.Add(profile);
            if (Save()) return true;

            Profiles.Remove(profile);
            ClearDraftSettings(path);
            return false;
        }

        private void ClearDraftSettings(string path)
        {
            try
            {
                File.Delete(path);
                if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
                var directory = Path.GetDirectoryName(path);
                if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                onError("The unfinished profile settings could not be removed", e);
            }
        }

        public bool Remove(Guid id)
        {
            if (!ProfileRules.CanRemove(id, SignedInId, Profiles.Count)) return false;
            var index = Profiles.FindIndex(p => p.Id == id);
            if (index < 0) return false;
            var profile = Profiles[index];
            Profiles.RemoveAt(index);
            if (!Save())
            {
                Profiles.Insert(index, profile);
                return false;
            }

            var profileFolder = Path.GetDirectoryName(SettingsPath(id));
            try
            {
                if (Directory.Exists(profileFolder)) Directory.Delete(profileFolder, true);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                onError("The removed profile's folder could not be deleted: " + profileFolder, e);
            }
            return true;
        }

        internal bool CompleteSetup(ProfileRecord profile, string name, AvatarChoice avatar)
        {
            if (profile != SignedIn || profile?.NeedsSetup != true) return false;
            var previousName = profile.Name;
            var previousAvatar = profile.Avatar;
            profile.Name = ProfileRules.Clean(name);
            profile.Avatar = avatar.ToString();
            profile.NeedsSetup = false;
            profile.NeedsAppearanceSetup = true;
            if (Save()) return true;

            profile.Name = previousName;
            profile.Avatar = previousAvatar;
            profile.NeedsSetup = true;
            profile.NeedsAppearanceSetup = false;
            return false;
        }

        internal bool CompleteAppearanceSetup()
        {
            var profile = SignedIn;
            if (profile?.NeedsAppearanceSetup != true) return false;
            profile.NeedsAppearanceSetup = false;
            profile.NeedsPreferencesSetup = true;
            if (Save()) return true;
            profile.NeedsAppearanceSetup = true;
            profile.NeedsPreferencesSetup = false;
            return false;
        }

        internal bool CompletePreferencesSetup()
        {
            var profile = SignedIn;
            if (profile?.NeedsPreferencesSetup != true) return false;
            profile.NeedsPreferencesSetup = false;
            if (Save()) return true;
            profile.NeedsPreferencesSetup = true;
            return false;
        }

        public bool Save()
        {
            if (!saving) return false;
            try
            {
                Directory.CreateDirectory(folder);
                ProfileFile.Write(FilePath, Serialize(), File.Replace, checkExisting: true);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException)
            {
                onError("Profiles could not be saved", e);
                return false;
            }

            foreach (var profile in Profiles)
                ProfileRecovery.Save(ProfileRecovery.PathFor(SettingsPath(profile.Id)), profile, onError);
            return true;
        }

        private bool Parse(string text)
        {
            try
            {
                var root = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 }.Deserialize<Dictionary<string, object>>(text);
                if (root == null || !(root.TryGetValue("Profiles", out var list) && list is System.Collections.ArrayList items)) return false;
                var profiles = new List<ProfileRecord>();
                foreach (var item in items.OfType<Dictionary<string, object>>())
                {
                    var id = GuidOf(item, "Id");
                    var name = ProfileRules.Clean(item.TryGetValue("Name", out var n) ? n as string : null);
                    if (id == Guid.Empty || name.Length == 0 || profiles.Any(p => p.Id == id)) continue;
                    var personal = PersonalGames.Read(item);
                    PersonalGames.Append(personal.Favorites, PersonalGames.Ids(item, "Favorites"));
                    if (!item.ContainsKey("Personal"))
                        personal = ProfileRecovery.Read(ProfileRecovery.PathFor(SettingsPath(id)), id, personal.Favorites, onError) ?? personal;
                    PersonalGames.Append(personal.Favorites, personal.LegacyPins);
                    profiles.Add(new ProfileRecord
                    {
                        Id = id,
                        Name = name,
                        Avatar = AvatarChoice.Parse(item.TryGetValue("Avatar", out var a) ? a as string : null).ToString(),
                        Created = DateOf(item, "Created") ?? DateTime.MinValue,
                        Personal = personal,
                        LastGameId = GuidOf(item, "LastGameId"),
                        LastPlayedAt = DateOf(item, "LastPlayedAt"),
                        SteamAvatarAccount = item.TryGetValue("SteamAvatarAccount", out var account) &&
                            ulong.TryParse(account as string, NumberStyles.None, CultureInfo.InvariantCulture, out var steamId) ? steamId : 0,
                        SteamAvatarUrl = item.TryGetValue("SteamAvatarUrl", out var steamAvatar) ? steamAvatar as string : null,
                        NeedsSetup = item.TryGetValue("NeedsSetup", out var pending) && pending is bool needsSetup && needsSetup,
                        NeedsAppearanceSetup = item.TryGetValue("NeedsAppearanceSetup", out var look) && look is bool needsLook && needsLook,
                        NeedsPreferencesSetup = item.TryGetValue("NeedsPreferencesSetup", out var preferences) && preferences is bool needsPreferences && needsPreferences
                    });
                }

                Profiles = profiles;
                SignedInId = GuidOf(root, "SignedInId");
                return true;
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
            {
                onError("Profiles are damaged", e);
                return false;
            }
        }

        private string Serialize()
        {
            var json = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
            var root = new Dictionary<string, object>
            {
                ["SignedInId"] = SignedInId.ToString(),
                ["Profiles"] = Profiles.Select(p => new Dictionary<string, object>
                {
                    ["Id"] = p.Id.ToString(),
                    ["Name"] = p.Name,
                    ["Avatar"] = p.Avatar,
                    ["Created"] = Iso(p.Created),
                    ["Personal"] = p.Personal,
                    ["Favorites"] = p.Favorites.Select(g => g.ToString()).ToList(),
                    ["LastGameId"] = p.LastGameId == Guid.Empty ? null : p.LastGameId.ToString(),
                    ["LastPlayedAt"] = p.LastPlayedAt == null ? null : Iso(p.LastPlayedAt.Value),
                    ["SteamAvatarAccount"] = p.SteamAvatarAccount == 0 ? null : p.SteamAvatarAccount.ToString(CultureInfo.InvariantCulture),
                    ["SteamAvatarUrl"] = p.SteamAvatarUrl,
                    ["NeedsSetup"] = p.NeedsSetup,
                    ["NeedsAppearanceSetup"] = p.NeedsAppearanceSetup,
                    ["NeedsPreferencesSetup"] = p.NeedsPreferencesSetup
                }).ToList()
            };
            return json.Serialize(root) + Environment.NewLine;
        }

        private static string Iso(DateTime at) => at.ToString("o", CultureInfo.InvariantCulture);

        private static Guid ParseGuid(string text) => Guid.TryParse(text, out var id) ? id : Guid.Empty;

        private static Guid GuidOf(Dictionary<string, object> item, string key) => item.TryGetValue(key, out var v) ? ParseGuid(v as string) : Guid.Empty;

        private static DateTime? DateOf(Dictionary<string, object> item, string key) =>
            item.TryGetValue(key, out var v) && v is string s && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
                ? at
                : (DateTime?)null;
    }
}
