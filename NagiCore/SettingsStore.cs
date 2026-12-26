using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    // The signed-in profile's settings file, plus the PC's file for what every profile shares (the keys and the update check).
    // Without a shared file, everything is kept in the one file.
    public class SettingsStore : ISettingsSource
    {
        private static readonly PropertyInfo[] Properties = typeof(NagiSettings)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite)
            .ToArray();

        private static readonly PropertyInfo[] SharedProperties = Properties
            .Where(p => p.Name == nameof(NagiSettings.SteamGridDbKey) || p.Name == nameof(NagiSettings.GgDealsKey) || p.Name == nameof(NagiSettings.IsThereAnyDealKey)
                || p.Name == nameof(NagiSettings.CheckForUpdates))
            .ToArray();

        private readonly string sharedPath;
        private readonly Action<string, Exception> onError;
        private string filePath;
        private string savedText;
        private string savedSharedText;

        public NagiSettings Current { get; private set; } = new NagiSettings();

        object ISettingsSource.Values => Current;

        void ISettingsSource.Update(SettingRow row, object value) => Update(s => row.Write(s, value));

        public event EventHandler Changed;

        public SettingsStore(string filePath, Action<string, Exception> onError = null, string sharedPath = null)
        {
            this.filePath = filePath;
            this.sharedPath = sharedPath;
            this.onError = onError ?? NagiLog.Error;
        }

        public string FilePath => filePath;

        private PropertyInfo[] OwnProperties => sharedPath == null ? Properties : Properties.Except(SharedProperties).ToArray();

        public void Load()
        {
            Current = Read();
            savedText = Serialize(Current, OwnProperties);
            savedSharedText = sharedPath == null ? null : Serialize(Current, SharedProperties);
        }

        // Another profile signed in: its file from now on, applied at once.
        internal event Action ProfileChanging;
        public void SwitchTo(string profilePath)
        {
            if (filePath != profilePath) ProfileChanging?.Invoke();
            filePath = profilePath;
            var before = Serialize(Current, Properties);
            Load();
            if (Serialize(Current, Properties) != before) Changed?.Invoke(this, EventArgs.Empty);
        }

        public bool Reload()
        {
            var settings = Read();
            if (Serialize(settings, Properties) == Serialize(Current, Properties)) return false;

            Current = settings;
            savedText = Serialize(settings, OwnProperties);
            savedSharedText = sharedPath == null ? null : Serialize(settings, SharedProperties);
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        public void Update(Action<NagiSettings> change)
        {
            var settings = Current.Clone();
            change(settings);
            Normalize(settings);
            if (Serialize(settings, Properties) == Serialize(Current, Properties)) return;

            Current = settings;
            savedText = Save(filePath, Serialize(settings, OwnProperties), savedText);
            if (sharedPath != null) savedSharedText = Save(sharedPath, Serialize(settings, SharedProperties), savedSharedText);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        internal bool SaveNewProfile(NagiSettings draft)
        {
            var settings = draft.Clone();
            Normalize(settings);
            var text = Serialize(settings, Properties.Except(SharedProperties).ToArray());
            return Save(filePath, text, null) == text;
        }

        internal bool SaveAppearance(string palette, string wallpaper) => SaveProfileSettings(settings =>
        {
            settings.Palette = palette;
            settings.Wallpaper = wallpaper;
        });

        private static bool IncludesGame(string list, Guid game) => game != Guid.Empty && !string.IsNullOrEmpty(list) &&
            list.Split(',').Contains(game.ToString("N"), StringComparer.OrdinalIgnoreCase);

        internal bool NeverPause(Guid game) => IncludesGame(Current.GuidePauseExceptions, game);
        internal bool LiveGuide(Guid game) => Current.InGameGuide && IncludesGame(Current.LiveGuideGames, game);
        internal bool CanUseGuide(Guid game) => Current.InGameGuide &&
            (LiveGuide(game) || Current.PauseOnGuide && !NeverPause(game));

        internal bool TogglePauseException(Guid game) => ToggleGame(game, Current.GuidePauseExceptions,
            (settings, value) => settings.GuidePauseExceptions = value);

        internal bool ToggleLiveGuide(Guid game) => ToggleGame(game, Current.LiveGuideGames,
            (settings, value) => settings.LiveGuideGames = value);

        private bool ToggleGame(Guid game, string list, Action<NagiSettings, string> write)
        {
            if (game == Guid.Empty) return false;
            var ids = new HashSet<string>((list ?? "").Split(new[] { ',' },
                StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
            var id = game.ToString("N");
            if (!ids.Remove(id)) ids.Add(id);
            return SaveProfileSettings(s => write(s, string.Join(",", ids)));
        }

        internal bool SaveGuide(GuidePreset preset, string custom) => SaveProfileSettings(settings =>
        {
            settings.GuidePreset = preset;
            settings.CustomGuide = custom;
        });

        internal bool SaveSoundPack(string id) => SaveProfileSettings(settings => settings.SoundPack = id);

        internal bool SaveFirstRunPreferences(NagiSettings draft) => SaveProfileSettings(settings =>
        {
            settings.FullScreenGameArt = draft.FullScreenGameArt;
            settings.Motion = draft.Motion;
            settings.CoverSize = draft.CoverSize;
            settings.InterfaceSounds = draft.InterfaceSounds;
            settings.PerformanceMode = draft.PerformanceMode;
            settings.IdleScreenAfter = draft.IdleScreenAfter;
            settings.DefaultShelf = draft.DefaultShelf;
            settings.SectionLabels = draft.SectionLabels;
            settings.TrailerPreviewLocation = draft.TrailerPreviewLocation;
            settings.ShowButtonHints = draft.ShowButtonHints;
            settings.ButtonStyle = draft.ButtonStyle;
            settings.StartupSound = draft.StartupSound;
        });

        private bool SaveProfileSettings(Action<NagiSettings> change)
        {
            var settings = Current.Clone();
            change(settings);
            Normalize(settings);
            var properties = OwnProperties;
            var text = Serialize(settings, properties);
            savedText = Save(filePath, text, savedText);
            if (text != savedText) return false;

            if (text != Serialize(Current, properties))
            {
                Current = settings;
                Changed?.Invoke(this, EventArgs.Empty);
            }
            return true;
        }

        private NagiSettings Read()
        {
            var settings = new NagiSettings();
            ReadInto(settings, filePath, OwnProperties);
            if (sharedPath != null) ReadInto(settings, sharedPath, SharedProperties);
            Normalize(settings);
            return settings;
        }

        private void ReadInto(NagiSettings settings, string path, PropertyInfo[] properties)
        {
            if (!File.Exists(path)) return;

            Dictionary<string, object> values;
            try
            {
                values = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                onError("Settings could not be read, using defaults", e);
                return;
            }

            if (values == null) return;
            // Older profiles used the Steam message preference for both services.
            if (!values.ContainsKey(nameof(NagiSettings.DiscordMessagePopUps)) &&
                values.TryGetValue(nameof(NagiSettings.FriendMessagePopUps), out var popUps))
                values[nameof(NagiSettings.DiscordMessagePopUps)] = popUps;

            if (properties.Any(p => p.Name == nameof(NagiSettings.TrailerPreviewLocation)) &&
                (!values.TryGetValue(nameof(NagiSettings.TrailerPreviewLocation), out var location) ||
                    !TryConvert(location, typeof(TrailerAutoplay), out _)) &&
                values.TryGetValue("AutoplayTrailerPreviews", out var legacy) && legacy is bool enabled)
            {
                settings.TrailerPreviewLocation = enabled ? TrailerAutoplay.GameInfo : TrailerAutoplay.Never;
            }

            foreach (var property in properties)
            {
                if (!values.TryGetValue(property.Name, out var raw)) continue;
                if (TryConvert(raw, property.PropertyType, out var value))
                {
                    property.SetValue(settings, value);
                }
                else
                {
                    onError($"Setting {property.Name} has an invalid value \"{raw}\", using the default", null);
                }
            }
        }

        private string Save(string path, string text, string saved)
        {
            if (text == saved) return saved;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                ProfileFile.Write(path, text, File.Replace);
                return text;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                onError("Settings could not be saved", e);
                return saved;
            }
        }

        private static void Normalize(NagiSettings settings)
        {
            settings.Corners = Math.Max(NagiSettings.MinCorners, Math.Min(NagiSettings.MaxCorners, settings.Corners));
            settings.WallpaperBlur = Math.Max(0, Math.Min(100, settings.WallpaperBlur));
            settings.GameArtBlur = Math.Max(0, Math.Min(100, settings.GameArtBlur));
            settings.GameMusicVolume = Math.Max(0, Math.Min(100, settings.GameMusicVolume));
            settings.SoundPack = DeckThemesAudio.SelectionId(settings.SoundPack);
            settings.Palette = string.IsNullOrWhiteSpace(settings.Palette) ? Palette.DefaultId : settings.Palette.Trim();
            settings.Accent = settings.Accent?.Trim() ?? "";
            settings.Wallpaper = settings.Wallpaper ?? "";
            settings.SteamGridDbKey = settings.SteamGridDbKey?.Trim() ?? "";
            settings.GgDealsKey = settings.GgDealsKey?.Trim() ?? "";
            settings.IsThereAnyDealKey = settings.IsThereAnyDealKey?.Trim() ?? "";
            settings.DefaultShelf = string.IsNullOrWhiteSpace(settings.DefaultShelf) ? new NagiSettings().DefaultShelf : settings.DefaultShelf.Trim();
        }

        private static bool TryConvert(object raw, Type type, out object value)
        {
            value = null;
            if (type == typeof(string))
            {
                value = raw as string;
                return value != null;
            }

            if (type == typeof(bool))
            {
                if (!(raw is bool)) return false;
                value = raw;
                return true;
            }

            if (type == typeof(int))
            {
                if (raw is int || raw is long || raw is decimal || raw is double)
                {
                    var number = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                    if (number < int.MinValue || number > int.MaxValue) return false;
                    value = (int)Math.Round(number);
                    return true;
                }

                return false;
            }

            if (type.IsEnum && raw is string name && Enum.GetNames(type).Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                value = Enum.Parse(type, name, true);
                return true;
            }

            return false;
        }

        private static string Serialize(NagiSettings settings, PropertyInfo[] properties)
        {
            var serializer = new JavaScriptSerializer();
            var lines = properties.Select(p =>
            {
                var value = p.GetValue(settings);
                var json = p.PropertyType.IsEnum ? serializer.Serialize(value.ToString()) : serializer.Serialize(value);
                return "  " + serializer.Serialize(p.Name) + ": " + json;
            });
            return "{" + Environment.NewLine + string.Join("," + Environment.NewLine, lines) + Environment.NewLine + "}" + Environment.NewLine;
        }
    }
}
