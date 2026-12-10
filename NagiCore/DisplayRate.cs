using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Nagi.Core
{
    public static class DisplayRate
    {
        public const int Fallback = 60;
        public const int Max = 144;

        // WPF animates at 60 fps unless a timeline asks for more, so Nagi asks for the screen's rate, up to Max. Above Max it
        // takes an even fraction of the screen's rate: 144 fps on a 240 Hz screen would move two frames and hold the third.
        public static int PacingFor(int displayHz) =>
            displayHz <= 1 ? Fallback : displayHz / (int)Math.Ceiling(displayHz / (double)Max);

        internal static int WidthOf(Window window) => Mode(window, out var mode) ? Math.Max(1, mode.PelsWidth) : (int)SystemParameters.PrimaryScreenWidth;

        public static int Of(Window window) => Mode(window, out var mode) ? mode.DisplayFrequency : Fallback;

        private static bool Mode(Window window, out DevMode mode)
        {
            var handle = window == null ? IntPtr.Zero : new WindowInteropHelper(window).Handle;
            var monitor = MonitorFromWindow(handle, MonitorDefaultToPrimary);
            var info = new MonitorInfoEx { Size = Marshal.SizeOf(typeof(MonitorInfoEx)) };
            mode = new DevMode { Size = (short)Marshal.SizeOf(typeof(DevMode)) };
            return GetMonitorInfo(monitor, ref info) && EnumDisplaySettings(info.Device, CurrentSettings, ref mode);
        }

        private const int MonitorDefaultToPrimary = 1;
        private const int CurrentSettings = -1;

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr window, int flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettings(string device, int mode, ref DevMode devMode);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MonitorInfoEx
        {
            public int Size;
            public Rect32 Monitor;
            public Rect32 Work;
            public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string Device;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect32
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            public short SpecVersion, DriverVersion, Size, DriverExtra;
            public int Fields, PositionX, PositionY, DisplayOrientation, DisplayFixedOutput;
            public short Color, Duplex, YResolution, TTOption, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string FormName;
            public short LogPixels;
            public int BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
            public int IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
        }
    }
}
