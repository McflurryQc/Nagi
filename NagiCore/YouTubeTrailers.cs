using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    // The yt-dlp, ffmpeg and cookie file the player set up in Extra Metadata Loader.
    internal sealed class YouTubeTools
    {
        internal YouTubeTools(string ytDlp, string ffmpeg, string cookies)
        {
            YtDlp = ytDlp;
            Ffmpeg = ffmpeg;
            Cookies = cookies;
        }

        internal string YtDlp { get; }
        internal string Ffmpeg { get; }
        internal string Cookies { get; }
    }

    internal sealed class YouTubeResult
    {
        internal YouTubeResult(string id, string title, string channel, TimeSpan length)
        {
            Id = id;
            Title = title;
            Channel = channel;
            Length = length;
        }

        internal string Id { get; }
        internal string Title { get; }
        internal string Channel { get; }
        internal TimeSpan Length { get; }
        internal Uri Thumbnail => new Uri("https://i.ytimg.com/vi/" + Id + "/mqdefault.jpg");
        internal Uri Poster => new Uri("https://i.ytimg.com/vi/" + Id + "/hqdefault.jpg");
    }

    internal static class YouTubeTrailers
    {
        internal const int ResultCount = 10;
        internal const string SetupGuide =
            "https://github.com/darklinkpower/PlayniteExtensionsCollection/wiki/Extra-Metadata-Loader/9ae89d097c27f6c894dd8757e6f206bb48a75412";
        internal const string DownloadName = "trailer.mp4";

        private const int DownloadAttempts = 3;
        private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(60);
        private static readonly Regex VideoId = new Regex("^[A-Za-z0-9_-]{11}$");
        private static readonly Regex Percent = new Regex(@"^\[download\]\s+(\d+(?:\.\d+)?)%");

        internal static YouTubeTools Tools(string extensionsDataPath, Func<string, string> expand)
        {
            try
            {
                var path = Path.Combine(extensionsDataPath, GameScreenshotSources.ExtraMetadataLoader, "config.json");
                if (!File.Exists(path)) return null;
                if (!(new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path)) is Dictionary<string, object> config))
                    return null;
                var ytDlp = ExistingFile(config, "YoutubeDlPath", expand);
                return ytDlp == null ? null
                    : new YouTubeTools(ytDlp, ExistingFile(config, "FfmpegPath", expand), ExistingFile(config, "YoutubeCookiesPath", expand));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is ArgumentException || error is InvalidOperationException || error is NotSupportedException)
            {
                NagiLog.Error("Could not read Extra Metadata Loader's yt-dlp setup", error);
                return null;
            }
        }

        private static string ExistingFile(Dictionary<string, object> config, string key, Func<string, string> expand)
        {
            if (!config.TryGetValue(key, out var value) || !(value is string text) || string.IsNullOrWhiteSpace(text)) return null;
            var path = expand(text.Trim());
            return !string.IsNullOrWhiteSpace(path) && File.Exists(path) ? Path.GetFullPath(path) : null;
        }

        internal static string Query(string gameName) =>
            Words.Say("NagiCoreTextYouTubeTrailerQuery", Regex.Replace(gameName ?? "", @"\s+", " ").Trim());

        internal static string SearchArguments(YouTubeTools tools, string query) =>
            Common(tools) + "--flat-playlist -J " + Quote("ytsearch" + ResultCount + ":" + query);

        // H.264 with AAC so Windows can play it; without ffmpeg nothing can merge, so take YouTube's single MP4.
        internal static string DownloadArguments(YouTubeTools tools, string videoId, string output)
        {
            if (videoId == null || !VideoId.IsMatch(videoId)) throw new ArgumentException("Invalid YouTube video ID.");
            var arguments = new StringBuilder(Common(tools)).Append("--newline --no-playlist --force-overwrites -f ");
            if (tools.Ffmpeg == null) arguments.Append(Quote("b[ext=mp4]"));
            else arguments.Append(Quote("bv*[vcodec^=avc1][height<=1080]+ba[ext=m4a]/b[ext=mp4]"))
                .Append(" --merge-output-format mp4 --ffmpeg-location ").Append(Quote(tools.Ffmpeg));
            return arguments.Append(" -o ").Append(Quote(output.Replace("%", "%%")))
                .Append(' ').Append(Quote("https://www.youtube.com/watch?v=" + videoId)).ToString();
        }

        private static string Common(YouTubeTools tools) =>
            "--encoding utf-8 --no-warnings " + (tools.Cookies == null ? "" : "--cookies " + Quote(tools.Cookies) + " ");

        // Windows command-line quoting, which yt-dlp's runtime parses back into the same argument.
        internal static string Quote(string value)
        {
            var quoted = new StringBuilder("\"");
            var slashes = 0;
            foreach (var c in value)
            {
                if (c == '\\')
                {
                    slashes++;
                    continue;
                }

                quoted.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
                slashes = 0;
            }
            return quoted.Append('\\', slashes * 2).Append('"').ToString();
        }

        internal static YouTubeResult[] ParseSearch(string json)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            if (!(serializer.DeserializeObject(json) is Dictionary<string, object> root) ||
                !root.TryGetValue("entries", out var listed) || !(listed is object[] entries))
                return new YouTubeResult[0];

            return entries.OfType<Dictionary<string, object>>().Select(entry =>
            {
                var id = Text(entry, "id");
                var title = Text(entry, "title");
                // Live streams and premieres have no length and cannot be saved as a trailer.
                if (id == null || !VideoId.IsMatch(id) || title == null ||
                    !entry.TryGetValue("duration", out var duration) || duration == null) return null;
                double seconds;
                try { seconds = Convert.ToDouble(duration, CultureInfo.InvariantCulture); }
                catch (Exception error) when (error is FormatException || error is InvalidCastException) { return null; }
                return seconds <= 0 ? null
                    : new YouTubeResult(id, title, Text(entry, "channel") ?? Text(entry, "uploader") ?? "", TimeSpan.FromSeconds(Math.Round(seconds)));
            }).Where(result => result != null).Take(ResultCount).ToArray();
        }

        private static string Text(Dictionary<string, object> entry, string key) =>
            entry.TryGetValue(key, out var value) && value is string text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;

        internal static string Length(TimeSpan length) =>
            length.TotalHours >= 1
                ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", (int)length.TotalHours, length.Minutes, length.Seconds)
                : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", length.Minutes, length.Seconds);

        internal static int? Progress(string line)
        {
            var match = line == null ? null : Percent.Match(line);
            return match?.Success == true
                ? (int?)Math.Min(100, (int)double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
                : null;
        }

        // The percentage of the first stream, which is the video and nearly all the bytes. The audio stream and
        // ffmpeg's merge that follow report -1: finishing, with no percentage.
        internal static int? DownloadProgress(string line, ref int streams)
        {
            if (line == null) return null;
            if (line.StartsWith("[download] Destination:", StringComparison.Ordinal))
                return ++streams > 1 ? -1 : (int?)null;
            if (line.StartsWith("[Merger]", StringComparison.Ordinal)) return -1;
            return streams > 1 ? null : Progress(line);
        }

        internal static async Task<YouTubeResult[]> Search(YouTubeTools tools, string query, CancellationToken cancellation)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                timeout.CancelAfter(SearchTimeout);
                try
                {
                    var output = await Task.Run(() => Run(tools, SearchArguments(tools, query), null, timeout.Token), timeout.Token);
                    return ParseSearch(output);
                }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                {
                    throw new TimeoutException("The YouTube search took too long.");
                }
            }
        }

        // Downloads into its own folder and returns the MP4; the caller deletes the folder.
        internal static async Task<string> Download(YouTubeTools tools, string videoId, string folder,
            IProgress<int> progress, CancellationToken cancellation)
        {
            Directory.CreateDirectory(folder);
            var output = Path.Combine(folder, DownloadName);
            var arguments = DownloadArguments(tools, videoId, output);
            for (var attempt = 1; ; attempt++)
            {
                var streams = 0;
                try
                {
                    await Task.Run(() => Run(tools, arguments, line =>
                    {
                        var percent = DownloadProgress(line, ref streams);
                        if (percent.HasValue) progress?.Report(percent.Value);
                    }, cancellation), cancellation);
                    break;
                }
                catch (IOException error) when (attempt < DownloadAttempts && IsRefused(error.Message))
                {
                    NagiLog.Info("YouTube refused the download; trying again.");
                    await Task.Delay(RetryDelay, cancellation);
                }
            }
            if (!File.Exists(output)) throw new IOException("yt-dlp did not produce an MP4.");
            return output;
        }

        // YouTube refuses some requests for a video's data at random, more often after several downloads.
        internal static bool IsRefused(string error) =>
            error != null && error.IndexOf("HTTP Error 403", StringComparison.OrdinalIgnoreCase) >= 0;

        private static async Task<string> Run(YouTubeTools tools, string arguments, Action<string> line, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var start = new ProcessStartInfo(tools.YtDlp, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(tools.Ffmpeg ?? tools.YtDlp)
            };
            start.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            var output = new StringBuilder();
            var errors = new StringBuilder();
            using (var process = new Process { StartInfo = start, EnableRaisingEvents = true })
            {
                var exited = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                process.Exited += (s, e) => exited.TrySetResult(true);
                process.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    lock (output) output.AppendLine(e.Data);
                    line?.Invoke(e.Data);
                };
                process.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    lock (errors) errors.AppendLine(e.Data);
                };
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                using (cancellation.Register(() => Stop(process)))
                    await exited.Task.ConfigureAwait(false);
                // Lets the redirected streams finish before reading them.
                process.WaitForExit();
                cancellation.ThrowIfCancellationRequested();
                if (process.ExitCode != 0)
                {
                    string message;
                    lock (errors) message = errors.ToString().Trim();
                    throw new IOException("yt-dlp exited with code " + process.ExitCode + ": " + message);
                }
                lock (output) return output.ToString();
            }
        }

        // yt-dlp starts ffmpeg to merge the streams, so stop the whole tree.
        private static void Stop(Process process)
        {
            try
            {
                if (process.HasExited) return;
                using (var kill = Process.Start(new ProcessStartInfo("taskkill.exe", "/PID " + process.Id + " /T /F")
                    { UseShellExecute = false, CreateNoWindow = true }))
                    kill?.WaitForExit(5000);
                if (!process.HasExited) process.Kill();
            }
            catch (Exception error) when (error is InvalidOperationException || error is System.ComponentModel.Win32Exception)
            {
                NagiLog.Info("yt-dlp had already stopped.");
            }
        }
    }
}
