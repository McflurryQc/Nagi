using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Playnite.SDK;

namespace Nagi.Core
{
    // Asks GitHub for the newest Nagi, offers it, downloads both packages and schedules them with Playnite so one
    // restart installs them; the release page is the way out whenever that cannot be done.
    internal sealed class Updater
    {
        private enum Phase { Idle, Checking, UpToDate, Available, Scheduled, Failed }

        private const string NotificationId = "NagiUpdateAvailable";
        private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(10);

        private readonly IPlayniteAPI api;
        private readonly Dispatcher dispatcher;
        private readonly Version installed;
        private readonly string downloads;
        private readonly UpdateCheckState state;
        private readonly Func<bool> automatic;
        private readonly HttpClient http;
        private Phase phase;
        private Release found;
        private Release scheduled;

        public Updater(IPlayniteAPI api, Dispatcher dispatcher, string dataDir, Version installed, Func<bool> automatic)
        {
            this.api = api;
            this.dispatcher = dispatcher;
            this.installed = new Version(installed.Major, installed.Minor, Math.Max(0, installed.Build));
            this.automatic = automatic;
            downloads = Path.Combine(dataDir, "Update");
            state = new UpdateCheckState(Path.Combine(dataDir, "update-check.json"));
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Nagi/" + UpdateCheck.Text(installed));
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        }

        public event Action Changed;

        public string Status
        {
            get
            {
                switch (phase)
                {
                    case Phase.Checking: return "NagiCoreTextCheckingForUpdates";
                    case Phase.UpToDate: return "NagiCoreTextUpToDate";
                    case Phase.Available: return Words.Say("NagiCoreTextVersion0Available", found.VersionText);
                    case Phase.Scheduled: return Words.Say("NagiCoreTextVersion0InstallsAtRestart", scheduled.VersionText);
                    case Phase.Failed: return "NagiCoreTextCouldntCheckForUpdates";
                    default: return "";
                }
            }
        }

        // Once Home is ready: clears what earlier updates left behind, then checks if a day has passed.
        public void StartLater()
        {
            RemoveInstalledDownloads();
            var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = StartDelay };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                if (!automatic()) return;
                if (!state.IsDue(DateTime.UtcNow))
                {
                    NagiLog.Info("Updates: checked " + state.LastChecked?.ToString("u") + ", not due");
                    return;
                }
                Check(manual: false);
            };
            timer.Start();
        }

        // A on Check for updates.
        public void CheckNow()
        {
            if (phase == Phase.Checking) return;
            Check(manual: true);
        }

        private async void Check(bool manual)
        {
            Show(Phase.Checking);
            var release = await Task.Run(() => Fetch());
            state.Checked(DateTime.UtcNow);
            if (release == null)
            {
                Show(Phase.Failed);
                return;
            }

            NagiLog.Info($"Updates: newest release {release.VersionText}, installed {UpdateCheck.Text(installed)}");
            if (scheduled != null && release.Version <= scheduled.Version)
            {
                Show(Phase.Scheduled);
                if (manual) AskRestart(scheduled);
                return;
            }

            if (!UpdateCheck.IsNewer(release, installed))
            {
                Show(Phase.UpToDate);
                return;
            }

            found = release;
            Show(Phase.Available);
            if (manual) Offer(release);
            else if (state.ShouldTell(release.Version)) Notify(release);
        }

        private async Task<Release> Fetch()
        {
            try
            {
                using (var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
                using (var response = await http.GetAsync(UpdateCheck.LatestReleaseUrl, cancel.Token).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        NagiLog.Info("Updates: GitHub answered " + (int)response.StatusCode);
                        return null;
                    }
                    var release = UpdateCheck.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                    if (release == null) NagiLog.Info("Updates: GitHub's answer has no usable release");
                    return release;
                }
            }
            catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException || e is WebException)
            {
                NagiLog.Info("Updates: GitHub could not be reached: " + e.GetBaseException().Message);
                return null;
            }
        }

        // The automatic check never interrupts: the update waits in Playnite's notifications (the top bar's bell), and
        // choosing it opens the same dialog as Check for updates.
        private void Notify(Release release)
        {
            state.Tell(release.Version);
            api.Notifications.Remove(NotificationId);
            api.Notifications.Add(new NotificationMessage(NotificationId,
                Words.Say("NagiCoreTextNagi0IsAvailableSelectToUpdate", release.VersionText), NotificationType.Info,
                () => dispatcher.BeginInvoke(new Action(() =>
                {
                    if (scheduled != null) AskRestart(scheduled);
                    else Offer(release);
                }))));
            NagiLog.Info("Updates: " + release.VersionText + " added to notifications");
        }

        private void Offer(Release release)
        {
            api.Notifications.Remove(NotificationId);
            var later = new MessageBoxOption(Words.Say("NagiCoreTextLater"), true, true);
            var update = new MessageBoxOption(Words.Say("NagiCoreTextUpdateNow"));
            var text = Words.Say("NagiCoreTextNagi0IsAvailableYouHave1", release.VersionText, UpdateCheck.Text(installed));
            var notes = UpdateCheck.PlainNotes(release.Notes);
            if (notes.Length > 0) text += Environment.NewLine + Environment.NewLine + notes;
            var answer = api.Dialogs.ShowMessage(text, Words.Say("NagiCoreTextUpdateAvailable"), MessageBoxImage.None,
                new List<MessageBoxOption> { later, update });
            state.Tell(release.Version);
            if (answer != update)
            {
                NagiLog.Info("Updates: " + release.VersionText + " left for later");
                return;
            }

            Install(release);
        }

        private void Install(Release release)
        {
            var installer = PlayniteInstaller.Find();
            var packages = UpdateCheck.Packages(release, NagiActivation.ThemeId);
            if (installer == null || packages == null)
            {
                if (packages == null) NagiLog.Info("Updates: release " + release.VersionText + " lacks a package or its checksum");
                Failed(release);
                return;
            }

            var folder = Path.Combine(downloads, release.VersionText);
            var files = packages.Select(p => new KeyValuePair<UpdatePackage, string>(p, Path.Combine(folder, p.Asset.Name))).ToList();
            var outcome = Download(release, files, folder);
            if (outcome == null)
            {
                NagiLog.Info("Updates: download cancelled");
                RemoveFolder(folder);
                return;
            }

            if (outcome == false)
            {
                RemoveFolder(folder);
                Failed(release);
                return;
            }

            try
            {
                UpdateInstall.Schedule(installer, files);
            }
            catch (Exception e)
            {
                NagiLog.Error("Updates: Playnite did not accept " + release.VersionText, e);
                RemoveFolder(folder);
                Failed(release);
                return;
            }

            NagiLog.Info("Updates: " + release.VersionText + " scheduled with Playnite");
            scheduled = release;
            Show(Phase.Scheduled);
            AskRestart(release);
        }

        // True when both files arrived and match their checksums, false when not, null when the player cancelled.
        private bool? Download(Release release, IReadOnlyList<KeyValuePair<UpdatePackage, string>> files, string folder)
        {
            bool? outcome = false;
            var options = new GlobalProgressOptions(Words.Say("NagiCoreTextDownloadingNagi0", release.VersionText), true) { IsIndeterminate = false };
            api.Dialogs.ActivateGlobalProgress(progress =>
            {
                try
                {
                    RemoveFolder(folder);
                    Directory.CreateDirectory(folder);
                    var total = 0L;
                    var received = 0L;
                    foreach (var file in files)
                    {
                        using (var response = http.GetAsync(file.Key.Asset.Url, HttpCompletionOption.ResponseHeadersRead, progress.CancelToken).GetAwaiter().GetResult())
                        {
                            response.EnsureSuccessStatusCode();
                            total += response.Content.Headers.ContentLength ?? 0;
                            progress.ProgressMaxValue = Math.Max(total, 1);
                            using (var from = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                            using (var to = File.Create(file.Value))
                            {
                                var buffer = new byte[81920];
                                int read;
                                while ((read = from.ReadAsync(buffer, 0, buffer.Length, progress.CancelToken).GetAwaiter().GetResult()) > 0)
                                {
                                    to.Write(buffer, 0, read);
                                    received += read;
                                    progress.CurrentProgressValue = received;
                                }
                            }
                        }

                        if (!UpdateCheck.Matches(file.Value, file.Key.Asset.Sha256))
                        {
                            NagiLog.Info("Updates: " + file.Key.Asset.Name + " does not match its checksum");
                            return;
                        }
                    }

                    outcome = true;
                }
                catch (OperationCanceledException) when (progress.CancelToken.IsCancellationRequested)
                {
                    outcome = null;
                }
                catch (Exception e) when (e is HttpRequestException || e is IOException || e is UnauthorizedAccessException || e is OperationCanceledException)
                {
                    NagiLog.Info("Updates: download failed: " + e.GetBaseException().Message);
                }
            }, options);
            return outcome;
        }

        private void AskRestart(Release release)
        {
            var later = new MessageBoxOption(Words.Say("NagiCoreTextLater"), true, true);
            var restart = new MessageBoxOption(Words.Say("NagiCoreTextRestartNow"));
            var answer = api.Dialogs.ShowMessage(Words.Say("NagiCoreTextNagi0InstallsWhenPlayniteRestarts", release.VersionText),
                Words.Say("NagiCoreTextUpdateReady"), MessageBoxImage.None, new List<MessageBoxOption> { later, restart });
            if (answer != restart) return;
            NagiLog.Info("Updates: restarting Playnite to install " + release.VersionText);
            dispatcher.BeginInvoke(new Action(PlayniteMain.Restart));
        }

        private void Failed(Release release)
        {
            var close = new MessageBoxOption(Words.Say("NagiCoreTextClose"), true, true);
            var open = new MessageBoxOption(Words.Say("NagiCoreTextOpenReleasePage"));
            var answer = api.Dialogs.ShowMessage(Words.Say("NagiCoreTextNagiCouldntDownloadOrInstallTheUpdate"),
                Words.Say("NagiCoreTextCouldntUpdateNagi"), MessageBoxImage.None, new List<MessageBoxOption> { close, open });
            if (answer != open) return;
            try
            {
                Process.Start(new ProcessStartInfo(release.PageUrl) { UseShellExecute = true });
                NagiLog.Info("Updates: opened " + release.PageUrl);
            }
            catch (Exception e) when (e is Win32Exception || e is InvalidOperationException)
            {
                NagiLog.Error("Updates: could not open " + release.PageUrl, e);
            }
        }

        private void Show(Phase now)
        {
            phase = now;
            Changed?.Invoke();
        }

        // Playnite has installed a downloaded version once Nagi Core runs it (or a later one).
        private void RemoveInstalledDownloads()
        {
            try
            {
                if (!Directory.Exists(downloads)) return;
                foreach (var folder in Directory.GetDirectories(downloads))
                {
                    var version = UpdateCheck.ParseVersion(Path.GetFileName(folder));
                    if (version == null || version <= installed) RemoveFolder(folder);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Info("Updates: could not tidy " + downloads + ": " + e.Message);
            }
        }

        private static void RemoveFolder(string folder)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Info("Updates: could not remove " + folder + ": " + e.Message);
            }
        }
    }
}
