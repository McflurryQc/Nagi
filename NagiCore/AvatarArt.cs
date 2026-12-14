using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    internal static class AvatarArt
    {
        private const string SeleneTheme = "Selene_a98e0027-fa6a-4f5e-a087-bad8d69f2443";

        internal static IReadOnlyList<string> Gamerpics(string configurationFolder)
        {
            if (string.IsNullOrEmpty(configurationFolder)) return Array.Empty<string>();
            var folder = Path.Combine(configurationFolder, "Themes", "Fullscreen", SeleneTheme, "Avatars");
            try
            {
                return Directory.GetFiles(folder, "*.jpg")
                    .Where(path => string.Equals(Path.GetExtension(path), ".jpg", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
            }
            catch (DirectoryNotFoundException) { return Array.Empty<string>(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Error("Profiles: Selene's Avatar folder could not be read", e);
                return Array.Empty<string>();
            }
        }

        // Keep a centered square in Nagi's data folder so the original can be moved or deleted.
        internal static AvatarChoice? Import(string source, string folder)
        {
            try
            {
                var image = ArtLoader.Decode(source, 512);
                if (image == null) return null;
                var side = Math.Min(image.PixelWidth, image.PixelHeight);
                var square = new CroppedBitmap(image, new Int32Rect((image.PixelWidth - side) / 2, (image.PixelHeight - side) / 2, side, side));
                var scale = Math.Min(1, 256.0 / side);
                var avatar = new TransformedBitmap(square, new ScaleTransform(scale, scale));
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(avatar));
                Directory.CreateDirectory(folder);
                var fileName = Guid.NewGuid().ToString("N") + ".png";
                var path = Path.Combine(folder, fileName);
                var temporary = path + ".tmp";
                try
                {
                    using (var output = File.Open(temporary, FileMode.CreateNew))
                        encoder.Save(output);
                    File.Move(temporary, path);
                }
                finally
                {
                    File.Delete(temporary);
                }

                return AvatarChoice.OfPicture(fileName);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is NotSupportedException ||
                e is ArgumentException || e is InvalidOperationException || e is System.Runtime.InteropServices.COMException)
            {
                NagiLog.Error("Profiles: avatar could not be imported", e);
                return null;
            }
        }
    }
}
