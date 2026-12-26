using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal interface IWallpaperPlayer : IDisposable
    {
        void Open(string path, Action<Brush> ready, Action ended, Action failed);
        void Pause(bool pause);
        void Restart();
    }

    internal sealed class WallpaperPlayer : IWallpaperPlayer
    {
        private readonly MediaPlayer player = new MediaPlayer { IsMuted = true, Volume = 0 };
        private readonly DispatcherTimer timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        private Action<Brush> opened;
        private Action loop;
        private Action failure;

        public void Open(string path, Action<Brush> ready, Action ended, Action failed)
        {
            opened = ready;
            loop = ended;
            failure = failed;
            player.MediaOpened += OnOpened;
            player.MediaEnded += OnEnded;
            player.MediaFailed += OnFailed;
            timeout.Tick += OnTimeout;
            timeout.Start();
            player.Open(new Uri(path));
            player.Play();
        }

        private void OnOpened(object sender, EventArgs args)
        {
            timeout.Stop();
            if (!player.HasVideo || player.NaturalVideoWidth <= 0 || player.NaturalVideoHeight <= 0)
            {
                failure();
                return;
            }
            opened(BrushFor(player, player.NaturalVideoWidth, player.NaturalVideoHeight));
        }

        internal static DrawingBrush BrushFor(MediaPlayer player, int width, int height)
        {
            var drawing = new VideoDrawing
            {
                Player = player,
                Rect = new Rect(0, 0, width, height)
            };
            var brush = new DrawingBrush(drawing) { Stretch = Stretch.UniformToFill };
            // WPF otherwise freezes the player with the application resource on first use.
            brush.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(1, TimeSpan.Zero));
            return brush;
        }

        private void OnTimeout(object sender, EventArgs args) => failure();
        private void OnFailed(object sender, ExceptionEventArgs args) => failure();
        private void OnEnded(object sender, EventArgs args) => loop();
        public void Pause(bool pause)
        {
            if (pause) player.Pause();
            else player.Play();
        }

        public void Restart()
        {
            player.Position = TimeSpan.Zero;
            player.Play();
        }

        public void Dispose()
        {
            timeout.Stop();
            timeout.Tick -= OnTimeout;
            player.MediaOpened -= OnOpened;
            player.MediaEnded -= OnEnded;
            player.MediaFailed -= OnFailed;
            player.Close();
        }
    }

    internal sealed class LiveWallpaper : IDisposable
    {
        private readonly Func<IWallpaperPlayer> create;
        private readonly Func<bool> visible;
        private readonly DispatcherTimer watch;
        private IWallpaperPlayer player;
        private WallpaperClip applied, preview, current;
        private bool previewing, disposed, blocked;
        private readonly ResourceDictionary resources;
        internal bool Paused { get; private set; }
        internal bool Failed { get; private set; }
        internal bool Playing => player != null;
        internal bool CanDecode => !disposed && !blocked && !Game && !Trailer;
        internal bool Game { get; set; }
        internal bool Trailer { get; set; }
        internal event Action Changed;
        internal event Action Suspended;

        internal LiveWallpaper(ResourceDictionary resources, Func<bool> visible, Func<IWallpaperPlayer> create = null)
        {
            this.resources = resources;
            this.visible = visible;
            this.create = create ?? (() => new WallpaperPlayer());
            watch = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
            watch.Tick += Check;
        }

        private void Check(object sender, EventArgs args) => Refresh();

        internal void Settings(NagiSettings settings)
        {
            blocked = settings.PerformanceMode || settings.Motion == MotionStyle.Reduced;
            Refresh();
        }

        internal void Select(WallpaperClip clip, bool picker, bool leave = false)
        {
            if (disposed) return;
            if (picker)
            {
                previewing = !leave;
                preview = clip;
            }
            else applied = clip;
            var next = previewing ? preview : applied;
            if (next != current)
            {
                var reuse = current != null && next != null && current.Version == next.Version &&
                    current.Source?.Path == next.Source?.Path;
                current = next;
                Failed = false;
                if (!reuse) Stop();
                else if (Paused)
                {
                    Paused = false;
                    player?.Pause(false);
                }
            }
            Refresh();
        }

        internal void Toggle()
        {
            if (!previewing || player == null) return;
            Paused = !Paused;
            player.Pause(Paused);
            Changed?.Invoke();
        }

        internal void Refresh()
        {
            if (disposed) return;
            if (!CanDecode) Suspended?.Invoke();
            watch.IsEnabled = current?.Source != null && !Failed && CanDecode;
            if (!watch.IsEnabled || !visible())
            {
                if (player != null) { Stop(); Changed?.Invoke(); }
                return;
            }
            if (player != null) return;
            var active = player = create();
            Action fail = () =>
            {
                if (active != player) return;
                Failed = true;
                watch.Stop();
                Stop();
                Changed?.Invoke();
            };
            try
            {
                active.Open(current.Source.Path, brush =>
                {
                    if (active != player) return;
                    if (brush is DrawingBrush && resources["NagiDurationScene"] is Duration scene)
                        brush.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(0, 1, scene));
                    resources["NagiWallpaperVideo"] = brush;
                }, () =>
                {
                    if (active != player || Paused) return;
                    try { active.Restart(); }
                    catch (Exception e)
                    {
                        NagiLog.Error("Live wallpaper could not loop", e);
                        fail();
                    }
                }, fail);
                Changed?.Invoke();
            }
            catch (Exception e)
            {
                NagiLog.Error("Live wallpaper could not open", e);
                fail();
            }
        }

        private void Stop()
        {
            var old = player;
            player = null;
            Paused = false;
            resources.Remove("NagiWallpaperVideo");
            old?.Dispose();
        }

        public void Dispose()
        {
            disposed = true;
            Suspended?.Invoke();
            watch.Stop();
            watch.Tick -= Check;
            Stop();
        }
    }
}
