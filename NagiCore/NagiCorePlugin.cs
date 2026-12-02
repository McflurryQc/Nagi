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

        public override Guid Id => PluginId;

        public static string DataDir { get; private set; }

        public NagiCorePlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = false };
            active = NagiActivation.IsActive(api.ApplicationInfo.Mode, ReadFullscreenTheme(api));
            if (active) PublishCorePresent();
        }

        private static void PublishCorePresent()
        {
            var app = Application.Current;
            if (app == null) return;
            app.Dispatcher.Invoke(() => app.Resources["NagiCoreNoticeVisibility"] = Visibility.Collapsed);
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            if (!active) return;
            NagiLog.StartSession(GetType().Assembly.GetName().Version.ToString(3));
            DataDir = GetPluginUserDataPath();
            Directory.CreateDirectory(DataDir);
            NagiLog.Info("Data folder: " + DataDir);
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            if (active) NagiLog.Info("Nagi Core stopped");
        }

        private static string ReadFullscreenTheme(IPlayniteAPI api)
        {
            try { return api.ApplicationSettings.FullscreenTheme; }
            catch (Exception) { return null; }
        }
    }
}
