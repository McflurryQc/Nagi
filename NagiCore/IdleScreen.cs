using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed class IdleScreen : IDisposable
    {
        private static readonly TimeSpan SlideTime = TimeSpan.FromSeconds(30);
        private const double DriftScale = 1.05;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly IdleCountdown countdown = new IdleCountdown();
        private readonly Random random = new Random();
        private readonly MotionPublisher motion;
        private readonly InputRouter input;
        private readonly Func<bool> eligible;
        private readonly Func<IEnumerable<IdleArt>> artwork;
        private readonly DispatcherTimer watch;
        private readonly DispatcherTimer slideTimer;
        private readonly DispatcherTimer clockTimer;
        private Window window;
        private FrameworkElement host;
        private ArtworkLayer[] layers;
        private TextBlock time;
        private TextBlock date;
        private UIElement originalFocus;
        private IdleDelay delay;
        private IdleStyle style;
        internal bool? WallpaperVisible => host?.IsVisible == true ? style == IdleStyle.ThemeWallpaper : (bool?)null;
        private bool showing;
        internal bool Showing => showing;
        private bool animating;
        private bool slideDue;
        private int front = -1;
        private int pan = 1;
        private CancellationTokenSource session;
        private Slide prepared;

        public IdleScreen(Dispatcher dispatcher, MotionPublisher motion, InputRouter input, Func<bool> eligible,
            Func<IEnumerable<IdleArt>> artwork)
        {
            this.motion = motion;
            this.input = input;
            this.eligible = eligible;
            this.artwork = artwork;
            watch = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(1) };
            watch.Tick += (s, e) => Check();
            slideTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = SlideTime };
            slideTimer.Tick += (s, e) =>
            {
                slideTimer.Stop();
                slideDue = true;
                ShowPrepared();
            };
            clockTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
            clockTimer.Tick += (s, e) => UpdateClock();
        }

        public void Attach(Window mainWindow)
        {
            if (mainWindow == null) return;
            var overlay = VisualTree.Named<FrameworkElement>(mainWindow, "NagiIdle");
            if (overlay == null) return;
            var first = ArtworkLayer.Find(overlay, "A");
            var second = ArtworkLayer.Find(overlay, "B");
            time = VisualTree.Named<TextBlock>(overlay, "NagiIdleClock");
            date = VisualTree.Named<TextBlock>(overlay, "NagiIdleDate");
            if (first == null || second == null || time == null || date == null) return;

            host = overlay;
            layers = new[] { first, second };
            window = mainWindow;
            window.Activated += WindowChanged;
            window.Deactivated += WindowChanged;
            window.StateChanged += WindowChanged;
            input.IdleActivity = Activity;
            ApplyDelay();
        }

        public void Apply(NagiSettings settings)
        {
            if (settings.IdleScreenAfter != delay || settings.IdleScreenStyle != style)
            {
                delay = settings.IdleScreenAfter;
                style = settings.IdleScreenStyle;
                Reset();
                ApplyDelay();
            }

            if (showing && !motion.Profile.Zoom) foreach (var layer in layers) layer.StopDrift();
        }

        private TimeSpan ActiveDelay => TimeSpan.FromMinutes((int)delay);

        private void ApplyDelay()
        {
            if (host == null || ActiveDelay == TimeSpan.Zero) watch.Stop();
            else
            {
                Check();
                watch.Start();
            }
        }

        private void WindowChanged(object sender, EventArgs args)
        {
            if (!window.IsActive) input.ClearIdleWake();
            Reset();
            if (watch.IsEnabled) Check();
        }

        public void Reset()
        {
            countdown.Reset();
            if (host != null && host.Visibility == Visibility.Visible)
            {
                StopSession();
                Clear();
            }
        }

        private bool Activity()
        {
            countdown.Reset();
            if (!showing) return false;
            StopSession();
            if (originalFocus != null && originalFocus.IsVisible && originalFocus.IsEnabled &&
                !originalFocus.IsKeyboardFocused && window.IsActive)
                Keyboard.Focus(originalFocus);
            Fade(host, 0, motion.Profile.Focus, Clear);
            return true;
        }

        private void Check()
        {
            if (!eligible() || input.IsTyping)
            {
                Reset();
                return;
            }

            if (host.Visibility == Visibility.Collapsed && countdown.IsDue(clock.Elapsed, ActiveDelay, !input.HasHeldButtons)) Show();
        }

        private void Show()
        {
            session = new CancellationTokenSource();
            originalFocus = Keyboard.FocusedElement as UIElement;
            showing = true;
            UpdateClock();
            clockTimer.Start();
            host.Opacity = 0;
            host.Tag = style == IdleStyle.ThemeWallpaper ? "Wallpaper" : null;
            host.Visibility = Visibility.Visible;
            NagiLog.Info($"Idle screen: showing {style}");
            Fade(host, 1, motion.Profile.Scene);
            if (style == IdleStyle.GameArtwork)
            {
                slideDue = true;
                _ = StartArtwork(session.Token);
            }
        }

        private async Task StartArtwork(CancellationToken cancellation)
        {
            try
            {
                var candidates = new List<IdleArt>(artwork());
                var seed = random.Next();
                var rotation = await Task.Run(() => new IdleArtwork(
                    candidates.Where(art => !cancellation.IsCancellationRequested && ArtLoader.IsLocalFile(art.Path)),
                    new Random(seed)), cancellation);
                if (!cancellation.IsCancellationRequested) await Prepare(rotation, null, cancellation);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error) { NagiLog.Error("Idle screen could not prepare the game list", error); }
        }

        private async Task Prepare(IdleArtwork rotation, string current, CancellationToken cancellation)
        {
            try
            {
                var width = Math.Min(3840, Math.Max(1920, DisplayRate.WidthOf(window)));
                var slide = await Task.Run(() => LoadNext(rotation, current, width, cancellation), cancellation);
                if (cancellation.IsCancellationRequested) return;
                prepared = slide;
                ShowPrepared();
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error) { NagiLog.Error("Idle screen could not prepare game artwork", error); }
        }

        private static Slide LoadNext(IdleArtwork rotation, string current, int width, CancellationToken cancellation)
        {
            BitmapSource image = null;
            var art = rotation.Next(current, candidate =>
            {
                var size = WallpaperPictures.Dimensions(candidate.Path);
                if (size.Width == 0 || size.Height == 0) return false;
                var scale = Math.Min(1, Math.Min(width / size.Width, 2160 / size.Height));
                try { image = ArtLoader.Decode(candidate.Path, Math.Max(1, (int)(size.Width * scale))); }
                catch (Exception error) when (error is FormatException || error is System.Runtime.InteropServices.COMException)
                {
                    NagiLog.Error("Idle screen could not read a game background", error);
                    return false;
                }
                return image != null;
            }, cancellation);
            return art == null ? null : new Slide(art, image, rotation, cancellation);
        }

        private void ShowPrepared()
        {
            if (!showing || !slideDue || animating || prepared == null) return;
            var slide = prepared;
            var cancellation = slide.Cancellation;
            prepared = null;
            slideDue = false;
            animating = true;
            var previous = front < 0 ? null : layers[front];
            front = front == 0 ? 1 : 0;
            var next = layers[front];
            next.Show(slide.Image, slide.Art.Title);
            Panel.SetZIndex(next.Frame, 1);
            var profile = motion.Profile;
            var change = profile.IdleCrossfade;
            var arrival = previous == null ? profile.Scene : change;
            if (previous != null)
            {
                Panel.SetZIndex(previous.Frame, 0);
                Fade(previous.Title, 0, profile.Focus, ease: motion.EvenEase);
            }
            pan = -pan;
            if (profile.Zoom) next.Drift(motion, arrival.TimeSpan + SlideTime + change.TimeSpan, pan);
            var titleWait = previous == null ? TimeSpan.Zero : TimeSpan.FromTicks(change.TimeSpan.Ticks / 2);
            Fade(next.Title, 1, profile.Move, wait: titleWait, ease: motion.EvenEase);
            if (profile.Slide) next.Rise(motion, profile.Drift / 2, titleWait, profile.Move);
            Fade(next.Frame, 1, arrival, () =>
            {
                if (cancellation.IsCancellationRequested) return;
                previous?.Clear();
                animating = false;
                _ = Prepare(slide.Rotation, slide.Art.Path, cancellation);
                slideTimer.Start();
            }, ease: previous == null ? motion.MoveEase : motion.EvenEase);
        }

        private void UpdateClock()
        {
            var now = DateTime.Now;
            time.Text = Dates.Time(now);
            date.Text = Dates.WeekdayAndDate(now, false);
            clockTimer.Interval = TimeSpan.FromMilliseconds(60000 - (now.Second * 1000 + now.Millisecond));
        }

        private void Fade(UIElement element, double to, Duration duration, Action completed = null, TimeSpan? wait = null,
            IEasingFunction ease = null)
        {
            var fade = motion.Paced(new DoubleAnimation(element.Opacity, to, duration)
            {
                EasingFunction = ease ?? motion.MoveEase,
                BeginTime = wait ?? TimeSpan.Zero
            });
            if (completed != null) fade.Completed += (s, e) => completed();
            element.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private void StopSession()
        {
            showing = false;
            slideTimer.Stop();
            clockTimer.Stop();
            session?.Cancel();
            session?.Dispose();
            session = null;
            prepared = null;
            foreach (var layer in layers) layer.StopDrift();
        }

        private void Clear()
        {
            host.Visibility = Visibility.Collapsed;
            host.BeginAnimation(UIElement.OpacityProperty, null);
            foreach (var layer in layers) layer.Clear();
            originalFocus = null;
            front = -1;
            animating = false;
        }

        public void Dispose()
        {
            watch.Stop();
            Reset();
            if (window == null) return;
            input.IdleActivity = null;
            window.Activated -= WindowChanged;
            window.Deactivated -= WindowChanged;
            window.StateChanged -= WindowChanged;
        }

        private sealed class Slide
        {
            public Slide(IdleArt art, BitmapSource image, IdleArtwork rotation, CancellationToken cancellation)
            {
                Art = art;
                Image = image;
                Rotation = rotation;
                Cancellation = cancellation;
            }

            public IdleArt Art { get; }
            public BitmapSource Image { get; }
            public IdleArtwork Rotation { get; }
            public CancellationToken Cancellation { get; }
        }

        private sealed class ArtworkLayer
        {
            private readonly Rectangle picture;
            private readonly ImageBrush art = new ImageBrush
            {
                Stretch = Stretch.UniformToFill,
                AlignmentX = AlignmentX.Center,
                AlignmentY = AlignmentY.Center
            };

            private ArtworkLayer(Border frame, Rectangle picture, TextBlock title)
            {
                Frame = frame;
                this.picture = picture;
                Title = title;
                picture.Fill = art;
            }

            public Border Frame { get; }
            public TextBlock Title { get; }

            public static ArtworkLayer Find(FrameworkElement host, string suffix)
            {
                var frame = VisualTree.Named<Border>(host, "NagiIdleArt" + suffix);
                var title = VisualTree.Named<TextBlock>(host, "NagiIdleTitle" + suffix);
                return frame?.Child is Rectangle picture && title != null ? new ArtworkLayer(frame, picture, title) : null;
            }

            public void Show(BitmapSource image, string title)
            {
                art.ImageSource = image;
                Title.Text = title;
            }

            // Runs until the slide is covered by the next one, so the outgoing picture never stops mid-dissolve.
            // The pan grows in step with the zoom and stays within the margin the zoom adds, so no edge shows.
            public void Drift(MotionPublisher motion, TimeSpan length, int direction)
            {
                var scale = new ScaleTransform();
                var shift = new TranslateTransform();
                picture.RenderTransform = new TransformGroup { Children = { scale, shift } };
                var time = new Duration(length);
                var grow = motion.Paced(new DoubleAnimation(1, DriftScale, time));
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
                var travel = direction * picture.ActualWidth * (DriftScale - 1) * 0.3;
                shift.BeginAnimation(TranslateTransform.XProperty, motion.Paced(new DoubleAnimation(0, travel, time)));
            }

            public void Rise(MotionPublisher motion, double distance, TimeSpan wait, Duration duration)
            {
                var lift = new TranslateTransform(0, distance);
                Title.RenderTransform = lift;
                lift.BeginAnimation(TranslateTransform.YProperty, motion.Paced(new DoubleAnimation(distance, 0, duration)
                {
                    EasingFunction = motion.MoveEase,
                    BeginTime = wait
                }));
            }

            public void StopDrift()
            {
                if (!picture.RenderTransform.IsFrozen)
                    picture.RenderTransform = (Transform)picture.RenderTransform.GetCurrentValueAsFrozen();
            }

            public void Clear()
            {
                Frame.BeginAnimation(UIElement.OpacityProperty, null);
                Title.BeginAnimation(UIElement.OpacityProperty, null);
                Title.RenderTransform = Transform.Identity;
                picture.RenderTransform = Transform.Identity;
                art.ImageSource = null;
                Title.Text = null;
            }
        }
    }
}
