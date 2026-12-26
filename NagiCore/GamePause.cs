using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Nagi.Core
{
    public enum PauseState { None, Paused, Muted }

    // Freezing a process and muting its sound, and what tells an online game apart. Each call stands alone; GamePauser
    // decides when.
    public static class GamePause
    {
        private static readonly string[] AntiCheatMarks =
        {
            "easyanticheat", "battleye", "beservice", "anticheat", "anti-cheat", "vanguard", "vgc", "gameguard", "nprotect",
            "xigncode", "punkbuster", "mhyprot", "acebase", "ace-base", "equ8", "faceit"
        };

        public static bool HasAntiCheat(string executable, bool unknown = false)
        {
            try
            {
                var folder = new DirectoryInfo(Path.GetDirectoryName(executable) ?? "");
                if (!folder.Exists) return unknown;
                for (var up = 0; up <= 3 && folder != null && folder.Exists; up++, folder = folder.Parent)
                {
                    if (folder.Parent == null) break;
                    foreach (var entry in folder.EnumerateFileSystemInfos())
                    {
                        var name = entry.Name.ToLowerInvariant();
                        if (AntiCheatMarks.Any(mark => mark == "vgc" ? Path.GetFileNameWithoutExtension(name) == mark : name.Contains(mark))) return true;
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is System.Security.SecurityException)
            {
                return unknown;
            }
            return false;
        }

        // Loopback, private, link-local and carrier-grade NAT ranges (Tailscale, a home server) are not the internet.
        public static bool IsInternet(byte a, byte b)
        {
            if (a == 0 || a == 10 || a == 127 || a >= 224) return false;
            if (a == 172 && b >= 16 && b <= 31) return false;
            if (a == 192 && b == 168) return false;
            if (a == 169 && b == 254) return false;
            if (a == 100 && b >= 64 && b <= 127) return false;
            return true;
        }

        public static bool IsOnline(ICollection<int> processes, bool unknown = false)
        {
            var owner = InternetOwner(processes);
            return owner.HasValue ? owner.Value != 0 : unknown;
        }

        // Zero means no established public connection. A failed lookup must never permit a pause.
        internal static int? InternetOwner(ICollection<int> processes)
        {
            var size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet, TcpTableOwnerPidAll, 0);
            if (size <= 0) return null;
            var table = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(table, ref size, false, AfInet, TcpTableOwnerPidAll, 0) != 0) return null;
                var rows = Marshal.ReadInt32(table);
                for (var i = 0; i < rows; i++)
                {
                    var row = table + 4 + i * 24;
                    var state = Marshal.ReadInt32(row);
                    var remote = (uint)Marshal.ReadInt32(row + 12);
                    var owner = Marshal.ReadInt32(row + 20);
                    if (state == Established && processes.Contains(owner) && IsInternet((byte)(remote & 0xFF), (byte)((remote >> 8) & 0xFF))) return owner;
                }
                return 0;
            }
            finally
            {
                Marshal.FreeHGlobal(table);
            }
        }

        public static string ExecutableOf(int processId)
        {
            var handle = OpenProcess(QueryLimited, false, processId);
            if (handle == IntPtr.Zero) return null;
            try
            {
                var name = new StringBuilder(1024);
                var length = name.Capacity;
                return QueryFullProcessImageName(handle, 0, name, ref length) ? name.ToString() : null;
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        // The process and everything it started, since many games play their sound from a helper.
        public static List<int> WithChildren(int processId)
        {
            var parents = new Dictionary<int, List<int>>();
            var snapshot = CreateToolhelp32Snapshot(SnapProcess, 0);
            if (snapshot == InvalidHandle) return new List<int> { processId };
            try
            {
                var entry = new ProcessEntry { Size = Marshal.SizeOf(typeof(ProcessEntry)) };
                for (var more = Process32FirstW(snapshot, ref entry); more; more = Process32NextW(snapshot, ref entry))
                {
                    if (!parents.TryGetValue(entry.ParentId, out var children)) parents[entry.ParentId] = children = new List<int>();
                    children.Add(entry.ProcessId);
                }
            }
            finally
            {
                CloseHandle(snapshot);
            }

            var found = new List<int> { processId };
            for (var i = 0; i < found.Count && found.Count < 64; i++)
                if (parents.TryGetValue(found[i], out var children))
                    found.AddRange(children.Where(child => child != found[i] && !found.Contains(child)));
            return found;
        }

        // Keep the original process handle for resume, even if its PID is reused while Guide is open.
        internal static IDisposable PauseForGuide(GuideTarget target, IntPtr panel)
        {
            var handle = OpenProcess(SuspendResume | QueryLimited, false, target.ProcessId);
            if (handle == IntPtr.Zero) return null;
            var lease = new GuidePause(handle);
            if (GameWindow.ProcessOf(target.Window) == target.ProcessId && ForegroundWindow.Current == panel &&
                NtSuspendProcess(handle) == 0) return lease;
            CloseHandle(handle);
            return null;
        }

        private sealed class GuidePause : IDisposable
        {
            private IntPtr handle;
            public GuidePause(IntPtr handle) => this.handle = handle;

            public void Dispose()
            {
                var process = System.Threading.Interlocked.Exchange(ref handle, IntPtr.Zero);
                if (process == IntPtr.Zero) return;
                try
                {
                    if (NtResumeProcess(process) != 0) NagiLog.Info("Guide: could not resume game process");
                }
                finally { CloseHandle(process); }
            }
        }

        public static bool Suspend(int processId) => Run(processId, NtSuspendProcess);

        public static bool Resume(int processId) => Run(processId, NtResumeProcess);

        private static bool Run(int processId, Func<IntPtr, int> action)
        {
            var handle = OpenProcess(SuspendResume, false, processId);
            if (handle == IntPtr.Zero) return false;
            try
            {
                return action(handle) == 0;
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        private const int AfInet = 2;
        private const int TcpTableOwnerPidAll = 5;
        private const int Established = 5;
        private const int QueryLimited = 0x1000;
        private const int SuspendResume = 0x0800;
        private const uint SnapProcess = 0x2;
        private static readonly IntPtr InvalidHandle = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ProcessEntry
        {
            public int Size;
            public int Usage;
            public int ProcessId;
            public IntPtr HeapId;
            public int ModuleId;
            public int Threads;
            public int ParentId;
            public int BasePriority;
            public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
        }

        [DllImport("ntdll.dll")] private static extern int NtSuspendProcess(IntPtr process);
        [DllImport("ntdll.dll")] private static extern int NtResumeProcess(IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(int access, bool inherit, int processId);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, int processId);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry entry);
        [DllImport("iphlpapi.dll")] private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int family, int tableClass, int reserved);
    }

    // The sound of some processes muted on every active output, then given back as it was: Windows keeps an app's mute
    // per device, so muting only the default one left the game silent on the other after a switch. Also reads how loud
    // they play, which tells the launch screen when a game has come up.
    public sealed class AppMute
    {
        private readonly List<ISimpleAudioVolume> muted = new List<ISimpleAudioVolume>();
        private readonly Action<ICollection<int>, Action<object>> visitSessions;

        public AppMute() : this(EachSession) { }

        internal AppMute(Action<ICollection<int>, Action<object>> visitSessions)
        {
            this.visitSessions = visitSessions;
        }

        public int Count => muted.Count;

        public void Mute(ICollection<int> processes)
        {
            try
            {
                visitSessions(processes, control =>
                {
                    if (!(control is ISimpleAudioVolume volume) || volume.GetMute(out var before) != 0 || before) return;
                    var context = Guid.Empty;
                    if (volume.SetMute(true, ref context) == 0) muted.Add(volume);
                });
            }
            catch (Exception e) when (e is COMException || e is InvalidCastException)
            {
                NagiLog.Info("Pause: could not mute (" + e.Message + ")");
            }
        }

        // The loudest sound these processes play right now on any active output, 0 to 1; 0 when Windows cannot say.
        public static float Peak(ICollection<int> processes)
        {
            var loudest = 0f;
            try
            {
                EachSession(processes, control =>
                {
                    if (control is IAudioMeterInformation meter && meter.GetPeakValue(out var peak) == 0) loudest = Math.Max(loudest, peak);
                });
            }
            catch (Exception e) when (e is COMException || e is InvalidCastException)
            {
                NagiLog.Info("Launch: could not read the game's sound (" + e.Message + ")");
            }
            return loudest;
        }

        // Every audio session the processes own, on every active output: Windows keeps them per device.
        private static void EachSession(ICollection<int> processes, Action<object> visit)
        {
            var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
            try
            {
                if (enumerator.EnumAudioEndpoints(Render, Active, out var devices) != 0) return;
                devices.GetCount(out var count);
                for (uint i = 0; i < count; i++)
                {
                    if (devices.Item(i, out var device) != 0) continue;
                    var id = SessionManagerId;
                    if (device.Activate(ref id, 23, IntPtr.Zero, out var activated) != 0 || !(activated is IAudioSessionManager2 manager)) continue;
                    if (manager.GetSessionEnumerator(out var sessions) != 0) continue;
                    sessions.GetCount(out var total);
                    for (var s = 0; s < total; s++)
                    {
                        if (sessions.GetSession(s, out var control) != 0) continue;
                        if (control.GetProcessId(out var owner) != 0 || !processes.Contains((int)owner)) continue;
                        visit(control);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(enumerator);
            }
        }

        public void Restore()
        {
            foreach (var volume in muted)
            {
                try
                {
                    var context = Guid.Empty;
                    volume.SetMute(false, ref context);
                }
                catch (Exception e) when (e is COMException || e is InvalidComObjectException)
                {
                }
            }
            muted.Clear();
        }

        private const int Render = 0;
        private const int Active = 1;
        private static readonly Guid SessionManagerId = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int stateMask, out IMMDeviceCollection devices);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int Item(uint index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object activated);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr group, int flags, out IntPtr control);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr group, int flags, out IntPtr volume);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
        }

        [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            [PreserveSig] int GetState(out int state);
            [PreserveSig] int GetDisplayName(out IntPtr name);
            [PreserveSig] int SetDisplayName(string name, ref Guid context);
            [PreserveSig] int GetIconPath(out IntPtr path);
            [PreserveSig] int SetIconPath(string path, ref Guid context);
            [PreserveSig] int GetGroupingParam(out Guid group);
            [PreserveSig] int SetGroupingParam(ref Guid group, ref Guid context);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
            [PreserveSig] int GetSessionIdentifier(out IntPtr id);
            [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
            [PreserveSig] int GetProcessId(out uint processId);
        }
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
