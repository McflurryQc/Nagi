using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Nagi.Core
{
    internal sealed class WallpaperImport
    {
        internal WallpaperSource Source;
        internal WallpaperClip Clip;
        internal System.Windows.Media.Imaging.BitmapSource Thumbnail;
        internal string Version;
    }

    public sealed partial class WallpaperSources
    {
        internal async Task<WallpaperImport> Import(string path, bool video, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            path = Path.GetFullPath(path);
            var extension = Path.GetExtension(path);
            if (!Accepts(extension, video))
                return null;

            Directory.CreateDirectory(Folder);
            if ((File.GetAttributes(Folder) & FileAttributes.ReparsePoint) != 0) return null;
            var existing = path.StartsWith(Folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            var name = existing ? path.Substring(Folder.Length + 1) : Path.GetFileName(path);
            var destination = Path.Combine(Folder, name);
            for (var n = 2; !existing && (File.Exists(destination) || Directory.Exists(destination)); n++)
            {
                name = $"{Path.GetFileNameWithoutExtension(path)} ({n}){extension}";
                destination = Path.Combine(Folder, name);
            }

            var key = (video ? "live:" : "file:") + name;
            if (existing && Resolve(key) == null) return null;
            string staged = null;
            try
            {
                if (!existing)
                {
                    // Keep incomplete files outside the watched folder, on the same volume.
                    var temp = Path.Combine(Path.GetDirectoryName(Folder), Guid.NewGuid().ToString("N") + extension);
                    using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
                    using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                    {
                        staged = temp;
                        await input.CopyToAsync(output, 81920, token);
                    }
                }

                var candidate = staged ?? path;
                WallpaperClip clip = null;
                var version = WallpaperClips.Version(candidate);
                if (video)
                {
                    clip = await Clips.Read(key, new WallpaperSource(key, name, candidate), true, token);
                    if (clip?.Source == null) return null;
                }
                var thumbnail = await Task.Run(() => WallpaperPictures.Thumbnail(clip?.Poster ?? candidate), token);
                if (thumbnail == null || version == null || WallpaperClips.Version(candidate) != version) return null;

                token.ThrowIfCancellationRequested();
                if (staged != null)
                {
                    File.Move(staged, destination);
                    staged = null;
                }
                var source = Resolve(key);
                if (source == null) return null;
                if (clip != null) clip.Source = source;
                return new WallpaperImport { Source = source, Clip = clip, Thumbnail = thumbnail, Version = version };
            }
            finally
            {
                if (staged != null) File.Delete(staged);
            }
        }
    }
}
