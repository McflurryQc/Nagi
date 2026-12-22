using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Nagi.Core
{
    internal static class SteamTrailerUri
    {
        public static Uri Parse(string value, params string[] extensions)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
                !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                !uri.Host.EndsWith(".steamstatic.com", StringComparison.OrdinalIgnoreCase) ||
                !Array.Exists(extensions, extension => uri.AbsolutePath.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
                return null;

            return uri.Scheme == Uri.UriSchemeHttps ? uri : new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri;
        }
    }

    internal sealed class SteamTrailerVideo : IDisposable
    {
        private const string PlayerHost = "nagi-trailer.example";
        private const string PlayerPage = "https://" + PlayerHost + "/player.html";

        private readonly Panel surface;
        private readonly WebView2CompositionControl view;
        private readonly string profileFolder;
        private bool disposed;

        public SteamTrailerVideo(Panel surface, string profileFolder)
        {
            this.surface = surface;
            this.profileFolder = profileFolder;
            view = new WebView2CompositionControl { Focusable = false, IsHitTestVisible = false };
            surface.Children.Add(view);
        }

        public event Action Opened;
        public event Action Ended;
        public event Action AudioAvailable;
        public event Action<string> Failed;

        public bool HasAudio { get; private set; }
        public TimeSpan Position { get; private set; }
        public TimeSpan? Duration { get; private set; }

        public async Task Open(Uri uri, bool preview = false)
        {
            try
            {
                var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required");
                var environment = await CoreWebView2Environment.CreateAsync(null, profileFolder, options);
                if (disposed) return;
                await view.EnsureCoreWebView2Async(environment);
                if (disposed) return;

                var browser = view.CoreWebView2;
                var folder = Path.Combine(Path.GetDirectoryName(typeof(SteamTrailerVideo).Assembly.Location), "Trailer");
                browser.SetVirtualHostNameToFolderMapping(PlayerHost, folder, CoreWebView2HostResourceAccessKind.Deny);
                browser.Settings.AreDefaultContextMenusEnabled = false;
                browser.Settings.AreDevToolsEnabled = false;
                browser.Settings.IsStatusBarEnabled = false;
                browser.NavigationStarting += (sender, args) => args.Cancel = args.Uri != PlayerPage;
                browser.NewWindowRequested += (sender, args) => args.Handled = true;
                browser.PermissionRequested += (sender, args) => args.State = CoreWebView2PermissionState.Deny;
                browser.WebMessageReceived += Receive;
                browser.ProcessFailed += (sender, args) => Failed?.Invoke(args.ProcessFailedKind.ToString());
                browser.NavigationCompleted += (sender, args) =>
                {
                    if (disposed) return;
                    if (args.IsSuccess) Send((preview ? "preview " : "open ") + uri.AbsoluteUri);
                    else Failed?.Invoke(args.WebErrorStatus.ToString());
                };
                browser.Navigate(PlayerPage);
            }
            catch (Exception exception)
            {
                if (!disposed) Failed?.Invoke(exception.GetBaseException().Message);
            }
        }

        public void Play() => Send("play");
        public void Pause() => Send("pause");
        public void SetMuted(bool muted) => Send(muted ? "mute" : "unmute");

        public void Seek(TimeSpan target)
        {
            Position = target;
            Send("seek " + target.TotalSeconds.ToString(CultureInfo.InvariantCulture));
        }

        private void Receive(object sender, CoreWebView2WebMessageReceivedEventArgs args)
        {
            if (disposed || args.Source != PlayerPage) return;
            string message;
            try { message = args.TryGetWebMessageAsString(); }
            catch (ArgumentException) { return; }
            if (message == null) return;
            if (message == "opened") Opened?.Invoke();
            else if (message == "ended") Ended?.Invoke();
            else if (message == "audio")
            {
                HasAudio = true;
                AudioAvailable?.Invoke();
            }
            else if (message.StartsWith("failed ", StringComparison.Ordinal)) Failed?.Invoke(message.Substring(7));
            else if (message.StartsWith("time ", StringComparison.Ordinal))
            {
                var times = message.Split(' ');
                if (times.Length != 3) return;
                Position = ReadTime(times[1]) ?? Position;
                Duration = ReadTime(times[2]);
            }
        }

        private static TimeSpan? ReadTime(string time) =>
            double.TryParse(time, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) &&
            seconds >= 0 && seconds < TimeSpan.MaxValue.TotalSeconds ? TimeSpan.FromSeconds(seconds) : (TimeSpan?)null;

        private void Send(string message)
        {
            if (!disposed) view.CoreWebView2?.PostWebMessageAsString(message);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            surface.Children.Remove(view);
            view.Dispose();
        }
    }
}
