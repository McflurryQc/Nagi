using System;

namespace Nagi.Core
{
    public static class SessionText
    {
        public static string Length(ulong seconds)
        {
            var minutes = seconds / 60;
            return minutes >= 60 ? $"{minutes / 60} h {minutes % 60:00}" : $"{Math.Max(1, minutes)} min";
        }

        // The pop-up's line: the length, and the unlocks when both counts are known and some were gained.
        public static string Summary(ulong seconds, int? before, int? after)
        {
            var length = Length(seconds);
            var gained = before == null || after == null ? 0 : after.Value - before.Value;
            if (gained <= 0) return Words.Say("NagiCoreTextSessionPlayed0", length);
            var unlocked = Words.Count(gained, "NagiCoreText0AchievementUnlocked", "NagiCoreText0AchievementsUnlocked");
            return Words.Say("NagiCoreTextSessionPlayed0Unlocked1", length, unlocked);
        }
    }

    // One play of a game, from Playnite reporting it started to it stopping.
    public sealed class GameSession
    {
        public static readonly TimeSpan Shortest = TimeSpan.FromMinutes(1);

        public GameSession(Guid gameId, string name, int? trophiesBefore)
        {
            GameId = gameId;
            Name = name;
            TrophiesBefore = trophiesBefore;
        }

        public Guid GameId { get; }
        public string Name { get; }
        public int? TrophiesBefore { get; set; }
        public ulong ElapsedSeconds { get; set; }

        // Why the session gets no summary, or null when it does.
        public static string Skip(bool cancelled, ulong elapsedSeconds, bool wanted)
        {
            if (cancelled) return "the start was cancelled";
            if (elapsedSeconds < Shortest.TotalSeconds) return $"it lasted {elapsedSeconds} s";
            return wanted ? null : "Session summary is off";
        }
    }
}
