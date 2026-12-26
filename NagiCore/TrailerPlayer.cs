using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Nagi.Core
{
    public static class TrailerClock
    {
        public static readonly TimeSpan Step = TimeSpan.FromSeconds(10);

        // Where a skip lands, never before the start; null once it would pass the end, which closes the trailer.
        public static TimeSpan? Skip(TimeSpan position, int direction, TimeSpan? total)
        {
            var target = position + TimeSpan.FromTicks(Step.Ticks * Math.Sign(direction));
            if (target < TimeSpan.Zero) return TimeSpan.Zero;
            if (total.HasValue && target >= total.Value) return null;
            return target;
        }

        public static string Text(TimeSpan elapsed, TimeSpan? total) =>
            total.HasValue ? Format(elapsed) + " / " + Format(total.Value) : Format(elapsed);

        private static string Format(TimeSpan time)
        {
            if (time < TimeSpan.Zero) time = TimeSpan.Zero;
            return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
        }

        public static double Progress(TimeSpan elapsed, TimeSpan? total) =>
            total.HasValue && total.Value > TimeSpan.Zero ? Math.Max(0, Math.Min(1, elapsed.TotalSeconds / total.Value.TotalSeconds)) : 0;
    }

    // What the theme's NagiTrailerTemplate binds to.
    public sealed class TrailerModel : Observable
    {
        private string time = "0:00";
        private double progress;
        private bool barShown = true;
        private bool failed;
        private IList<Hint> hints = new Hint[0];

        public TrailerModel(string name) => Name = name;

        public string Name { get; }

        public string Time { get => time; set => Set(ref time, value); }

        public double Progress { get => progress; set => Set(ref progress, value); }

        public bool BarShown { get => barShown; set => Set(ref barShown, value); }

        public bool Failed
        {
            get => failed;
            set
            {
                Set(ref failed, value);
                Notify(nameof(FailedVisibility));
                Notify(nameof(BarVisibility));
            }
        }

        public Visibility FailedVisibility => failed ? Visibility.Visible : Visibility.Collapsed;

        public Visibility BarVisibility => failed ? Visibility.Collapsed : Visibility.Visible;

        public string FailedText => Words.Say("NagiCoreTextThisTrailerCantBePlayed");

        public IList<Hint> Hints { get => hints; set => Set(ref hints, value); }
    }

    // The full-screen trailer overlay shared by the local player and the Store stream.
    public sealed class TrailerPlayer
    {
        public const string HostName = "NagiTrailerHost";
        public const string VideoName = "NagiTrailerVideo";

        private static readonly TimeSpan BarTime = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan OpenLimit = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan StreamOpenLimit = TimeSpan.FromSeconds(20);

        private readonly LiveState live;
        private readonly Action silenceMusic;
        private readonly Func<ButtonStyle?> style;
        private readonly string streamProfileFolder;
        private DispatcherTimer clock;
        private DispatcherTimer barHide;
        private DispatcherTimer openWatch;
        private DispatcherTimer failClose;
        private Window window;
        private ContentControl host;
        private MediaElement video;
        private SteamTrailerVideo stream;
        private TrailerModel model;
        private Action closed;
        private string path;
        private bool opened;
        private bool paused;

        public TrailerPlayer(LiveState live, Action silenceMusic, Func<ButtonStyle?> style, string streamProfileFolder)
        {
            this.live = live;
            this.silenceMusic = silenceMusic;
            this.style = style;
            this.streamProfileFolder = streamProfileFolder;
            live.TrailerVisibility = Visibility.Collapsed;
        }

        // Default timers (Background priority, made with the player) never ticked while a trailer played.
        private DispatcherTimer Timer(TimeSpan interval) => new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = interval };

        public event Action Opened;
        public event Action Closed;

        public bool IsOpen { get; private set; }

        public bool Attach(Window mainWindow)
        {
            window = mainWindow;
            clock = Timer(TimeSpan.FromMilliseconds(250));
            clock.Tick += (s, e) => ShowTime();
            barHide = Timer(BarTime);
            barHide.Tick += (s, e) =>
            {
                barHide.Stop();
                if (model != null && !paused) model.BarShown = false;
            };
            openWatch = Timer(OpenLimit);
            openWatch.Tick += (s, e) =>
            {
                openWatch.Stop();
                if (!opened) Fail("it did not open within " + openWatch.Interval.TotalSeconds + " s");
            };
            failClose = Timer(BarTime);
            failClose.Tick += (s, e) => Close("could not play");
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null) NagiLog.Info($"Trailer: the theme has no {HostName}; no trailers");
            window.Deactivated += (s, e) => Close("Playnite lost the foreground");
            return host != null;
        }

        public void Open(string file, string gameName, Action onClosed) =>
            Open(file, gameName, onClosed, SteamTrailerUri.Parse(file, ".m3u8", ".mp4"));

        public void OpenStream(Uri uri, string gameName) => Open(uri.AbsoluteUri, gameName, null, uri);

        private void Open(string file, string gameName, Action onClosed, Uri streamUri)
        {
            if (IsOpen || host == null || string.IsNullOrEmpty(file)) return;
            path = file;
            closed = onClosed;
            opened = false;
            paused = false;
            model = new TrailerModel(gameName);
            host.Content = model;
            live.TrailerVisibility = Visibility.Visible;
            IsOpen = true;
            Opened?.Invoke();
            silenceMusic();
            host.UpdateLayout();
            if (streamUri != null)
            {
                OpenStreamVideo(streamUri, gameName);
                return;
            }

            video = VisualTree.Named<MediaElement>(host, VideoName);
            if (video == null)
            {
                NagiLog.Info($"Trailer: the theme's trailer layer has no {VideoName}");
                Close("no video element");
                return;
            }

            video.MediaOpened += OnOpened;
            video.MediaEnded += OnEnded;
            video.MediaFailed += OnFailed;
            NagiLog.Info($"Trailer: {gameName} from {file}");
            try
            {
                video.Source = new Uri(file);
                video.Play();
            }
            catch (Exception e)
            {
                Fail(e.Message);
                return;
            }

            StartClock(OpenLimit);
        }

        private void OpenStreamVideo(Uri uri, string gameName)
        {
            var surface = VisualTree.Named<Grid>(host, "NagiStreamSurface");
            if (surface == null)
            {
                Fail("the theme has no stream surface");
                return;
            }

            try
            {
                stream = new SteamTrailerVideo(surface, streamProfileFolder);
                stream.Opened += MediaOpened;
                stream.Ended += () => Close("the trailer ended");
                stream.Failed += Fail;
                NagiLog.Info($"Trailer: {gameName} from {uri}");
                StartClock(StreamOpenLimit);
                _ = stream.Open(uri);
            }
            catch (Exception e)
            {
                Fail(e.GetBaseException().Message);
            }
        }

        private void StartClock(TimeSpan limit)
        {
            openWatch.Interval = limit;
            openWatch.Start();
            clock.Start();
            ShowBar();
        }

        public bool Owns(PadButton button) => IsOpen && button != PadButton.Guide;

        public bool Handle(NagiInput input)
        {
            if (!IsOpen) return false;
            if (input.Action == NagiAction.QuickMenu)
            {
                if (input.Kind == InputKind.Press) Close("Guide");
                return false;
            }

            var press = input.Kind == InputKind.Press;
            if (input.Action == NagiAction.Back)
            {
                if (press) Close("B");
                return true;
            }

            if (model.Failed) return true;
            switch (input.Action)
            {
                case NagiAction.Confirm:
                    if (press) TogglePause();
                    break;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    if (press || input.Kind == InputKind.Repeat) Skip(input.Action == NagiAction.MoveRight ? 1 : -1);
                    break;
            }

            return true;
        }

        public void Close(string reason)
        {
            if (!IsOpen) return;
            IsOpen = false;
            clock.Stop();
            barHide.Stop();
            openWatch.Stop();
            failClose.Stop();
            if (video != null)
            {
                video.MediaOpened -= OnOpened;
                video.MediaEnded -= OnEnded;
                video.MediaFailed -= OnFailed;
                try
                {
                    video.Stop();
                    video.Source = null;
                }
                catch (InvalidOperationException) { }
                video = null;
            }
            stream?.Dispose();
            stream = null;

            host.Content = null;
            model = null;
            live.TrailerVisibility = Visibility.Collapsed;
            NagiLog.Info("Trailer: closed, " + reason);
            var then = closed;
            closed = null;
            then?.Invoke();
            Closed?.Invoke();
        }

        private void OnOpened(object sender, RoutedEventArgs e) => MediaOpened();

        private void MediaOpened()
        {
            if (!IsOpen || model.Failed) return;
            opened = true;
            openWatch.Stop();
            if (!paused)
            {
                video?.Play();
                stream?.Play();
            }
            ShowTime();
        }

        private void OnEnded(object sender, RoutedEventArgs e) => Close("the trailer ended");

        private void OnFailed(object sender, ExceptionRoutedEventArgs e) => Fail(e.ErrorException?.Message ?? "unknown error");

        private void Fail(string reason)
        {
            if (!IsOpen || model.Failed) return;
            NagiLog.Info($"Trailer: could not play {path}: {reason}");
            clock.Stop();
            barHide.Stop();
            openWatch.Stop();
            try
            {
                video?.Stop();
                stream?.Pause();
            }
            catch (InvalidOperationException) { }
            model.Failed = true;
            RefreshHints();
            failClose.Start();
        }

        private void TogglePause()
        {
            if (video == null && stream == null) return;
            paused = !paused;
            if (paused)
            {
                video?.Pause();
                stream?.Pause();
            }
            else if (opened)
            {
                video?.Play();
                stream?.Play();
            }
            ShowBar();
        }

        private void Skip(int direction)
        {
            if (!opened) return;
            var target = TrailerClock.Skip(Elapsed, direction, Total);
            if (target == null)
            {
                Close("skipped past the end");
                return;
            }

            if (stream != null) stream.Seek(target.Value);
            else if (video != null) video.Position = target.Value;
            ShowBar();
            ShowTime();
        }

        internal void RefreshHints()
        {
            if (model == null) return;
            var place = model.Failed ? HintPlace.TrailerFailed : paused ? HintPlace.TrailerPaused : HintPlace.Trailer;
            model.Hints = HintSets.For(place, style());
        }

        private void ShowBar()
        {
            if (model == null) return;
            RefreshHints();
            model.BarShown = true;
            barHide.Stop();
            if (!paused) barHide.Start();
        }

        private void ShowTime()
        {
            if (model == null || (video == null && stream == null)) return;
            var total = Total;
            var elapsed = Elapsed;
            model.Time = TrailerClock.Text(elapsed, total);
            model.Progress = TrailerClock.Progress(elapsed, total);
        }

        private TimeSpan Elapsed => stream?.Position ?? video?.Position ?? TimeSpan.Zero;

        private TimeSpan? Total => stream != null ? stream.Duration
            : video != null && video.NaturalDuration.HasTimeSpan ? video.NaturalDuration.TimeSpan : (TimeSpan?)null;
    }
}
