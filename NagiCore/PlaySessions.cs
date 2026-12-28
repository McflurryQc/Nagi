using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Playnite.SDK;

namespace Nagi.Core
{
    public struct PlaySession
    {
        public PlaySession(DateTime start, ulong seconds)
        {
            Start = start;
            Seconds = seconds;
        }

        // Local time.
        public DateTime Start { get; }
        public ulong Seconds { get; }
    }

    public static class PlaySessionFile
    {
        public static IReadOnlyList<PlaySession> Parse(string json) => Read(json) ?? Array.Empty<PlaySession>();

        internal static IReadOnlyList<PlaySession> Read(string json)
        {
            var file = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as Dictionary<string, object>;
            if (file == null || !file.TryGetValue("Items", out var items) || !(items is IList list)) return null;
            var sessions = new List<PlaySession>();
            foreach (var item in list.OfType<Dictionary<string, object>>())
            {
                if (!item.TryGetValue("DateSession", out var date) || !item.TryGetValue("ElapsedSeconds", out var elapsed)) continue;
                if (!(date is string text) || !DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var start)) continue;
                ulong seconds;
                try { seconds = Convert.ToUInt64(elapsed, CultureInfo.InvariantCulture); }
                catch (Exception e) when (e is FormatException || e is InvalidCastException || e is OverflowException) { continue; }
                var local = start.Kind == DateTimeKind.Local ? start : DateTime.SpecifyKind(start, DateTimeKind.Utc).ToLocalTime();
                sessions.Add(new PlaySession(local, seconds));
            }

            return sessions.OrderBy(s => s.Start).ToList();
        }
    }

    public enum PlaySessionFileState { Missing, Readable, Unreadable }

    public sealed class PlaySessions
    {
        public static readonly Guid AddonId = Guid.Parse("afbb1a0d-04a1-4d0c-9afa-c6e42ca855b4");

        private readonly string folder;

        public PlaySessions(string folder)
        {
            this.folder = folder;
        }

        public static PlaySessions Find(IPlayniteAPI api)
        {
            if (!api.Addons.Plugins.Any(p => p.Id == AddonId))
            {
                NagiLog.Info("GameActivity: the add-on is not installed");
                return null;
            }

            return new PlaySessions(Path.Combine(api.Paths.ExtensionsDataPath, AddonId.ToString(), "GameActivity"));
        }

        public IReadOnlyList<PlaySession> For(Guid gameId)
        {
            Read(gameId, out var sessions);
            return sessions;
        }

        // GameActivity rewrites a game's file when a session ends, so its date bounds that game's latest session.
        public DateTime? Written(Guid gameId)
        {
            try
            {
                var file = new FileInfo(Path.Combine(folder, gameId + ".json"));
                return file.Exists ? file.LastWriteTime : (DateTime?)null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return null; }
        }

        public PlaySessionFileState Read(Guid gameId, out IReadOnlyList<PlaySession> sessions)
        {
            var name = gameId + ".json";
            var file = Path.Combine(folder, name);
            sessions = Array.Empty<PlaySession>();
            try
            {
                var parsed = PlaySessionFile.Read(File.ReadAllText(file));
                if (parsed == null)
                {
                    NagiLog.Info("GameActivity: invalid session file " + name);
                    return PlaySessionFileState.Unreadable;
                }

                sessions = parsed;
                return PlaySessionFileState.Readable;
            }
            catch (FileNotFoundException) { return PlaySessionFileState.Missing; }
            catch (DirectoryNotFoundException) { return PlaySessionFileState.Missing; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                NagiLog.Info("GameActivity: could not read " + name + " (" + e.GetType().Name + ")");
                return PlaySessionFileState.Unreadable;
            }
        }
    }
}
