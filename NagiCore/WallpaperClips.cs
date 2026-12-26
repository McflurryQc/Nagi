using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    internal sealed class WallpaperClip
    {
        internal WallpaperSource Source;
        internal string Poster;
        internal long Seconds;
        internal string Version;
        internal bool Available => Source != null && Version == WallpaperClips.Version(Source.Path);
    }

    internal sealed class WallpaperClips
    {
        private readonly string folder;
        private readonly SemaphoreSlim gate = new SemaphoreSlim(1);
        private readonly Func<string, CancellationToken, Task<Tuple<long, BitmapSource>>> probe;
        private readonly int timeout;
        private CancellationTokenSource activeProbe;
        internal Func<bool> CanDecode { get; set; }
        internal void Suspend() => activeProbe?.Cancel();

        internal WallpaperClips(string folder, Func<string, CancellationToken, Task<Tuple<long, BitmapSource>>> probe = null, int timeout = 5000)
        {
            this.folder = folder;
            this.probe = probe ?? Probe;
            this.timeout = timeout;
        }

        internal static string Version(string path)
        {
            try
            {
                var file = new FileInfo(path);
                return file.Exists ? file.LastWriteTimeUtc.Ticks + "-" + file.Length : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        private static string Id(string key)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(key.ToUpperInvariant()))).Replace("-", "");
        }

        internal void Forget(string key)
        {
            try
            {
                if (Directory.Exists(folder))
                    foreach (var path in Directory.GetFiles(folder, Id(key) + "-*.jpg")) File.Delete(path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Error("Wallpaper poster cleanup failed", e);
            }
        }

        internal async Task<WallpaperClip> Read(string key, WallpaperSource source, bool decode, CancellationToken token)
        {
            if (!key.StartsWith("live:", StringComparison.Ordinal)) return null;
            await gate.WaitAsync(token);
            var clip = new WallpaperClip();
            try
            {
                var id = Id(key);
                var version = source == null ? null : Version(source.Path);
                var saved = await Task.Run(() =>
                {
                    Directory.CreateDirectory(folder);
                    return Directory.GetFiles(folder, id + "-*.jpg").OrderByDescending(File.GetLastWriteTimeUtc)
                        .FirstOrDefault(p => WallpaperPictures.Width(p) > 0);
                }, token);
                clip.Poster = saved;
                if (version == null) return clip;
                var prefix = id + "-" + version + "-";
                var name = Path.GetFileNameWithoutExtension(saved);
                if (name != null && name.StartsWith(prefix, StringComparison.Ordinal) &&
                    long.TryParse(name.Substring(prefix.Length), out var seconds) && seconds > 0)
                {
                    clip.Source = source;
                    clip.Version = version;
                    clip.Seconds = seconds;
                    return clip;
                }
                if (!decode || CanDecode?.Invoke() == false) return clip;
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    activeProbe = limit;
                    limit.CancelAfter(timeout);
                    var frame = await probe(source.Path, limit.Token);
                    activeProbe = null;
                    if (frame?.Item2 == null || frame.Item1 <= 0 || version != Version(source.Path)) return clip;
                    var path = Path.Combine(folder, prefix + frame.Item1 + ".jpg");
                    await Task.Run(() =>
                    {
                        var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
                        encoder.Frames.Add(BitmapFrame.Create(frame.Item2));
                        using (var file = File.Create(path)) encoder.Save(file);
                        if (saved != null && saved != path) File.Delete(saved);
                        foreach (var old in new DirectoryInfo(folder).GetFiles("*.jpg").OrderByDescending(f => f.LastWriteTimeUtc).Skip(256))
                            old.Delete();
                    }, token);
                    return new WallpaperClip { Source = source, Poster = path, Seconds = frame.Item1, Version = version };
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (OperationCanceledException) { return clip; }
            catch (Exception e)
            {
                NagiLog.Error("Wallpaper video unavailable", e);
                return clip;
            }
            finally
            {
                activeProbe = null;
                gate.Release();
            }
        }

        private static async Task<Tuple<long, BitmapSource>> Probe(string path, CancellationToken token)
        {
            var player = new MediaPlayer { IsMuted = true, Volume = 0, ScrubbingEnabled = true };
            var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler opened = (s, e) => ready.TrySetResult(true);
            EventHandler<ExceptionEventArgs> failed = (s, e) => ready.TrySetResult(false);
            player.MediaOpened += opened;
            player.MediaFailed += failed;
            try
            {
                using (token.Register(() => ready.TrySetCanceled()))
                {
                    player.Open(new Uri(path));
                    if (!await ready.Task || !player.HasVideo || !player.NaturalDuration.HasTimeSpan ||
                        player.NaturalVideoWidth <= 0 || player.NaturalVideoHeight <= 0) return null;
                    var duration = player.NaturalDuration.TimeSpan.TotalSeconds;
                    if (duration <= 0) return null;
                    player.Pause();
                    player.Position = TimeSpan.FromSeconds(Math.Min(0.2, duration / 2));
                    var scale = Math.Min(1d, Math.Min(1920d / player.NaturalVideoWidth, 1080d / player.NaturalVideoHeight));
                    var width = Math.Max(1, (int)(player.NaturalVideoWidth * scale));
                    var height = Math.Max(1, (int)(player.NaturalVideoHeight * scale));
                    var visual = new DrawingVisual();
                    using (var context = visual.RenderOpen()) context.DrawVideo(player, new Rect(0, 0, width, height));
                    var pixel = new byte[4];
                    var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    while (true)
                    {
                        await Task.Delay(100, token);
                        bitmap.Render(visual);
                        bitmap.CopyPixels(new Int32Rect(width / 2, height / 2, 1, 1), pixel, 4, 0);
                        if (pixel[3] == 0) continue;
                        bitmap.Freeze();
                        return Tuple.Create((long)Math.Ceiling(duration), (BitmapSource)bitmap);
                    }
                }
            }
            finally
            {
                player.MediaOpened -= opened;
                player.MediaFailed -= failed;
                player.Close();
            }
        }
    }
}
