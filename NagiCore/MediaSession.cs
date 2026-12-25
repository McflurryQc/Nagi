using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Input;

namespace Nagi.Core
{
    internal enum Transport : ushort { Previous = 0xB1, Toggle = 0xB3, Next = 0xB0 }

    internal sealed class MediaTrack
    {
        public string Title;
        public string Artist;
        public string Player;
        internal object Session;
        public bool Playing;
    }

    internal interface IMediaSession
    {
        Task<MediaTrack> Read();
        Task<bool> TryControl(Transport control);
    }

    public sealed class QuickMusic : Observable
    {
        private readonly IMediaSession session;
        private readonly Action<Transport> sendKey;
        private MediaTrack track;

        internal QuickMusic(IMediaSession session, Action<Transport> sendKey)
        {
            this.session = session;
            this.sendKey = sendKey;
            Previous = new ActionCommand(async () => await Control(Transport.Previous));
            Toggle = new ActionCommand(async () => await Control(Transport.Toggle));
            Next = new ActionCommand(async () => await Control(Transport.Next));
        }

        public string Title => track?.Title;
        public string Artist => track?.Artist;
        public bool Playing => track?.Playing == true;
        public string Line1 => string.IsNullOrWhiteSpace(Title) ? Words.Say("NagiCoreTextNothingPlaying") :
            string.IsNullOrWhiteSpace(Artist) ? Title : Title + " — " + Artist;
        public string PlayerName => string.IsNullOrWhiteSpace(track?.Player) ? Words.Say("NagiCoreTextYourMusicPlayer") : track.Player;
        public ICommand Previous { get; }
        public ICommand Toggle { get; }
        public ICommand Next { get; }

        internal async Task Refresh(Func<bool> current)
        {
            MediaTrack next;
            try { next = await session.Read(); }
            catch (Exception) { next = null; }
            if (!current()) return;
            track = next;
            Notify(nameof(Title));
            Notify(nameof(Artist));
            Notify(nameof(Playing));
            Notify(nameof(Line1));
            Notify(nameof(PlayerName));
        }

        internal async Task Control(Transport control)
        {
            try { if (await session.TryControl(control)) return; }
            catch (Exception) { }
            sendKey(control);
        }
    }

    internal sealed class WindowsMediaSession : IMediaSession
    {
        private const string Namespace = "Windows.Media.Control.";
        private const string Assembly = ", Windows.Media.Control, ContentType=WindowsRuntime";
        private readonly Type managerType;
        private readonly Type sessionType;
        private readonly MethodInfo asTask;
        private object manager;
        private string lastId;
        private string lastPlayer;

        public WindowsMediaSession()
        {
            try
            {
                managerType = Type.GetType(Namespace + "GlobalSystemMediaTransportControlsSessionManager" + Assembly);
                sessionType = Type.GetType(Namespace + "GlobalSystemMediaTransportControlsSession" + Assembly);
                var extensions = Type.GetType("System.WindowsRuntimeSystemExtensions, System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
                asTask = extensions?.GetMethods().FirstOrDefault(m => m.Name == "AsTask" && m.GetParameters().Length == 1 &&
                    m.GetParameters()[0].ParameterType.Name == "IAsyncOperation`1");
            }
            catch (Exception error) { NagiLog.Error("Music: Windows media projection is unavailable", error); }
        }

        private async Task<object> Await(object target, MethodInfo method)
        {
            var resultType = method.ReturnType.GetGenericArguments()[0];
            var operation = method.Invoke(target, null);
            var task = (Task)asTask.MakeGenericMethod(resultType).Invoke(null, new[] { operation });
            await task;
            return typeof(Task<>).MakeGenericType(resultType).GetProperty("Result").GetValue(task);
        }

        private async Task<object> Current()
        {
            if (asTask == null || managerType == null || sessionType == null) return null;
            if (manager == null) manager = await Await(null, managerType.GetMethod("RequestAsync"));
            return managerType.GetMethod("GetCurrentSession").Invoke(manager, null);
        }

        public async Task<MediaTrack> Read()
        {
            var session = await Current();
            if (session == null) return null;
            var read = sessionType.GetMethod("TryGetMediaPropertiesAsync");
            var metadata = await Await(session, read);
            var type = read.ReturnType.GetGenericArguments()[0];
            var playback = sessionType.GetMethod("GetPlaybackInfo");
            var info = playback.Invoke(session, null);
            var id = sessionType.GetProperty("SourceAppUserModelId").GetValue(session) as string;
            if (id != lastId)
            {
                lastPlayer = await Task.Run(() => DisplayName(id));
                lastId = id;
            }
            return new MediaTrack
            {
                Session = session,
                Title = type.GetProperty("Title").GetValue(metadata) as string,
                Artist = type.GetProperty("Artist").GetValue(metadata) as string,
                Player = lastPlayer,
                Playing = info != null && playback.ReturnType.GetProperty("PlaybackStatus").GetValue(info)?.ToString() == "Playing"
            };
        }

        private static string DisplayName(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            try
            {
                var type = Type.GetType("Windows.ApplicationModel.AppInfo, Windows.ApplicationModel, ContentType=WindowsRuntime");
                var app = type?.GetMethod("GetFromAppUserModelId")?.Invoke(null, new object[] { id });
                var display = type?.GetProperty("DisplayInfo");
                if (app != null && display != null)
                {
                    var name = display.PropertyType.GetProperty("DisplayName").GetValue(display.GetValue(app)) as string;
                    if (!string.IsNullOrWhiteSpace(name) && !IsOpaque(name)) return FriendlyName(name);
                }
            }
            catch (Exception) { }
            if (!IsOpaque(id)) return NameFromId(id);

            // Desktop browsers can register an installation hash only in the Windows Apps folder.
            var item = IntPtr.Zero;
            try
            {
                if (SHParseDisplayName(@"shell:AppsFolder\" + id, IntPtr.Zero, out item, 0, IntPtr.Zero) == 0 &&
                    SHGetNameFromIDList(item, 0, out var name) == 0)
                    return FriendlyName(name);
            }
            finally { Marshal.FreeCoTaskMem(item); }
            return null;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr item, uint attributes, IntPtr result);

        [DllImport("shell32.dll", ExactSpelling = true)]
        private static extern int SHGetNameFromIDList(IntPtr item, uint format, [MarshalAs(UnmanagedType.LPWStr)] out string name);

        private static bool IsOpaque(string id) =>
            Guid.TryParse(id, out _) || (id.Length >= 12 && id.All(Uri.IsHexDigit));

        internal static string FriendlyName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || IsOpaque(name)) return null;
            return name.Equals("Zen", StringComparison.OrdinalIgnoreCase) ? "Zen Browser" : name;
        }

        internal static string NameFromId(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || IsOpaque(id)) return null;
            var parts = id.Split('!');
            if (parts.Length == 2 && parts[1].Length > 0 && !parts[1].Equals("App", StringComparison.OrdinalIgnoreCase))
                return parts[1];
            var executable = System.IO.Path.GetFileName(parts[0]);
            if (executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return executable.Substring(0, executable.Length - 4);
            var package = executable.Split('_')[0];
            return package.Split('.').Last();
        }

        internal static bool CanControl(object session, MediaTrack expected, Func<bool> current) =>
            session != null && current() && (expected == null || ReferenceEquals(session, expected.Session));

        public Task<bool> TryControl(Transport control) => TryControl(control, null, () => true);

        internal async Task<bool> TryControl(Transport control, MediaTrack expected, Func<bool> current)
        {
            var session = await Current();
            if (!CanControl(session, expected, current)) return false;
            var name = control == Transport.Toggle ? "TryTogglePlayPauseAsync" :
                control == Transport.Next ? "TrySkipNextAsync" : "TrySkipPreviousAsync";
            return (bool)await Await(session, sessionType.GetMethod(name));
        }
    }

    internal static class MediaKeys
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardInput
        {
            public ushort Key, Scan;
            public uint Flags, Time;
            public UIntPtr Extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            public int X, Y;
            public uint Data, Flags, Time;
            public UIntPtr Extra;
        }

        // INPUT's union takes the size and alignment of MOUSEINPUT even for keyboard events.
        [StructLayout(LayoutKind.Explicit)]
        private struct InputData
        {
            [FieldOffset(0)] public KeyboardInput Keyboard;
            [FieldOffset(0)] public MouseInput Mouse;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Input
        {
            public uint Type;
            public InputData Data;
        }

        [DllImport("user32.dll")]
        private static extern uint SendInput(uint count, Input[] inputs, int size);

        internal static void Send(Transport control)
        {
            var down = new Input { Type = 1, Data = new InputData { Keyboard = new KeyboardInput { Key = (ushort)control, Flags = 1 } } };
            var up = down;
            up.Data.Keyboard.Flags |= 2;
            SendInput(2, new[] { down, up }, Marshal.SizeOf(typeof(Input)));
        }
    }
}
