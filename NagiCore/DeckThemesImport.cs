using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    internal static class DeckThemesImport
    {
        internal const string NameFile = "name.txt";
        private const string StagingPrefix = ".import-";
        private const int ManifestLimit = 64 * 1024;
        private const int CueLimit = 8 * 1024 * 1024;
        private static readonly object PublishLock = new object();
        private static readonly IReadOnlyDictionary<InterfaceSound, string[]> Events = new Dictionary<InterfaceSound, string[]>
        {
            [InterfaceSound.Move] = new[] { "deck_ui_navigation.wav", "deck_ui_misc_10.wav", "deck_ui_tile_scroll.wav" },
            [InterfaceSound.Select] = new[] { "deck_ui_default_activation.wav", "deck_ui_into_game_detail.wav" },
            [InterfaceSound.Back] = new[] { "deck_ui_hide_modal.wav", "deck_ui_out_of_game_detail.wav", "deck_ui_side_menu_fly_out.wav" },
            [InterfaceSound.Panel] = new[] { "deck_ui_side_menu_fly_in.wav", "deck_ui_show_modal.wav" },
            [InterfaceSound.Startup] = new[] { "deck_ui_startup.wav", "startup.wav" }
        };

        internal static string Folder(string root, Guid id) => Path.Combine(root, id.ToString("D"));

        internal static void Uninstall(string root, Guid id)
        {
            var target = Folder(root, id);
            var detached = Path.Combine(root, StagingPrefix + "removed-" + Guid.NewGuid().ToString("N"));
            lock (PublishLock)
            {
                FileAttributes attributes;
                try { attributes = File.GetAttributes(target); }
                catch (Exception e) when (e is DirectoryNotFoundException || e is FileNotFoundException) { return; }
                if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                    throw new IOException("The sound pack is not a local download folder.");
                Directory.Move(target, detached);
            }
            Remove(detached);
        }

        // A crash during a download or preview leaves its staging folder behind. Nothing is staged before Nagi Core starts.
        internal static void RemoveLeftovers(string root)
        {
            string[] leftovers;
            try { leftovers = Directory.GetDirectories(root, StagingPrefix + "*"); }
            catch (Exception e) when (SoundPacks.IsFileError(e)) { return; }
            foreach (var folder in leftovers) Remove(folder);
        }

        public static void Install(byte[] zip, string root, DeckThemesPack pack, CancellationToken token)
        {
            using (var prepared = Prepare(zip, root, pack, token))
                prepared.Publish(token);
        }

        internal static PreparedPack Prepare(byte[] zip, string root, DeckThemesPack pack, CancellationToken token)
        {
            using (var source = new MemoryStream(zip, writable: false))
            using (var archive = new ZipArchive(source, ZipArchiveMode.Read))
            {
                var entries = ReadEntries(archive);
                var manifestPath = entries.Keys.SingleOrDefault(path => string.Equals(Path.GetFileName(path), "pack.json", StringComparison.OrdinalIgnoreCase));
                if (manifestPath == null) throw new InvalidDataException("The sound pack manifest is missing.");
                var manifest = ReadManifest(entries[manifestPath]);
                if (manifest.Music || (!string.IsNullOrWhiteSpace(manifest.Id) && !string.Equals(manifest.Id, pack.Id.ToString("D"), StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("The download is not the requested sound pack.");

                var parent = manifestPath.Substring(0, manifestPath.LastIndexOf('/') + 1);
                var ignored = new HashSet<string>((manifest.Ignore ?? Array.Empty<string>()).Select(ArchivePath)
                    .Where(path => path != null), StringComparer.OrdinalIgnoreCase);
                var mappings = (manifest.Mappings ?? new Dictionary<string, string[]>())
                    .ToLookup(item => ArchivePath(item.Key), item => item.Value ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

                var staging = Path.Combine(root, StagingPrefix + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(staging);
                    var count = 0;
                    foreach (var cue in SoundPacks.Files)
                    {
                        token.ThrowIfCancellationRequested();
                        var names = Candidates(pack, cue.Key).Where(name => !ignored.Contains(name))
                            .SelectMany(name => mappings.Contains(name) ? mappings[name].SelectMany(values => values) : new[] { name });
                        foreach (var name in names.Select(ArchivePath).Where(path => path != null && !ignored.Contains(path))
                            .Distinct(StringComparer.OrdinalIgnoreCase).Take(12))
                        {
                            token.ThrowIfCancellationRequested();
                            if (!entries.TryGetValue(parent + name, out var entry) || !CanRead(entry, CueLimit)) continue;
                            using (var clip = ReadEntry(entry, CueLimit))
                            {
                                var wave = ImportedWave.Convert(clip, cue.Key == InterfaceSound.Startup ? 3 : 1);
                                if (wave == null) continue;
                                File.WriteAllBytes(Path.Combine(staging, cue.Value), wave);
                                count++;
                                break;
                            }
                        }
                    }

                    if (count == 0) throw new InvalidDataException("The sound pack has no usable menu cues.");
                    File.WriteAllText(Path.Combine(staging, NameFile), pack.Name, Encoding.UTF8);
                    token.ThrowIfCancellationRequested();
                    return new PreparedPack(staging, Folder(root, pack.Id), pack);
                }
                catch
                {
                    Remove(staging);
                    throw;
                }
            }
        }

        internal sealed class PreparedPack : IDisposable
        {
            private readonly string staging;
            private readonly string target;
            private readonly DeckThemesPack pack;

            internal PreparedPack(string staging, string target, DeckThemesPack pack)
            {
                this.staging = staging;
                this.target = target;
                this.pack = pack;
            }

            public string Id => pack.SoundPackId;

            public SoundPacks.Pack Read() => new SoundPacks.Pack(Id, pack.Name, false, staging);

            public void Publish(CancellationToken token)
            {
                lock (PublishLock)
                {
                    token.ThrowIfCancellationRequested();
                    DeckThemesImport.Publish(staging, target, pack);
                }
            }

            public void Dispose() => Remove(staging);
        }

        private static IEnumerable<string> Candidates(DeckThemesPack pack, InterfaceSound cue)
        {
            var featured = DeckThemesAudio.ConsolePacks.FirstOrDefault(item => item.Id == pack.Id);
            if (featured != null)
            {
                if (cue == InterfaceSound.Panel && featured.Name != "Xbox One") yield return "deck_ui_show_modal.wav";
                if (cue == InterfaceSound.Startup)
                {
                    yield return featured.Name == "Xbox 360" ? "Welcome.wav" :
                        featured.Name == "PS5" ? "deck_ui_toast.wav" : "deck_ui_launch_game.wav";
                }
            }
            foreach (var name in Events[cue]) yield return name;
        }

        private static Dictionary<string, ZipArchiveEntry> ReadEntries(ZipArchive archive)
        {
            if (archive.Entries.Count > 2000) throw new InvalidDataException("The sound pack has too many files.");
            var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
            {
                var path = ArchivePath(entry.FullName);
                if (path == null) continue;
                if (files.ContainsKey(path)) throw new InvalidDataException("The sound pack contains duplicate files.");
                files.Add(path, entry);
            }
            if (files.Keys.Count(path => string.Equals(Path.GetFileName(path), "pack.json", StringComparison.OrdinalIgnoreCase)) > 1)
                throw new InvalidDataException("The download contains multiple packs.");
            return files;
        }

        private static string ArchivePath(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 512) return null;
            var normalized = path.Replace('\\', '/');
            return normalized.Split('/').Any(part => part == "" || part == "." || part == ".." ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ? null : normalized;
        }

        private static bool CanRead(ZipArchiveEntry entry, int limit) => entry.Length > 0 && entry.Length <= limit;

        private static MemoryStream ReadEntry(ZipArchiveEntry entry, int limit)
        {
            if (!CanRead(entry, limit)) throw new InvalidDataException("A sound pack entry exceeds the size limit.");
            var data = new byte[(int)entry.Length];
            using (var stream = entry.Open())
            {
                var offset = 0;
                while (offset < data.Length)
                {
                    var read = stream.Read(data, offset, data.Length - offset);
                    if (read == 0) throw new InvalidDataException("The sound pack entry is truncated.");
                    offset += read;
                }
                if (stream.ReadByte() != -1) throw new InvalidDataException("The sound pack entry exceeds its stated length.");
            }
            return new MemoryStream(data, writable: false);
        }

        private static PackManifest ReadManifest(ZipArchiveEntry entry)
        {
            using (var stream = ReadEntry(entry, ManifestLimit))
            using (var reader = new StreamReader(stream))
            {
                try
                {
                    var manifest = new JavaScriptSerializer { MaxJsonLength = ManifestLimit, RecursionLimit = 16 }
                        .Deserialize<PackManifest>(reader.ReadToEnd());
                    return manifest ?? throw new InvalidDataException("The sound pack manifest is empty.");
                }
                catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
                {
                    throw new InvalidDataException("The sound pack manifest is invalid.", e);
                }
            }
        }

        private static void Publish(string staging, string target, DeckThemesPack pack)
        {
            if (!Directory.Exists(target))
            {
                Directory.Move(staging, target);
                return;
            }

            if (SoundPacks.ReadDownloaded(target) != null) return;
            var previous = staging + "-previous";
            Directory.Move(target, previous);
            try { Directory.Move(staging, target); }
            catch
            {
                Directory.Move(previous, target);
                throw;
            }
            Remove(previous);
        }

        private static void Remove(string folder)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
            catch (Exception e) when (SoundPacks.IsFileError(e)) { NagiLog.Error("Sound packs: could not remove import files", e); }
        }

        private sealed class PackManifest
        {
            public string Id { get; set; }
            public bool Music { get; set; }
            public string[] Ignore { get; set; }
            public Dictionary<string, string[]> Mappings { get; set; }
        }
    }
}
