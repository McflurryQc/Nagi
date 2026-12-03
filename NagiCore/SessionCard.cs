using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Playnite.SDK;

namespace Nagi.Core
{
    public sealed class SessionCardModel : Observable
    {
        private string trophies;
        private bool mainFocused = true;

        public SessionCardModel(GameSession session, ulong totalSeconds)
        {
            Name = session.Name;
            Length = SessionText.Length(session.ElapsedSeconds);
            Total = SessionText.Total(totalSeconds);
            MainLabel = SessionText.MainLabel(session.Origin);
        }

        public string Name { get; }
        public string Length { get; }
        public string Total { get; }
        public string MainLabel { get; }

        public string Trophies
        {
            get => trophies;
            set
            {
                Set(ref trophies, value);
                Notify(nameof(TrophiesVisibility));
                Notify(nameof(TrophiesGained));
            }
        }

        public Visibility TrophiesVisibility => trophies == null ? Visibility.Collapsed : Visibility.Visible;

        public bool TrophiesGained => trophies != null && trophies.StartsWith("+", StringComparison.Ordinal);

        public bool MainFocused
        {
            get => mainFocused;
            set
            {
                Set(ref mainFocused, value);
                Notify(nameof(AgainFocused));
            }
        }

        public bool AgainFocused => !mainFocused;

        public string FocusedLabel => mainFocused ? MainLabel : SessionText.PlayAgainLabel;
    }

    // The card after a game (NagiSessionCardHost). Each start the player makes from Nagi is followed from Playnite's
    // OnGameStarting to OnGameStopped; a session worth a card shows once Playnite is back in front.
    public sealed class SessionCard
    {
        public const string HostName = "NagiSessionCardHost";
        public const string PanelName = "NagiSessionCardPanel";

        private const double RiseDistance = 24;
        private static readonly TimeSpan AutoClose = TimeSpan.FromSeconds(8);
        private static readonly TimeSpan FrontWait = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan FrontCheck = TimeSpan.FromMilliseconds(250);
        private static readonly TimeSpan TrophyRecheck = TimeSpan.FromSeconds(2);

        private readonly IPlayniteAPI api;
        private readonly ResourceDictionary resources;
        private readonly MotionPublisher motion;
        private readonly Func<bool> readyToShow;
        private readonly Func<bool> overlayOpen;
        private readonly Dictionary<Guid, GameSession> pending = new Dictionary<Guid, GameSession>();
        private readonly HashSet<Guid> started = new HashSet<Guid>();
        private readonly DispatcherTimer autoClose;
        private readonly DispatcherTimer frontCheck;
        private readonly DispatcherTimer trophyCheck;
        private Window window;
        private ContentControl host;
        private AchievementsReader achievements;
        private GameSession waiting;
        private DateTime waitingSince;
        private GameSession shown;
        private SessionCardModel model;

        public SessionCard(IPlayniteAPI api, ResourceDictionary resources, MotionPublisher motion, Func<bool> readyToShow, Func<bool> overlayOpen)
        {
            this.api = api;
            this.resources = resources;
            this.motion = motion;
            this.readyToShow = readyToShow;
            this.overlayOpen = overlayOpen;
            autoClose = new DispatcherTimer { Interval = AutoClose };
            autoClose.Tick += (s, e) =>
            {
                autoClose.Stop();
                NagiLog.Info("Session card: closed by itself");
                Close();
            };
            frontCheck = new DispatcherTimer { Interval = FrontCheck };
            frontCheck.Tick += (s, e) => ShowWhenInFront();
            trophyCheck = new DispatcherTimer { Interval = TrophyRecheck };
            trophyCheck.Tick += (s, e) => ReadTrophies();
            resources["NagiSessionCardVisibility"] = Visibility.Collapsed;
        }

        public event Action Closed;

        public event Action FocusMoved;

        public bool IsOpen { get; private set; }

        public string ActionLabel => model?.FocusedLabel;

        private bool InFront => IsOpen && window != null && window.IsActive && !overlayOpen();

        public bool Attach(Window mainWindow, AddonData addons)
        {
            window = mainWindow;
            achievements = addons?.Achievements;
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null) NagiLog.Info($"Session card: the theme has no {HostName}; no card after a game");
            return host != null;
        }

        public void Starting(Guid gameId, string name, SessionOrigin origin)
        {
            pending[gameId] = new GameSession(gameId, name, origin, null);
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
            var skip = wasStarted ? GameSession.Skip(cancelled, elapsedSeconds) : "it never started";
            NagiLog.Info($"Session: {session.Name} from {session.Origin}, {elapsedSeconds} s, trophies before {session.TrophiesBefore?.ToString() ?? "unknown"}"
                + (skip == null ? "" : "; no card: " + skip));
            if (skip != null || host == null) return;
            waiting = session;
            waitingSince = DateTime.Now;
            frontCheck.Start();
        }

        public bool Owns(PadButton button) => InFront && button != PadButton.Guide;

        public bool Handle(NagiInput input)
        {
            if (!InFront || input.Action == NagiAction.QuickMenu) return false;
            var press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            if (autoClose.IsEnabled)
            {
                autoClose.Stop();
                NagiLog.Info("Session card: kept open by a press");
            }

            switch (input.Action)
            {
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    model.MainFocused = input.Action == NagiAction.MoveLeft;
                    FocusMoved?.Invoke();
                    break;
                case NagiAction.Confirm:
                    if (!press) break;
                    if (model.MainFocused) Close();
                    else PlayAgain();
                    break;
                case NagiAction.Back:
                    if (press) Close();
                    break;
            }

            return true;
        }

        private void ShowWhenInFront()
        {
            if (waiting == null)
            {
                frontCheck.Stop();
                return;
            }

            if (DateTime.Now - waitingSince > FrontWait)
            {
                NagiLog.Info($"Session card: Playnite did not come back within {FrontWait.TotalSeconds:0} s; no card for {waiting.Name}");
                waiting = null;
                frontCheck.Stop();
                return;
            }

            if (!readyToShow() || overlayOpen()) return;
            frontCheck.Stop();
            var session = waiting;
            waiting = null;
            Show(session);
        }

        private void Show(GameSession session)
        {
            var game = api.Database.Games.Get(session.GameId);
            shown = session;
            model = new SessionCardModel(session, GameSession.Total(game?.Playtime ?? 0, session.ElapsedSeconds));
            host.Content = model;
            IsOpen = true;
            resources["NagiSessionCardVisibility"] = Visibility.Visible;
            Animate(true);
            ReadTrophies();
            trophyCheck.Start();
            autoClose.Start();
            NagiLog.Info($"Session card: {model.Name} {model.Length}, total {model.Total}, main action {model.MainLabel}");
            FocusMoved?.Invoke();
        }

        private void ReadTrophies()
        {
            var session = shown;
            var reader = achievements;
            if (session == null || reader == null || session.TrophiesBefore == null) return;
            var card = model;
            Task.Run(() => reader.Read(session.GameId)?.Unlocked).ContinueWith(read =>
            {
                if (read.Status != TaskStatus.RanToCompletion) return;
                var text = SessionText.Trophies(session.TrophiesBefore, read.Result);
                window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (card != model || card.Trophies == text) return;
                    card.Trophies = text;
                    NagiLog.Info($"Session card: new trophies {text}");
                }));
            });
        }

        private void PlayAgain()
        {
            var id = shown.GameId;
            NagiLog.Info("Session card: play " + shown.Name + " again");
            Close();
            api.StartGame(id);
        }

        private void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            shown = null;
            autoClose.Stop();
            trophyCheck.Stop();
            Animate(false);
            Closed?.Invoke();
        }

        private void Animate(bool opening)
        {
            var profile = motion.Profile;
            var fade = motion.Paced(new DoubleAnimation(opening ? 0 : 1, opening ? 1 : 0, opening ? profile.Scene : profile.Focus) { EasingFunction = motion.MoveEase });
            if (!opening)
            {
                fade.Completed += (s, e) =>
                {
                    if (!IsOpen) resources["NagiSessionCardVisibility"] = Visibility.Collapsed;
                };
            }

            host.BeginAnimation(UIElement.OpacityProperty, fade);
            if (!opening || !profile.Slide) return;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!(VisualTree.Named<FrameworkElement>(host, PanelName) is FrameworkElement panel)) return;
                var shift = new TranslateTransform();
                panel.RenderTransform = shift;
                shift.BeginAnimation(TranslateTransform.YProperty, motion.Paced(new DoubleAnimation(RiseDistance, 0, profile.Scene) { EasingFunction = motion.MoveEase }));
            }), DispatcherPriority.Loaded);
        }
    }
}
