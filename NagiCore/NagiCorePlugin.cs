using System;
using System.IO;
using System.Windows;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Plugins;

namespace Nagi.Core
{
    public class NagiCorePlugin : GenericPlugin
    {
        public static readonly Guid PluginId = Guid.Parse("9b9f6bd5-3100-4149-837e-981c786bdd10");

        private readonly bool active;
        private SettingsWatcher settingsWatcher;

        public override Guid Id => PluginId;

        public static string DataDir { get; private set; }

        public static SettingsStore Settings { get; private set; }

        public NagiCorePlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = false };
            active = NagiActivation.IsActive(api.ApplicationInfo.Mode, ReadFullscreenTheme(api));
            if (active) Start(api);
        }

        private void Start(IPlayniteAPI api)
        {
            NagiLog.StartSession(GetType().Assembly.GetName().Version.ToString(3));
            DataDir = GetPluginUserDataPath();
            Directory.CreateDirectory(DataDir);
            NagiLog.Info("Data folder: " + DataDir);

            var settingsFile = Path.Combine(DataDir, "settings.json");
            Settings = new SettingsStore(settingsFile);
            Settings.Load();

            var app = Application.Current;
            if (app == null) return;

            var paletteFolder = Path.Combine(api.Paths.ConfigurationPath, "Themes", "Fullscreen", NagiActivation.ThemeId, "Palettes");
            var palettes = Palette.LoadFolder(paletteFolder);
            NagiLog.Info($"{palettes.Count} palettes in {paletteFolder}");

            app.Dispatcher.Invoke(() =>
            {
                var appearance = new AppearancePublisher(app.Resources, palettes);
                app.Resources["NagiCoreNoticeVisibility"] = Visibility.Collapsed;
                Publish(appearance);
                Settings.Changed += (s, e) => Publish(appearance);
                settingsWatcher = new SettingsWatcher(settingsFile, Settings, app.Dispatcher);
            });
        }

        private static void Publish(AppearancePublisher appearance)
        {
            var settings = Settings.Current;
            var palette = appearance.Apply(settings);
            NagiLog.Info($"Appearance: palette {palette?.Id ?? "none"} (asked {settings.Palette}), accent {(settings.Accent.Length > 0 ? settings.Accent : "from palette")}, corners {settings.Corners}");
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            if (!active) return;
            settingsWatcher?.Dispose();
            NagiLog.Info("Nagi Core stopped");
        }

        private static string ReadFullscreenTheme(IPlayniteAPI api)
        {
            try { return api.ApplicationSettings.FullscreenTheme; }
            catch (Exception) { return null; }
        }
    }
}
