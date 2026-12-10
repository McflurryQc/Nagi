using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Nagi.Core
{
    // The window a running game shows. Playnite may report a launcher or a stub that hands the game to another process,
    // so after the reported process and its children, any window of a program inside the game's folder counts. Only calls
    // that never wait on the game's thread are used: the game may be frozen.
    public static class GameWindow
    {
        public static IntPtr Find(int reportedProcess, string installFolder, int self)
        {
            var family = reportedProcess > 0 ? new HashSet<int>(GamePause.WithChildren(reportedProcess)) : new HashSet<int>();
            var inFolder = new Dictionary<int, bool>();
            var ofFamily = IntPtr.Zero;
            var ofFolder = IntPtr.Zero;
            EnumWindows((window, unused) =>
            {
                if (!IsWindowVisible(window) || GetWindow(window, Owner) != IntPtr.Zero) return true;
                GetWindowThreadProcessId(window, out var owner);
                if (owner == 0 || owner == self) return true;
                if (family.Contains(owner))
                {
                    ofFamily = window;
                    return false;
                }

                if (ofFolder != IntPtr.Zero || string.IsNullOrEmpty(installFolder)) return true;
                if (!inFolder.TryGetValue(owner, out var inside))
                    inFolder[owner] = inside = GamePauser.IsInside(GamePause.ExecutableOf(owner), installFolder);
                if (inside) ofFolder = window;
                return true;
            }, IntPtr.Zero);
            return ofFamily != IntPtr.Zero ? ofFamily : ofFolder;
        }

        public static int ProcessOf(IntPtr window)
        {
            if (window == IntPtr.Zero) return 0;
            GetWindowThreadProcessId(window, out var owner);
            return owner;
        }

        private const uint Owner = 4;

        private delegate bool EnumProc(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr window, uint command);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);
    }
}
