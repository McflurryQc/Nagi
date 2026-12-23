using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;
using Playnite.SDK;

namespace Nagi.Core
{
    // The pop-up after a game. Each start the player makes from Nagi is followed from Playnite's OnGameStarting to
    // OnGameStopped; a session worth a summary shows once Playnite is back in front, and takes no button.
    public sealed class SessionSummary
    {
        private const int IconWidth = 112;
        private const int TrophyRechecks = 3;
        private static readonly TimeSpan FrontWait = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan FrontCheck = TimeSpan.FromMilliseconds(250);
        private static readonly TimeSpan TrophyRecheck = TimeSpan.FromSeconds(2);

        private readonly IPlayniteAPI api;
        private readonly PopUps popUps;
        private readonly Dispatcher dispatcher;
        private readonly Func<bool> readyToShow;
        private readonly Func<bool> wanted;
        private readonly Dictionary<Guid, GameSession> pending = new Dictionary<Guid, GameSession>();
        private readonly HashSet<Guid> started = new HashSet<Guid>();
        private readonly DispatcherTimer frontCheck;
        private readonly DispatcherTimer trophyCheck;
        private TrophyStore achievements;
        private GameSession waiting;
        private DateTime waitingSince;
        private GameSession shown;
        private PopUp card;
        private int rechecks;

        public SessionSummary(IPlayniteAPI api, PopUps popUps, Dispatcher dispatcher, Func<bool> readyToShow, Func<bool> wanted)
        {
            this.api = api;
            this.popUps = popUps;
            this.dispatcher = dispatcher;
            this.readyToShow = readyToShow;
            this.wanted = wanted;
            frontCheck = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = FrontCheck };
            frontCheck.Tick += (s, e) => ShowWhenInFront();
            trophyCheck = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TrophyRecheck };
            trophyCheck.Tick += (s, e) => RecheckTrophies();
        }

        public void Attach(AddonData addons) => achievements = addons?.Achievements;

        public void Starting(Guid gameId, string name)
        {
            pending[gameId] = new GameSession(gameId, name, null);
            started.Remove(gameId);
        }

        public void Started(Guid gameId)
        {
            if (!pending.TryGetValue(gameId, out var session)) return;
            started.Add(gameId);
            var reader = achievements;
            if (reader == null) return;
            Task.Run(() => reader.Read(gameId)?.Unlocked).ContinueWith(read =>
            {
                if (read.Status == TaskStatus.RanToCompletion) session.TrophiesBefore = read.Result;
            });
        }

        public void Stopped(Guid gameId, ulong elapsedSeconds, bool cancelled)
        {
            if (!pending.TryGetValue(gameId, out var session)) return;
            pending.Remove(gameId);
            var wasStarted = started.Remove(gameId);
            session.ElapsedSeconds = elapsedSeconds;
            var skip = wasStarted ? GameSession.Skip(cancelled, elapsedSeconds, wanted()) : "it never started";
            NagiLog.Info($"Session: {session.Name}, {elapsedSeconds} s, trophies before {session.TrophiesBefore?.ToString() ?? "unknown"}"
                + (skip == null ? "" : "; no summary: " + skip));
            if (skip != null) return;
            waiting = session;
            waitingSince = DateTime.Now;
            frontCheck.Start();
        }

        private void ShowWhenInFront()
        {
            if (waiting == null)
            {
                frontCheck.Stop();
                return;
            }

            var dropped = !wanted() ? "Session summary was turned off"
                : DateTime.Now - waitingSince > FrontWait ? $"Playnite did not come back within {FrontWait.TotalSeconds:0} s" : null;
            if (dropped != null)
            {
                NagiLog.Info($"Session summary: {dropped}; none for {waiting.Name}");
                waiting = null;
                frontCheck.Stop();
                return;
            }

            if (!readyToShow()) return;
            frontCheck.Stop();
            var session = waiting;
            waiting = null;
            Read(session);
        }

        // The icon and the unlocked count are read off the UI thread before the pop-up shows.
        private void Read(GameSession session)
        {
            var game = api.Database.Games.Get(session.GameId);
            var iconPath = string.IsNullOrEmpty(game?.Icon) ? null : api.Database.GetFullFilePath(game.Icon);
            var icon = Task.Run(() => ArtLoader.Decode(iconPath, IconWidth));
            var unlocked = ReadUnlocked(session);
            Task.WhenAll(icon, unlocked).ContinueWith(read => dispatcher.BeginInvoke(new Action(() => Show(session,
                icon.Status == TaskStatus.RanToCompletion ? icon.Result : null,
                unlocked.Status == TaskStatus.RanToCompletion ? unlocked.Result : null))));
        }

        private Task<int?> ReadUnlocked(GameSession session)
        {
            var reader = achievements;
            if (reader == null || session.TrophiesBefore == null) return Task.FromResult<int?>(null);
            return Task.Run(() => reader.Read(session.GameId)?.Unlocked);
        }

        internal static PopUp PopUpFor(GameSession session, ImageSource icon, int? unlocked) =>
            new PopUp("session:" + session.GameId, null, session.Name,
                SessionText.Summary(session.ElapsedSeconds, session.TrophiesBefore, unlocked)) { Picture = icon };

        private void Show(GameSession session, ImageSource icon, int? unlocked)
        {
            var popUp = PopUpFor(session, icon, unlocked);
            if (!popUps.Show(popUp))
            {
                NagiLog.Info($"Session summary: none for {session.Name}, Nagi is not in front");
                return;
            }

            shown = session;
            card = popUp;
            rechecks = 0;
            if (session.TrophiesBefore != null && achievements != null) trophyCheck.Start();
            else trophyCheck.Stop();
            NagiLog.Info($"Session summary: {session.Name}, {popUp.Line}{(icon == null ? ", no icon" : "")}");
        }

        // Playnite Achievements can record the session's unlocks a few seconds after the game stopped.
        private void RecheckTrophies()
        {
            if (++rechecks >= TrophyRechecks) trophyCheck.Stop();
            var session = shown;
            var popUp = card;
            if (session == null) return;
            ReadUnlocked(session).ContinueWith(read =>
            {
                if (read.Status != TaskStatus.RanToCompletion) return;
                var line = SessionText.Summary(session.ElapsedSeconds, session.TrophiesBefore, read.Result);
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (popUp != card || popUp.Line == line) return;
                    popUp.Line = line;
                    NagiLog.Info("Session summary: now " + line);
                }));
            });
        }
    }
}
