using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    internal static class BackdropBlur
    {
        private const int MaxWidth = 800;
        private static readonly PictureCache<BitmapSource> Copies = new PictureCache<BitmapSource>(12);
        private static readonly SemaphoreSlim Worker = new SemaphoreSlim(1);
        private static readonly ConditionalWeakTable<BitmapSource, Identity> Sources = new ConditionalWeakTable<BitmapSource, Identity>();

        // A new decode is a new revision, even when Playnite reuses the file name.
        private sealed class Identity
        {
            internal readonly string Key = Guid.NewGuid().ToString("N");
        }

        // Radius in pixels on the 800-wide reference image.
        internal static double Radius(int strength)
        {
            if (strength <= 20) return strength / 20d;
            if (strength <= 25) return 1 + (strength - 20) * .1;
            if (strength <= 50) return 1.5 + (strength - 25) * .14;
            if (strength <= 75) return 5 + (strength - 50) * .24;
            return 11 + (strength - 75) * .36;
        }

        internal static async Task<ImageSource> Prepare(BitmapSource source, int strength, CancellationToken cancel = default)
        {
            if (source == null || strength <= 0) return source;
            if (cancel.IsCancellationRequested) return null;
            try
            {
                if (!source.IsFrozen) source = (BitmapSource)source.GetCurrentValueAsFrozen();
                var width = Math.Min(source.PixelWidth, MaxWidth);
                width = Math.Max(1, Math.Min(width, (int)(MaxWidth * (double)source.PixelWidth / source.PixelHeight)));
                var maximum = Math.Max(1, Math.Round(width / 40d));
                var radius = Radius(strength) * maximum / 20;
                var lower = (int)radius;
                var first = lower == 0 ? source : await Copy(source, width, lower, cancel).ConfigureAwait(false);
                if (radius == lower) return first;
                var second = await Copy(source, width, lower + 1, cancel).ConfigureAwait(false);

                // Keep the native detail at the sharp end. Only bounded bitmap copies enter the cache.
                var area = new Rect(0, 0, source.Width, source.Height);
                var drawing = new DrawingGroup();
                using (var context = drawing.Open())
                {
                    context.DrawImage(first, area);
                    context.PushOpacity(radius - lower);
                    context.DrawImage(second, area);
                    context.Pop();
                }
                var picture = new DrawingImage(drawing);
                picture.Freeze();
                return picture;
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception error)
            {
                NagiLog.Error("Could not soften backdrop", error);
                return source;
            }
        }

        private static async Task<BitmapSource> Copy(BitmapSource source, int width, int pixels, CancellationToken cancel)
        {
            var id = Sources.GetValue(source, _ => new Identity()).Key + "|" + pixels;
            lock (Copies)
            {
                var cached = Copies.Get(id);
                if (cached != null) return cached;
            }
            await Worker.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                lock (Copies)
                {
                    var cached = Copies.Get(id);
                    if (cached != null) return cached;
                }
                var result = await Task.Run(() => GlassPicture.Blur(source, width, pixels), cancel).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
                lock (Copies) Copies.Add(id, result);
                return result;
            }
            finally { Worker.Release(); }
        }
    }
}
