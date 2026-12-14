using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Nagi.Core
{
    public sealed class AudioOutput
    {
        public AudioOutput(string id, string name)
        {
            Id = id;
            Name = name;
        }

        public string Id { get; }

        public string Name { get; }
    }

    public sealed class AudioState
    {
        public string Id { get; set; }

        public string Name { get; set; }

        public int Volume { get; set; }

        public bool Muted { get; set; }

        public bool SameAs(AudioState other) =>
            other != null && other.Id == Id && other.Name == Name && other.Volume == Volume && other.Muted == Muted;
    }

    // Windows' default sound output through Core Audio. Setting the default output uses IPolicyConfig, which Windows'
    // own Settings and every audio switcher use; it is not in the SDK, so its interface is declared here.
    public static class WindowsAudio
    {
        private const int Render = 0;
        private const int Console = 0;
        private const int Multimedia = 1;
        private const int Communications = 2;
        private const int Active = 1;
        private static readonly HashSet<string> Failed = new HashSet<string>();
        private static readonly Guid EndpointVolumeId = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        private static Guid noContext = Guid.Empty;

        public static AudioState Current() => Try("read", () => With(enumerator =>
        {
            if (enumerator.GetDefaultAudioEndpoint(Render, Multimedia, out var device) != 0 || device == null) return null;
            try
            {
                var volume = Volume(device);
                if (volume == null) return null;
                try
                {
                    volume.GetMasterVolumeLevelScalar(out var level);
                    volume.GetMute(out var muted);
                    device.GetId(out var id);
                    return new AudioState { Id = id, Name = NameOf(device), Volume = (int)Math.Round(level * 100), Muted = muted };
                }
                finally
                {
                    Marshal.ReleaseComObject(volume);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }));

        public static IList<AudioOutput> Outputs() => Try("list outputs", () => With(enumerator =>
        {
            var outputs = new List<AudioOutput>();
            if (enumerator.EnumAudioEndpoints(Render, Active, out var devices) != 0 || devices == null) return outputs;
            try
            {
                devices.GetCount(out var count);
                for (uint i = 0; i < count; i++)
                {
                    if (devices.Item(i, out var device) != 0 || device == null) continue;
                    try
                    {
                        device.GetId(out var id);
                        outputs.Add(new AudioOutput(id, NameOf(device)));
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(device);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(devices);
            }

            return outputs;
        })) ?? new List<AudioOutput>();

        public static bool SetVolume(int volume) => WithVolume("set the volume", v => v.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(100, volume)) / 100f, ref noContext));

        public static bool SetMuted(bool muted) => WithVolume("mute", v => v.SetMute(muted, ref noContext));

        public static bool SetDefault(string id) => Try("set the default output", () =>
        {
            var policy = (IPolicyConfig)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")));
            try
            {
                return policy.SetDefaultEndpoint(id, Console) == 0 & policy.SetDefaultEndpoint(id, Multimedia) == 0 &
                       policy.SetDefaultEndpoint(id, Communications) == 0;
            }
            finally
            {
                Marshal.ReleaseComObject(policy);
            }
        });

        private static bool WithVolume(string what, Func<IAudioEndpointVolume, int> change) => Try(what, () => With(enumerator =>
        {
            if (enumerator.GetDefaultAudioEndpoint(Render, Multimedia, out var device) != 0 || device == null) return false;
            try
            {
                var volume = Volume(device);
                if (volume == null) return false;
                try
                {
                    return change(volume) == 0;
                }
                finally
                {
                    Marshal.ReleaseComObject(volume);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }));

        private static T With<T>(Func<IMMDeviceEnumerator, T> use)
        {
            var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
            try
            {
                return use(enumerator);
            }
            finally
            {
                Marshal.ReleaseComObject(enumerator);
            }
        }

        private static T Try<T>(string what, Func<T> run)
        {
            try
            {
                return run();
            }
            catch (Exception error)
            {
                lock (Failed)
                {
                    if (Failed.Add(what)) NagiLog.Info("Sound: could not " + what + " (" + error.GetType().Name + ": " + error.Message + ")");
                }

                return default(T);
            }
        }

        private static IAudioEndpointVolume Volume(IMMDevice device)
        {
            var id = EndpointVolumeId;
            return device.Activate(ref id, 23, IntPtr.Zero, out var activated) == 0 ? activated as IAudioEndpointVolume : null;
        }

        private static string NameOf(IMMDevice device)
        {
            if (device.OpenPropertyStore(0, out var store) != 0 || store == null) return Words.Say("NagiCoreTextSpeakers");
            try
            {
                var key = new PropertyKey { Category = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14 };
                if (store.GetValue(ref key, out var value) != 0) return Words.Say("NagiCoreTextSpeakers");
                try
                {
                    return value.Type == 31 && value.Pointer != IntPtr.Zero ? Marshal.PtrToStringUni(value.Pointer) : Words.Say("NagiCoreTextSpeakers");
                }
                finally
                {
                    PropVariantClear(ref value);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(store);
            }
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant value);

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey
        {
            public Guid Category;
            public int Id;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropVariant
        {
            public ushort Type;
            public ushort Reserved1;
            public ushort Reserved2;
            public ushort Reserved3;
            public IntPtr Pointer;
            public IntPtr Pointer2;
        }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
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
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float decibels, ref Guid context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
            [PreserveSig] int GetMasterVolumeLevel(out float decibels);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float decibels, ref Guid context);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float decibels);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
        }

        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat(string id, IntPtr format);
            [PreserveSig] int GetDeviceFormat(string id, int defaultFormat, IntPtr format);
            [PreserveSig] int ResetDeviceFormat(string id);
            [PreserveSig] int SetDeviceFormat(string id, IntPtr endpointFormat, IntPtr mixFormat);
            [PreserveSig] int GetProcessingPeriod(string id, int defaultPeriod, IntPtr defaultTime, IntPtr minimumTime);
            [PreserveSig] int SetProcessingPeriod(string id, IntPtr period);
            [PreserveSig] int GetShareMode(string id, IntPtr mode);
            [PreserveSig] int SetShareMode(string id, IntPtr mode);
            [PreserveSig] int GetPropertyValue(string id, IntPtr key, IntPtr value);
            [PreserveSig] int SetPropertyValue(string id, IntPtr key, IntPtr value);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        }
    }
}
