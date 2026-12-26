using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Nagi.Core
{
    // Reads Guide and B from XInput controllers directly, so Nagi hears them while another window has the focus and
    // Playnite hears no controller. The documented XInputGetState hides Guide; the undocumented XInputGetStateEx (ordinal
    // 100 of xinput1_4.dll) reports it as bit 0x0400. Empty slots answer slowly, so they are asked about once a second
    // and the connected ones at 60 Hz.
    public sealed class XInputWatch : IDisposable
    {
        private const int GuideBit = 0x0400;
        private const int BBit = 0x2000;
        private const int Connected = 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct State
        {
            public uint PacketNumber;
            public ushort Buttons;
            public byte LeftTrigger;
            public byte RightTrigger;
            public short LeftX;
            public short LeftY;
            public short RightX;
            public short RightY;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "#100")]
        private static extern int GetStateEx(int user, out State state);

        private readonly Action<PadButton, bool> changed;
        private readonly Thread thread;
        private volatile bool stopped;
        private volatile int sample;

        internal int Sample => sample;
        internal const int SlotMask = 15;
        internal const int Held = 16;

        internal static bool HasInput(ushort buttons, byte leftTrigger, byte rightTrigger,
            short leftX, short leftY, short rightX, short rightY) =>
            buttons != 0 || leftTrigger > 30 || rightTrigger > 30 ||
            (long)leftX * leftX + (long)leftY * leftY > 7849 * 7849 ||
            (long)rightX * rightX + (long)rightY * rightY > 8689 * 8689;

        public XInputWatch(Action<PadButton, bool> changed)
        {
            this.changed = changed;
            thread = new Thread(Run) { IsBackground = true, Name = "Nagi XInput watch", Priority = ThreadPriority.AboveNormal };
        }

        public void Start() => thread.Start();

        public void Dispose() => stopped = true;

        private void Run()
        {
            var slots = 0;
            var down = 0;
            var lastScan = DateTime.MinValue;
            try
            {
                while (!stopped)
                {
                    var scan = (DateTime.UtcNow - lastScan).TotalSeconds >= 1;
                    if (scan) lastScan = DateTime.UtcNow;
                    var buttons = 0;
                    var held = false;
                    for (var user = 0; user < 4; user++)
                    {
                        if (!scan && (slots & (1 << user)) == 0) continue;
                        if (GetStateEx(user, out var state) != Connected)
                        {
                            slots &= ~(1 << user);
                            continue;
                        }

                        slots |= 1 << user;
                        held |= HasInput(state.Buttons, state.LeftTrigger, state.RightTrigger,
                            state.LeftX, state.LeftY, state.RightX, state.RightY);
                        buttons |= state.Buttons & (GuideBit | BBit);
                    }

                    sample = slots | (held ? Held : 0);
                    if (((buttons ^ down) & GuideBit) != 0) changed(PadButton.Guide, (buttons & GuideBit) != 0);
                    if (((buttons ^ down) & BBit) != 0) changed(PadButton.B, (buttons & BBit) != 0);
                    down = buttons;
                    Thread.Sleep(16);
                }
            }
            catch (Exception error) when (error is DllNotFoundException || error is EntryPointNotFoundException)
            {
                NagiLog.Info("Input: XInput unavailable (" + error.GetType().Name + "); Guide and B come from Playnite only");
            }
            finally { sample = 0; }
        }
    }
}
