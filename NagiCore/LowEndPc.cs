using System;
using System.Windows.Media;
using Microsoft.Win32;

namespace Nagi.Core
{
    // A PC where WPF draws without full graphics acceleration: Nagi's art, blur and shadows are then drawn by the CPU.
    // Measured with WPF forced to software rendering, holding Right on Home fell to 12 fps and opening a game page
    // froze for over half a second, while two CPU cores with a working GPU stayed smooth.
    public static class LowEndPc
    {
        private const string GraphicsKey = @"Software\Microsoft\Avalon.Graphics";

        public static bool Detected() => Detected(RenderCapability.Tier >> 16, SoftwareRenderingForced());

        internal static bool Detected(int renderTier, bool softwareRendering) => renderTier < 2 || softwareRendering;

        private static bool SoftwareRenderingForced()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(GraphicsKey))
                    return key?.GetValue("DisableHWAcceleration") is int disabled && disabled != 0;
            }
            catch (Exception error) when (error is System.Security.SecurityException || error is UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
