using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Nagi.Core
{
    internal sealed class PlayniteSettingsCatalog
    {
        private readonly PlayniteSettingsSource source;
        private readonly SettingOption[] languages;
        private readonly int displays;
        private static readonly SettingOption[] AfterClose =
        {
            new SettingOption("None", "Do nothing"), new SettingOption("Restore", "Show Playnite"),
            new SettingOption("RestoreOnlyFromUI", "Show for games launched here"), new SettingOption("Exit", "Exit Playnite")
        };
        private static readonly SettingOption[] BackupTimes =
        {
            new SettingOption("OnceADay", "Once a day"), new SettingOption("OnceAWeek", "Once a week")
        };
        private static readonly SettingOption[] UpdateTimes = BackupTimes.Concat(new[]
        {
            new SettingOption("OnEveryStartup", "Every startup"), new SettingOption("Manually", "Manually")
        }).ToArray();

        internal PlayniteSettingsCatalog(PlayniteSettingsSource source, IEnumerable<string> languageFiles, int displays)
        {
            this.source = source;
            this.displays = displays;
            // English is built into Playnite and has no file in Localization.
            languages = languageFiles.Select(Path.GetFileNameWithoutExtension).Concat(new[] { "english" })
                .Distinct(StringComparer.OrdinalIgnoreCase).Select(Language).Where(o => o != null).OrderBy(o => o.Label).ToArray();
        }

        internal static PlayniteSettingsCatalog Installed(PlayniteSettingsSource source)
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Localization");
            return new PlayniteSettingsCatalog(source, Directory.Exists(path) ? Directory.GetFiles(path, "*.xaml") : new string[0],
                Screen.AllScreens.Length);
        }

        private static SettingOption Language(string file)
        {
            var id = Path.GetFileNameWithoutExtension(file);
            try
            {
                var culture = CultureInfo.GetCultureInfo(id == "english" ? "en" : id.Replace('_', '-'));
                var name = culture.NativeName;
                name = culture.TextInfo.ToUpper(name.Substring(0, 1)) + name.Substring(1);
                return new SettingOption(id, name, () => name);
            }
            catch (CultureNotFoundException) { return null; }
        }

        internal SettingsModel Build()
        {
            if (!source.CanSave) return new SettingsModel(new SettingsGroup[0], "Playnite settings");
            var groups = new[]
            {
                Group("General",
                    Languages("Language", "Choose the language Playnite uses."),
                    Boot("Start with Windows", "Launch Playnite when you sign in to Windows."),
                    Switch("Open in fullscreen", "Start Playnite in fullscreen mode.", "StartInFullscreen", restart: true),
                    EnumChoice("After a game closes", "Choose what Playnite does when you leave a game.", "AfterGameClose", AfterClose),
                    EnumChoice("Check for Playnite updates", "How often Playnite checks for a new version.", "CheckForProgramUpdates", UpdateTimes),
                    EnumChoice("Check for add-on updates", "How often Playnite checks installed add-ons for updates.", "CheckForAddonUpdates", UpdateTimes),
                    EnumChoice("Check for library updates", "How often Playnite refreshes your libraries.", "CheckForLibraryUpdates", UpdateTimes)),
                Group("Display",
                    Screens("Screen", "Choose the display for fullscreen mode."),
                    Switch("Hide the mouse pointer", "Hide the pointer while browsing in fullscreen.", "Fullscreen.HideMouserCursor"),
                    Switch("Minimize when a game starts", "Minimize Playnite while your game opens.", "Fullscreen.MinimizeAfterGameStartup")),
                Group("Audio",
                    Volume("Interface sounds", "Set the volume of Playnite’s interface sounds.", "Fullscreen.InterfaceVolume"),
                    Volume("Background music", "Set the volume of Playnite’s background music.", "Fullscreen.BackgroundVolume"),
                    Switch("Quiet in the background", "Mute Playnite when another window is active.", "Fullscreen.MuteInBackground")),
                Group("Controller",
                    Switch("Guide brings Playnite up", "Bring Playnite to the front with the Guide button.", "Fullscreen.GuideButtonFocus"),
                    Switch("Only when no game runs", "Ignore Guide while a game is running.", "Fullscreen.GuideButtonFocusOnlyWhenNoGameRunning", parent: "Fullscreen.GuideButtonFocus"),
                    Switch("Guide opens fullscreen from desktop mode", "Switch from desktop to fullscreen with Guide.", "GuideControllerButtonSwitchesFullscreen")),
                Group("Library",
                    Switch("Download metadata on import", "Fetch game details when importing games.", "DownloadMetadataOnImport"),
                    Switch("Measure install sizes on update", "Measure installed games when refreshing libraries.", "ScanLibInstallSizeOnLibUpdate"),
                    Switch("Automatic backups", "Back up your Playnite data automatically.", "AutoBackupEnabled"),
                    EnumChoice("Backup frequency", "Choose how often Playnite creates a backup.", "AutoBackupFrequency", BackupTimes, parent: "AutoBackupEnabled"))
            };
            foreach (var group in groups) group.RefreshVisibility();
            return new SettingsModel(groups.Where(g => g.Rows.Count > 0).ToList(), "Playnite settings");
        }

        private static SettingsGroup Group(string key, params SettingRow[] rows) =>
            new SettingsGroup(key, rows.Where(r => r != null).ToArray());

        private SettingRow Switch(string label, string description, string key, bool restart = false, string parent = null) =>
            Row<bool>(label, description, key, null, restart, parent);

        private SettingRow Boot(string label, string description) =>
            source.CanRegister ? Switch(label, description, "StartOnBoot") : null;

        private SettingRow Languages(string label, string description) =>
            Row<string>(label, description, "Language", languages, true);

        private SettingRow EnumChoice(string label, string description, string key, SettingOption[] labels, string parent = null)
        {
            var type = source.TypeOf(key);
            if (type?.IsEnum != true) return null;
            var options = Enum.GetNames(type).Select(name => labels.FirstOrDefault(o => Equals(o.Value, name)))
                .Where(o => o != null).ToArray();
            return Row<string>(label, description, key, options, parent: parent);
        }

        private SettingRow Volume(string label, string description, string key)
        {
            var options = new[] { 0, 25, 50, 75, 100 }.Select(p => new SettingOption(p / 100.0, p == 0 ? "Off" : null,
                () => p == 0 ? Words.Say("Off") : Words.Say("{0}%", p))).ToArray();
            var row = Row<double>(label, description, key, options);
            if (row != null) row.UnlistedLabel = v => Words.Say("{0}%", Math.Round((double)v * 100));
            return row;
        }

        private SettingRow Row<T>(string label, string description, string key, SettingOption[] options,
            bool restart = false, string parent = null)
        {
            var type = source.TypeOf(key);
            if (type == null || options?.Length == 0 || parent != null && source.TypeOf(parent) != typeof(bool)) return null;
            if (type != typeof(T) && !(type.IsEnum && typeof(T) == typeof(string)) &&
                !(type == typeof(float) && typeof(T) == typeof(double))) return null;
            var row = SettingRow.ForSource(label, description, options == null ? RowKind.Switch : RowKind.Choice, source,
                s => s.Read<T>(key), (s, v) => s.Write(key, v), options, restart);
            if (parent != null) row.Visible = () => source.Read<bool>(parent);
            return row;
        }

        private SettingRow Screens(string label, string description)
        {
            const string primary = "Fullscreen.UsePrimaryDisplay";
            const string monitor = "Fullscreen.Monitor";
            if (source.TypeOf(primary) != typeof(bool) || source.TypeOf(monitor) != typeof(int)) return null;
            var options = new[] { new SettingOption(-1, "Main display") }.Concat(Enumerable.Range(0, displays)
                .Select(i => new SettingOption(i, null, () => Words.Say("Display {0}", i + 1)))).ToArray();
            return SettingRow.ForSource(label, description, RowKind.Choice, source,
                s => s.Read<bool>(primary) ? -1 : s.Read<int>(monitor), (s, v) =>
                {
                    var index = (int)v;
                    if (index >= 0) s.Write(monitor, index);
                    s.Write(primary, index < 0);
                }, options, true);
        }
    }
}
