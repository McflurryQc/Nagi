using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Nagi.Core
{
    public sealed class ProfileBackdropScene
    {
        private readonly Palette palette;
        private readonly string accent;

        internal ProfileBackdropScene(Palette palette, WallpaperPicture picture, WallpaperVeil veil, string accent = null, GlassTone glassTone = null)
        {
            this.palette = palette;
            this.accent = accent;
            GlassTone = glassTone;
            Background = new SolidColorBrush(palette.Colors["Background"]);
            Background.Freeze();
            Picture = picture?.Image;
            Veil = picture == null ? 0 : WallpaperPictures.Veil(picture.Luminance, palette.IsLight, veil);
        }

        public Brush Background { get; }
        public ImageSource Picture { get; }
        public double Veil { get; }
        public Brush Shade { get; internal set; }

        internal GlassTone GlassTone { get; }

        internal bool TryColor(string role, out Color color)
        {
            if (role == "QuickSurface") role = "Ink";
            if (role == "LightGlass" && palette.Colors.ContainsKey("Glass"))
            {
                color = AppearancePublisher.LightGlass(palette);
                return true;
            }
            if (role == "Accent")
            {
                if (!(!SettingsCatalog.HidesAccent(accent, palette.IsLight) && Palette.TryParseColor(accent, out color)
                    || palette.Colors.TryGetValue(role, out color))) return false;
                color = AccentShades.Shown(palette, color);
                return true;
            }
            return palette.Colors.TryGetValue(role, out color);
        }
    }

    internal sealed class ProfileBackdropPreview
    {
        private static readonly CubicBezierEase CrossfadeEase = new CubicBezierEase(0.42, 0, 0.58, 1);
        private static readonly CubicBezierEase ColorEase = new CubicBezierEase(0.28, 0.14, 0.72, 0.86);
        private static readonly string[] PreviewColors =
            { "Background", "Surface", "Ink", "MutedInk", "Focus", "OnFocus", "Accent", "LightGlass", "GlassBorder", "ScrimSoft", "Warning", "Success", "QuickSurface" };
        private readonly ContentControl host;
        private readonly MotionPublisher motion;
        private readonly Func<Guid, Task<ProfileBackdropScene>> load;
        private Guid? requested;
        private int request;
        private int transition;
        private ProfileBackdropScene ready;
        private ContentControl first;
        private ContentControl second;
        private ContentControl front;
        private FrameworkElement look;
        private Grid glassBackdrop;
        private ClockGroup crossfade;
        private ClockGroup settled;

        static ProfileBackdropPreview()
        {
            CrossfadeEase.Freeze();
            ColorEase.Freeze();
        }

        public ProfileBackdropPreview(ContentControl host, MotionPublisher motion, Func<Guid, Task<ProfileBackdropScene>> load)
        {
            this.host = host;
            this.motion = motion;
            this.load = load;
        }

        public void Select(Guid? profile)
        {
            if (requested == profile) return;
            requested = profile;
            ready = null;
            var ticket = ++request;
            if (profile.HasValue) _ = Load(profile.Value, ticket);
        }

        public void Reset()
        {
            Select(null);
            transition++;
            crossfade?.Controller.Remove();
            settled?.Controller.Remove();
            crossfade = null;
            settled = null;
            Clear(first);
            Clear(second);
            if (look != null)
            {
                foreach (var role in PreviewColors)
                {
                    var key = BrushKey(role);
                    if (role == "LightGlass")
                        (look.Resources[key] as SolidColorBrush)?.BeginAnimation(SolidColorBrush.ColorProperty, null);
                    else look.Resources.Remove(key);
                }
            }
            first = null;
            second = null;
            front = null;
            look = null;
            if (glassBackdrop != null) PageGlass.UseLocalTone(glassBackdrop, null);
            glassBackdrop = null;
        }

        private async Task Load(Guid profile, int ticket)
        {
            try
            {
                await Task.Delay(60);
                if (ticket != request) return;
                var scene = await load(profile);
                if (ticket != request) return;
                ready = scene;
            }
            catch (Exception error)
            {
                NagiLog.Error("Profiles: could not preview the selected background", error);
                return;
            }

            await ShowWhenReady();
        }

        private async Task ShowWhenReady()
        {
            try { await host.Dispatcher.InvokeAsync(ShowReady, DispatcherPriority.Loaded); }
            catch (Exception error) { NagiLog.Error("Profiles: could not transition to the selected background", error); }
        }

        private void ShowReady()
        {
            if (ready == null || crossfade != null) return;

            first = first ?? VisualTree.Named<ContentControl>(host, "NagiProfileBackdropA");
            second = second ?? VisualTree.Named<ContentControl>(host, "NagiProfileBackdropB");
            if (first == null || second == null) return;
            var scene = ready;
            var outgoing = front;
            var incoming = front == first ? second : first;
            if (scene.Shade == null && host.TryFindResource("NagiProfileShadeFadeShape") is GradientBrush shape
                && scene.TryColor("Background", out var ground))
                scene.Shade = PaletteFades.Tint(shape, ground);
            incoming.Content = scene;
            ready = null;
            if (outgoing != null) Panel.SetZIndex(outgoing, 0);
            Panel.SetZIndex(incoming, 1);
            incoming.ApplyTemplate();
            var ticket = ++transition;
            var profile = motion.Profile;
            var duration = profile.Scene == profile.Move ? profile.Scene
                : new Duration(TimeSpan.FromTicks((long)(profile.Scene.TimeSpan.Ticks * 0.7)));
            var timeline = motion.Paced(new ParallelTimeline());
            timeline.Children.Add(new DoubleAnimation(0, 1, duration) { EasingFunction = CrossfadeEase });
            var newBrushes = AnimateLook(timeline, scene, duration);
            glassBackdrop = glassBackdrop ?? VisualTree.Named<Grid>(host, "NagiGlassBackdrop");
            if (glassBackdrop != null) PageGlass.UseLocalTone(glassBackdrop, scene.GlassTone);
            var fade = (ClockGroup)timeline.CreateClock(true);
            fade.Completed += (s, e) =>
            {
                if (ticket != transition) return;
                incoming.Opacity = 1;
                Clear(outgoing);
                settled = fade;
                crossfade = null;
                if (ready != null) _ = ShowWhenReady();
            };
            incoming.ApplyAnimationClock(UIElement.OpacityProperty, (AnimationClock)fade.Children[0]);
            front = incoming;
            crossfade = fade;
            for (var index = 0; index < newBrushes.Count; index++)
            {
                var brush = newBrushes[index];
                brush.Value.ApplyAnimationClock(SolidColorBrush.ColorProperty, (AnimationClock)fade.Children[index + 1]);
                if (!ReferenceEquals(look.Resources[brush.Key], brush.Value)) look.Resources[brush.Key] = brush.Value;
            }
            // Release the old clocks only after their brushes have been replaced.
            settled?.Controller.Remove();
            settled = null;
        }

        private List<KeyValuePair<string, SolidColorBrush>> AnimateLook(ParallelTimeline timeline, ProfileBackdropScene scene, Duration duration)
        {
            var newBrushes = new List<KeyValuePair<string, SolidColorBrush>>();
            look = look ?? VisualTree.Named<FrameworkElement>(host, "NagiProfilesLook");
            if (look == null) return newBrushes;
            foreach (var role in PreviewColors)
            {
                if (!scene.TryColor(role, out var target)) continue;
                var key = BrushKey(role);
                var current = look.TryFindResource(key) as SolidColorBrush;
                var previous = current?.Color ?? target;
                // QuickSurface is the ink at a low brush opacity, which the replacement brush has to keep.
                var brush = role == "LightGlass" ? look.Resources[key] as SolidColorBrush
                    : new SolidColorBrush(previous) { Opacity = current?.Opacity ?? 1 };
                if (brush == null) continue;
                timeline.Children.Add(BlendColor(previous, target, duration));
                newBrushes.Add(new KeyValuePair<string, SolidColorBrush>(key, brush));
            }
            return newBrushes;
        }

        private static ColorAnimationUsingKeyFrames BlendColor(Color from, Color to, Duration duration)
        {
            const int steps = 8;
            var animation = new ColorAnimationUsingKeyFrames { Duration = duration };
            // Sample in sRGB so light-to-dark changes don't rush through the lighter shades.
            for (var step = 0; step <= steps; step++)
            {
                var fraction = (double)step / steps;
                var amount = ColorEase.Ease(fraction);
                var color = Color.FromArgb(
                    Channel(from.A, to.A, amount), Channel(from.R, to.R, amount),
                    Channel(from.G, to.G, amount), Channel(from.B, to.B, amount));
                animation.KeyFrames.Add(new LinearColorKeyFrame(color, KeyTime.FromPercent(fraction)));
            }
            return animation;
        }

        private static byte Channel(byte from, byte to, double amount) => (byte)Math.Round(from + (to - from) * amount);

        private static string BrushKey(string role) => "Nagi" + role + "Brush";

        private static void Clear(ContentControl layer)
        {
            if (layer == null) return;
            layer.BeginAnimation(UIElement.OpacityProperty, null);
            layer.Opacity = 0;
            layer.Content = null;
        }
    }
}
