using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Playnite.SDK;

namespace Nagi.Core
{
    public enum SessionButton { Main, Captures, Again }

    public sealed class SessionCardModel : Observable
    {
        private string trophies;
        private SessionButton focused = SessionButton.Main;
        private IReadOnlyList<Capture> captures = new Capture[0];

        public SessionCardModel(GameSession session, ulong totalSeconds)
        {
            Name = session.Name;
            Length = SessionText.Length(session.ElapsedSeconds);
            Total = SessionText.Total(totalSeconds);
            mainLabelKey = SessionText.MainLabelKey(session.Origin);
            MainLabel = Words.Say(mainLabelKey);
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

        public SessionButton Focused
        {
            get => focused;
            set
            {
                Set(ref focused, value);
                Notify(nameof(MainFocused));
                Notify(nameof(CapturesFocused));
                Notify(nameof(AgainFocused));
            }
        }

        public bool MainFocused => focused == SessionButton.Main;
        public bool CapturesFocused => focused == SessionButton.Captures;
        public bool AgainFocused => focused == SessionButton.Again;

        // The session's captures, newest first; View captures works only with some.
        public IReadOnlyList<Capture> Captures
        {
            get => captures;
            set
            {
                Set(ref captures, value ?? new Capture[0]);
                Notify(nameof(HasCaptures));
                Notify(nameof(CapturesLabel));
            }
        }

        public bool HasCaptures => captures.Count > 0;
        public string CapturesLabel => HasCaptures ? Words.Say("NagiCoreTextViewCaptures0", captures.Count) : Words.Say("NagiCoreTextViewCaptures");

        private readonly string mainLabelKey;

        public string FocusedLabel => focused == SessionButton.Main ? mainLabelKey : focused == SessionButton.Captures ? "NagiCoreTextViewCaptures" : SessionText.PlayAgainLabel;

        // Left and Right along the buttons, past View captures while it has nothing to show.
        public void Step(int by)
        {
            var next = (int)focused;
            do next += by;
            while (next == (int)SessionButton.Captures && !HasCaptures);
            if (next >= (int)SessionButton.Main && next <= (int)SessionButton.Again) Focused = (SessionButton)next;
        }
    }

    public static class SessionCaptures
    {
        // Game Bar saves a clip a moment after its hotkey, so the window runs a little past the game's end.
        public static IReadOnlyList<Capture> During(IEnumerable<Capture> captures, DateTime ended, ulong elapsedSeconds)
        {
            var from = ended.AddSeconds(-(double)elapsedSeconds).AddMinutes(-1);
            var to = ended.AddMinutes(2);
            return captures.Where(c => c.Taken >= from && c.Taken <= to).OrderByDescending(c => c.Taken).ToList();
        }
    }

    // The card after a game (NagiSessionCardHost). Each start the player makes from Nagi is followed from Playnite's
    // OnGameStarting to OnGameStopped; a session worth a card shows once Playnite is back in front.
    public sealed class SessionCard
    {
        public const string HostName = "NagiSessionCardHost";
        public const string PanelName = "NagiSessionCardPanel";

        private const double SlideDistance = 24;
        private static readonly TimeSpan AutoClose = TimeSpan.FromSeconds(8);
        private static readonly TimeSpan FrontWait = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan FrontCheck = TimeSpan.FromMilliseconds(250);
        private static readonly TimeSpan TrophyRecheck = TimeSpan.FromSeconds(2);

        private readonly IPlayniteAPI api;
        private readonly LiveState live;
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
        private TrophyStore achievements;
        private GameSession waiting;
        private DateTime waitingSince;
        private GameSession shown;
        private SessionCardModel model;

        public SessionCard(IPlayniteAPI api, LiveState live, MotionPublisher motion, Func<bool> readyToShow, Func<bool> overlayOpen)
        {
            this.api = api;
            this.live = live;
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
            live.SessionCardVisibility = Visibility.Collapsed;
        }

        public event Action Closed;

        public event Action FocusMoved;

        // View captures: the game, and the newest capture of the session.
        public event Action<Guid, string> CapturesRequested;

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
            session.Ended = DateTime.Now;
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
                    model.Step(input.Action == NagiAction.MoveRight ? 1 : -1);
                    FocusMoved?.Invoke();
                    break;
                case NagiAction.Confirm:
                    if (!press) break;
                    if (model.MainFocused) Close();
                    else if (model.CapturesFocused) ViewCaptures();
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
            live.SessionCardVisibility = Visibility.Visible;
            Animate(true);
            ReadTrophies();
            ReadCaptures(game);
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

        private void ReadCaptures(Playnite.SDK.Models.Game game)
        {
            var session = shown;
            if (game == null || session?.Ended == null) return;
            var card = model;
            var ended = session.Ended.Value;
            Task.Run(CaptureIndex.Reader(api, game)).ContinueWith(read =>
            {
                if (read.Status != TaskStatus.RanToCompletion) return;
                var taken = SessionCaptures.During(read.Result, ended, session.ElapsedSeconds);
                window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (card != model || taken.Count == 0) return;
                    card.Captures = taken;
                    NagiLog.Info($"Session card: {taken.Count} captures");
                }));
            });
        }

        private void ViewCaptures()
        {
            if (!model.HasCaptures) return;
            var id = shown.GameId;
            var newest = model.Captures[0].Path;
            NagiLog.Info("Session card: captures of " + shown.Name);
            Close();
            CapturesRequested?.Invoke(id, newest);
        }

        private void PlayAgain()
        {
            var id = shown.GameId;
            NagiLog.Info("Session card: play " + shown.Name + " again");
            Close();
            api.StartGame(id);
        }

        public void Close()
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
            var fade = motion.Paced(new DoubleAnimation(opening ? 0 : host.Opacity, opening ? 1 : 0, opening ? profile.Move : profile.Focus) { EasingFunction = motion.MoveEase });
            if (!opening)
            {
                fade.Completed += (s, e) =>
                {
                    if (!IsOpen) live.SessionCardVisibility = Visibility.Collapsed;
                };
            }

            host.BeginAnimation(UIElement.OpacityProperty, fade);
            if (!opening || !profile.Slide) return;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!(VisualTree.Named<FrameworkElement>(host, PanelName) is FrameworkElement panel)) return;
                var shift = new TranslateTransform();
                panel.RenderTransform = shift;
                shift.BeginAnimation(TranslateTransform.XProperty, motion.Paced(new DoubleAnimation(SlideDistance, 0, profile.Move) { EasingFunction = motion.MoveEase }));
            }), DispatcherPriority.Loaded);
        }
    }
}
