using System;
using System.Windows;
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
        private const double EntranceSpeed = 0.85;
        private const double StartScale = 0.94;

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

        public void Play(Window window)
        {
            if (steps.Phase == IntroPhase.Off) return;
            if (router != null) Listen(router);
            host = VisualTree.Named<FrameworkElement>(window, HostName);
            if (host == null)
            {
                NagiLog.Info($"Start-up logo: the theme has no {HostName}");
                Finish();
                return;
            }

            if (steps.Phase == IntroPhase.Leaving)
            {
                FadeAway("skipped while loading");
                return;
            }

            if (!steps.Play()) return;
            ShowLockup();
            hold.Start();
            NagiLog.Info("Start-up logo: shown");
        }

        private bool Handle(NagiInput input)
        {
            if (!steps.Take(input.Kind, out var leave)) return false;
            if (leave && host != null) FadeAway("skipped by " + input.Button);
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

        private void FadeAway(string why)
        {
            hold.Stop();
            listening?.Dispose();
            listening = null;
            NagiLog.Info("Start-up logo: " + why);
            var fade = motion.Paced(new DoubleAnimation(1, 0, motion.Profile.Scene) { EasingFunction = motion.MoveEase });
            fade.Completed += (s, e) => Finish();
            host.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private void Finish()
        {
            hold.Stop();
            listening?.Dispose();
            listening = null;
            steps.Done();
            live.IntroVisibility = Visibility.Collapsed;
        }
    }
}
