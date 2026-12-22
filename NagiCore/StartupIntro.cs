using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Nagi.Core
{
    public enum IntroPhase { Off, Waiting, Showing, Leaving }

    // What the start-up logo does next, kept apart from WPF so it can be tested.
    public sealed class IntroSteps
    {
        public IntroSteps(bool wanted)
        {
            Phase = wanted ? IntroPhase.Waiting : IntroPhase.Off;
        }

        public IntroPhase Phase { get; private set; }

        public bool Covering => Phase == IntroPhase.Waiting || Phase == IntroPhase.Showing;

        public bool Play()
        {
            if (Phase != IntroPhase.Waiting) return false;
            Phase = IntroPhase.Showing;
            return true;
        }

        // While the logo covers the screen it takes every input, so the press that skips it does nothing else.
        public bool Take(InputKind kind, out bool leave)
        {
            leave = false;
            if (!Covering) return false;
            if (kind == InputKind.Press) leave = Leave();
            return true;
        }

        public bool Leave()
        {
            if (!Covering) return false;
            Phase = IntroPhase.Leaving;
            return true;
        }

        public void Done() => Phase = IntroPhase.Off;
    }

    public sealed class StartupIntro
    {
        public const string HostName = "NagiIntro";
        public const string LockupName = "NagiIntroLockup";
        private const string WordmarkName = "NagiIntroWordmark";

        // From the start of the fade in to the start of the fade out.
        public static readonly TimeSpan Hold = TimeSpan.FromSeconds(1.55);
        private static readonly TimeSpan ForegroundWait = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan FocusRetry = TimeSpan.FromMilliseconds(500);
        private const double EntranceSpeed = 0.85;
        private const double StartScale = 0.94;
        private const double LeaveScale = 1.04;

        // The backdrop thins slowly at first, so the logo is gone before the screen behind shows through, and slowly at
        // the end, so the screen settles in rather than snapping clear.
        private static readonly IEasingFunction Crossfade = FrozenEase(new CubicBezierEase(0.45, 0, 0.55, 1));

        private readonly LiveState live;
        private readonly MotionPublisher motion;
        private readonly IntroSteps steps;
        private readonly DispatcherTimer hold;
        private FrameworkElement host;
        private IDisposable listening;
        private InputRouter router;

        public StartupIntro(LiveState live, MotionPublisher motion, bool wanted)
        {
            this.live = live;
            this.motion = motion;
            steps = new IntroSteps(wanted);
            live.IntroVisibility = wanted ? Visibility.Visible : Visibility.Collapsed;
            hold = new DispatcherTimer { Interval = Hold };
            hold.Tick += (s, e) =>
            {
                hold.Stop();
                if (steps.Leave()) FadeAway("held");
            };
        }

        // Listening again when it plays keeps the logo ahead of the screens that start listening as Playnite starts.
        public void Listen(InputRouter input)
        {
            router = input;
            listening?.Dispose();
            listening = steps.Covering ? input.Listen(Handle) : null;
        }

        public void Play(Window window, Action playSound = null)
        {
            if (steps.Phase == IntroPhase.Off)
            {
                playSound?.Invoke();
                return;
            }
            if (router != null) Listen(router);
            host = VisualTree.Named<FrameworkElement>(window, HostName);
            if (host == null)
            {
                NagiLog.Info($"Start-up logo: the theme has no {HostName}");
                Finish();
                playSound?.Invoke();
                return;
            }

            if (steps.Phase == IntroPhase.Waiting && window.IsVisible && window.IsEnabled &&
                window.WindowState != WindowState.Minimized)
            {
                var handle = new WindowInteropHelper(window).Handle;
                if (handle != IntPtr.Zero)
                {
                    WaitForForeground(window, handle, playSound);
                    return;
                }
            }

            StartAnimation(playSound);
        }

        private void WaitForForeground(Window window, IntPtr handle, Action playSound)
        {
            var waiting = Stopwatch.StartNew();
            var lastAttempt = -FocusRetry;
            var cancellation = new CancellationTokenSource();
            var token = cancellation.Token;
            Task attempt = null;
            var check = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(50)
            };
            void StopWaiting()
            {
                check.Stop();
                cancellation.Cancel();
                cancellation.Dispose();
            }

            check.Tick += (s, e) =>
            {
                if (!host.IsLoaded)
                {
                    StopWaiting();
                    Finish();
                    return;
                }

                var foreground = ForegroundWindow.Current;
                var elapsed = waiting.Elapsed;
                if (steps.Phase == IntroPhase.Waiting && foreground != handle && elapsed < ForegroundWait &&
                    window.IsVisible && window.IsEnabled && window.WindowState != WindowState.Minimized)
                {
                    if (foreground != IntPtr.Zero && elapsed - lastAttempt >= FocusRetry &&
                        (attempt == null || attempt.IsCompleted) && !LaunchWatch.LooksLikeFullscreenGame(foreground))
                    {
                        lastAttempt = elapsed;
                        attempt = Task.Run(() => ForegroundWindow.TryStartupFocus(handle, foreground, token));
                    }
                    return;
                }

                StopWaiting();
                if (steps.Phase == IntroPhase.Waiting)
                    NagiLog.Info(foreground == handle ? "Start-up logo: fullscreen window is in the foreground"
                        : "Start-up logo: Windows did not transfer focus before the intro");
                StartAnimation(playSound);
            };
            check.Start();
        }

        private void StartAnimation(Action playSound)
        {
            if (steps.Phase == IntroPhase.Leaving)
            {
                FadeAway("skipped while loading");
            }
            else if (steps.Play())
            {
                ShowLockup();
                hold.Start();
                NagiLog.Info("Start-up logo: shown");
            }

            playSound?.Invoke();
        }

        private bool Handle(NagiInput input)
        {
            if (!steps.Take(input.Kind, out var leave)) return false;
            if (leave && hold.IsEnabled) FadeAway("skipped by " + input.Button);
            return true;
        }

        private void ShowLockup()
        {
            if (!(VisualTree.Named<FrameworkElement>(host, LockupName) is FrameworkElement lockup)) return;
            var profile = motion.Profile;
            lockup.BeginAnimation(UIElement.OpacityProperty,
                motion.Paced(new DoubleAnimation(0, 1, profile.Scene) { EasingFunction = motion.MoveEase, SpeedRatio = EntranceSpeed }));
            if (!profile.Slide) return;
            var scale = new ScaleTransform(StartScale, StartScale);
            lockup.RenderTransformOrigin = new Point(0.5, 0.5);
            lockup.RenderTransform = scale;
            var grow = motion.Paced(new DoubleAnimation(StartScale, 1, profile.Scene) { EasingFunction = motion.MoveEase, SpeedRatio = EntranceSpeed });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            if (VisualTree.Named<FrameworkElement>(lockup, WordmarkName) is FrameworkElement wordmark)
                RevealWordmark(wordmark, profile);
        }

        private void RevealWordmark(FrameworkElement wordmark, MotionProfile profile)
        {
            const double edgeWidth = 0.14;
            var sweep = new TranslateTransform(-edgeWidth, 0);
            wordmark.OpacityMask = new LinearGradientBrush(Colors.Black, Colors.Transparent, 0)
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(edgeWidth, 0),
                RelativeTransform = sweep
            };
            sweep.BeginAnimation(TranslateTransform.XProperty,
                motion.Paced(new DoubleAnimation(-edgeWidth, 1, profile.Scene) { BeginTime = profile.TextDelay, SpeedRatio = EntranceSpeed }));
        }

        // Called with the crossfade's duration as the logo starts to leave, so the screen behind can fade in with it.
        public Action<Duration> Leaving { get; set; }
        internal Action Finished { get; set; }

        // The logo leaves first, growing a little as it fades; the backdrop then thins over the screen arriving behind.
        private void FadeAway(string why)
        {
            hold.Stop();
            listening?.Dispose();
            listening = null;
            NagiLog.Info("Start-up logo: " + why);
            var profile = motion.Profile;
            if (VisualTree.Named<FrameworkElement>(host, LockupName) is FrameworkElement lockup)
            {
                var away = new Duration(TimeSpan.FromTicks(profile.Scene.TimeSpan.Ticks / 2));
                lockup.BeginAnimation(UIElement.OpacityProperty, motion.Paced(new DoubleAnimation(0, away) { EasingFunction = motion.ExitEase }));
                if (profile.Slide && lockup.RenderTransform is ScaleTransform scale && !scale.IsFrozen)
                {
                    var grow = motion.Paced(new DoubleAnimation(LeaveScale, away) { EasingFunction = motion.MoveEase });
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
                }
            }

            var fade = motion.Paced(new DoubleAnimation(1, 0, profile.Scene) { EasingFunction = Crossfade });
            fade.Completed += (s, e) => Finish();
            host.BeginAnimation(UIElement.OpacityProperty, fade);
            Leaving?.Invoke(profile.Scene);
        }

        private static IEasingFunction FrozenEase(CubicBezierEase ease)
        {
            ease.Freeze();
            return ease;
        }

        private void Finish()
        {
            hold.Stop();
            listening?.Dispose();
            listening = null;
            steps.Done();
            live.IntroVisibility = Visibility.Collapsed;
            Finished?.Invoke();
        }
    }
}
