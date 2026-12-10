using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Playnite.SDK;

namespace Nagi.Core
{
    // UniPlaySong pauses its music while its live settings say a video plays. Its settings come from the add-on's own
    // object: asking Playnite for them can hand back a copy the player never reads.
    public sealed class MusicHold
    {
        private static readonly Guid UniPlaySongId = new Guid("a1b2c3d4-e5f6-7890-abcd-ef1234567890");
        private const string Flag = "VideoIsPlaying";

        private readonly IPlayniteAPI api;
        private object settings;
        private bool missingLogged;

        public MusicHold(IPlayniteAPI api) => this.api = api;

        public void Hold(bool videoPlaying)
        {
            try
            {
                var target = settings ?? (settings = Find());
                var property = target?.GetType().GetProperty(Flag);
                if (property == null || !property.CanWrite || property.PropertyType != typeof(bool))
                {
                    settings = null;
                    if (!missingLogged) NagiLog.Info("Music: UniPlaySong's video flag was not found; music plays on under trailers");
                    missingLogged = true;
                    return;
                }

                property.SetValue(target, videoPlaying, null);
                NagiLog.Info($"Music: UniPlaySong told a video {(videoPlaying ? "plays" : "stopped")}, flag now {property.GetValue(target, null)}");
            }
            catch (Exception e)
            {
                settings = null;
                NagiLog.Info("Music: could not hold UniPlaySong: " + e.Message);
            }
        }

        private object Find()
        {
            var plugin = api?.Addons?.Plugins?.FirstOrDefault(p => p.Id == UniPlaySongId);
            return plugin == null ? null : WithFlag(plugin, 3);
        }

        internal static object WithFlag(object start, int depth)
        {
            if (start == null || depth < 0) return null;
            if (HasFlag(start.GetType())) return start;
            if (depth == 0) return null;
            foreach (var field in start.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (field.FieldType.IsPrimitive || field.FieldType == typeof(string) || typeof(IEnumerable).IsAssignableFrom(field.FieldType)) continue;
                var found = WithFlag(field.GetValue(start), depth - 1);
                if (found != null) return found;
            }

            return null;
        }

        private static bool HasFlag(Type type)
        {
            var property = type.GetProperty(Flag);
            return property != null && property.CanWrite && property.PropertyType == typeof(bool);
        }
    }
}
