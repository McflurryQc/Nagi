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
        private Palette palette;
        private Color? ink;
        private Color? mutedInk;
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
            resources["NagiWallpaperTextVeil"] = 0d;
            resources["NagiWallpaperHintVeil"] = 0d;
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
                _ = Apply(settings, palette, reload: true);
        }

        internal void RefreshDisplay(NagiSettings settings) =>
            _ = Apply(settings, palette, reload: shown == null && settings.Wallpaper.StartsWith("game:", StringComparison.Ordinal));

        public async Task Apply(NagiSettings settings, Palette palette, string previewPath = null, bool reload = false, WallpaperClip clip = null)
        {
            var restyled = palette != this.palette || level != settings.WallpaperVeil;
            this.palette = palette;
            level = settings.WallpaperVeil;
            // The picture still shown takes the new palette's veil and ink at once, not after the next one loads.
            if (installed && restyled) PublishVeils();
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
            foreach (var key in new[] { "NagiVideoBlur", "NagiWallpaper", "NagiWallpaperLayerA", "NagiWallpaperLayerB", "NagiWallpaperFrostA", "NagiWallpaperFrostB", "NagiWallpaperVeil", "NagiWallpaperTextVeil", "NagiWallpaperHintVeil", "NagiIntroBackdrop" })
                resources.Remove(key);
            var darker = ink != null || mutedInk != null;
            ink = SetInk("NagiInkBrush", ink, null);
            mutedInk = SetInk("NagiMutedInkBrush", mutedInk, null);
            if (darker) InksChanged?.Invoke();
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
            PublishVeils();
            ResourceWriter.Set(resources, "NagiIntroBackdrop", Intro(behindLogo, key.Length == 0 || (!loading && shown == null), !loading && shown != null));
        }

        private void PublishVeils()
        {
            var veils = shown == null ? WallpaperVeils.None : WallpaperVeils.For(palette, shown.Shade, level);
            ResourceWriter.Set(resources, "NagiWallpaperVeil", veils.Flat);
            ResourceWriter.Set(resources, "NagiWallpaperTextVeil", veils.Left);
            ResourceWriter.Set(resources, "NagiWallpaperHintVeil", veils.Hints);
            if (veils.Ink == ink && veils.MutedInk == mutedInk) return;
            ink = SetInk("NagiInkBrush", ink, veils.Ink);
            mutedInk = SetInk("NagiMutedInkBrush", mutedInk, veils.MutedInk);
            InksChanged?.Invoke();
        }

        // The darker ink shown while the wallpaper needs one, null while the palette's own ink applies.
        internal Color? Ink => ink;
        internal Color? MutedInk => mutedInk;

        internal event Action InksChanged;

        // Over the palette layer's brush while the wallpaper needs a darker ink; removed, the palette's brush is back.
        private Color? SetInk(string key, Color? current, Color? next)
        {
            if (next == current) return current;
            if (next == null) resources.Remove(key);
            else
            {
                var brush = new SolidColorBrush(next.Value);
                brush.Freeze();
                resources[key] = brush;
            }
            return next;
        }
    }
}
