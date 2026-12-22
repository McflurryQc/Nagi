using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class YouTubeTrailersTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "nagi-youtube-tests-" + Guid.NewGuid());

        public void Dispose()
        {
            Words.Use("en");
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        private string Tool(string name)
        {
            var path = Path.Combine(folder, "Tools", name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "x");
            return path;
        }

        private void Config(string json)
        {
            var path = Path.Combine(folder, "ExtensionsData", GameScreenshotSources.ExtraMetadataLoader, "config.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, json);
        }

        private YouTubeTools Tools(Func<string, string> expand = null) =>
            YouTubeTrailers.Tools(Path.Combine(folder, "ExtensionsData"), expand ?? (path => path));

        private static string Json(string path) => path.Replace("\\", "\\\\");

        [Fact]
        public void WithoutExtraMetadataLoaderSettingsThereAreNoTools()
        {
            Assert.Null(Tools());
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("{\"YoutubeDlPath\":\"\"}")]
        [InlineData("{\"YoutubeDlPath\":null}")]
        [InlineData("{\"YoutubeDlPath\":\"C:\\\\missing\\\\yt-dlp.exe\"}")]
        [InlineData("not json")]
        public void AnEmptyMissingOrUnreadableYtDlpIsNotSetUp(string json)
        {
            Config(json);
            Assert.Null(Tools());
        }

        [Fact]
        public void ReadsTheConfiguredTools()
        {
            var ytDlp = Tool("yt-dlp.exe");
            var ffmpeg = Tool("ffmpeg.exe");
            var cookies = Tool("cookies.txt");
            Config("{\"YoutubeDlPath\":\"" + Json(ytDlp) + "\",\"FfmpegPath\":\"" + Json(ffmpeg) +
                "\",\"YoutubeCookiesPath\":\"" + Json(cookies) + "\"}");

            var tools = Tools();

            Assert.Equal(ytDlp, tools.YtDlp);
            Assert.Equal(ffmpeg, tools.Ffmpeg);
            Assert.Equal(cookies, tools.Cookies);
        }

        [Fact]
        public void AMissingFfmpegOrCookieFileLeavesYtDlpUsable()
        {
            var ytDlp = Tool("yt-dlp.exe");
            Config("{\"YoutubeDlPath\":\"" + Json(ytDlp) + "\",\"FfmpegPath\":\"C:\\\\missing\\\\ffmpeg.exe\",\"YoutubeCookiesPath\":\"\"}");

            var tools = Tools();

            Assert.Equal(ytDlp, tools.YtDlp);
            Assert.Null(tools.Ffmpeg);
            Assert.Null(tools.Cookies);
        }

        [Fact]
        public void ExpandsPlayniteVariablesInPaths()
        {
            var ytDlp = Tool("yt-dlp.exe");
            Config("{\"YoutubeDlPath\":\"{PlayniteDir}\\\\Tools\\\\yt-dlp.exe\"}");

            var tools = Tools(path => path.Replace("{PlayniteDir}", folder));

            Assert.Equal(ytDlp, tools.YtDlp);
        }

        [Theory]
        [InlineData("en", "Hollow Knight trailer")]
        [InlineData("fr", "Hollow Knight bande-annonce")]
        public void SearchesForTheGameAndTheLocalizedWordForTrailer(string language, string expected)
        {
            Words.Use(language);
            Assert.Equal(expected, YouTubeTrailers.Query("  Hollow \r\n Knight "));
        }

        [Fact]
        public void SearchAsksForTheTopResultsAsJson()
        {
            var arguments = YouTubeTrailers.SearchArguments(new YouTubeTools("yt-dlp.exe", null, null), "Portal 2 trailer");
            Assert.Equal("--encoding utf-8 --no-warnings --flat-playlist -J \"ytsearch10:Portal 2 trailer\"", arguments);
        }

        [Fact]
        public void PassesTheCookieFileWhenSetUp()
        {
            var arguments = YouTubeTrailers.SearchArguments(new YouTubeTools("yt-dlp.exe", null, @"C:\My Cookies\c.txt"), "x");
            Assert.Contains("--cookies \"C:\\My Cookies\\c.txt\"", arguments);
        }

        [Fact]
        public void DownloadsWindowsPlayableVideoMergedByFfmpeg()
        {
            var tools = new YouTubeTools("yt-dlp.exe", @"C:\Tools\ffmpeg.exe", null);

            var arguments = YouTubeTrailers.DownloadArguments(tools, "UAO2urG23S4", @"C:\Temp\100%\trailer.mp4");

            Assert.Equal("--encoding utf-8 --no-warnings --newline --no-playlist --force-overwrites " +
                "-f \"bv*[vcodec^=avc1][height<=1080]+ba[ext=m4a]/b[ext=mp4]\" --merge-output-format mp4 " +
                "--ffmpeg-location \"C:\\Tools\\ffmpeg.exe\" -o \"C:\\Temp\\100%%\\trailer.mp4\" " +
                "\"https://www.youtube.com/watch?v=UAO2urG23S4\"", arguments);
        }

        [Fact]
        public void WithoutFfmpegDownloadsTheSingleMp4()
        {
            var arguments = YouTubeTrailers.DownloadArguments(new YouTubeTools("yt-dlp.exe", null, null), "UAO2urG23S4", @"C:\t.mp4");

            Assert.Contains("-f \"b[ext=mp4]\" -o", arguments);
            Assert.DoesNotContain("--merge-output-format", arguments);
            Assert.DoesNotContain("--ffmpeg-location", arguments);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("short")]
        [InlineData("UAO2urG23S4\" --exec \"x")]
        public void RefusesAnInvalidVideoId(string id)
        {
            Assert.Throws<ArgumentException>(() =>
                YouTubeTrailers.DownloadArguments(new YouTubeTools("yt-dlp.exe", null, null), id, @"C:\t.mp4"));
        }

        [Theory]
        [InlineData("plain", "\"plain\"")]
        [InlineData("two words", "\"two words\"")]
        [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
        [InlineData(@"C:\folder\", "\"C:\\folder\\\\\"")]
        [InlineData("a\\\"b", "\"a\\\\\\\"b\"")]
        public void QuotesArgumentsForTheWindowsCommandLine(string value, string expected)
        {
            Assert.Equal(expected, YouTubeTrailers.Quote(value));
        }

        [Fact]
        public void ParsesSearchResultsAndSkipsUnusableEntries()
        {
            const string json = "{\"entries\":[" +
                "{\"id\":\"UAO2urG23S4\",\"title\":\"Hollow Knight - Release Trailer\",\"channel\":\"Team Cherry\",\"duration\":124.0}," +
                "{\"id\":\"liveStream1\",\"title\":\"Live now\",\"channel\":\"Someone\",\"duration\":null}," +
                "{\"id\":\"bad\",\"title\":\"Bad id\",\"duration\":60}," +
                "{\"id\":\"Y2amTl5lBYM\",\"title\":\"Hollow Knight Trailer\",\"uploader\":\"Fan\",\"duration\":3725}" +
                "]}";

            var results = YouTubeTrailers.ParseSearch(json);

            Assert.Equal(new[] { "UAO2urG23S4", "Y2amTl5lBYM" }, results.Select(result => result.Id));
            Assert.Equal("Hollow Knight - Release Trailer", results[0].Title);
            Assert.Equal("Team Cherry", results[0].Channel);
            Assert.Equal(TimeSpan.FromSeconds(124), results[0].Length);
            Assert.Equal("Fan", results[1].Channel);
            Assert.Equal("https://i.ytimg.com/vi/UAO2urG23S4/mqdefault.jpg", results[0].Thumbnail.AbsoluteUri);
        }

        [Fact]
        public void KeepsAtMostTheTopResults()
        {
            var entries = Enumerable.Range(0, 15).Select(index =>
                "{\"id\":\"abcdefghi" + index.ToString("00") + "\",\"title\":\"T" + index + "\",\"duration\":60}");

            var results = YouTubeTrailers.ParseSearch("{\"entries\":[" + string.Join(",", entries) + "]}");

            Assert.Equal(YouTubeTrailers.ResultCount, results.Length);
            Assert.Equal("abcdefghi00", results[0].Id);
        }

        [Fact]
        public void AnswerWithoutEntriesHasNoResults()
        {
            Assert.Empty(YouTubeTrailers.ParseSearch("{\"title\":\"ytsearch\"}"));
        }

        [Theory]
        [InlineData(124, "2:04")]
        [InlineData(59, "0:59")]
        [InlineData(3725, "1:02:05")]
        public void FormatsTheLength(int seconds, string expected)
        {
            Assert.Equal(expected, YouTubeTrailers.Length(TimeSpan.FromSeconds(seconds)));
        }

        [Theory]
        [InlineData("[download]  45.3% of   12.34MiB at  1.23MiB/s ETA 00:10", 45)]
        [InlineData("[download] 100% of   12.34MiB in 00:00:05", 100)]
        [InlineData("[Merger] Merging formats into \"trailer.mp4\"", null)]
        [InlineData("[download] Destination: trailer.f137.mp4", null)]
        public void ReadsTheDownloadPercentage(string line, int? expected)
        {
            Assert.Equal(expected, YouTubeTrailers.Progress(line));
        }

        [Theory]
        [InlineData("yt-dlp exited with code 1: ERROR: unable to download video data: HTTP Error 403: Forbidden", true)]
        [InlineData("yt-dlp exited with code 1: ERROR: Video unavailable", false)]
        [InlineData(null, false)]
        public void RetriesOnlyWhenYouTubeRefusesTheRequest(string error, bool expected)
        {
            Assert.Equal(expected, YouTubeTrailers.IsRefused(error));
        }

        [Fact]
        public void ReportsTheVideoStreamThenFinishing()
        {
            var lines = new[]
            {
                "[info] UAO2urG23S4: Downloading 1 format(s): 137+140",
                "[download] Destination: trailer.f137.mp4",
                "[download]  10.0% of   20.00MiB",
                "[download] 100% of   20.00MiB",
                "[download] Destination: trailer.f140.m4a",
                "[download]  50.0% of    2.00MiB",
                "[Merger] Merging formats into \"trailer.mp4\""
            };
            var streams = 0;

            var reports = lines.Select(line => YouTubeTrailers.DownloadProgress(line, ref streams)).ToArray();

            Assert.Equal(new int?[] { null, null, 10, 100, -1, null, -1 }, reports);
        }
    }
}
