using System;
using System.Windows.Media;

namespace Nagi.Core
{
    // WCAG 2 contrast. A color with alpha is first composited in sRGB over what is behind it, as WPF draws it.
    public static class Contrast
    {
        public const double Text = 4.5;

        public static Color Over(Color top, Color bottom)
        {
            var alpha = top.A / 255.0;
            byte Mix(byte t, byte b) => (byte)Math.Round(t * alpha + b * (1 - alpha));
            return Color.FromRgb(Mix(top.R, bottom.R), Mix(top.G, bottom.G), Mix(top.B, bottom.B));
        }

        public static double Luminance(Color color) =>
            WeightedRgb(Linear(color.R), Linear(color.G), Linear(color.B));

        internal static double WeightedRgb(double red, double green, double blue) =>
            0.2126 * red + 0.7152 * green + 0.0722 * blue;

        public static double Ratio(Color text, Color ground)
        {
            var solidGround = Color.FromRgb(ground.R, ground.G, ground.B);
            var a = Luminance(Over(text, solidGround));
            var b = Luminance(solidGround);
            return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        }

        private static double Linear(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
    }
}
