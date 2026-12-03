using System;
using System.Windows;

namespace Nagi.Core
{
    public sealed class MotionProfile
    {
        public const double BaseFocusMs = 200;
        public const double BaseMoveMs = 320;
        public const double BaseSceneMs = 700;
        public const double BaseTextDelayMs = 80;
        public const double BaseStaggerMs = 40;
        public const double TextDrift = 16;

        private MotionProfile(MotionStyle style, double factor, bool lift, bool slide, bool zoom, bool sceneAsMove)
        {
            Style = style;
            Focus = Of(BaseFocusMs * factor);
            Move = Of(BaseMoveMs * factor);
            Scene = sceneAsMove ? Move : Of(BaseSceneMs * factor);
            TextDelay = TimeSpan.FromMilliseconds(Math.Round(BaseTextDelayMs * factor));
            Stagger = TimeSpan.FromMilliseconds(Math.Round(BaseStaggerMs * factor));
            Drift = slide ? TextDrift : 0;
            Lift = lift;
            Slide = slide;
            Zoom = zoom;
        }

        public MotionStyle Style { get; }

        public Duration Focus { get; }

        public Duration Move { get; }

        public Duration Scene { get; }

        // How long a newly selected game's text waits after its art starts.
        public TimeSpan TextDelay { get; }

        // How far a newly selected game's text drifts in from the left, and how long its facts wait after its title.
        public double Drift { get; }

        public TimeSpan Stagger { get; }

        public bool Lift { get; }

        public bool Slide { get; }

        public bool Zoom { get; }

        public static MotionProfile For(NagiSettings settings)
        {
            var performance = settings.PerformanceMode;
            switch (settings.Motion)
            {
                case MotionStyle.Calm: return new MotionProfile(MotionStyle.Calm, 1.6, true, true, !performance, performance);
                case MotionStyle.Snappy: return new MotionProfile(MotionStyle.Snappy, 0.55, true, true, !performance, performance);
                case MotionStyle.Reduced: return new MotionProfile(MotionStyle.Reduced, 1, false, false, false, true);
                default: return new MotionProfile(MotionStyle.Fluid, 1, true, true, !performance, performance);
            }
        }

        public override string ToString() =>
            $"{Style}: focus {Focus.TimeSpan.TotalMilliseconds} ms, move {Move.TimeSpan.TotalMilliseconds}, scene {Scene.TimeSpan.TotalMilliseconds}, lift {(Lift ? "on" : "off")}, slide {(Slide ? "on" : "off")}, zoom {(Zoom ? "on" : "off")}, text drift {Drift} px, facts after {Stagger.TotalMilliseconds} ms";

        private static Duration Of(double ms) => new Duration(TimeSpan.FromMilliseconds(Math.Round(ms)));
    }
}
