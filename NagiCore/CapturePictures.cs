using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    // Pictures of captures: screenshots decoded small, clips through Windows' own thumbnails and lengths.
    public sealed class CapturePictures
    {
        public const int TileWidth = 480;
        public const int ViewerWidth = 2560;

        private readonly ConcurrentDictionary<string, Task<ImageSource>> tiles = new ConcurrentDictionary<string, Task<ImageSource>>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, Task<TimeSpan?>> lengths = new ConcurrentDictionary<string, Task<TimeSpan?>>(StringComparer.OrdinalIgnoreCase);

        public void Clear()
        {
            tiles.Clear();
            lengths.Clear();
        }

        internal void Forget(string path)
        {
            tiles.TryRemove(path, out _);
            lengths.TryRemove(path, out _);
        }

        public Task<ImageSource> Tile(Capture capture) => tiles.GetOrAdd(capture.Path, path => ReadTile(capture));

        internal static Task<ImageSource> ReadTile(Capture capture) => Picture(capture, TileWidth);

        internal Task<ImageSource> ClipTile(string path) => tiles.GetOrAdd(path, file => Shell.Run(() => ShellFiles.Thumbnail(file, TileWidth)));
        internal void ForgetClipTile(string path) => tiles.TryRemove(path, out _);

        public Task<ImageSource> Full(Capture capture) => Picture(capture, ViewerWidth);

        public Task<TimeSpan?> Length(Capture capture) =>
            capture.IsClip ? lengths.GetOrAdd(capture.Path, path => Shell.Run(() => ShellFiles.Duration(path))) : Task.FromResult<TimeSpan?>(null);

        private static Task<ImageSource> Picture(Capture capture, int width) =>
            capture.IsClip
                ? Shell.Run(() => ShellFiles.Thumbnail(capture.Path, width))
                : Task.Run(() => Decode(capture.Path, width));

        private static ImageSource Decode(string path, int width)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    image.DecodePixelWidth = width;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is NotSupportedException || e is ArgumentException || e is InvalidOperationException)
            {
                NagiLog.Info($"Captures: can't read {path}: {e.Message}");
                return null;
            }
        }

        // The shell's thumbnail and property handlers want one single-threaded apartment.
        private static class Shell
        {
            private static readonly BlockingCollection<Action> Work = new BlockingCollection<Action>();
            private static int started;

            public static Task<T> Run<T>(Func<T> work)
            {
                if (Interlocked.Exchange(ref started, 1) == 0)
                {
                    var thread = new Thread(() =>
                    {
                        foreach (var next in Work.GetConsumingEnumerable()) next();
                    }) { IsBackground = true, Name = "Nagi shell pictures" };
                    thread.SetApartmentState(ApartmentState.STA);
                    thread.Start();
                }

                var done = new TaskCompletionSource<T>();
                Work.Add(() =>
                {
                    try
                    {
                        done.SetResult(work());
                    }
                    catch (Exception e)
                    {
                        done.SetException(e);
                    }
                });
                return done.Task;
            }
        }
    }

    internal static class ShellFiles
    {
        private static readonly Guid ImageFactory = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
        private static readonly Guid PropertyStore = new Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
        private static PropertyKey mediaDuration = new PropertyKey { Format = new Guid("64440490-4C8B-11D1-8B70-080036B11A03"), Id = 3 };
        private const int ThumbnailOnly = 0x8;
        private const int BiggerSizeOk = 0x1;
        private const ushort UnsignedLong = 21;

        public static ImageSource Thumbnail(string path, int width)
        {
            IntPtr bitmap = IntPtr.Zero;
            try
            {
                SHCreateItemFromParsingName(path, IntPtr.Zero, ImageFactory, out var factory);
                var size = new Size { Width = width, Height = width * 9 / 16 };
                if (factory.GetImage(size, ThumbnailOnly | BiggerSizeOk, out bitmap) != 0) return null;
                var picture = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                picture.Freeze();
                return picture;
            }
            catch (Exception e) when (e is COMException || e is ArgumentException || e is FileNotFoundException || e is UnauthorizedAccessException)
            {
                NagiLog.Info($"Captures: no thumbnail for {path}: {e.Message}");
                return null;
            }
            finally
            {
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            }
        }

        public static TimeSpan? Duration(string path)
        {
            try
            {
                var store = PropertyStore;
                SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref store, out var properties);
                try
                {
                    properties.GetValue(ref mediaDuration, out var value);
                    return value.Type == UnsignedLong && value.Value > 0 ? TimeSpan.FromTicks((long)value.Value) : (TimeSpan?)null;
                }
                finally
                {
                    Marshal.ReleaseComObject(properties);
                }
            }
            catch (Exception e) when (e is COMException || e is ArgumentException || e is FileNotFoundException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Size
        {
            public int Width;
            public int Height;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PropertyKey
        {
            public Guid Format;
            public uint Id;
        }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PropertyValue
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public ulong Value;
        }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemImageFactory
        {
            [PreserveSig]
            int GetImage(Size size, int flags, out IntPtr bitmap);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            void GetCount(out uint count);
            void GetAt(uint index, out PropertyKey key);
            void GetValue(ref PropertyKey key, out PropertyValue value);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(string path, IntPtr context, [MarshalAs(UnmanagedType.LPStruct)] Guid interfaceId,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHGetPropertyStoreFromParsingName(string path, IntPtr context, int flags, ref Guid interfaceId,
            [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr handle);
    }
}
