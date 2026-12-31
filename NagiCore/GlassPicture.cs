using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    // The background picture behind glass, decoded small from its file, blurred; drawn many times larger, the
    // small copy is the rest of the blur.
    public static class GlassPicture
    {
        public const int DecodeWidth = 240;
        public const int BlurRadius = 5;

        public static BitmapSource Blur(string path)
        {
            var picture = ArtLoader.Decode(path, DecodeWidth);
            return Blur(picture);
        }

        internal static BitmapSource Blur(BitmapSource picture, int width = DecodeWidth, int radius = BlurRadius, GlassTone tone = null)
        {
            if (picture == null) return null;
            if (picture.PixelWidth > width)
            {
                var scale = width / (double)picture.PixelWidth;
                picture = new TransformedBitmap(picture, new ScaleTransform(scale, scale));
            }
            var converted = new FormatConvertedBitmap(picture, PixelFormats.Pbgra32, null, 0);
            var pixelWidth = converted.PixelWidth;
            var height = converted.PixelHeight;
            var pixels = new byte[pixelWidth * height * 4];
            converted.CopyPixels(pixels, pixelWidth * 4, 0);
            BoxBlur.Apply(pixels, pixelWidth, height, radius);
            tone?.Apply(pixels);
            var blurred = BitmapSource.Create(pixelWidth, height, 96, 96, PixelFormats.Pbgra32, null, pixels, pixelWidth * 4);
            blurred.Freeze();
            return blurred;
        }

        // Where an Image lays a picture out in its slot, as WPF does: scaled for the stretch, then aligned, except that a
        // picture larger than its slot under Stretch alignment is pinned to the top left.
        public static Rect Place(Size picture, Rect slot, Stretch stretch, HorizontalAlignment horizontal, VerticalAlignment vertical)
        {
            if (picture.Width <= 0 || picture.Height <= 0 || slot.IsEmpty) return slot;
            var scaleX = slot.Width / picture.Width;
            var scaleY = slot.Height / picture.Height;
            double width, height;
            switch (stretch)
            {
                case Stretch.None:
                    width = picture.Width;
                    height = picture.Height;
                    break;
                case Stretch.Fill:
                    return slot;
                case Stretch.Uniform:
                    width = picture.Width * Math.Min(scaleX, scaleY);
                    height = picture.Height * Math.Min(scaleX, scaleY);
                    break;
                default:
                    width = picture.Width * Math.Max(scaleX, scaleY);
                    height = picture.Height * Math.Max(scaleX, scaleY);
                    break;
            }

            return new Rect(slot.X + Offset(slot.Width, width, Share(horizontal, width > slot.Width)),
                slot.Y + Offset(slot.Height, height, Share(vertical, height > slot.Height)), width, height);
        }

        private static double Share(HorizontalAlignment alignment, bool larger)
        {
            switch (alignment)
            {
                case HorizontalAlignment.Left: return 0;
                case HorizontalAlignment.Right: return 1;
                case HorizontalAlignment.Stretch: return larger ? 0 : 0.5;
                default: return 0.5;
            }
        }

        private static double Share(VerticalAlignment alignment, bool larger)
        {
            switch (alignment)
            {
                case VerticalAlignment.Top: return 0;
                case VerticalAlignment.Bottom: return 1;
                case VerticalAlignment.Stretch: return larger ? 0 : 0.5;
                default: return 0.5;
            }
        }

        private static double Offset(double room, double size, double share) => (room - size) * share;
    }

    // The most recently used pictures, by path; the oldest goes when it is full.
    public sealed class PictureCache<T> where T : class
    {
        private readonly int capacity;
        private readonly Dictionary<string, LinkedListNode<KeyValuePair<string, T>>> entries;
        private readonly LinkedList<KeyValuePair<string, T>> order = new LinkedList<KeyValuePair<string, T>>();

        public PictureCache(int capacity, StringComparer comparer = null)
        {
            this.capacity = Math.Max(1, capacity);
            entries = new Dictionary<string, LinkedListNode<KeyValuePair<string, T>>>(comparer ?? StringComparer.OrdinalIgnoreCase);
        }

        public int Count => entries.Count;

        public T Get(string path)
        {
            if (path == null || !entries.TryGetValue(path, out var node)) return null;
            order.Remove(node);
            order.AddFirst(node);
            return node.Value.Value;
        }

        public void Add(string path, T value)
        {
            if (path == null || value == null) return;
            Remove(path);
            var node = order.AddFirst(new KeyValuePair<string, T>(path, value));
            entries[path] = node;
            while (entries.Count > capacity)
            {
                entries.Remove(order.Last.Value.Key);
                order.RemoveLast();
            }
        }

        public void Remove(string path)
        {
            if (!entries.TryGetValue(path, out var node)) return;
            order.Remove(node);
            entries.Remove(path);
        }

        public void Clear()
        {
            entries.Clear();
            order.Clear();
        }
    }
}
