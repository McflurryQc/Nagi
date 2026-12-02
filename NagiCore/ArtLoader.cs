using System;
using System.IO;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    // Decodes game images at the size they are shown, frozen so a worker thread may hand them to WPF. Only local
    // files: an image Playnite has not downloaded yet counts as missing.
    public static class ArtLoader
    {
        public static bool IsLocalFile(string path) =>
            !string.IsNullOrEmpty(path) && !path.StartsWith("http", StringComparison.OrdinalIgnoreCase) && File.Exists(path);

        public static BitmapSource Decode(string path, int decodeWidth)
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
                    image.DecodePixelWidth = decodeWidth;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
            catch (Exception error) when (error is IOException || error is NotSupportedException || error is UnauthorizedAccessException || error is ArgumentException || error is InvalidOperationException)
            {
                NagiLog.Info($"Art: cannot read {Path.GetFileName(path)} ({error.GetType().Name})");
                return null;
            }
        }
    }
}
