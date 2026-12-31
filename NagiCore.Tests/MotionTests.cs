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
        [Fact]
        public void AMoveBetweenCoversPointsFromTheOldCoverToTheNewOne()
        {
            var step = MotionPublisher.Step(new Point(100, 300), new Point(400, 300));

            Assert.Equal(new Vector(1, 0), step);
        }

        [Fact]
        public void ADiagonalMoveIsAUnitVector()
        {
            var step = MotionPublisher.Step(new Point(0, 0), new Point(300, 400)).Value;

            Assert.Equal(1, step.Length, 6);
            Assert.Equal(0.6, step.X, 6);
            Assert.Equal(0.8, step.Y, 6);
        }

        [Fact]
        public void CoversInTheSamePlaceGiveNoDirection()
        {
            Assert.Null(MotionPublisher.Step(new Point(10, 10), new Point(10.5, 10)));
        }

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

            new MotionPublisher(resources).Apply(new NagiSettings());

            Assert.Equal(new Duration(TimeSpan.FromMilliseconds(200)), resources["NagiDurationFocus"]);
            Assert.Equal(new Duration(TimeSpan.FromMilliseconds(320)), resources["NagiDurationMove"]);
            Assert.Equal(new Duration(TimeSpan.FromMilliseconds(700)), resources["NagiDurationScene"]);
            Assert.IsType<CubicBezierEase>(resources["NagiEaseMove"]);
            Assert.IsType<CubicBezierEase>(resources["NagiEaseFocus"]);
        }

        private static MotionProfile Profile(MotionStyle motion, bool performance = false) =>
            MotionProfile.For(new NagiSettings { Motion = motion, PerformanceMode = performance });

        private static double Ms(Duration duration) => duration.TimeSpan.TotalMilliseconds;

        [Theory]
        [InlineData(MotionStyle.Fluid, 170)]
        [InlineData(MotionStyle.Calm, 272)]
        [InlineData(MotionStyle.Snappy, 94)]
        [InlineData(MotionStyle.Reduced, 105)]
        public void GameDetailsEntranceUsesTheSelectedMotionLevel(MotionStyle style, double expected)
        {
            Assert.Equal(expected, Ms(Profile(style).Details));
        }

        [Theory]
        [InlineData(MotionStyle.Fluid, 200, 320, 700, 900, 80)]
        [InlineData(MotionStyle.Calm, 320, 512, 1120, 1440, 128)]
        [InlineData(MotionStyle.Snappy, 110, 176, 385, 495, 44)]
        public void MotionScalesEveryDuration(MotionStyle motion, double focus, double move, double scene, double listZoom, double textDelay)
        {
            var profile = Profile(motion);

            Assert.Equal(focus, Ms(profile.Focus));
            Assert.Equal(move, Ms(profile.Move));
            Assert.Equal(scene, Ms(profile.Scene));
            Assert.Equal(listZoom, Ms(profile.HomeListZoom));
            Assert.Equal(textDelay, profile.TextDelay.TotalMilliseconds);
            Assert.True(profile.Lift && profile.Slide && profile.Zoom && profile.Depth);
        }

        [Theory]
        [InlineData(MotionStyle.Fluid, 16, 40)]
        [InlineData(MotionStyle.Calm, 16, 64)]
        [InlineData(MotionStyle.Snappy, 16, 22)]
        [InlineData(MotionStyle.Reduced, 0, 40)]
        public void TextDriftsInAndItsFactsFollow(MotionStyle motion, double drift, double stagger)
        {
            var profile = Profile(motion);

            Assert.Equal(drift, profile.Drift);
            Assert.Equal(stagger, profile.Stagger.TotalMilliseconds);
        }

        [Fact]
        public void ReducedKeepsOnlyShortFades()
        {
            var profile = Profile(MotionStyle.Reduced);

            Assert.False(profile.Lift);
            Assert.False(profile.Slide);
            Assert.False(profile.Zoom);
            Assert.False(profile.Depth);
            Assert.Equal(320, Ms(profile.Scene));
        }

        [Theory]
        [InlineData(MotionStyle.Fluid)]
        [InlineData(MotionStyle.Calm)]
        [InlineData(MotionStyle.Snappy)]
        public void PerformanceModeStopsTheZoomAndCoverDepthAndShortensCrossfadesToTheMove(MotionStyle motion)
        {
            var profile = Profile(motion, performance: true);

            Assert.False(profile.Zoom);
            Assert.False(profile.Depth);
            Assert.True(profile.Lift);
            Assert.Equal(Ms(profile.Move), Ms(profile.Scene));
        }

        [Theory]
        [InlineData(MotionStyle.Fluid, false, 1600)]
        [InlineData(MotionStyle.Calm, false, 2560)]
        [InlineData(MotionStyle.Snappy, false, 880)]
        [InlineData(MotionStyle.Reduced, false, 1600)]
        [InlineData(MotionStyle.Fluid, true, 800)]
        [InlineData(MotionStyle.Calm, true, 1280)]
        [InlineData(MotionStyle.Reduced, true, 800)]
        public void IdleArtDissolvesSlowerThanAScene(MotionStyle motion, bool performance, double expected)
        {
            var profile = Profile(motion, performance);

            Assert.Equal(expected, Ms(profile.IdleCrossfade));
            Assert.True(Ms(profile.IdleCrossfade) > Ms(profile.Scene));
        }

        [Fact]
        public void ApplyingASettingRepublishesTheDurations()
        {
            var resources = new ResourceDictionary();
            var publisher = new MotionPublisher(resources);

            publisher.Apply(new NagiSettings { Motion = MotionStyle.Calm });

            Assert.Equal(new Duration(TimeSpan.FromMilliseconds(1120)), resources["NagiDurationScene"]);
            Assert.Equal(MotionStyle.Calm, publisher.Profile.Style);
        }

        [Fact]
        public void TheThemeDefinesEveryKeyNagiCorePublishes()
        {
            var published = new ResourceDictionary();
            new MotionPublisher(published).Apply(new NagiSettings());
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
