using System.Windows;

namespace Nagi.Core
{
    // Titles and logos over game art carry the theme's soft shadows. Without full WPF acceleration each one is redrawn
    // on the CPU whenever anything under it moves, so Performance mode removes them. The theme defines each shadow as
    // Nagi*ShadowEffect and its elements use Nagi*Shadow, which Nagi Core publishes: the theme's effect, or nothing.
    public sealed class ShadowPublisher
    {
        public const string SourceSuffix = "Effect";

        internal static readonly string[] Keys =
        {
            "NagiTitleShadow", "NagiBandTitleShadow", "NagiRunningTitleShadow", "NagiRunningStatusShadow",
            "NagiGameLogoShadow", "NagiGameLogoLightShadow"
        };

        private readonly ResourceDictionary resources;

        public ShadowPublisher(ResourceDictionary resources) => this.resources = resources;

        public void Apply(NagiSettings settings)
        {
            foreach (var key in Keys)
                ResourceWriter.Set(resources, key, settings.PerformanceMode ? null : resources[key + SourceSuffix]);
        }
    }
}
