using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    internal sealed class WallpaperPicture
    {
        private readonly BitmapSource original;
        public ImageSource Image { get; private set; }
        public BitmapSource Frost { get; private set; }
        public WallpaperShade Shade { get; }
        public double Luminance => Shade.Average;

        internal void PrepareGlass()
        {
            if (Frost == null) Frost = GlassPicture.Blur(original);
        }

        internal async Task<WallpaperPicture> Softened(int strength, CancellationToken cancel = default)
        {
            if (strength == 0) return this;
            var image = await BackdropBlur.Prepare(original, strength, cancel).ConfigureAwait(false);
            return image == null ? null : new WallpaperPicture(original, Shade) { Image = image, Frost = Frost };
        }

        public WallpaperPicture(BitmapSource image, WallpaperShade shade) { original = image; Image = image; Shade = shade; }
    }

    // How bright a wallpaper is where text sits: the weighted average that sets the veil, and the darker parts (a low
    // percentile) of the left text area and of the hint strip, which light palettes protect on their own.
    internal struct WallpaperShade
    {
        public WallpaperShade(double average, double left, double hints)
        {
            Average = average;
            Left = left;
            Hints = hints;
        }

        public double Average { get; }
        public double Left { get; }
        public double Hints { get; }
    }

    internal sealed class WallpaperPictures
    {
        private readonly PictureCache<WallpaperPicture> cache = new PictureCache<WallpaperPicture>(6);

        internal static int Width(string path) => (int)Dimensions(path).Width;

        internal static System.Windows.Size Dimensions(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                        BitmapCacheOption.None).Frames[0];
                    return new System.Windows.Size(frame.PixelWidth, frame.PixelHeight);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is NotSupportedException ||
                e is ArgumentException || e is FormatException || e is InvalidOperationException || e is System.Runtime.InteropServices.COMException)
            { return default; }
        }

        public static BitmapSource Thumbnail(string path) => DecodeAtMost(path, 400);

        internal static BitmapSource DecodeAtMost(string path, int width)
        {
            if (!File.Exists(path)) return null;
            var native = Width(path);
            return native <= 0 ? null : ArtLoader.Decode(path, Math.Min(native, width));
        }

        public Task<WallpaperPicture> Load(string path, int width, bool glass = false) => Task.Run(() =>
        {
            if (!File.Exists(path)) return null;
            var key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks + "|" + width;
            lock (cache)
            {
                var found = cache.Get(key);
                if (found != null)
                {
                    if (glass) found.PrepareGlass();
                    return found;
                }
                var image = DecodeAtMost(path, width);
                if (image == null) return null;
                var picture = new WallpaperPicture(image, Measure(image));
                if (glass) picture.PrepareGlass();
                cache.Add(key, picture);
                return picture;
            }
        });

        internal static WallpaperShade Measure(BitmapSource image)
        {
            const int width = 192, height = 108;
            var scaled = new TransformedBitmap(image, new ScaleTransform(width / (double)image.PixelWidth, height / (double)image.PixelHeight));
            var rgb = new FormatConvertedBitmap(scaled, PixelFormats.Bgr32, null, 0);
            var bytes = new byte[width * height * 4];
            rgb.CopyPixels(bytes, width * 4, 0);
            double sum = 0, weights = 0;
            var left = new List<double>();
            var hints = new List<double>();
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var weight = (x < width / 2 ? 2 : 0) + (y < height * .12 || y >= height * .85 ? 1 : 0);
                var offset = (y * width + x) * 4;
                var luma = (.2126 * bytes[offset + 2] + .7152 * bytes[offset + 1] + .0722 * bytes[offset]) / 255;
                sum += weight * luma;
                weights += weight;
                if (x < width * .35 && y >= height * .1 && y < height * .9) left.Add(luma);
                if (x >= width * .3 && y >= height * .92) hints.Add(luma);
            }
            return new WallpaperShade(sum / weights, Darker(left), Darker(hints));
        }

        private static double Darker(List<double> values)
        {
            values.Sort();
            return values[values.Count / 4];
        }

        internal static double Veil(double luminance, bool light, WallpaperVeil level)
        {
            if (level == WallpaperVeil.Off) return 0;
            var factor = level == WallpaperVeil.High ? 1.3 : level == WallpaperVeil.Low ? .7 : 1;
            // A light palette only lightens a dark picture a little: the fades where text sits and a darker ink keep the
            // text readable, so the picture stays visible.
            if (light) return Math.Min(.55, Math.Max(.08, Math.Min(.45, Math.Max(.10, .10 + .45 * (.75 - luminance))) * factor));
            var normal = Math.Min(.80, Math.Max(.30, .30 + .9 * (luminance - .25)));
            return Math.Min(.90, Math.Max(.15, normal * factor));
        }
    }
}
