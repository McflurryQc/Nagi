using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Nagi.Core
{
    internal sealed class SoundPacks
    {
        public const string DefaultId = "nagi";
        private const string FolderName = "SoundPacks";
        private readonly string themeFolder;
        private readonly string shippedFolder;

        internal static IReadOnlyDictionary<InterfaceSound, string> Files { get; } = new Dictionary<InterfaceSound, string>
        {
            [InterfaceSound.Move] = "navigation.wav",
            [InterfaceSound.Select] = "activation.wav",
            [InterfaceSound.Back] = "back.wav",
            [InterfaceSound.Panel] = "panel.wav",
            [InterfaceSound.Startup] = "startup.wav"
        };

        private Pack fallback;
        public string CustomFolder { get; }
        public string DownloadedFolder { get; }
        public IReadOnlyList<Pack> Available { get; private set; } = Array.Empty<Pack>();

        public SoundPacks(string themeFolder, string dataFolder)
        {
            this.themeFolder = themeFolder;
            shippedFolder = Path.Combine(themeFolder, FolderName);
            CustomFolder = Path.Combine(dataFolder, FolderName);
            DownloadedFolder = Path.Combine(dataFolder, "DownloadedSoundPacks");
        }

        public void Refresh()
        {
            fallback = new Pack(DefaultId, "Nagi", true, Path.Combine(themeFolder, "Audio"));
            var downloaded = Directories(DownloadedFolder).Select(ReadDownloaded).Where(pack => pack != null)
                .OrderBy(pack => pack.Name, StringComparer.OrdinalIgnoreCase);
            Available = new[] { fallback }.Concat(downloaded).Concat(ReadPacks(shippedFolder, true)).Concat(ReadPacks(CustomFolder, false))
                .GroupBy(pack => pack.Id, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToArray();
        }

        public Pack Find(string id) => Available.FirstOrDefault(pack => pack.Id == DeckThemesAudio.SelectionId(id));

        public Clip DefaultClip(InterfaceSound sound) => fallback?.ClipFor(sound);

        public Clip Resolve(string id, InterfaceSound sound) => Find(id)?.ClipFor(sound) ?? DefaultClip(sound);

        private static IEnumerable<Pack> ReadPacks(string folder, bool bundled)
        {
            var prefix = bundled ? "bundled:" : "custom:";
            return Directories(folder).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Select(path => new Pack(DeckThemesAudio.SelectionId(prefix + Path.GetFileName(path)), Path.GetFileName(path), bundled, path))
                .Where(pack => pack.HasClips);
        }

        private static string[] Directories(string folder)
        {
            try { return Directory.GetDirectories(folder); }
            catch (Exception e) when (IsFileError(e)) { return Array.Empty<string>(); }
        }

        internal static Pack ReadDownloaded(string folder)
        {
            if (!Guid.TryParseExact(Path.GetFileName(folder), "D", out var id)) return null;
            try
            {
                var nameFile = new FileInfo(Path.Combine(folder, DeckThemesImport.NameFile));
                if (!nameFile.Exists || nameFile.Length > 1024) return null;
                var name = File.ReadAllText(nameFile.FullName).Trim();
                if (string.IsNullOrWhiteSpace(name)) return null;
                var pack = new Pack("deckthemes:" + id.ToString("D"), name, false, folder, id);
                return pack.HasClips ? pack : null;
            }
            catch (Exception e) when (IsFileError(e)) { return null; }
        }

        internal static bool IsFileError(Exception error) =>
            error is IOException || error is UnauthorizedAccessException || error is System.Security.SecurityException;

        internal sealed class Pack
        {
            private readonly Dictionary<InterfaceSound, Clip> clips = new Dictionary<InterfaceSound, Clip>();

            public Pack(string id, string name, bool bundled, string folder, Guid? downloadId = null)
            {
                Id = id;
                Name = name;
                Bundled = bundled;
                DownloadId = downloadId;
                foreach (var cue in Files)
                {
                    var clip = Clip.Read(Path.Combine(folder, cue.Value), cue.Key == InterfaceSound.Startup ? 3 : 1);
                    if (clip != null) clips.Add(cue.Key, clip);
                }
            }

            public string Id { get; }
            public string Name { get; }
            public bool Bundled { get; }
            public Guid? DownloadId { get; }
            public bool HasClips => clips.Count != 0;
            public Clip ClipFor(InterfaceSound sound) => clips.TryGetValue(sound, out var clip) ? clip : null;
        }

        internal sealed class Clip
        {
            private static readonly Guid PcmSubtype = new Guid("00000001-0000-0010-8000-00aa00389b71");
            private readonly long size;
            private readonly DateTime written;

            private Clip(string path, long size, DateTime written)
            {
                Path = path;
                this.size = size;
                this.written = written;
            }

            public string Path { get; }

            public bool Matches(Clip other) => other != null && size == other.size && written == other.written &&
                StringComparer.OrdinalIgnoreCase.Equals(Path, other.Path);

            public static Clip Read(string path, int seconds)
            {
                try
                {
                    using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new BinaryReader(stream, Encoding.ASCII))
                    {
                        if (stream.Length < 44 || stream.Length > 48000 * 4 * seconds + 65536 || Tag(reader) != "RIFF") return null;
                        var end = 8L + reader.ReadUInt32();
                        if (end > stream.Length || Tag(reader) != "WAVE") return null;

                        uint bytesPerSecond = 0;
                        ushort alignment = 0;
                        uint dataSize = 0;
                        while (stream.Position + 8 <= end)
                        {
                            var chunk = Tag(reader);
                            var size = reader.ReadUInt32();
                            var next = stream.Position + size + (size & 1);
                            if (next > end) return null;
                            if (chunk == "fmt " && !ReadFormat(reader, size, out bytesPerSecond, out alignment)) return null;
                            else if (chunk == "data") dataSize = size;
                            if (bytesPerSecond > 0 && dataSize > 0)
                            {
                                if (dataSize % alignment != 0 || dataSize > bytesPerSecond * seconds) return null;
                                return new Clip(path, stream.Length, File.GetLastWriteTimeUtc(path));
                            }
                            stream.Position = next;
                        }
                    }
                }
                catch (Exception e) when (IsFileError(e)) { }
                return null;
            }

            private static bool ReadFormat(BinaryReader reader, uint size, out uint bytesPerSecond, out ushort alignment)
            {
                bytesPerSecond = 0;
                alignment = 0;
                if (size < 16) return false;
                var type = reader.ReadUInt16();
                var channels = reader.ReadUInt16();
                var rate = reader.ReadUInt32();
                bytesPerSecond = reader.ReadUInt32();
                alignment = reader.ReadUInt16();
                var bits = reader.ReadUInt16();
                if (channels < 1 || channels > 2 || (rate != 44100 && rate != 48000) || bits != 16 ||
                    alignment != channels * 2 || bytesPerSecond != rate * alignment) return false;
                if (type == 1) return true;
                if (type != 0xfffe || size < 40 || reader.ReadUInt16() < 22 || reader.ReadUInt16() != 16) return false;
                reader.ReadUInt32();
                var subtype = reader.ReadBytes(16);
                return subtype.Length == 16 && new Guid(subtype) == PcmSubtype;
            }

            private static string Tag(BinaryReader reader) => new string(reader.ReadChars(4));
        }
    }
}
