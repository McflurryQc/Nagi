using System.Windows;

namespace Nagi.Core
{
    // What Performance mode takes away so a weak GPU, or none, keeps up. The theme's elements use the published keys,
    // which Nagi Core sets to the theme's own resource or to nothing:
    // - Titles and logos over game art carry soft shadows. The theme defines each as Nagi*ShadowEffect; elements use
    //   Nagi*Shadow. Without full acceleration each shadow is redrawn by the CPU whenever anything under it moves.
    // - Art fades into the background through a mask, an extra layer every frame. The theme defines each as
    //   Nagi*ArtMaskSource; frames use Nagi*ArtMask. In Performance mode NagiPerformanceVisibility shows a palette
    //   gradient over the art instead (PaletteFades' Nagi*ArtFade), which looks close and costs no layer.
    public sealed class PerformanceEffects
    {
        public const string ShadowSuffix = "Effect";
        public const string MaskSuffix = "Source";
        public const string VisibilityKey = "NagiPerformanceVisibility";

        internal static readonly string[] Shadows =
        {
            "NagiTitleShadow", "NagiBandTitleShadow", "NagiRunningTitleShadow", "NagiRunningStatusShadow",
            "NagiGameLogoShadow", "NagiGameLogoLightShadow"
        };

        internal static readonly string[] Masks = { "NagiArtMask", "NagiFullScreenArtMask" };

        private readonly ResourceDictionary resources;

        public PerformanceEffects(ResourceDictionary resources) => this.resources = resources;

        public void Apply(NagiSettings settings)
        {
            var performance = settings.PerformanceMode;
            foreach (var key in Shadows)
                ResourceWriter.Set(resources, key, performance ? null : resources[key + ShadowSuffix]);
            foreach (var key in Masks)
                ResourceWriter.Set(resources, key, performance ? null : resources[key + MaskSuffix]);
            ResourceWriter.Set(resources, VisibilityKey, performance ? Visibility.Visible : Visibility.Collapsed);
        }
    }
}
