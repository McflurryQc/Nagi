using System;
using System.IO;
using System.Windows.Threading;

namespace Nagi.Core
{
    // Picks up edits made to settings.json outside Nagi, so a change applies without restarting Playnite.
    public sealed class SettingsWatcher : IDisposable
    {
        private readonly FileSystemWatcher watcher;
        private readonly DispatcherTimer settle;

        public SettingsWatcher(string filePath, SettingsStore store, Dispatcher dispatcher)
        {
            // Editors save in several steps (truncate, write, rename), so reload once the file has been quiet briefly.
            settle = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (s, e) =>
            {
                ((DispatcherTimer)s).Stop();
                store.Reload();
            }, dispatcher);
            settle.Stop();

            Directory.CreateDirectory(Path.GetDirectoryName(filePath));
            watcher = new FileSystemWatcher(Path.GetDirectoryName(filePath), Path.GetFileName(filePath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size
            };
            FileSystemEventHandler restart = (s, e) => dispatcher.BeginInvoke(new Action(() =>
            {
                settle.Stop();
                settle.Start();
            }));
            watcher.Changed += restart;
            watcher.Created += restart;
            watcher.Renamed += (s, e) => restart(s, e);
            watcher.EnableRaisingEvents = true;
        }

        public void Dispose()
        {
            watcher.Dispose();
            settle.Stop();
        }
    }
}
