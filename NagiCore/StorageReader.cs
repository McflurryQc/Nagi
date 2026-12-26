using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Nagi.Core
{
    internal static class StorageReader
    {
        private static readonly SemaphoreSlim Workers = new SemaphoreSlim(4);

        // A timed-out Windows call still owns its worker until it actually finishes.
        internal static async Task<T> Probe<T>(Func<T> read, CancellationToken token, int timeout = 3000) where T : class
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(timeout);
                try
                {
                    await Workers.WaitAsync(deadline.Token).ConfigureAwait(false);
                    var work = Task.Run(() =>
                    {
                        try { return read(); }
                        catch (Exception e) { NagiLog.Error("Storage probe", e); return null; }
                        finally { Workers.Release(); }
                    });
                    var timer = Task.Delay(Timeout.Infinite, deadline.Token);
                    await Task.WhenAny(work, timer).ConfigureAwait(false);
                    return deadline.IsCancellationRequested ? null : await work.ConfigureAwait(false);
                }
                catch (OperationCanceledException) { return null; }
                finally { deadline.Cancel(); }
            }
        }

        private sealed class Locations
        {
            internal readonly Dictionary<string, List<string>> Paths = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            internal readonly HashSet<string> Remote = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private static Locations Discover()
        {
            var found = new Locations();
            foreach (var drive in DriveInfo.GetDrives())
                if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable)
                    found.Remote.Add(drive.Name);

            var name = new StringBuilder(1024);
            var handle = FindFirstVolume(name, name.Capacity);
            if (handle != new IntPtr(-1))
            {
                try
                {
                    do
                    {
                        var paths = new char[32768];
                        var id = name.ToString();
                        if (!GetVolumePathNamesForVolumeName(id, paths, paths.Length, out var count)) continue;
                        var roots = new string(paths, 0, count).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries)
                            .Where(p => p.Length >= 3 && p[1] == ':' && !found.Remote.Contains(p.Substring(0, 3)))
                            .OrderBy(p => p.Length).ToList();
                        if (roots.Count > 0) found.Paths[id] = roots;
                    } while (FindNextVolume(handle, name, name.Capacity));
                }
                finally { FindVolumeClose(handle); }
            }
            foreach (var root in Environment.GetLogicalDrives())
                if (!found.Remote.Contains(root) && !found.Paths.Values.Any(paths => paths.Contains(root, StringComparer.OrdinalIgnoreCase)))
                    found.Paths[root] = new List<string> { root };
            return found;
        }

        public static async Task<List<StorageVolume>> Load(List<StorageGame> games, CancellationToken token)
        {
            var found = await Probe(Discover, token).ConfigureAwait(false);
            if (found == null) return null;
            var reads = found.Paths.Select(async pair =>
            {
                var root = pair.Value[0];
                var volume = await Probe(() => Read(root), token).ConfigureAwait(false) ?? new StorageVolume();
                volume.Id = pair.Key;
                volume.Roots = pair.Value.ToArray();
                return volume;
            });
            var volumes = await Task.WhenAll(reads).ConfigureAwait(false);
            return token.IsCancellationRequested ? null : StorageVolume.Group(volumes, games, found.Remote);
        }

        private static StorageVolume Read(string path)
        {
            if (!GetDiskFreeSpaceEx(path, out var available, out var total, out var free)) return null;
            var label = new StringBuilder(261);
            GetVolumeInformation(path, label, label.Capacity, out _, out _, out _, null, 0);
            return new StorageVolume { Total = total, Free = free, Available = available, Label = label.ToString() };
        }

        public static string Verify(string folder, string id)
        {
            if (folder == null || id == null || !id.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase)) return null;
            if (!Directory.Exists(folder)) return null;
            var root = new StringBuilder(32768);
            var actual = new StringBuilder(1024);
            if (!GetVolumePathName(folder, root, root.Capacity) ||
                !GetVolumeNameForVolumeMountPoint(root.ToString(), actual, actual.Capacity) ||
                !string.Equals(id, actual.ToString(), StringComparison.OrdinalIgnoreCase)) return null;
            return folder;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindFirstVolume(StringBuilder name, int length);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool FindNextVolume(IntPtr handle, StringBuilder name, int length);
        [DllImport("kernel32.dll")]
        private static extern bool FindVolumeClose(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetVolumePathNamesForVolumeName(string name, [Out] char[] paths, int length, out int count);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetDiskFreeSpaceEx(string path, out long available, out long total, out long free);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetVolumeInformation(string path, StringBuilder label, int length,
            out uint serial, out uint max, out uint flags, StringBuilder fs, int size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetVolumePathName(string path, StringBuilder root, int size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetVolumeNameForVolumeMountPoint(string path, StringBuilder name, int size);
    }
}
