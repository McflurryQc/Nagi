using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Nagi.Core
{
    internal sealed class SteamTrailerPicker
    {
        private readonly GameSettingsSubmenu submenu;
        private readonly StoreClient client;
        private readonly Func<string> country;
        private readonly string browserFolder;
        private readonly int appId;
        private readonly Func<int, SteamTrailerOption, bool> save;
        private readonly Action back;
        private StackPanel listing;
        private SteamTrailerVideo preview;
        private int visit;

        internal SteamTrailerPicker(GameSettingsSubmenu submenu, StoreClient client, Func<string> country, string browserFolder,
            int appId, Func<int, SteamTrailerOption, bool> save, Action back)
        {
            this.submenu = submenu;
            this.client = client;
            this.country = country;
            this.browserFolder = browserFolder;
            this.appId = appId;
            this.save = save;
            this.back = back;
            submenu.Closed += EndVisit;
        }

        internal async void Show()
        {
            var opening = ++visit;
            var page = TrailerPickerLayout.Page(submenu, Words.Say("NagiCoreTextBrowseSteamTrailers"));
            var status = TrailerPickerLayout.Status(submenu, Words.Say("NagiCoreTextSteamTrailersLoading"), out var message, out var bar);
            page.Children.Add(status);
            listing = page;
            submenu.ShowAlternate(listing, BackToMenu);
            var details = await client.Details(appId, country(), refresh: true);
            if (opening != visit || !submenu.IsOpen) return;

            var options = details?.Trailers.Where(option => option.Id > 0).ToArray();
            if (options == null || options.Length == 0)
            {
                bar.Visibility = Visibility.Collapsed;
                message.Text = Words.Say(options == null ? "NagiCoreTextSteamTrailersUnavailable" : "NagiCoreTextSteamTrailersEmpty");
                return;
            }

            page.Children.Remove(status);
            var rows = new StackPanel();
            listing.Children.Add(TrailerPickerLayout.List(rows));
            for (var index = 0; index < options.Length; index++)
            {
                var option = options[index];
                var title = string.IsNullOrWhiteSpace(option.Name) ? Words.Say("NagiCoreTextSteamTrailerNumber", index + 1) : option.Name;
                ButtonBase row = null;
                row = TrailerPickerLayout.Option(submenu, option.Thumbnail, title, null, () => Preview(option, title, row));
                rows.Children.Add(row);
            }

            submenu.Focus(rows.Children[0]);
        }

        private void Preview(SteamTrailerOption option, string title, IInputElement returnRow)
        {
            var page = TrailerPickerLayout.Page(submenu, title);
            var video = TrailerPickerLayout.Video();
            page.Children.Add(video);
            var status = TrailerPickerLayout.Status(submenu, Words.Say("NagiCoreTextLoadingTrailer"), out var feedback, out var bar);
            page.Children.Add(status);
            var use = submenu.CreateRow(Words.Say("NagiCoreTextUseSteamTrailer"), () =>
            {
                if (save(appId, option)) EndVisit();
                else
                {
                    status.Visibility = Visibility.Visible;
                    bar.Visibility = Visibility.Collapsed;
                    feedback.Text = Words.Say("NagiCoreTextSteamTrailerSaveFailed");
                }
            });
            page.Children.Add(use);
            submenu.ShowAlternate(page, () =>
            {
                StopPreview();
                submenu.ShowAlternate(listing, BackToMenu);
                submenu.Focus(returnRow);
            });
            submenu.Focus(use);

            var player = preview = new SteamTrailerVideo(video, browserFolder);
            // Above the video so its page cannot hide the thumbnail before the first frame.
            var poster = TrailerPickerLayout.Picture(option.Thumbnail, TrailerPickerLayout.VideoWidth, TrailerPickerLayout.VideoHeight);
            video.Children.Add(poster);
            player.Opened += () =>
            {
                if (!ReferenceEquals(preview, player)) return;
                status.Visibility = Visibility.Hidden;
                poster.Visibility = Visibility.Collapsed;
                player.Play();
            };
            player.Failed += reason =>
            {
                if (!ReferenceEquals(preview, player)) return;
                NagiLog.Info("Steam trailer picker: " + reason);
                bar.Visibility = Visibility.Collapsed;
                feedback.Text = Words.Say("NagiCoreTextSteamTrailerPreviewFailed");
                StopPreview();
            };
            _ = player.Open(option.Stream);
        }

        private void BackToMenu()
        {
            EndVisit();
            back();
        }

        private void EndVisit()
        {
            visit++;
            StopPreview();
            listing = null;
        }

        private void StopPreview()
        {
            preview?.Dispose();
            preview = null;
        }
    }
}
