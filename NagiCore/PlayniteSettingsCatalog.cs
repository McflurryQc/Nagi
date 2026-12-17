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
            new SettingOption("None", "NagiCoreTextDoNothing"), new SettingOption("Restore", "NagiCoreTextShowPlaynite"),
            new SettingOption("RestoreOnlyFromUI", "NagiCoreTextShowForGamesLaunchedHere"), new SettingOption("Exit", "NagiCoreTextExitPlaynite")
        };
        private static readonly SettingOption[] BackupTimes =
        {
            new SettingOption("OnceADay", "NagiCoreTextOnceADay"), new SettingOption("OnceAWeek", "NagiCoreTextOnceAWeek")
        };
        private static readonly SettingOption[] UpdateTimes = BackupTimes.Concat(new[]
        {
            new SettingOption("OnEveryStartup", "NagiCoreTextEveryStartup"), new SettingOption("Manually", "NagiCoreTextManually")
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
            if (!source.CanSave) return new SettingsModel(new SettingsGroup[0], "NagiCoreTextPlayniteSettings");
            var groups = new[]
            {
                Group("NagiCoreTextGeneral",
                    Languages("NagiCoreTextLanguage", "NagiCoreTextPlayniteLanguageDescription"),
                    Boot("NagiCoreTextStartWithWindows", "NagiCoreTextPlayniteStartWithWindowsDescription"),
                    Switch("NagiCoreTextOpenInFullscreen", "NagiCoreTextPlayniteOpenInFullscreenDescription", "StartInFullscreen", restart: true),
                    EnumChoice("NagiCoreTextAfterAGameCloses", "NagiCoreTextPlayniteAfterAGameClosesDescription", "AfterGameClose", AfterClose),
                    EnumChoice("NagiCoreTextCheckForPlayniteUpdates", "NagiCoreTextPlayniteCheckForPlayniteUpdatesDescription", "CheckForProgramUpdates", UpdateTimes),
                    EnumChoice("NagiCoreTextCheckForAddOnUpdates", "NagiCoreTextPlayniteCheckForAddOnUpdatesDescription", "CheckForAddonUpdates", UpdateTimes),
                    EnumChoice("NagiCoreTextCheckForLibraryUpdates", "NagiCoreTextPlayniteCheckForLibraryUpdatesDescription", "CheckForLibraryUpdates", UpdateTimes)),
                Group("NagiCoreTextDisplay",
                    Screens("NagiCoreTextScreen", "NagiCoreTextPlayniteScreenDescription"),
                    Switch("NagiCoreTextHideTheMousePointer", "NagiCoreTextPlayniteHideTheMousePointerDescription", "Fullscreen.HideMouserCursor"),
                    Switch("NagiCoreTextMinimizeWhenAGameStarts", "NagiCoreTextPlayniteMinimizeWhenAGameStartsDescription", "Fullscreen.MinimizeAfterGameStartup")),
                Group("NagiCoreTextAudio",
                    Volume("NagiCoreTextInterfaceSoundVolume", "NagiCoreTextPlayniteInterfaceSoundsDescription", "Fullscreen.InterfaceVolume"),
                    Volume("NagiCoreTextBackgroundMusicVolume", "NagiCoreTextPlayniteBackgroundMusicDescription", "Fullscreen.BackgroundVolume"),
                    Switch("NagiCoreTextQuietInTheBackground", "NagiCoreTextPlayniteQuietInTheBackgroundDescription", "Fullscreen.MuteInBackground")),
                Group("NagiCoreTextController",
                    Switch("NagiCoreTextGuideBringsPlayniteUp", "NagiCoreTextPlayniteGuideBringsPlayniteUpDescription", "Fullscreen.GuideButtonFocus"),
                    Switch("NagiCoreTextOnlyWhenNoGameRuns", "NagiCoreTextPlayniteOnlyWhenNoGameRunsDescription", "Fullscreen.GuideButtonFocusOnlyWhenNoGameRunning", parent: "Fullscreen.GuideButtonFocus"),
                    Switch("NagiCoreTextGuideOpensFullscreenFromDesktopMode", "NagiCoreTextPlayniteGuideOpensFullscreenFromDesktopModeDescription", "GuideControllerButtonSwitchesFullscreen")),
                Group("NagiCoreTextLibrary",
                    Switch("NagiCoreTextDownloadMetadataOnImport", "NagiCoreTextPlayniteDownloadMetadataOnImportDescription", "DownloadMetadataOnImport"),
                    Switch("NagiCoreTextMeasureInstallSizesOnUpdate", "NagiCoreTextPlayniteMeasureInstallSizesOnUpdateDescription", "ScanLibInstallSizeOnLibUpdate"),
                    Switch("NagiCoreTextAutomaticBackups", "NagiCoreTextPlayniteAutomaticBackupsDescription", "AutoBackupEnabled"),
                    EnumChoice("NagiCoreTextBackupFrequency", "NagiCoreTextPlayniteBackupFrequencyDescription", "AutoBackupFrequency", BackupTimes, parent: "AutoBackupEnabled"))
            };
            foreach (var group in groups) group.RefreshVisibility();
            return new SettingsModel(groups.Where(g => g.Rows.Count > 0).ToList(), "NagiCoreTextPlayniteSettings");
        }

        private static SettingsGroup Group(string key, params SettingRow[] rows) =>
            new SettingsGroup(key, rows.Where(r => r != null).ToArray());

        private SettingRow Switch(string label, string description, string key, bool restart = false, string parent = null) =>
            Row<bool>(label, description, key, null, restart, parent);

        private SettingRow Boot(string label, string description) =>
            source.CanRegister ? Switch(label, description, "StartOnBoot") : null;

        private SettingRow Languages(string label, string description)
        {
            const string key = "Language";
            if (source.TypeOf(key) != typeof(string)) return null;
            return SettingRow.ForSource(label, description, RowKind.Choice, source,
                s =>
                {
                    var language = s.Read<string>(key);
                    return string.Equals(language, "en_US", StringComparison.OrdinalIgnoreCase) ? "english" : language;
                }, (s, v) => s.Write(key, v), languages, true);
        }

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
            var options = new[] { 0, 25, 50, 75, 100 }.Select(p => new SettingOption(p / 100.0, p == 0 ? "NagiCoreTextOff" : null,
                () => p == 0 ? Words.Say("NagiCoreTextOff") : Words.Say("NagiCoreTextPercent", p))).ToArray();
            var row = Row<double>(label, description, key, options);
            if (row != null) row.UnlistedLabel = v => Words.Say("NagiCoreTextPercent", Math.Round((double)v * 100));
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
            var options = new[] { new SettingOption(-1, "NagiCoreTextMainDisplay") }.Concat(Enumerable.Range(0, displays)
                .Select(i => new SettingOption(i, null, () => Words.Say("NagiCoreTextDisplay0", i + 1)))).ToArray();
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
