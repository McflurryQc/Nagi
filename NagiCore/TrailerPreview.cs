using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed class TrailerPreviewVisit
    {
        private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);
        private TimeSpan? visibleSince;

        public bool Attempted { get; private set; }
        public object ActiveAttempt { get; private set; }

        public object Update(bool eligible, TimeSpan now)
        {
            if (!eligible)
            {
                Interrupt();
                return null;
            }

            if (Attempted) return null;
            if (!visibleSince.HasValue) visibleSince = now;
            if (now - visibleSince.Value < Wait) return null;
            Attempted = true;
            return ActiveAttempt = new object();
        }

        public bool IsCurrent(object attempt) => attempt != null && ReferenceEquals(ActiveAttempt, attempt);

        public void Interrupt(bool manual = false)
        {
            visibleSince = null;
            ActiveAttempt = null;
            Attempted |= manual;
        }

        public static bool Enabled(NagiSettings settings, TrailerAutoplay location) =>
            (location == TrailerAutoplay.Home || location == TrailerAutoplay.GameInfo) &&
            (settings.TrailerPreviewLocation == location || settings.TrailerPreviewLocation == TrailerAutoplay.Both) &&
            !settings.PerformanceMode && settings.Motion != MotionStyle.Reduced;
    }

    internal sealed class TrailerPreview : IDisposable
    {
        private static readonly TimeSpan LoadLimit = TimeSpan.FromSeconds(5);
        private readonly DispatcherTimer watch;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Func<bool> inFront;
        private readonly string streamProfileFolder;
        private TrailerPreviewVisit visit = new TrailerPreviewVisit();
        private string path;
        private Grid host;
        private MediaElement video;
        private SteamTrailerVideo stream;
        private bool streamMuted;
        private TimeSpan loadDeadline;
        private bool ready;
        private bool canStart;
        private bool soundStarted;
        private RoutedEventHandler opened;
        private RoutedEventHandler ended;
        private EventHandler<ExceptionRoutedEventArgs> failed;

        public TrailerPreview(Dispatcher dispatcher, Func<bool> inFront, string streamProfileFolder)
        {
            this.inFront = inFront;
            this.streamProfileFolder = streamProfileFolder;
            watch = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromMilliseconds(50) };
            watch.Tick += OnTick;
        }

        public event Action AudioChanged;
        public event Action<bool> VisibilityChanged;

        public bool StartAudible { get; set; }
        public Action SilenceMusic { get; set; }

        internal bool HasPlayer => video != null || stream != null;
        private bool CanToggleAudio => (video?.HasAudio == true || stream?.HasAudio == true) && host.Opacity == 1;
        public bool IsAudible => video != null && !video.IsMuted || stream != null && !streamMuted;
        public string AudioHint => CanToggleAudio && inFront()
            ? (IsAudible ? "NagiCoreTextMuteTrailer" : "NagiCoreTextUnmuteTrailer") : null;

        public void ToggleAudio(Action silenceMusic)
        {
            if (AudioHint == null) return;

            var mute = IsAudible;
            if (!mute) silenceMusic?.Invoke();
            if (stream != null)
            {
                streamMuted = mute;
                stream.SetMuted(mute);
            }
            else
            {
                video.Volume = mute ? 0 : 1;
                video.IsMuted = mute;
            }

            AudioChanged?.Invoke();
        }

        public void Watch(Grid surface, string file, bool mayStart)
        {
            if (host != surface || path != file) Interrupt();
            host = surface;
            path = file;
            canStart = mayStart;
            Refresh();
        }

        public void Refresh()
        {
            if (host == null || path == null || (visit.Attempted && !HasPlayer)) return;
            if (!canStart && !HasPlayer)
            {
                Interrupt();
                return;
            }

            if (!watch.IsEnabled) watch.Start();
            Check();
        }

        private void OnTick(object sender, EventArgs args) => Check();

        private void Check()
        {
            var eligible = host.IsVisible && inFront();
            var now = clock.Elapsed;
            if (!HasPlayer)
            {
                var attempt = visit.Update(eligible, now);
                if (attempt != null) Open(attempt, now);
                return;
            }

            if (!eligible || (host.Opacity == 0 && now >= loadDeadline))
            {
                Interrupt();
                return;
            }

            // MediaOpened can arrive before the first frame. Keep the artwork behind the decoder until playback advances.
            if (ready && host.Opacity == 0 && (video?.Position ?? stream.Position) > TimeSpan.Zero)
            {
                host.Opacity = 1;
                VisibilityChanged?.Invoke(true);
                StartSound();
                if (CanToggleAudio) AudioChanged?.Invoke();
            }
        }

        private void Open(object attempt, TimeSpan now)
        {
            var uri = SteamTrailerUri.Parse(path, ".m3u8", ".mp4");
            if (uri != null)
            {
                OpenStream(attempt, uri, now);
                return;
            }

            video = new MediaElement
            {
                Focusable = false,
                IsHitTestVisible = false,
                LoadedBehavior = MediaState.Manual,
                UnloadedBehavior = MediaState.Close,
                IsMuted = true,
                Volume = 0,
                Stretch = Stretch.UniformToFill
            };
            var file = path;
            var loops = GameTrailer.IsShortClip(file);
            opened = (s, e) =>
            {
                if (!visit.IsCurrent(attempt)) return;
                if (!host.IsVisible || !inFront() || video.NaturalVideoWidth == 0) Interrupt();
                else ready = true;
            };
            ended = (s, e) =>
            {
                if (!visit.IsCurrent(attempt)) return;
                if (!loops)
                {
                    Interrupt();
                    return;
                }

                // A short clip lasts seconds, so it starts over in place instead of handing back to the artwork.
                video.Position = TimeSpan.Zero;
                video.Play();
            };
            failed = (s, e) => Failed(attempt, file, e.ErrorException);
            video.MediaOpened += opened;
            video.MediaEnded += ended;
            video.MediaFailed += failed;
            loadDeadline = now + LoadLimit;
            try
            {
                host.Children.Add(video);
                video.Source = new Uri(file, UriKind.Absolute);
                video.Play();
            }
            catch (Exception error) when (error is UriFormatException || error is InvalidOperationException || error is System.IO.IOException)
            {
                Failed(attempt, file, error);
            }
        }

        private void OpenStream(object attempt, Uri uri, TimeSpan now)
        {
            loadDeadline = now + TimeSpan.FromSeconds(12);
            streamMuted = true;
            var player = stream = new SteamTrailerVideo(host, streamProfileFolder);
            player.Opened += () =>
            {
                if (!visit.IsCurrent(attempt)) return;
                if (!host.IsVisible || !inFront()) Interrupt();
                else
                {
                    ready = true;
                    player.Play();
                }
            };
            player.AudioAvailable += () =>
            {
                if (!visit.IsCurrent(attempt) || !CanToggleAudio) return;
                StartSound();
                AudioChanged?.Invoke();
            };
            player.Ended += () =>
            {
                if (visit.IsCurrent(attempt)) Interrupt();
            };
            player.Failed += reason =>
            {
                if (!visit.IsCurrent(attempt)) return;
                NagiLog.Info("Steam trailer preview: " + reason);
                Interrupt();
            };
            _ = player.Open(uri, preview: true);
        }

        private void Failed(object attempt, string file, Exception error)
        {
            if (!visit.IsCurrent(attempt)) return;
            NagiLog.Info($"Trailer preview: could not play {file} ({error?.Message})");
            Interrupt();
        }

        public void Interrupt(bool manual = false)
        {
            visit.Interrupt(manual);
            watch.Stop();
            if (!HasPlayer) return;

            var hadAudioHint = CanToggleAudio;
            if (video != null)
            {
                video.IsMuted = true;
                video.Volume = 0;
            }
            else
            {
                stream.Dispose();
                stream = null;
            }
            if (host.Opacity != 0)
            {
                host.Opacity = 0;
                VisibilityChanged?.Invoke(false);
            }
            if (video != null)
            {
                video.MediaOpened -= opened;
                video.MediaEnded -= ended;
                video.MediaFailed -= failed;
                video.Close();
                video.Source = null;
                host.Children.Remove(video);
                video = null;
            }
            opened = null;
            ended = null;
            failed = null;
            ready = false;
            soundStarted = false;
            if (hadAudioHint) AudioChanged?.Invoke();
        }

        // Steam streams report their audio after the first frame, so this runs once for whichever comes last.
        private void StartSound()
        {
            if (!StartAudible || soundStarted || !CanToggleAudio) return;
            soundStarted = true;
            if (!IsAudible) ToggleAudio(SilenceMusic);
        }

        public void EndVisit()
        {
            Interrupt();
            path = null;
            host = null;
            visit = new TrailerPreviewVisit();
        }

        public void Dispose()
        {
            EndVisit();
            watch.Tick -= OnTick;
        }
    }
}
