using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Nagi.Core
{
    // The connected controller's battery from the best source that has a current reading. Slow (device enumeration, HID
    // reads), so it runs off the UI thread.
    public static class PadBattery
    {
        private static readonly HashSet<string> Failed = new HashSet<string>();
        private static string passedOver;

        public static PadReading Read()
        {
            return Try("pad report", PadReport) ?? Try("Bluetooth", Bluetooth) ?? Try("Windows.Gaming.Input", GamingInput) ?? Try("XInput", XInput);
        }

        private static PadReading Try(string source, Func<PadReading> read)
        {
            try
            {
                return read();
            }
            catch (Exception error)
            {
                lock (Failed)
                {
                    if (Failed.Add(source)) NagiLog.Info("Controller battery: " + source + " unavailable (" + error.GetType().Name + ": " + error.Message + ")");
                }

                return null;
            }
        }

        private static PadReading PadReport()
        {
            NativeMethods.HidD_GetHidGuid(out var hid);
            var set = NativeMethods.SetupDiGetClassDevs(ref hid, IntPtr.Zero, IntPtr.Zero, NativeMethods.DigcfPresent | NativeMethods.DigcfDeviceInterface);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return null;
            try
            {
                var data = new NativeMethods.DeviceInterfaceData { Size = Marshal.SizeOf(typeof(NativeMethods.DeviceInterfaceData)) };
                for (var i = 0; NativeMethods.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hid, i, ref data); i++)
                {
                    var path = InterfacePath(set, ref data);
                    if (path == null) continue;
                    var lower = path.ToLowerInvariant();
                    if (!lower.Contains("vid_054c") && !lower.Contains("vid_057e")) continue;
                    var reading = ReadPad(path);
                    if (reading != null) return reading;
                }
            }
            finally
            {
                NativeMethods.SetupDiDestroyDeviceInfoList(set);
            }

            return null;
        }

        private static string InterfacePath(IntPtr set, ref NativeMethods.DeviceInterfaceData data)
        {
            NativeMethods.SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out var required, IntPtr.Zero);
            if (required <= 0) return null;
            var buffer = Marshal.AllocHGlobal(required);
            try
            {
                Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
                if (!NativeMethods.SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, required, out required, IntPtr.Zero)) return null;
                return Marshal.PtrToStringUni(buffer + 4);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static PadReading ReadPad(string path)
        {
            using (var handle = NativeMethods.CreateFile(path, NativeMethods.GenericRead | NativeMethods.GenericWrite, 3, IntPtr.Zero, 3, NativeMethods.FileFlagOverlapped, IntPtr.Zero))
            {
                if (handle.IsInvalid) return null;
                var attributes = new NativeMethods.HidAttributes { Size = Marshal.SizeOf(typeof(NativeMethods.HidAttributes)) };
                if (!NativeMethods.HidD_GetAttributes(handle, ref attributes)) return null;
                var caps = Caps(handle);
                if (attributes.VendorId == PadReports.Sony) return ReadSony(handle, attributes.ProductId, caps);
                if (attributes.VendorId == PadReports.Nintendo) return ReadSwitch(handle, attributes.ProductId, caps);
                return null;
            }
        }

        // Over Bluetooth a Sony pad sends its full report only once its calibration feature report has been asked for.
        private static PadReading ReadSony(SafeFileHandle handle, ushort product, NativeMethods.HidCaps caps)
        {
            var dualSense = PadReports.IsDualSense(product);
            if (!dualSense && !PadReports.IsDualShock4(product)) return null;
            if (caps.InputReportByteLength < 10) return null;
            var bluetooth = caps.InputReportByteLength > 64;
            if (bluetooth)
            {
                var feature = new byte[Math.Max(41, (int)caps.FeatureReportByteLength)];
                feature[0] = dualSense ? (byte)0x05 : (byte)0x02;
                NativeMethods.HidD_GetFeature(handle, feature, feature.Length);
            }

            for (var tries = 0; tries < 6; tries++)
            {
                var report = ReadReport(handle, caps.InputReportByteLength);
                if (report == null) return null;
                var reading = dualSense ? PadReports.DualSense(report, bluetooth) : PadReports.DualShock4(report, bluetooth);
                if (reading != null) return reading;
            }

            return null;
        }

        // A Switch pad sends its battery in the full report, which the "set input report mode" subcommand turns on.
        private static PadReading ReadSwitch(SafeFileHandle handle, ushort product, NativeMethods.HidCaps caps)
        {
            if (!PadReports.IsSwitchPad(product) || caps.OutputReportByteLength < 12 || caps.InputReportByteLength < 13) return null;
            var command = new byte[caps.OutputReportByteLength];
            command[0] = 0x01;
            command[1] = 0x01;
            new byte[] { 0x00, 0x01, 0x40, 0x40, 0x00, 0x01, 0x40, 0x40 }.CopyTo(command, 2);
            command[10] = 0x03;
            command[11] = 0x30;
            WriteReport(handle, command);
            for (var tries = 0; tries < 8; tries++)
            {
                var report = ReadReport(handle, caps.InputReportByteLength);
                if (report == null) return null;
                var reading = PadReports.Switch(report, product);
                if (reading != null) return reading;
            }

            return null;
        }

        private static NativeMethods.HidCaps Caps(SafeFileHandle handle)
        {
            var caps = new NativeMethods.HidCaps();
            if (NativeMethods.HidD_GetPreparsedData(handle, out var data))
            {
                NativeMethods.HidP_GetCaps(data, ref caps);
                NativeMethods.HidD_FreePreparsedData(data);
            }

            return caps;
        }

        private static byte[] ReadReport(SafeFileHandle handle, int length) =>
            Overlapped(handle, new byte[length], (h, buffer, overlapped) => NativeMethods.ReadFile(h, buffer, buffer.Length, out _, overlapped));

        private static void WriteReport(SafeFileHandle handle, byte[] report) =>
            Overlapped(handle, report, (h, buffer, overlapped) => NativeMethods.WriteFile(h, buffer, buffer.Length, out _, overlapped));

        private static byte[] Overlapped(SafeFileHandle handle, byte[] buffer, Func<SafeFileHandle, byte[], IntPtr, bool> start)
        {
            const int Pending = 997;
            var done = NativeMethods.CreateEvent(IntPtr.Zero, true, false, null);
            var overlapped = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeMethods.OverlappedData)));
            var pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                Marshal.StructureToPtr(new NativeMethods.OverlappedData { Event = done }, overlapped, false);
                if (!start(handle, buffer, overlapped))
                {
                    if (Marshal.GetLastWin32Error() != Pending) return null;
                    if (NativeMethods.WaitForSingleObject(done, 400) != 0)
                    {
                        NativeMethods.CancelIo(handle);
                        NativeMethods.GetOverlappedResult(handle, overlapped, out _, true);
                        return null;
                    }
                }

                return NativeMethods.GetOverlappedResult(handle, overlapped, out var count, false) && count > 0 ? buffer : null;
            }
            finally
            {
                pinned.Free();
                Marshal.FreeHGlobal(overlapped);
                NativeMethods.CloseHandle(done);
            }
        }

        // Windows keeps a paired pad's last figure while the pad is off or in use on the wireless adapter, so only a
        // device connected now counts.
        private static PadReading Bluetooth()
        {
            var set = NativeMethods.SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, NativeMethods.DigcfPresent | NativeMethods.DigcfAllClasses);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return null;
            try
            {
                var info = new NativeMethods.DeviceInfoData { Size = Marshal.SizeOf(typeof(NativeMethods.DeviceInfoData)) };
                var battery = NativeMethods.BluetoothBattery;
                var nameKey = NativeMethods.DeviceName;
                var buffer = new byte[1024];
                for (var i = 0; NativeMethods.SetupDiEnumDeviceInfo(set, i, ref info); i++)
                {
                    if (!NativeMethods.SetupDiGetDevicePropertyW(set, ref info, ref battery, out _, buffer, buffer.Length, out var size, 0) || size < 1) continue;
                    int percent = buffer[0];
                    if (percent > 100) continue;
                    if (!NativeMethods.SetupDiGetDevicePropertyW(set, ref info, ref nameKey, out _, buffer, buffer.Length, out size, 0) || size <= 2) continue;
                    var name = Encoding.Unicode.GetString(buffer, 0, size).TrimEnd('\0');
                    if (!PadChoice.LooksLikePad(name)) continue;
                    if (!Connected(set, ref info, buffer))
                    {
                        var note = name + " " + percent;
                        if (passedOver != note) NagiLog.Info("Controller battery: " + name + " is paired but not connected (Windows keeps " + percent + "%), passed over");
                        passedOver = note;
                        continue;
                    }

                    passedOver = null;
                    return new PadReading
                    {
                        Name = name, Percent = percent, Level = PadReading.LevelOf(percent), Connection = PadConnection.Bluetooth, Source = "Bluetooth"
                    };
                }
            }
            finally
            {
                NativeMethods.SetupDiDestroyDeviceInfoList(set);
            }

            return null;
        }

        // Bluetooth Classic keeps "is connected" a level or two above the device that carries the battery.
        private static bool Connected(IntPtr set, ref NativeMethods.DeviceInfoData info, byte[] buffer)
        {
            var key = NativeMethods.IsConnected;
            if (NativeMethods.SetupDiGetDevicePropertyW(set, ref info, ref key, out _, buffer, buffer.Length, out var size, 0) && size >= 1) return buffer[0] != 0;
            var node = info.DevInst;
            for (var up = 0; up < 2; up++)
            {
                if (NativeMethods.CM_Get_Parent(out var parent, node, 0) != 0) return false;
                var length = buffer.Length;
                if (NativeMethods.CM_Get_DevNode_PropertyW(parent, ref key, out _, buffer, ref length, 0) == 0 && length >= 1) return buffer[0] != 0;
                node = parent;
            }

            return false;
        }

        // By reflection, so Nagi Core needs no Windows Runtime reference to build and runs where the API is missing.
        private static PadReading GamingInput()
        {
            var type = Type.GetType("Windows.Gaming.Input.RawGameController, Windows, ContentType=WindowsRuntime");
            if (!(type?.GetProperty("RawGameControllers")?.GetValue(null, null) is IEnumerable pads)) return null;
            foreach (var pad in pads)
            {
                var padType = pad.GetType();
                var report = padType.GetMethod("TryGetBatteryReport")?.Invoke(pad, null);
                if (report == null) continue;
                var reportType = report.GetType();
                var status = Convert.ToInt32(reportType.GetProperty("Status")?.GetValue(report, null));
                var remaining = reportType.GetProperty("RemainingCapacityInMilliwattHours")?.GetValue(report, null);
                var full = reportType.GetProperty("FullChargeCapacityInMilliwattHours")?.GetValue(report, null);
                if (remaining == null || full == null) continue;
                var name = padType.GetProperty("DisplayName")?.GetValue(pad, null) as string;
                var wireless = padType.GetProperty("IsWireless")?.GetValue(pad, null) is bool isWireless && isWireless;
                var reading = PadChoice.GamingInput(name, wireless, status, Convert.ToInt32(remaining), Convert.ToInt32(full));
                if (reading != null) return reading;
            }

            return null;
        }

        private static PadReading XInput()
        {
            var types = new byte[4];
            var levels = new byte[4];
            for (var user = 0; user < 4; user++)
            {
                var battery = new NativeMethods.XInputBattery();
                if (NativeMethods.XInputGetBatteryInformation(user, 0, ref battery) != 0) continue;
                types[user] = battery.Type;
                levels[user] = battery.Level;
            }

            var slot = PadChoice.FirstChargedSlot(types);
            return slot < 0 ? null : PadChoice.XInput(levels[slot]);
        }

        private static class NativeMethods
        {
            public const int DigcfPresent = 0x02;
            public const int DigcfAllClasses = 0x04;
            public const int DigcfDeviceInterface = 0x10;
            public const uint GenericRead = 0x80000000;
            public const uint GenericWrite = 0x40000000;
            public const uint FileFlagOverlapped = 0x40000000;

            public static DevPropKey BluetoothBattery = new DevPropKey { Category = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), Id = 2 };
            public static DevPropKey DeviceName = new DevPropKey { Category = new Guid("B725F130-47EF-101A-A5F1-02608C9EEBAC"), Id = 10 };
            public static DevPropKey IsConnected = new DevPropKey { Category = new Guid("83DA6326-97A6-4088-9453-A1923F573B29"), Id = 15 };

            [StructLayout(LayoutKind.Sequential)]
            public struct DeviceInterfaceData
            {
                public int Size;
                public Guid InterfaceClass;
                public int Flags;
                public IntPtr Reserved;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct DeviceInfoData
            {
                public int Size;
                public Guid ClassGuid;
                public int DevInst;
                public IntPtr Reserved;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct DevPropKey
            {
                public Guid Category;
                public uint Id;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct HidAttributes
            {
                public int Size;
                public ushort VendorId;
                public ushort ProductId;
                public ushort Version;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct HidCaps
            {
                public ushort Usage;
                public ushort UsagePage;
                public ushort InputReportByteLength;
                public ushort OutputReportByteLength;
                public ushort FeatureReportByteLength;
                [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
                public ushort NumberLinkCollectionNodes;
                public ushort NumberInputButtonCaps;
                public ushort NumberInputValueCaps;
                public ushort NumberInputDataIndices;
                public ushort NumberOutputButtonCaps;
                public ushort NumberOutputValueCaps;
                public ushort NumberOutputDataIndices;
                public ushort NumberFeatureButtonCaps;
                public ushort NumberFeatureValueCaps;
                public ushort NumberFeatureDataIndices;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct OverlappedData
            {
                public IntPtr Internal;
                public IntPtr InternalHigh;
                public int OffsetLow;
                public int OffsetHigh;
                public IntPtr Event;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct XInputBattery
            {
                public byte Type;
                public byte Level;
            }

            [DllImport("hid.dll")]
            public static extern void HidD_GetHidGuid(out Guid guid);

            [DllImport("hid.dll")]
            public static extern bool HidD_GetAttributes(SafeFileHandle handle, ref HidAttributes attributes);

            [DllImport("hid.dll")]
            public static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);

            [DllImport("hid.dll")]
            public static extern bool HidD_FreePreparsedData(IntPtr data);

            [DllImport("hid.dll")]
            public static extern int HidP_GetCaps(IntPtr data, ref HidCaps caps);

            [DllImport("hid.dll")]
            public static extern bool HidD_GetFeature(SafeFileHandle handle, byte[] buffer, int length);

            [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr parent, int flags);

            [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern IntPtr SetupDiGetClassDevsW(IntPtr guid, string enumerator, IntPtr parent, int flags);

            [DllImport("setupapi.dll", SetLastError = true)]
            public static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, int index, ref DeviceInterfaceData data);

            [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref DeviceInterfaceData data, IntPtr detail, int size, out int required, IntPtr info);

            [DllImport("setupapi.dll", SetLastError = true)]
            public static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref DeviceInfoData info);

            [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref DeviceInfoData info, ref DevPropKey key, out uint type, byte[] buffer, int size, out int required, int flags);

            [DllImport("setupapi.dll", SetLastError = true)]
            public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

            [DllImport("cfgmgr32.dll")]
            public static extern int CM_Get_Parent(out int parent, int node, int flags);

            [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
            public static extern int CM_Get_DevNode_PropertyW(int node, ref DevPropKey key, out uint type, byte[] buffer, ref int size, int flags);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool ReadFile(SafeFileHandle handle, byte[] buffer, int length, out int read, IntPtr overlapped);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool WriteFile(SafeFileHandle handle, byte[] buffer, int length, out int written, IntPtr overlapped);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool GetOverlappedResult(SafeFileHandle handle, IntPtr overlapped, out int count, bool wait);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool CancelIo(SafeFileHandle handle);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern IntPtr CreateEvent(IntPtr security, bool manualReset, bool initialState, string name);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern int WaitForSingleObject(IntPtr handle, int milliseconds);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool CloseHandle(IntPtr handle);

            [DllImport("xinput1_4.dll")]
            public static extern int XInputGetBatteryInformation(int user, byte deviceType, ref XInputBattery battery);
        }
    }
}
