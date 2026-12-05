// Ported on purpose from Keven's Selene fork (SeleneCore\src\SteamShop.cs, commit f0a3a55), see NOTICE.md: Steam's
// store opened in Big Picture, the link sent once Big Picture is ready, and Nagi back in front when it closes.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Nagi.Core
{
    public sealed class BigPicture
    {
        private readonly Func<IntPtr> nagiWindow;
        private int generation;

        public BigPicture(Func<IntPtr> nagiWindow)
        {
            this.nagiWindow = nagiWindow;
        }

        public static string StoreLink(int? appId) => appId == null ? "steam://store" : "steam://store/" + appId.Value;

        public static string WebLink(int? appId) => appId == null ? "https://store.steampowered.com/" : "https://store.steampowered.com/app/" + appId.Value + "/";

        // Without Steam installed the page opens on Steam's website in the default browser. Call on the UI thread.
        public void OpenStore(int? appId)
        {
            if (SteamPath() == null)
            {
                NagiLog.Info("Big Picture: Steam isn't installed, the store page opens in the browser");
                Start(WebLink(appId));
                return;
            }

            Open(StoreLink(appId));
        }

        // Big Picture's window shows about a second after steam://open/bigpicture but plays its intro for several more, and a
        // link sent before that is dropped. Steam writes its notification layer into logs\webhelper.txt right as Big
        // Picture's home appears: the link goes once that line is there, or 10 s after the window if Steam changes its log.
        // On the way out Steam shows its desktop window: put away again when it wasn't open before, and Nagi in front.
        private void Open(string link)
        {
            var opened = ++generation;
            var nagi = nagiWindow();
            var wasUp = BigPictureWindow() != IntPtr.Zero;
            var desktopBefore = DesktopWindow() != IntPtr.Zero;
            var log = WebhelperLog();
            var from = LogLength(log);
            NagiLog.Info("Big Picture: " + (wasUp ? "already open" : "opening") + ", then " + link);
            AllowSetForegroundWindow(AnyProcess);
            Start("steam://open/bigpicture");
            Task.Run(() =>
            {
                try
                {
                    if (!wasUp) WaitUntilReady(log, from);
                    else Thread.Sleep(300);
                    if (opened != generation) return;
                    AllowSetForegroundWindow(AnyProcess);
                    Start(link);
                    for (var i = 0; i < 6 && opened == generation; i++)
                    {
                        Thread.Sleep(i == 0 ? 500 : 400);
                        var window = BigPictureWindow();
                        if (window == IntPtr.Zero || GetForegroundWindow() == window) break;
                        BringToFront(window);
                    }

                    WatchUntilClosed(opened, desktopBefore, nagi);
                }
                catch (Exception error)
                {
                    NagiLog.Error("Big Picture: hand-off failed", error);
                }
            });
        }

        private static void Start(string target)
        {
            try
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception || error is FileNotFoundException)
            {
                NagiLog.Info("Big Picture: " + target + " didn't open (" + error.GetType().Name + ")");
            }
        }

        private static void WaitUntilReady(string log, long from)
        {
            var start = DateTime.UtcNow;
            DateTime? windowAt = null;
            var sawBigPicture = false;
            var carry = "";
            while ((DateTime.UtcNow - start).TotalSeconds < 90)
            {
                if (windowAt == null && BigPictureWindow() != IntPtr.Zero) windowAt = DateTime.UtcNow;
                if (ReadyInLog(log, ref from, ref carry, ref sawBigPicture))
                {
                    NagiLog.Info("Big Picture: ready after " + (DateTime.UtcNow - start).TotalSeconds.ToString("0.0") + " s");
                    Thread.Sleep(600);
                    return;
                }

                if (windowAt != null && (DateTime.UtcNow - windowAt.Value).TotalSeconds > 10)
                {
                    NagiLog.Info("Big Picture: its ready line wasn't seen, the link goes anyway");
                    return;
                }

                Thread.Sleep(250);
            }

            NagiLog.Info("Big Picture: not open after 90 s, the link goes anyway");
        }

        public static bool ReadyInLog(string log, ref long from, ref string carry, ref bool sawBigPicture)
        {
            if (log == null) return false;
            try
            {
                using (var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (stream.Length < from) from = 0;
                    if (stream.Length == from) return false;
                    stream.Seek(from, SeekOrigin.Begin);
                    var bytes = new byte[stream.Length - from];
                    var read = stream.Read(bytes, 0, bytes.Length);
                    from += read;
                    var text = carry + Encoding.UTF8.GetString(bytes, 0, read);
                    return Ready(text, ref carry, ref sawBigPicture);
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                return false;
            }
        }

        public static bool Ready(string text, ref string carry, ref bool sawBigPicture)
        {
            var at = text.IndexOf("name:SP BPM_uid", StringComparison.Ordinal);
            if (at >= 0) sawBigPicture = true;
            var ready = sawBigPicture && text.IndexOf("name:notificationtoasts_uid", Math.Max(0, at), StringComparison.Ordinal) >= 0;
            carry = text.Length > 200 ? text.Substring(text.Length - 200) : text;
            return ready;
        }

        public static string SteamPath()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    var path = (key?.GetValue("SteamPath") as string)?.Replace('/', '\\');
                    return !string.IsNullOrEmpty(path) && File.Exists(Path.Combine(path, "steam.exe")) ? path : null;
                }
            }
            catch (Exception error) when (error is System.Security.SecurityException || error is IOException || error is UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static string WebhelperLog()
        {
            var path = SteamPath();
            return path == null ? null : Path.Combine(path, "logs", "webhelper.txt");
        }

        private static long LogLength(string log)
        {
            try
            {
                return log != null && File.Exists(log) ? new FileInfo(log).Length : 0;
            }
            catch (IOException)
            {
                return 0;
            }
        }

        // Big Picture closed for a moment: Nagi in front first, while Steam still holds the focus and may hand it over;
        // closing Steam's desktop window first gave the focus to whatever window was next, and Windows then refused Nagi.
        private void WatchUntilClosed(int opened, bool desktopBefore, IntPtr nagi)
        {
            var start = DateTime.UtcNow;
            var gone = 0;
            var seen = false;
            while (opened == generation && gone < 3)
            {
                if ((DateTime.UtcNow - start).TotalHours > 6) return;
                var up = BigPictureWindow() != IntPtr.Zero;
                if (up) seen = true;
                if (!seen && (DateTime.UtcNow - start).TotalSeconds > 30)
                {
                    NagiLog.Info("Big Picture: never showed");
                    return;
                }

                gone = seen && !up ? gone + 1 : 0;
                Thread.Sleep(500);
            }

            if (opened != generation) return;
            NagiLog.Info("Big Picture: closed");
            if (nagi != IntPtr.Zero) BringToFront(nagi);
            if (!desktopBefore)
            {
                for (var i = 0; i < 20; i++)
                {
                    var desktop = DesktopWindow();
                    if (desktop != IntPtr.Zero)
                    {
                        PostMessage(desktop, CloseMessage, IntPtr.Zero, IntPtr.Zero);
                        NagiLog.Info("Big Picture: Steam's desktop window put away (Steam keeps running)");
                        break;
                    }

                    Thread.Sleep(250);
                }
            }

            if (nagi == IntPtr.Zero) return;
            for (var i = 0; i < 8 && opened == generation; i++)
            {
                Thread.Sleep(250);
                if (GetForegroundWindow() == nagi)
                {
                    NagiLog.Info("Big Picture: back in Nagi");
                    return;
                }

                BringToFront(nagi);
            }

            NagiLog.Info("Big Picture: Nagi isn't in front after Big Picture");
        }

        // Big Picture's title is "Steam Big Picture Mode"; in French "Steam : mode Big Picture", with non-breaking spaces.
        public static bool IsBigPictureTitle(string title) => title.Replace(' ', ' ').IndexOf("Big Picture", StringComparison.OrdinalIgnoreCase) >= 0;

        private static IntPtr BigPictureWindow() => SteamWindow(IsBigPictureTitle);

        private static IntPtr DesktopWindow() => SteamWindow(title => title == "Steam");

        // A visible window of Steam's interface (steamwebhelper's SDL window) whose title passes the test.
        private static IntPtr SteamWindow(Func<string, bool> title)
        {
            var found = IntPtr.Zero;
            EnumWindows((handle, _) =>
            {
                if (!IsWindowVisible(handle)) return true;
                var kind = new StringBuilder(64);
                GetClassName(handle, kind, kind.Capacity);
                if (kind.ToString() != "SDL_app") return true;
                var text = new StringBuilder(256);
                GetWindowText(handle, text, text.Capacity);
                if (!title(text.ToString())) return true;
                GetWindowThreadProcessId(handle, out var processId);
                try
                {
                    using (var process = Process.GetProcessById((int)processId))
                        if (!process.ProcessName.Equals("steamwebhelper", StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch (Exception error) when (error is ArgumentException || error is InvalidOperationException)
                {
                    return true;
                }

                found = handle;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        private static void BringToFront(IntPtr handle)
        {
            if (IsIconic(handle)) ShowWindow(handle, RestoreCommand);
            var front = GetWindowThreadProcessId(GetForegroundWindow(), out _);
            var me = GetCurrentThreadId();
            var attached = front != 0 && front != me && AttachThreadInput(me, front, true);
            BringWindowToTop(handle);
            SetForegroundWindow(handle);
            if (attached) AttachThreadInput(me, front, false);
        }

        private const int AnyProcess = -1;
        private const uint CloseMessage = 0x0010;
        private const int RestoreCommand = 9;

        private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr handle, StringBuilder text, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr handle, StringBuilder text, int max);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr handle, uint message, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr handle, int command);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint attach, uint to, bool on);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    }
}
