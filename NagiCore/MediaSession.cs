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
                lastPlayer = DisplayName(id);
                lastId = id;
            }
            return new MediaTrack
            {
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
                    if (!string.IsNullOrWhiteSpace(name)) return name;
                }
            }
            catch (Exception) { }
            return NameFromId(id);
        }

        internal static string NameFromId(string id)
        {
            var parts = id.Split('!');
            if (parts.Length == 2 && parts[1].Length > 0 && !parts[1].Equals("App", StringComparison.OrdinalIgnoreCase))
                return parts[1];
            var executable = System.IO.Path.GetFileName(parts[0]);
            if (executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return executable.Substring(0, executable.Length - 4);
            var package = executable.Split('_')[0];
            return package.Split('.').Last();
        }

        public async Task<bool> TryControl(Transport control)
        {
            var session = await Current();
            if (session == null) return false;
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
