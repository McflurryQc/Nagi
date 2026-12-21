using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    // Home shows a game's cover, blurred, behind a game without background art when no wallpaper is set. The cover is
    // blurred once, small and off the UI thread, instead of by a live blur effect that was redrawn on every frame of
    // the art's slow zoom. Playnite's FadeImage only takes a file, so the blurred copy is saved as one.
    public static class CoverBackdrop
    {
        public const int DecodeWidth = 240;

        // Matches the soft look of the 60 px blur it replaces at full screen size.
        public const int BlurRadius = 4;

        private static readonly PictureCache<string> Files = new PictureCache<string>(64);

        internal static string Folder { get; set; } = Path.Combine(Path.GetTempPath(), "Nagi-cover-blur");

        public static string Cached(string cover)
        {
            lock (Files) return Files.Get(cover);
        }

        // The blurred copy's file, or null when the cover can't be read.
        public static string For(string cover)
        {
            var cached = Cached(cover);
            if (cached != null && File.Exists(cached)) return cached;
            if (!ArtLoader.IsLocalFile(cover)) return null;
            try
            {
                var file = Path.Combine(Folder, Name(cover) + ".png");
                if (!File.Exists(file))
                {
                    var blurred = GlassPicture.Blur(ArtLoader.Decode(cover, DecodeWidth), DecodeWidth, BlurRadius);
                    if (blurred == null) return null;
                    Directory.CreateDirectory(Folder);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(blurred));
                    var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    using (var stream = File.Create(temporary)) encoder.Save(stream);
                    if (File.Exists(file)) File.Delete(temporary);
                    else File.Move(temporary, file);
                }

                lock (Files) Files.Add(cover, file);
                return file;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is NotSupportedException)
            {
                NagiLog.Info($"Art: cannot blur {Path.GetFileName(cover)} ({error.GetType().Name})");
                return null;
            }
        }

        // A changed cover file gets a new blurred copy.
        private static string Name(string cover)
        {
            using (var sha = SHA1.Create())
            {
                var key = cover.ToLowerInvariant() + "|" + File.GetLastWriteTimeUtc(cover).Ticks;
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}
