using System;
using System.Windows;

namespace Nagi.Core
{
    public sealed class MotionProfile
    {
        public const double BaseFocusMs = 200;
        public const double BaseMoveMs = 320;
        public const double BaseSceneMs = 700;
        public const double BaseIdleCrossfadeMs = 1600;
        public const double BaseTextDelayMs = 80;
        public const double BaseStaggerMs = 40;
        public const double TextDrift = 16;

        private MotionProfile(MotionStyle style, double factor, bool lift, bool slide, bool zoom, bool sceneAsMove, bool performance)
        {
            Style = style;
            Focus = Of(BaseFocusMs * factor);
            Move = Of(BaseMoveMs * factor);
            Scene = sceneAsMove ? Move : Of(BaseSceneMs * factor);
            HomeListZoom = Of(900 * factor);
            IdleCrossfade = Of((performance ? BaseIdleCrossfadeMs / 2 : BaseIdleCrossfadeMs) * factor);
            Section = Of(slide ? 230 * factor : 145);
            Details = Of(slide ? 170 * factor : 105);
            DetailsExit = Of(slide ? 150 * factor : 95);
            QuickMenu = Of(slide ? 195 * factor : 110);
            QuickMenuExit = Of(slide ? 155 * factor : 95);
            Settings = Of(slide ? 185 * factor : 110);
            SettingsExit = Of(slide ? 150 * factor : 95);
            SettingsCategory = Of(slide ? 135 * factor : 100);
            Themes = Of(slide ? 190 * factor : 110);
            ThemesExit = Of(slide ? 155 * factor : 95);
            ThemesScroll = Of(155 * factor);
            // Game settings opens and closes like the Quick menu, the panel it shares its look with.
            GameMenu = Of(slide ? 195 * factor : 110);
            GameMenuExit = Of(slide ? 155 * factor : 95);
            EditImages = Of(slide ? 180 * factor : 105);
            EditImagesExit = Of(slide ? 135 * factor : 90);
            EditImagesStep = Of(slide ? 125 * factor : 85);
            EditImagesStepExit = Of(slide ? 55 * factor : 45);
            Chip = Of(slide ? 220 * factor : 140);
            Results = Of(slide ? 150 * factor : 100);
            TextDelay = TimeSpan.FromMilliseconds(Math.Round(BaseTextDelayMs * factor));
            Stagger = TimeSpan.FromMilliseconds(Math.Round(BaseStaggerMs * factor));
            Drift = slide ? TextDrift : 0;
            Lift = lift;
            Slide = slide;
            Zoom = zoom;
            Depth = zoom;
        }

        public MotionStyle Style { get; }

        public Duration Focus { get; }

        public Duration Move { get; }

        public Duration Scene { get; }

        internal Duration HomeListZoom { get; }

        // How long one idle game picture takes to dissolve into the next.
        internal Duration IdleCrossfade { get; }

        internal Duration Section { get; }

        internal Duration Details { get; }

        internal Duration DetailsExit { get; }

        internal Duration QuickMenu { get; }

        internal Duration QuickMenuExit { get; }

        internal Duration Settings { get; }

        internal Duration SettingsExit { get; }

        internal Duration SettingsCategory { get; }

        internal Duration Themes { get; }

        internal Duration ThemesExit { get; }

        internal Duration ThemesScroll { get; }

        internal Duration GameMenu { get; }

        internal Duration GameMenuExit { get; }

        internal Duration EditImages { get; }

        internal Duration EditImagesExit { get; }

        internal Duration EditImagesStep { get; }

        internal Duration EditImagesStepExit { get; }

        internal Duration Chip { get; }

        internal Duration Results { get; }

        // How long a newly selected game's text waits after its art starts.
        public TimeSpan TextDelay { get; }

        // How far a newly selected game's text drifts in from the left, and how long its facts wait after its title.
        public double Drift { get; }

        public TimeSpan Stagger { get; }

        public bool Lift { get; }

        public bool Slide { get; }

        public bool Zoom { get; }

        // A focused cover's shadow and resting light sweep; off with Performance mode and with Motion Reduced, like Zoom.
        public bool Depth { get; }

        public static MotionProfile For(NagiSettings settings)
        {
            var performance = settings.PerformanceMode;
            switch (settings.Motion)
            {
                case MotionStyle.Calm: return new MotionProfile(MotionStyle.Calm, 1.6, true, true, !performance, performance, performance);
                case MotionStyle.Snappy: return new MotionProfile(MotionStyle.Snappy, 0.55, true, true, !performance, performance, performance);
                case MotionStyle.Reduced: return new MotionProfile(MotionStyle.Reduced, 1, false, false, false, true, performance);
                default: return new MotionProfile(MotionStyle.Fluid, 1, true, true, !performance, performance, performance);
            }
        }

        public override string ToString() =>
            $"{Style}: focus {Focus.TimeSpan.TotalMilliseconds} ms, move {Move.TimeSpan.TotalMilliseconds}, scene {Scene.TimeSpan.TotalMilliseconds}, lift {(Lift ? "on" : "off")}, slide {(Slide ? "on" : "off")}, zoom {(Zoom ? "on" : "off")}, depth {(Depth ? "on" : "off")}, text drift {Drift} px, facts after {Stagger.TotalMilliseconds} ms";

        private static Duration Of(double ms) => new Duration(TimeSpan.FromMilliseconds(Math.Round(ms)));
    }
}
