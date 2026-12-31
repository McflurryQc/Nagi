using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    // Extra Metadata Loader's full trailer; its short silent clip is not a trailer, only a preview source.
    public static class GameTrailer
    {
        public const string FileName = "VideoTrailer.mp4";
        public const string ShortClipName = "VideoMicrotrailer.mp4";

        public static string PathFor(IPlayniteAPI api, Game game) =>
            api == null || game == null ? null : PathFor(api.Paths.ConfigurationPath, game.Id);

        public static string PathFor(string configurationPath, Guid gameId)
        {
            if (string.IsNullOrEmpty(configurationPath)) return null;
            try
            {
                var path = TrailerFile(configurationPath, gameId);
                return File.Exists(path) ? path : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                return null;
            }
        }

        internal sealed class SteamSelection
        {
            public SteamSelection() { }

            public int AppId { get; set; }
            public long MovieId { get; set; }
            public string Title { get; set; }
            public string Url { get; set; }
            public string Image { get; set; }

            internal Uri Stream => SteamTrailerUri.Parse(Url, ".m3u8", ".mp4");
            internal Uri Thumbnail => SteamTrailerUri.Parse(Image, ".jpg", ".jpeg", ".png", ".webp");
        }

        private static string SelectionFile(string configurationPath, Guid gameId) =>
            Path.Combine(configurationPath, "ExtraMetadata", "games", gameId.ToString(), "NagiSteamTrailer.json");

        internal static SteamSelection SteamFor(string configurationPath, Guid gameId)
        {
            try
            {
                var path = SelectionFile(configurationPath, gameId);
                if (!File.Exists(path)) return null;
                var selection = new JavaScriptSerializer().Deserialize<SteamSelection>(File.ReadAllText(path));
                return selection?.AppId > 0 && selection.MovieId > 0 && selection.Stream != null ? selection : null;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is InvalidOperationException || error is ArgumentException)
            {
                NagiLog.Info("Could not read the selected Steam trailer.");
                return null;
            }
        }

        internal static string ActivePath(string configurationPath, Guid gameId) =>
            SteamFor(configurationPath, gameId)?.Stream.AbsoluteUri ?? PathFor(configurationPath, gameId);

        internal static string PreviewPath(string configurationPath, Guid gameId, TrailerPreviewVideo preference) =>
            preference == TrailerPreviewVideo.ShortClip
                ? ShortClipFor(configurationPath, gameId) ?? ActivePath(configurationPath, gameId)
                : ActivePath(configurationPath, gameId) ?? ShortClipFor(configurationPath, gameId);

        internal static bool IsShortClip(string path)
        {
            if (string.IsNullOrEmpty(path) || Uri.TryCreate(path, UriKind.Absolute, out var uri) && !uri.IsFile) return false;
            try
            {
                return string.Equals(Path.GetFileName(path), ShortClipName, StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static string ShortClipFor(string configurationPath, Guid gameId)
        {
            if (string.IsNullOrEmpty(configurationPath)) return null;
            try
            {
                var path = Path.Combine(configurationPath, "ExtraMetadata", "games", gameId.ToString(), ShortClipName);
                return File.Exists(path) ? path : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                return null;
            }
        }

        internal static void SelectSteam(string configurationPath, Guid gameId, int appId, SteamTrailerOption option)
        {
            if (appId <= 0 || option == null || option.Id <= 0 ||
                SteamTrailerUri.Parse(option.Stream?.AbsoluteUri, ".m3u8", ".mp4") == null)
                throw new ArgumentException("Invalid Steam trailer selection.");

            var destination = SelectionFile(configurationPath, gameId);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(new SteamSelection
                {
                    AppId = appId, MovieId = option.Id, Title = option.Name,
                    Url = option.Stream.AbsoluteUri, Image = option.Thumbnail?.AbsoluteUri
                }));
                if (File.Exists(destination)) File.Replace(temporary, destination, null);
                else File.Move(temporary, destination);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        internal static void SelectLocal(string configurationPath, Guid gameId) =>
            File.Delete(SelectionFile(configurationPath, gameId));

        private static string TrailerFile(string configurationPath, Guid gameId) =>
            Path.Combine(configurationPath, "ExtraMetadata", "games", gameId.ToString(), FileName);

        internal static async Task<bool> Import(string configurationPath, Guid gameId, string source, bool replacing,
            Func<string, CancellationToken, Task<bool>> canPlay, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var destination = Path.GetFullPath(TrailerFile(configurationPath, gameId));
            source = Path.GetFullPath(source);
            if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(Path.GetExtension(source), ".mp4", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The trailer must be an MP4 file.");

            var existing = new FileInfo(destination);
            if (existing.Exists != replacing) throw new IOException("The saved trailer changed.");
            var length = replacing ? existing.Length : 0;
            var written = existing.LastWriteTimeUtc;
            var directory = Path.GetDirectoryName(destination);
            var staged = Path.Combine(directory, ".nagi-trailer-" + Guid.NewGuid().ToString("N") + ".mp4");
            try
            {
                await Task.Run(async () =>
                {
                    Directory.CreateDirectory(directory);
                    using (var input = File.OpenRead(source))
                    using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                        await input.CopyToAsync(output, 81920, cancellation).ConfigureAwait(false);
                }, cancellation);

                if (!await canPlay(staged, cancellation))
                    throw new InvalidDataException("Windows could not open the MP4 as video.");
                cancellation.ThrowIfCancellationRequested();
                if (replacing)
                {
                    existing.Refresh();
                    if (!existing.Exists || existing.Length != length || existing.LastWriteTimeUtc != written)
                        throw new IOException("The saved trailer changed.");
                    File.Replace(staged, destination, null);
                }
                else File.Move(staged, destination);
                return true;
            }
            finally
            {
                try
                {
                    if (File.Exists(staged)) File.Delete(staged);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    NagiLog.Error("Could not clear the staged trailer", error);
                }
            }
        }

        internal static void Remove(string configurationPath, Guid gameId) =>
            File.Delete(TrailerFile(configurationPath, gameId));
    }
}
