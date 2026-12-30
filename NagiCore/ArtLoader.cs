using System;
using System.IO;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    // Decodes game images at the size they are shown, frozen so a worker thread may hand them to WPF. Only local
    // files: an image Playnite has not downloaded yet counts as missing.
    public static class ArtLoader
    {
        private static readonly PictureCache<BitmapSource> Logos = new PictureCache<BitmapSource>(64);

        // Trimmed of its transparent margins, so logos of every shape can be sized alike.
        public static BitmapSource DecodeLogo(string path)
        {
            if (!IsLocalFile(path)) return null;
            try
            {
                var key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks;
                lock (Logos)
                {
                    var cached = Logos.Get(key);
                    if (cached != null) return cached;
                    var picture = Decode(path, 800);
                    if (picture == null) return null;
                    try { picture = LogoShape.Trim(picture); }
                    catch (Exception error) when (error is ArgumentException || error is InvalidOperationException ||
                        error is NotSupportedException || error is OverflowException || error is IOException)
                    {
                        NagiLog.Info($"Art: cannot trim {Path.GetFileName(path)} ({error.GetType().Name})");
                    }
                    Logos.Add(key, picture);
                    return picture;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                return null;
            }
        }

        internal static string CoverKey(string path, int width)
        {
            if (string.IsNullOrEmpty(path) || path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                var file = new FileInfo(path);
                return file.Exists ? path + "|" + file.LastWriteTimeUtc.Ticks + "|" + width : null;
            }
            catch (ArgumentException) { return null; }
            catch (IOException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public static bool IsLocalFile(string path) =>
            !string.IsNullOrEmpty(path) && !path.StartsWith("http", StringComparison.OrdinalIgnoreCase) && File.Exists(path);

        public static BitmapSource Decode(string path, int decodeWidth) => Decode(path, decodeWidth, false);

        internal static BitmapSource Decode(string path, int decodeWidth, bool cropTop)
        {
            if (!IsLocalFile(path)) return null;
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    if (cropTop)
                    {
                        // Clip before WIC scales and caches the bitmap. Wide artwork still fills by height.
                        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                            BitmapCacheOption.None).Frames[0];
                        if (frame.PixelHeight > frame.PixelWidth)
                            image.SourceRect = new System.Windows.Int32Rect(0, 0, frame.PixelWidth, frame.PixelWidth);
                        stream.Position = 0;
                    }
                    image.DecodePixelWidth = decodeWidth;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
            catch (Exception error) when (error is IOException || error is NotSupportedException || error is UnauthorizedAccessException ||
                error is ArgumentException || error is InvalidOperationException || error is FormatException || error is System.Runtime.InteropServices.COMException)
            {
                NagiLog.Info($"Art: cannot read {Path.GetFileName(path)} ({error.GetType().Name})");
                return null;
            }
        }
    }
}
