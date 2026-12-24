using System;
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
        public double Luminance { get; }

        internal void PrepareGlass()
        {
            if (Frost == null) Frost = GlassPicture.Blur(original);
        }

        internal async Task<WallpaperPicture> Softened(int strength, CancellationToken cancel = default)
        {
            if (strength == 0) return this;
            var image = await BackdropBlur.Prepare(original, strength, cancel).ConfigureAwait(false);
            return image == null ? null : new WallpaperPicture(original, Luminance) { Image = image, Frost = Frost };
        }

        public WallpaperPicture(BitmapSource image, double luminance) { original = image; Image = image; Luminance = luminance; }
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

        public static BitmapSource Thumbnail(string path) => Decode(path, 400);

        private static BitmapSource Decode(string path, int width)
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
                var image = Decode(path, width);
                if (image == null) return null;
                var picture = new WallpaperPicture(image, Measure(image));
                if (glass) picture.PrepareGlass();
                cache.Add(key, picture);
                return picture;
            }
        });

        internal static double Measure(BitmapSource image)
        {
            const int width = 192, height = 108;
            var scaled = new TransformedBitmap(image, new ScaleTransform(width / (double)image.PixelWidth, height / (double)image.PixelHeight));
            var rgb = new FormatConvertedBitmap(scaled, PixelFormats.Bgr32, null, 0);
            var bytes = new byte[width * height * 4];
            rgb.CopyPixels(bytes, width * 4, 0);
            double sum = 0, weights = 0;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var weight = (x < width / 2 ? 2 : 0) + (y < height * .12 || y >= height * .85 ? 1 : 0);
                var offset = (y * width + x) * 4;
                sum += weight * (.2126 * bytes[offset + 2] + .7152 * bytes[offset + 1] + .0722 * bytes[offset]);
                weights += weight;
            }
            return sum / (255 * weights);
        }

        internal static double Veil(double luminance, bool light, WallpaperVeil level)
        {
            var normal = Math.Min(.80, Math.Max(.30, .30 + .9 * ((light ? 1 - luminance : luminance) - .25)));
            var factor = level == WallpaperVeil.High ? 1.3 : level == WallpaperVeil.Low ? .7 : 1;
            return Math.Min(.90, Math.Max(.15, normal * factor));
        }
    }
}
