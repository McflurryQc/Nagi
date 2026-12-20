using System.Windows;
using System.Windows.Media.Effects;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class ShadowPublisherTests
    {
        [Fact]
        public void PerformanceModeRemovesTheThemeShadowsUntilItIsTurnedOff()
        {
            // The theme's shadows live in a merged dictionary, as Playnite loads Constants.xaml.
            var theme = new ResourceDictionary();
            var shadow = new DropShadowEffect { BlurRadius = 32 };
            foreach (var key in ShadowPublisher.Keys) theme[key + ShadowPublisher.SourceSuffix] = shadow;
            var resources = new ResourceDictionary();
            resources.MergedDictionaries.Add(theme);
            var publisher = new ShadowPublisher(resources);

            publisher.Apply(new NagiSettings());
            foreach (var key in ShadowPublisher.Keys) Assert.Same(shadow, resources[key]);

            publisher.Apply(new NagiSettings { PerformanceMode = true });
            foreach (var key in ShadowPublisher.Keys) Assert.Null(resources[key]);

            publisher.Apply(new NagiSettings());
            foreach (var key in ShadowPublisher.Keys) Assert.Same(shadow, resources[key]);
        }
    }
}
