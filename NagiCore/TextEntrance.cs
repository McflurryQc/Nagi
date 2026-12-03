using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Nagi.Core
{
    // The selected game's text enters in parts the theme names: its title first, then its facts a moment later, each
    // fading in while drifting a short way from the left; the aside (genres, counts) fades in with the facts without
    // moving. A block with no named parts fades in as a whole.
    public sealed class TextEntrance
    {
        public const string TitleName = "NagiInfoTitle";
        public const string FactsName = "NagiInfoFacts";
        public const string AsideName = "NagiInfoAside";

        private static readonly string[] PartNames = { TitleName, FactsName, AsideName };

        private readonly MotionPublisher motion;
        private readonly GlassSurfaces glass;

        // glass is told to follow surfaces inside the block while they drift.
        public TextEntrance(MotionPublisher motion, GlassSurfaces glass = null)
        {
            this.motion = motion;
            this.glass = glass;
        }

        public void Play(FrameworkElement block)
        {
            var profile = motion.Profile;
            var parts = Enter(block, TitleName, TimeSpan.Zero, profile.Drift)
                + Enter(block, FactsName, profile.Stagger, profile.Drift)
                + Enter(block, AsideName, profile.Stagger, 0);
            if (parts == 0)
            {
                var fadeIn = motion.Paced(new DoubleAnimation(1, profile.Focus) { EasingFunction = motion.MoveEase });
                fadeIn.Freeze();
                block.BeginAnimation(UIElement.OpacityProperty, fadeIn);
                return;
            }

            block.BeginAnimation(UIElement.OpacityProperty, null);
            block.Opacity = 1;
            if (profile.Drift > 0) glass?.Follow(profile.Focus.TimeSpan + profile.Stagger);
        }

        public void Settle(FrameworkElement block)
        {
            block.BeginAnimation(UIElement.OpacityProperty, null);
            block.Opacity = 1;
            foreach (var name in PartNames)
            {
                var part = VisualTree.Named<FrameworkElement>(block, name);
                if (part == null) continue;
                part.BeginAnimation(UIElement.OpacityProperty, null);
                part.Opacity = 1;
                if (!(ShiftOf(part) is TranslateTransform shift)) continue;
                shift.BeginAnimation(TranslateTransform.XProperty, null);
                shift.X = 0;
            }
        }

        // Each part rests at its start (hidden, shifted) until its delay is over; the animations then hold the end. A new
        // animation would hold the last one's end through its delay, so that one goes first.
        private int Enter(FrameworkElement block, string name, TimeSpan delay, double drift)
        {
            var part = VisualTree.Named<FrameworkElement>(block, name);
            if (part == null) return 0;
            var duration = motion.Profile.Focus;
            part.BeginAnimation(UIElement.OpacityProperty, null);
            part.Opacity = 0;
            var fade = motion.Paced(new DoubleAnimation(0, 1, duration) { BeginTime = delay, EasingFunction = motion.MoveEase });
            fade.Freeze();
            part.BeginAnimation(UIElement.OpacityProperty, fade);

            if (!(ShiftOf(part) is TranslateTransform shift)) return 1;
            if (drift <= 0)
            {
                shift.BeginAnimation(TranslateTransform.XProperty, null);
                shift.X = 0;
                return 1;
            }

            shift.BeginAnimation(TranslateTransform.XProperty, null);
            shift.X = -drift;
            var move = motion.Paced(new DoubleAnimation(-drift, 0, duration) { BeginTime = delay, EasingFunction = motion.MoveEase });
            move.Freeze();
            shift.BeginAnimation(TranslateTransform.XProperty, move);
            return 1;
        }

        // A template shares and freezes its Freezables, so a part gets its own transform to move; a part the theme gave
        // another kind of transform is left where it is.
        private static TranslateTransform ShiftOf(FrameworkElement part)
        {
            switch (part.RenderTransform)
            {
                case TranslateTransform shift when !shift.IsFrozen:
                    return shift;
                case TranslateTransform frozen:
                    var copy = frozen.Clone();
                    part.RenderTransform = copy;
                    return copy;
                case null:
                case MatrixTransform identity when identity.Value.IsIdentity:
                    var created = new TranslateTransform();
                    part.RenderTransform = created;
                    return created;
                default:
                    return null;
            }
        }
    }
}
