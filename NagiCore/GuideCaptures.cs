using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;

namespace Nagi.Core
{
    // Keep only the newest tile for this game session. A visit can end while the tile is loading.
    internal sealed class GuideCaptures : IDisposable
    {
        private readonly Guid game;
        private readonly string profile;
        private readonly ulong account;
        private readonly Func<IReadOnlyList<Capture>> read;
        private readonly Func<Capture, Task<ImageSource>> decode;
        private readonly Func<DateTime> now;
        private DateTime next, written;
        private long length;
        private Task pending;
        private bool disposed;

        public Capture Latest { get; private set; }
        public ImageSource Thumbnail { get; private set; }
        public int Revision { get; private set; }

        public GuideCaptures(Guid game, string profile, ulong account, Func<IReadOnlyList<Capture>> read,
            Func<DateTime> now = null, Func<Capture, Task<ImageSource>> decode = null)
        {
            this.game = game;
            this.profile = profile;
            this.account = account;
            this.read = read;
            this.now = now ?? (() => DateTime.UtcNow);
            this.decode = decode ?? CapturePictures.ReadTile;
        }

        public bool Matches(Guid id, string path, ulong steamId) =>
            !disposed && game == id && profile == path && account == steamId;

        public Task Refresh()
        {
            if (disposed) return Task.CompletedTask;
            if (pending != null && !pending.IsCompleted) return pending;
            if (now() < next) return Task.CompletedTask;
            return pending = Load();
        }

        private async Task Load()
        {
            try
            {
                // CaptureIndex returns the newest match first. Files may disappear while it enumerates.
                var result = await Task.Run(() =>
                {
                    var latest = read()?.FirstOrDefault(c => File.Exists(c.Path));
                    if (latest == null) return null;
                    var file = new FileInfo(latest.Path);
                    return new { Item = latest, file.LastWriteTimeUtc, file.Length };
                });
                if (disposed) return;
                if (result == null)
                {
                    Clear();
                    return;
                }
                var item = result.Item;
                if (Latest != null && Latest.Path == item.Path && Latest.Taken == item.Taken &&
                    written == result.LastWriteTimeUtc && length == result.Length) return;

                var image = await decode(item);
                if (disposed || image == null) return;
                Latest = item;
                Thumbnail = image;
                written = result.LastWriteTimeUtc;
                length = result.Length;
                Revision++;
            }
            catch (Exception e) { NagiLog.Error("Guide capture", e); }
            finally { next = now().AddSeconds(3); }
        }

        private void Clear()
        {
            if (Latest == null) return;
            Latest = null;
            Thumbnail = null;
            Revision++;
        }

        public void Dispose()
        {
            disposed = true;
            Clear();
        }
    }
}
