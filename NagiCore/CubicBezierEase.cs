using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace Nagi.Core
{
    // A CSS cubic-bezier timing curve. WPF's KeySpline only takes control points inside 0..1 and only works on key
    // frames, so the focus overshoot (y = 1.56) and plain DoubleAnimations need this instead.
    public sealed class CubicBezierEase : EasingFunctionBase
    {
        public static readonly DependencyProperty X1Property = Register(nameof(X1));
        public static readonly DependencyProperty Y1Property = Register(nameof(Y1));
        public static readonly DependencyProperty X2Property = Register(nameof(X2));
        public static readonly DependencyProperty Y2Property = Register(nameof(Y2));

        public CubicBezierEase()
        {
            // EaseIn hands progress to EaseInCore unchanged; the curve's own shape decides how it eases.
            EasingMode = EasingMode.EaseIn;
        }

        public CubicBezierEase(double x1, double y1, double x2, double y2) : this()
        {
            X1 = x1;
            Y1 = y1;
            X2 = x2;
            Y2 = y2;
        }

        public double X1 { get => (double)GetValue(X1Property); set => SetValue(X1Property, value); }

        public double Y1 { get => (double)GetValue(Y1Property); set => SetValue(Y1Property, value); }

        public double X2 { get => (double)GetValue(X2Property); set => SetValue(X2Property, value); }

        public double Y2 { get => (double)GetValue(Y2Property); set => SetValue(Y2Property, value); }

        private static DependencyProperty Register(string name) =>
            DependencyProperty.Register(name, typeof(double), typeof(CubicBezierEase), new PropertyMetadata(0.0));

        protected override double EaseInCore(double normalizedTime)
        {
            if (normalizedTime <= 0) return 0;
            if (normalizedTime >= 1) return 1;
            return Bezier(SolveForX(normalizedTime), Y1, Y2);
        }

        // x(s) is monotonic for x1, x2 in 0..1: Newton steps, with bisection when the slope is too flat.
        private double SolveForX(double x)
        {
            var s = x;
            for (var i = 0; i < 8; i++)
            {
                var error = Bezier(s, X1, X2) - x;
                if (Math.Abs(error) < 1e-6) return s;
                var slope = Slope(s, X1, X2);
                if (Math.Abs(slope) < 1e-6) break;
                s -= error / slope;
            }

            double low = 0, high = 1;
            s = x;
            for (var i = 0; i < 40; i++)
            {
                var value = Bezier(s, X1, X2);
                if (Math.Abs(value - x) < 1e-6) break;
                if (value < x) low = s; else high = s;
                s = (low + high) / 2;
            }

            return s;
        }

        private static double Bezier(double s, double p1, double p2)
        {
            var inverse = 1 - s;
            return 3 * inverse * inverse * s * p1 + 3 * inverse * s * s * p2 + s * s * s;
        }

        private static double Slope(double s, double p1, double p2)
        {
            var inverse = 1 - s;
            return 3 * inverse * inverse * p1 + 6 * inverse * s * (p2 - p1) + 3 * s * s * (1 - p2);
        }

        protected override Freezable CreateInstanceCore() => new CubicBezierEase();
    }
}
