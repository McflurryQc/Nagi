using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using Microsoft.Win32;

namespace Nagi.Core
{
    // A PC that can't keep Nagi smooth unless Performance mode starts on. Measured with WPF forced to software rendering,
    // holding Right on Home fell to 12 fps; on a Ryzen's integrated Radeon at 1080p it ran at 38 fps with frames over
    // 50 ms, while two CPU cores with a discrete GPU stayed smooth. Windows reports full acceleration for integrated
    // graphics, so the GPU's own video memory tells them apart.
    public static class LowEndPc
    {
        public const long CapableVideoMemory = 2L * 1024 * 1024 * 1024;

        private const string GraphicsKey = @"Software\Microsoft\Avalon.Graphics";
        private const string DisplayAdapters = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

        public static bool Detected()
        {
            var memory = VideoMemory();
            var low = Detected(RenderCapability.Tier >> 16, SoftwareRenderingForced(), memory);
            NagiLog.Info($"Low-end PC: {(low ? "yes" : "no")} (render tier {RenderCapability.Tier >> 16}, video memory "
                + (memory == null ? "unreadable" : string.Join(", ", memory.Select(m => $"{m / (1024 * 1024)} MB"))) + ")");
            return low;
        }

        // Video memory lists each real display adapter's own memory; null when none could be read, which leaves the
        // decision to graphics acceleration alone.
        internal static bool Detected(int renderTier, bool softwareRendering, IReadOnlyCollection<long> videoMemory = null) =>
            renderTier < 2 || softwareRendering || (videoMemory != null && !videoMemory.Any(m => m >= CapableVideoMemory));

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

        // Each adapter's driver records its memory under the display class key. Virtual adapters (streaming hosts' virtual
        // displays) record none and are skipped.
        private static IReadOnlyCollection<long> VideoMemory()
        {
            try
            {
                using (var adapters = Registry.LocalMachine.OpenSubKey(DisplayAdapters))
                {
                    if (adapters == null) return null;
                    var sizes = new List<long>();
                    foreach (var name in adapters.GetSubKeyNames().Where(n => n.All(char.IsDigit)))
                    {
                        try
                        {
                            using (var adapter = adapters.OpenSubKey(name))
                            {
                                var size = MemorySize(adapter?.GetValue("HardwareInformation.qwMemorySize"))
                                    ?? MemorySize(adapter?.GetValue("HardwareInformation.MemorySize"));
                                if (size > 0) sizes.Add(size.Value);
                            }
                        }
                        catch (Exception error) when (error is System.Security.SecurityException || error is UnauthorizedAccessException)
                        {
                            // An adapter whose key is closed to this user counts as one without a reading.
                        }
                    }
                    return sizes.Count == 0 ? null : sizes;
                }
            }
            catch (Exception error) when (error is System.Security.SecurityException || error is UnauthorizedAccessException)
            {
                return null;
            }
        }

        internal static long? MemorySize(object value)
        {
            switch (value)
            {
                case long size: return size;
                case int size: return (uint)size;
                case byte[] bytes when bytes.Length >= 8: return BitConverter.ToInt64(bytes, 0);
                case byte[] bytes when bytes.Length >= 4: return BitConverter.ToUInt32(bytes, 0);
                default: return null;
            }
        }
    }
}
