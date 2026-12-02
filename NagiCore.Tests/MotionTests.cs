using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media.Animation;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class MotionTests
    {
        private static double[] Samples(IEasingFunction ease) =>
            Enumerable.Range(0, 101).Select(i => ease.Ease(i / 100.0)).ToArray();

        [Fact]
        public void AStraightCurveIsLinear()
        {
            var ease = new CubicBezierEase(0, 0, 1, 1);

            for (var t = 0.0; t <= 1; t += 0.125) Assert.Equal(t, ease.Ease(t), 4);
        }

        [Fact]
        public void MatchesTheCssEaseCurve()
        {
            var ease = new CubicBezierEase(0.25, 0.1, 0.25, 1);

            Assert.Equal(0.8024, ease.Ease(0.5), 3);
        }

        [Fact]
        public void MoveCurveStartsFastAndNeverOvershoots()
        {
            var values = Samples(new CubicBezierEase(0.22, 1, 0.36, 1));

            Assert.Equal(0, values[0], 6);
            Assert.Equal(1, values[100], 6);
            Assert.True(values[20] > 0.6, $"at 20% the move is only {values[20]:0.00}");
            Assert.All(values.Zip(values.Skip(1), (a, b) => b - a), step => Assert.True(step >= -1e-9));
            Assert.All(values, v => Assert.True(v <= 1 + 1e-9));
        }

        [Fact]
        public void FocusCurveOvershootsSlightlyThenSettles()
        {
            var values = Samples(new CubicBezierEase(0.34, 1.56, 0.64, 1));

            Assert.InRange(values.Max(), 1.05, 1.15);
            Assert.Equal(1, values[100], 6);
        }

        [Fact]
        public void PublishesTheThreeDurationsAndBothCurves()
        {
            var resources = new ResourceDictionary();

            new MotionPublisher(resources).Apply();

            Assert.Equal(new Duration(TimeSpan.FromMilliseconds(200)), resources["NagiDurationFocus"]);
            Assert.Equal(new Duration(TimeSpan.FromMilliseconds(320)), resources["NagiDurationMove"]);
            Assert.Equal(new Duration(TimeSpan.FromMilliseconds(700)), resources["NagiDurationScene"]);
            Assert.IsType<CubicBezierEase>(resources["NagiEaseMove"]);
            Assert.IsType<CubicBezierEase>(resources["NagiEaseFocus"]);
        }

        [Fact]
        public void TheThemeDefinesEveryKeyNagiCorePublishes()
        {
            var published = new ResourceDictionary();
            new MotionPublisher(published).Apply();
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Constants.xaml");
            var theme = (ResourceDictionary)XamlReader.Parse(File.ReadAllText(path));

            foreach (var key in published.Keys.Cast<string>())
            {
                Assert.True(theme.Contains(key), $"Constants.xaml has no {key}");
                if (published[key] is EasingFunctionBase) Assert.IsAssignableFrom<EasingFunctionBase>(theme[key]);
                else Assert.IsType(published[key].GetType(), theme[key]);
            }
        }
    }
}
