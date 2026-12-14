using System;

namespace Nagi.Core
{
    public enum SessionOrigin { Home, Library, GamePage }

    public static class SessionText
    {
        public const string CloseLabel = "NagiCoreTextClose";
        public const string PlayAgainLabel = "NagiCoreTextPlayAgain";

        public static string Length(ulong seconds)
        {
            var minutes = seconds / 60;
            return minutes >= 60 ? $"{minutes / 60} h {minutes % 60:00}" : $"{Math.Max(1, minutes)} min";
        }

        public static string Total(ulong seconds) => seconds >= 3600 ? $"{seconds / 3600} h" : $"{Math.Max(1, seconds / 60)} min";

        // Null when either count is unknown: the tile is then left out.
        public static string Trophies(int? before, int? after)
        {
            if (before == null || after == null) return null;
            var gained = after.Value - before.Value;
            return gained > 0 ? "+" + gained : Words.Say("NagiCoreTextNone");
        }

        public static string MainLabel(SessionOrigin origin) => Words.Say(MainLabelKey(origin));

        internal static string MainLabelKey(SessionOrigin origin)
        {
            switch (origin)
            {
                case SessionOrigin.Library: return "NagiCoreTextBackToLibrary";
                case SessionOrigin.GamePage: return "NagiCoreTextBackToTheGamePage";
                default: return "NagiCoreTextBackToHome";
            }
        }
    }

    // One play of a game, from Playnite reporting it started to it stopping.
    public sealed class GameSession
    {
        public static readonly TimeSpan Shortest = TimeSpan.FromMinutes(1);

        public GameSession(Guid gameId, string name, SessionOrigin origin, int? trophiesBefore)
        {
            GameId = gameId;
            Name = name;
            Origin = origin;
            TrophiesBefore = trophiesBefore;
        }

        public Guid GameId { get; }
        public string Name { get; }
        public SessionOrigin Origin { get; }
        public int? TrophiesBefore { get; set; }
        public ulong ElapsedSeconds { get; set; }
        public DateTime? Ended { get; set; }

        // Why the session gets no card, or null when it does.
        public static string Skip(bool cancelled, ulong elapsedSeconds)
        {
            if (cancelled) return "the start was cancelled";
            return elapsedSeconds < Shortest.TotalSeconds ? $"it lasted {elapsedSeconds} s" : null;
        }

        // Playnite adds the session to Playtime before plugins hear the game stopped; an add-on that tracks time itself
        // may not, so the total is never less than the session.
        public static ulong Total(ulong playtime, ulong elapsedSeconds) => Math.Max(playtime, elapsedSeconds);
    }
}
