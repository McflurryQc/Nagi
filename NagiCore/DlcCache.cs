using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    internal sealed class DlcCache<T>
    {
        public static readonly TimeSpan Fresh = TimeSpan.FromHours(24);

        public sealed class Entry
        {
            public DateTime SavedAt { get; set; }
            public T Value { get; set; }
        }

        private readonly string path;
        private readonly Func<DateTime> now;
        private readonly object gate = new object();
        private Dictionary<string, Entry> entries;
        private Task writes = Task.CompletedTask;
        private int savedVersion;
        private int version;

        public DlcCache(string path, Func<DateTime> now)
        {
            this.path = path;
            this.now = now ?? (() => DateTime.UtcNow);
        }

        public bool TryGet(string key, out T value, out bool fresh)
        {
            lock (gate)
            {
                if (Load().TryGetValue(key, out var entry) && entry != null && entry.Value != null)
                {
                    value = entry.Value;
                    fresh = now() - entry.SavedAt.ToUniversalTime() < Fresh;
                    return true;
                }
            }

            value = default;
            fresh = false;
            return false;
        }

        public Task Keep(string key, T value)
        {
            lock (gate)
            {
                Load()[key] = new Entry { SavedAt = now().ToUniversalTime(), Value = value };
                if (path == null) return Task.CompletedTask;
                version++;
                writes = writes.ContinueWith(_ => Save(), TaskScheduler.Default);
                return writes;
            }
        }

        private Dictionary<string, Entry> Load()
        {
            if (entries != null) return entries;
            try
            {
                if (path != null && File.Exists(path))
                    entries = Serializer().Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                NagiLog.Info("Steam DLC: kept data unreadable (" + e.GetType().Name + ")");
            }

            return entries ?? (entries = new Dictionary<string, Entry>());
        }

        private void Save()
        {
            Dictionary<string, Entry> snapshot;
            int writing;
            lock (gate)
            {
                writing = version;
                if (writing == savedVersion) return;
                snapshot = new Dictionary<string, Entry>(entries);
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var part = path + ".part";
                File.WriteAllText(part, Serializer().Serialize(snapshot));
                if (File.Exists(path)) File.Replace(part, path, null);
                else File.Move(part, path);
                lock (gate) savedVersion = writing;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException)
            {
                NagiLog.Info("Steam DLC: data not saved (" + e.GetType().Name + ")");
            }
        }

        private static JavaScriptSerializer Serializer() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    }
}
