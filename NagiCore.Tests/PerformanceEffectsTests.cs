using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class PerformanceEffectsTests
    {
        [Fact]
        public void PerformanceModeRemovesTheThemeShadowsAndArtMasksUntilItIsTurnedOff()
        {
            // The theme's resources live in a merged dictionary, as Playnite loads Constants.xaml.
            var theme = new ResourceDictionary();
            var shadow = new DropShadowEffect { BlurRadius = 32 };
            var mask = new RadialGradientBrush(Colors.Black, Colors.Transparent);
            foreach (var key in PerformanceEffects.Shadows) theme[key + PerformanceEffects.ShadowSuffix] = shadow;
            foreach (var key in PerformanceEffects.Masks) theme[key + PerformanceEffects.MaskSuffix] = mask;
            var resources = new ResourceDictionary();
            resources.MergedDictionaries.Add(theme);
            var publisher = new PerformanceEffects(resources);

            publisher.Apply(new NagiSettings());
            AssertNormal();

            publisher.Apply(new NagiSettings { PerformanceMode = true });
            foreach (var key in PerformanceEffects.Shadows) Assert.Null(resources[key]);
            foreach (var key in PerformanceEffects.Masks) Assert.Null(resources[key]);
            Assert.Equal(Visibility.Visible, resources[PerformanceEffects.VisibilityKey]);

            publisher.Apply(new NagiSettings());
            AssertNormal();

            void AssertNormal()
            {
                foreach (var key in PerformanceEffects.Shadows) Assert.Same(shadow, resources[key]);
                foreach (var key in PerformanceEffects.Masks) Assert.Same(mask, resources[key]);
                Assert.Equal(Visibility.Collapsed, resources[PerformanceEffects.VisibilityKey]);
            }
        }
    }
}
