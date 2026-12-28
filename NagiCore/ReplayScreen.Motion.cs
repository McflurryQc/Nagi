using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed partial class ReplayScreen
    {
        private enum Entrance { None, Page, Chapter }

        private const double ZoomedScale = 1.06;
        private const double Rise = 24;
        private static readonly Duration ZoomDuration = new Duration(TimeSpan.FromSeconds(9));

        private readonly Dictionary<Guid, Task<ImageSource>> backdrops = new Dictionary<Guid, Task<ImageSource>>();
        private readonly Dictionary<Guid, Task<ImageSource>> logos = new Dictionary<Guid, Task<ImageSource>>();
        private readonly List<FrameworkElement> sequence = new List<FrameworkElement>();
        private readonly List<FrameworkElement> rising = new List<FrameworkElement>();
        private readonly List<FrameworkElement> bars = new List<FrameworkElement>();
        private Grid art, zoom;
        private Guid[] shownArt = Array.Empty<Guid>();
        private Border progress;
        private Entrance entrance;
        private int direction;
        private DateTime settled;
        private DispatcherTimer counter;

        // Home's hero frame: the picture sits top right under the art mask, with the veil only when art fills the screen.
        private void BuildArt()
        {
            // Named as the page backdrop the glass samples, so cards and buttons frost this chapter's art as on Captures.
            art = new Grid { Name = "NagiCardBackdrop", IsHitTestVisible = false };
            var wallpaper = new Control { Focusable = false };
            wallpaper.SetResourceReference(Control.TemplateProperty, "NagiBackdropTemplate");
            art.Children.Add(wallpaper);
            var placement = new Grid();
            placement.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(35, GridUnitType.Star) });
            placement.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(65, GridUnitType.Star) });
            placement.RowDefinitions.Add(new RowDefinition { Height = new GridLength(75, GridUnitType.Star) });
            placement.RowDefinitions.Add(new RowDefinition { Height = new GridLength(25, GridUnitType.Star) });
            var frame = new Grid();
            frame.SetResourceReference(FrameworkElement.StyleProperty, "NagiColumnGameArtFrameStyle");
            zoom = new Grid { RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform() };
            zoom.SetResourceReference(FrameworkElement.StyleProperty, "NagiGameArtBlurStyle");
            frame.Children.Add(zoom);
            var fade = new Border();
            fade.SetResourceReference(FrameworkElement.StyleProperty, "NagiArtFadeStyle");
            frame.Children.Add(fade);
            placement.Children.Add(frame);
            var veil = new Border();
            veil.SetResourceReference(FrameworkElement.StyleProperty, "NagiGameArtVeilStyle");
            veil.SetResourceReference(Border.BackgroundProperty, "NagiLeftGameArtFade");
            Grid.SetColumnSpan(veil, 2);
            Grid.SetRowSpan(veil, 2);
            placement.Children.Add(veil);
            art.Children.Add(placement);
            var footerFade = Fill("NagiFooterFade");
            footerFade.Height = 220;
            footerFade.VerticalAlignment = VerticalAlignment.Bottom;
            art.Children.Add(footerFade);
            host.Children.Insert(0, art);
            shownArt = Array.Empty<Guid>();
        }

        private void ClearArt()
        {
            StopCounter();
            art = zoom = null;
            shownArt = Array.Empty<Guid>();
            backdrops.Clear();
            logos.Clear();
        }

        private Task<ImageSource> Backdrop(Guid id)
        {
            if (backdrops.TryGetValue(id, out var task)) return task;
            var path = backdropPath(id);
            return backdrops[id] = Task.Run(() => Decode(() => ArtLoader.IsLocalFile(path) ? ArtLoader.Decode(path, 1920) : null));
        }

        private Task<ImageSource> Logo(Guid id)
        {
            if (logos.TryGetValue(id, out var task)) return task;
            var path = logoPath(id);
            return logos[id] = Task.Run(() => Decode(() => ArtLoader.IsLocalFile(path) ? ArtLoader.DecodeLogo(path) : null));
        }

        private static ImageSource Decode(Func<ImageSource> read)
        {
            try { return read(); }
            catch (Exception error)
            {
                NagiLog.Error("Replay artwork", error);
                return null;
            }
        }

        // The chapter's own game first, then the top game; the palette backdrop shows when neither has art.
        private Guid[] ArtFor(ReplayView view, int chapter)
        {
            if (stats == null || stats.Top.Length == 0 || view == ReplayView.Stats) return Array.Empty<Guid>();
            var top = stats.Top[0].Game.Id;
            if (view != ReplayView.Story || nav.Chapters == null || chapter >= nav.Chapters.Length) return new[] { top };
            Guid own;
            switch (nav.Chapters[chapter])
            {
                case ReplayPart.Calendar: own = stats.PeakGame?.Id ?? top; break;
                case ReplayPart.Habits: own = stats.Top.Length > 1 ? stats.Top[1].Game.Id : top; break;
                case ReplayPart.Achievements: own = unlocks?.HighestGame ?? top; break;
                case ReplayPart.Captures: own = captures?.Newest ?? top; break;
                default: own = top; break;
            }
            return own == top || own == Guid.Empty ? new[] { top } : new[] { own, top };
        }

        private async void ShowArt(Guid[] candidates)
        {
            if (art == null || candidates.SequenceEqual(shownArt)) return;
            shownArt = candidates;
            ImageSource picture = null;
            foreach (var id in candidates)
            {
                picture = await Backdrop(id);
                if (picture != null || shownArt != candidates) break;
            }
            if (shownArt != candidates || zoom == null) return;
            Crossfade(picture);
        }

        // Decodes the next chapter's picture while the player reads this one.
        private void PreloadArt()
        {
            if (nav?.View != ReplayView.Story || nav.Last) return;
            foreach (var id in ArtFor(ReplayView.Story, nav.Chapter + 1)) Backdrop(id);
        }

        private void Crossfade(ImageSource picture)
        {
            var time = motion.Profile.Scene;
            foreach (var old in zoom.Children.OfType<Image>().ToList())
            {
                var from = old.Opacity;
                old.Opacity = 0;
                var leave = motion.Tween(from, 0, time, leaving: true);
                leave.Completed += (s, e) => zoom?.Children.Remove(old);
                MotionPublisher.Start(old, UIElement.OpacityProperty, leave);
            }
            if (picture == null) return;
            var image = new Image { Source = picture, Stretch = Stretch.UniformToFill };
            zoom.Children.Add(image);
            MotionPublisher.Start(image, UIElement.OpacityProperty, motion.Tween(0, 1, time));
            Drift();
        }

        // The slow zoom turns around at each new picture instead of jumping back, as on Home.
        private void Drift()
        {
            var scale = (ScaleTransform)zoom.RenderTransform;
            if (!motion.Profile.Zoom)
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                return;
            }
            var target = scale.ScaleX < (1 + ZoomedScale) / 2 ? ZoomedScale : 1.0;
            var animation = motion.Paced(new DoubleAnimation(target, ZoomDuration));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }

        // A value held until its delay ends, then eased to its target, so staggered items never flash before they start.
        private DoubleAnimationUsingKeyFrames Staged(double from, double to, TimeSpan delay, Duration duration)
        {
            var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            if (delay > TimeSpan.Zero) animation.KeyFrames.Add(new LinearDoubleKeyFrame(from, KeyTime.FromTimeSpan(delay)));
            animation.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(delay + duration.TimeSpan), motion.MoveEase));
            return motion.Paced(animation);
        }

        private void Enter(FrameworkElement element, TimeSpan delay, double x, double y)
        {
            var time = motion.Profile.Move;
            var opacity = element.Opacity;
            MotionPublisher.Start(element, UIElement.OpacityProperty, Staged(0, opacity, delay, time));
            if (!motion.Profile.Slide || x == 0 && y == 0) return;
            var shift = MotionPublisher.TranslationOf(element);
            if (shift == null) return;
            if (x != 0) MotionPublisher.Start(shift, TranslateTransform.XProperty, Staged(x, 0, delay, time));
            if (y != 0) MotionPublisher.Start(shift, TranslateTransform.YProperty, Staged(y, 0, delay, time));
        }

        private void Grow(FrameworkElement element, TimeSpan delay, bool horizontal)
        {
            var scale = new ScaleTransform();
            element.RenderTransformOrigin = horizontal ? new Point(0, 0.5) : new Point(0.5, 1);
            element.RenderTransform = scale;
            MotionPublisher.Start(scale, horizontal ? ScaleTransform.ScaleXProperty : ScaleTransform.ScaleYProperty,
                Staged(0, 1, delay, motion.Profile.Move));
        }

        // Text and facts arrive in order, covers and bars rise after them, as a newly selected game's text does on Home.
        private void Animate(UIElement leaving)
        {
            var kind = entrance;
            entrance = Entrance.None;
            var profile = motion.Profile;
            if (kind == Entrance.None)
            {
                if (leaving != null) host.Children.Remove(leaving);
                ClearMotion();
                return;
            }
            if (leaving is FrameworkElement old)
            {
                old.IsHitTestVisible = false;
                var exit = motion.Tween(1, 0, profile.DetailsExit, leaving: true);
                old.Opacity = 0;
                exit.Completed += (s, e) => host.Children.Remove(old);
                MotionPublisher.Start(old, UIElement.OpacityProperty, exit);
            }
            double x = kind == Entrance.Chapter ? profile.Drift * direction : 0, y = kind == Entrance.Page ? profile.Drift : 0;
            var delay = TimeSpan.Zero;
            for (int i = 0; i < sequence.Count; i++)
            {
                Enter(sequence[i], delay, x, y);
                delay += i == 0 ? profile.TextDelay : profile.Stagger;
            }
            var start = profile.TextDelay;
            for (int i = 0; i < rising.Count; i++)
                Enter(rising[i], start + TimeSpan.FromTicks(profile.Stagger.Ticks * i), 0, profile.Slide ? Rise : 0);
            if (profile.Slide)
            {
                for (int i = 0; i < bars.Count; i++) Grow(bars[i], start + TimeSpan.FromTicks(profile.Stagger.Ticks * i / 3), false);
                if (progress != null && direction > 0) Grow(progress, TimeSpan.Zero, true);
            }
            var last = delay > start ? delay : start;
            settled = DateTime.UtcNow + last + profile.Move.TimeSpan;
            // Glass is placed on layout; drifting and rising move it by render transform, so it follows every frame.
            if (profile.Slide) follow?.Invoke(last + profile.Move.TimeSpan);
            ClearMotion();
        }

        private void ClearMotion()
        {
            sequence.Clear();
            rising.Clear();
            bars.Clear();
            progress = null;
        }

        // A press during a transition skips to the final state, so quick presses never queue animations.
        private Entrance Next(Entrance kind) => DateTime.UtcNow < settled ? Entrance.None : kind;

        // The chapter's headline figure counts up with Fluid and Calm motion; the final text is always exact.
        private void CountUp(TextBlock text, ulong target, Func<ulong, string> format)
        {
            StopCounter();
            var profile = motion.Profile;
            if (entrance == Entrance.None || !profile.Zoom || profile.Style != MotionStyle.Fluid && profile.Style != MotionStyle.Calm)
                return;
            var length = profile.Scene.TimeSpan.TotalMilliseconds;
            var began = DateTime.UtcNow;
            text.Text = format(0);
            counter = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            counter.Tick += (s, e) =>
            {
                var done = (DateTime.UtcNow - began).TotalMilliseconds / length;
                if (done >= 1 || !text.IsVisible && text.IsLoaded)
                {
                    text.Text = format(target);
                    StopCounter();
                    return;
                }
                text.Text = format((ulong)(target * motion.MoveEase.Ease(done)));
            };
            counter.Start();
        }

        private void StopCounter()
        {
            counter?.Stop();
            counter = null;
        }
    }
}
