using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Nagi.Core
{
    internal sealed class YouTubeTrailerPicker
    {
        private readonly GameSettingsSubmenu submenu;
        private readonly string gameName;
        private readonly Func<YouTubeTools> findTools;
        private readonly Func<bool> confirmReplace;
        private readonly Func<string, CancellationToken, Task> save;
        private readonly Action back;
        private readonly Action saved;
        private YouTubeTools tools;
        private StackPanel listing;
        private CancellationTokenSource work;
        private int visit;

        internal YouTubeTrailerPicker(GameSettingsSubmenu submenu, string gameName, Func<YouTubeTools> findTools,
            Func<bool> confirmReplace, Func<string, CancellationToken, Task> save, Action back, Action saved)
        {
            this.submenu = submenu;
            this.gameName = gameName;
            this.findTools = findTools;
            this.confirmReplace = confirmReplace;
            this.save = save;
            this.back = back;
            this.saved = saved;
            submenu.Closed += EndVisit;
        }

        internal void Show()
        {
            EndVisit();
            var caption = Words.Say("NagiCoreTextBrowseYouTubeTrailers");
            tools = findTools();
            if (tools == null)
            {
                var page = TrailerPickerLayout.Page(submenu, caption, Words.Say("NagiCoreTextYouTubeNeedsYtDlp"));
                var guide = submenu.CreateRow(Words.Say("NagiCoreTextOpenSetupGuide"), OpenSetupGuide);
                guide.Margin = new Thickness(8, 16, 8, 8);
                page.Children.Add(guide);
                listing = page;
                submenu.ShowAlternate(page, BackToMenu);
                submenu.Focus(guide);
                return;
            }

            var query = YouTubeTrailers.Query(gameName);
            listing = TrailerPickerLayout.Page(submenu, caption, Words.Say("NagiCoreTextYouTubeResultsFor", query));
            submenu.ShowAlternate(listing, BackToMenu);
            Search(query);
        }

        private async void Search(string query)
        {
            var opening = visit;
            var page = listing;
            var status = TrailerPickerLayout.Status(submenu, Words.Say("NagiCoreTextSearchingYouTube"), out var message, out var bar);
            page.Children.Add(status);
            var search = work = new CancellationTokenSource();
            YouTubeResult[] results = null;
            var cancelled = false;
            try { results = await YouTubeTrailers.Search(tools, query, search.Token); }
            catch (OperationCanceledException) when (search.IsCancellationRequested) { cancelled = true; }
            catch (Exception error) when (IsToolError(error)) { NagiLog.Error("YouTube trailer search failed", error); }
            finally { Finish(search); }

            if (cancelled || opening != visit || !submenu.IsOpen) return;
            if (results == null || results.Length == 0)
            {
                bar.Visibility = Visibility.Collapsed;
                message.Text = Words.Say(results == null ? "NagiCoreTextYouTubeSearchFailed" : "NagiCoreTextYouTubeTrailersEmpty");
                if (results != null) return;
                ButtonBase retry = null;
                retry = submenu.CreateRow(Words.Say("NagiCoreTextTryAgain"), () =>
                {
                    page.Children.Remove(status);
                    page.Children.Remove(retry);
                    Search(query);
                });
                page.Children.Add(retry);
                submenu.Focus(retry);
                return;
            }

            page.Children.Remove(status);
            var rows = new StackPanel();
            page.Children.Add(TrailerPickerLayout.List(rows));
            foreach (var result in results)
            {
                ButtonBase row = null;
                row = TrailerPickerLayout.Option(submenu, result.Thumbnail, result.Title, Details(result),
                    () => Download(result, row, confirmed: false));
                rows.Children.Add(row);
            }

            submenu.Focus(rows.Children[0]);
        }

        private static string Details(YouTubeResult result) =>
            Words.Say("NagiCoreTextYouTubeTrailerDetails", result.Channel, YouTubeTrailers.Length(result.Length));

        private async void Download(YouTubeResult result, IInputElement returnRow, bool confirmed)
        {
            if (work != null || tools == null) return;
            var opening = visit;
            if (!confirmed && !confirmReplace())
            {
                if (opening == visit && submenu.IsOpen) submenu.Focus(returnRow);
                return;
            }
            if (opening != visit || !submenu.IsOpen) return;

            var page = TrailerPickerLayout.Page(submenu, result.Title, Details(result));
            page.Children.Add(TrailerPickerLayout.Poster(result.Poster));
            page.Children.Add(TrailerPickerLayout.Status(submenu, Words.Say("NagiCoreTextDownloadingTrailer"), out var message, out var bar));
            var download = work = new CancellationTokenSource();
            var action = submenu.CreateRow(Words.Say("NagiCoreTextCancel"), () => BackToResults(download, returnRow));
            page.Children.Add(action);
            submenu.ShowAlternate(page, () => BackToResults(download, returnRow));
            submenu.Focus(action);

            var downloading = true;
            var progress = new Progress<int>(percent =>
            {
                if (!downloading) return;
                bar.IsIndeterminate = percent < 0;
                if (percent >= 0) bar.Value = percent;
                message.Text = percent < 0 ? Words.Say("NagiCoreTextFinishingTrailer")
                    : Words.Say("NagiCoreTextDownloadingTrailerPercent", percent);
            });
            var folder = Path.Combine(Path.GetTempPath(), "nagi-youtube-" + Guid.NewGuid().ToString("N"));
            try
            {
                var file = await YouTubeTrailers.Download(tools, result.Id, folder, progress, download.Token);
                downloading = false;
                bar.IsIndeterminate = true;
                message.Text = Words.Say("NagiCoreTextImportingTrailer");
                await save(file, download.Token);
                if (opening == visit && submenu.IsOpen)
                {
                    EndVisit();
                    saved();
                }
            }
            catch (OperationCanceledException) when (download.IsCancellationRequested) { }
            catch (Exception error) when (IsToolError(error))
            {
                NagiLog.Error("Could not download the YouTube trailer", error);
                downloading = false;
                if (opening == visit && submenu.IsOpen)
                {
                    bar.Visibility = Visibility.Collapsed;
                    message.Text = Words.Say("NagiCoreTextYouTubeDownloadFailed");
                    action.Content = Words.Say("NagiCoreTextTryAgain");
                    action.Command = new ActionCommand(() => Download(result, returnRow, confirmed: true));
                }
            }
            finally
            {
                Finish(download);
                DeleteFolder(folder);
            }
        }

        private void BackToResults(CancellationTokenSource download, IInputElement returnRow)
        {
            if (ReferenceEquals(work, download)) download.Cancel();
            submenu.ShowAlternate(listing, BackToMenu);
            submenu.Focus(returnRow);
        }

        private static void OpenSetupGuide()
        {
            try
            {
                Process.Start(new ProcessStartInfo(YouTubeTrailers.SetupGuide) { UseShellExecute = true })?.Dispose();
                NagiLog.Info("Opened Extra Metadata Loader's setup guide.");
            }
            catch (Exception error) when (error is Win32Exception || error is InvalidOperationException)
            {
                NagiLog.Error("Could not open Extra Metadata Loader's setup guide", error);
            }
        }

        private void BackToMenu()
        {
            EndVisit();
            back();
        }

        private void EndVisit()
        {
            visit++;
            work?.Cancel();
            listing = null;
        }

        private void Finish(CancellationTokenSource finished)
        {
            if (ReferenceEquals(work, finished)) work = null;
            finished.Dispose();
        }

        private static void DeleteFolder(string folder)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                NagiLog.Error("Could not clear the downloaded YouTube trailer", error);
            }
        }

        private static bool IsToolError(Exception error) => error is IOException || error is UnauthorizedAccessException ||
            error is InvalidDataException || error is TimeoutException || error is Win32Exception ||
            error is ArgumentException || error is InvalidOperationException || error is NotSupportedException;
    }
}
