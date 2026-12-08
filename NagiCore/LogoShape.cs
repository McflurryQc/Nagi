using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    public enum LogoBox { Home, Band }

    public static class LogoShape
    {
        public static BitmapSource Trim(BitmapSource source)
        {
            var width = source.PixelWidth;
            var height = source.PixelHeight;
            var bitmap = source.Format == PixelFormats.Bgra32 || source.Format == PixelFormats.Pbgra32
                ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            var stride = checked(width * 4);
            var pixels = new byte[checked(height * stride)];
            bitmap.CopyPixels(pixels, stride, 0);
            int left = width, top = height, right = -1, bottom = -1;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    if (pixels[y * stride + x * 4 + 3] <= 8) continue;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = y;
                }
            }

            if (right < left || (left == 0 && top == 0 && right == width - 1 && bottom == height - 1)) return source;
            var cropped = new CroppedBitmap(source, new Int32Rect(left, top, right - left + 1, bottom - top + 1));
            cropped.Freeze();
            return cropped;
        }

        public static Size Fit(double width, double height, LogoBox box)
        {
            if (width <= 0 || height <= 0) return new Size();
            var area = box == LogoBox.Band ? 26000 : 57000;
            var maxWidth = box == LogoBox.Band ? 420 : 560;
            var maxHeight = box == LogoBox.Band ? 112 : 200;
            var scale = Math.Min(Math.Sqrt(area / (width * height)), Math.Min(maxWidth / width, maxHeight / height));
            return new Size(width * scale, height * scale);
        }
    }
}
