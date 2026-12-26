using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Nagi.Core
{
    internal sealed class WallpaperBackdrop
    {
        private readonly ResourceDictionary resources;
        private readonly WallpaperPictures pictures;
        private readonly MotionPublisher motion;
        private readonly Func<string, Task<string>> resolve;
        private readonly ImageBrush[] layers = { Layer(), Layer() };
        private readonly ImageBrush[] frost = { Layer(), Layer() };
        private readonly WallpaperSources sources;
        private readonly bool picker;
        private bool glass;
        private string requested;
        private int generation;
        private int current;
        private int width;
        private WallpaperPicture shown;
        private WallpaperPicture original;
        private bool loading;
        private bool deferred;
        private bool light;
        private bool behindLogo;
        private WallpaperVeil level;
        private int blur;
        private CancellationTokenSource pending;

        public WallpaperBackdrop(ResourceDictionary resources, WallpaperPictures pictures, MotionPublisher motion, Func<string, Task<string>> resolve, WallpaperSources sources = null, bool picker = false)
        {
            this.sources = sources;
            this.picker = picker;
            this.resources = resources;
            this.pictures = pictures;
            this.motion = motion;
            this.resolve = resolve;
            if (!picker) InstallLayers();
        }

        private bool installed;

        private void InstallLayers()
        {
            installed = true;
            resources["NagiWallpaperLayerA"] = layers[0];
            resources["NagiWallpaperLayerB"] = layers[1];
            resources["NagiWallpaperFrostA"] = frost[0];
            resources["NagiWallpaperFrostB"] = frost[1];
            resources["NagiWallpaper"] = null;
            resources["NagiWallpaperVeil"] = 0d;
            resources["NagiIntroBackdrop"] = "Black";
        }

        private static ImageBrush Layer()
        {
            var brush = new ImageBrush { Stretch = Stretch.UniformToFill };
            // Animated brushes must stay mutable when WPF seals application resources.
            brush.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(0, TimeSpan.Zero));
            return brush;
        }

        internal void FileChanged(NagiSettings settings, string key)
        {
            if (settings.Wallpaper.StartsWith("live:", StringComparison.Ordinal) && key.StartsWith("file:", StringComparison.Ordinal))
                key = "live:" + key.Substring(5);
            if (settings.Wallpaper.Equals(key, StringComparison.OrdinalIgnoreCase) ||
                settings.Wallpaper.StartsWith(key + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                _ = Apply(settings, light, reload: true);
        }

        internal void RefreshDisplay(NagiSettings settings) =>
            _ = Apply(settings, light, reload: shown == null && settings.Wallpaper.StartsWith("game:", StringComparison.Ordinal));

        public async Task Apply(NagiSettings settings, bool isLight, string previewPath = null, bool reload = false, WallpaperClip clip = null)
        {
            light = isLight;
            level = settings.WallpaperVeil;
            behindLogo = settings.WallpaperBehindLogo;
            var key = settings.Wallpaper ?? "";
            int pixels = DisplayRate.WidthOf(Application.Current?.MainWindow);
            var live = sources?.Playback;
            var video = live != null && key.StartsWith("live:", StringComparison.Ordinal);
            if (!picker) live?.Settings(settings);
            var identity = key.StartsWith("file:", StringComparison.Ordinal) || video ? key : previewPath ?? key;
            var sameSource = !reload && !(video && deferred && live.CanDecode) &&
                identity == requested && width == pixels && glass == !settings.PerformanceMode;
            if (sameSource && blur == settings.WallpaperBlur && (loading || shown != null || key.Length == 0))
            {
                if (installed) Publish(key);
                return;
            }
            if (!sameSource)
            {
                original = null;
                if (installed) live?.Select(null, picker);
            }
            glass = !settings.PerformanceMode;
            CancelPending();
            requested = identity;
            width = pixels;
            var ticket = generation;
            blur = settings.WallpaperBlur;
            if (video && blur > 0 && glass)
                resources["NagiVideoBlur"] = new System.Windows.Media.Effects.BlurEffect { Radius = blur * 0.4 };
            else resources.Remove("NagiVideoBlur");
            if (key.Length == 0) { Show(null, key); return; }
            pending = new CancellationTokenSource();
            var cancel = pending.Token;
            var decoded = original;
            WallpaperPicture picture = null;
            try
            {
                if (decoded == null)
                {
                    loading = true;
                    ResourceWriter.Set(resources, "NagiIntroBackdrop", "Black");
                    if (video && clip == null)
                    {
                        clip = await sources.Clips.Read(key, sources.Resolve(key), live.CanDecode, cancel);
                        if (ticket != generation) return;
                        deferred = clip?.Source == null && !live.CanDecode;
                    }
                    var path = video ? clip?.Poster : previewPath ?? await resolve(key);
                    if (ticket != generation) return;
                    decoded = await pictures.Load(path, pixels, glass);
                    if (ticket != generation) return;
                }
                if (decoded != null) picture = await decoded.Softened(blur, cancel);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return; }
            catch (Exception e) { NagiLog.Error("Wallpaper could not be decoded", e); }
            var ui = layers[0].Dispatcher;
            await ui.InvokeAsync(() =>
            {
                if (ticket != generation) return;
                if (original != null && picture != null)
                {
                    // A slider step replaces the picture without restarting the wallpaper fade.
                    shown = picture;
                    layers[current].ImageSource = picture.Image;
                    resources["NagiWallpaper"] = picture.Image;
                    Publish(key);
                }
                else
                {
                    original = decoded;
                    Show(picture, key);
                    if (video && picture != null) live.Select(clip, picker);
                }
            });
        }

        internal void Detach()
        {
            CancelPending();
            if (picker) sources?.Playback?.Select(null, true, leave: true);
            foreach (var key in new[] { "NagiVideoBlur", "NagiWallpaper", "NagiWallpaperLayerA", "NagiWallpaperLayerB", "NagiWallpaperFrostA", "NagiWallpaperFrostB", "NagiWallpaperVeil", "NagiIntroBackdrop" })
                resources.Remove(key);
        }

        internal void CancelPending()
        {
            if (loading)
            {
                requested = null;
                loading = false;
            }
            generation++;
            pending?.Cancel();
            pending?.Dispose();
            pending = null;
        }

        private void Show(WallpaperPicture picture, string key)
        {
            loading = false;
            // Inherit the applied backdrop until the first picker frame is ready.
            var firstPreview = !installed;
            if (firstPreview)
            {
                InstallLayers();
                sources?.Playback?.Select(null, true);
            }
            if (shown != picture)
            {
                var previous = current;
                current = 1 - current;
                var next = layers[current];
                next.ImageSource = picture?.Image;
                var duration = firstPreview ? new Duration(TimeSpan.Zero) : motion.Profile.Scene;
                Animate(previous, new DoubleAnimation(layers[previous].Opacity, 0, duration));
                Animate(current, new DoubleAnimation(0, 1, duration));
                shown = picture;
                resources["NagiWallpaper"] = picture?.Image;
            }
            frost[current].ImageSource = glass ? picture?.Frost : null;
            Publish(key);
        }

        private void Animate(int index, DoubleAnimation animation)
        {
            var clock = motion.Paced(animation).CreateClock();
            layers[index].ApplyAnimationClock(Brush.OpacityProperty, clock);
            frost[index].ApplyAnimationClock(Brush.OpacityProperty, clock);
        }

        internal static string Intro(bool enabled, bool palette, bool ready) =>
            !enabled ? "Black" : palette ? "Palette" : ready ? "Picture" : "Black";

        private void Publish(string key)
        {
            ResourceWriter.Set(resources, "NagiWallpaperVeil", shown == null ? 0d : WallpaperPictures.Veil(shown.Luminance, light, level));
            ResourceWriter.Set(resources, "NagiIntroBackdrop", Intro(behindLogo, key.Length == 0 || (!loading && shown == null), !loading && shown != null));
        }
    }
}
