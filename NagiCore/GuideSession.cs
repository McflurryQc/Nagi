using System;

namespace Nagi.Core
{
    internal enum GuideRoute { Ignore, Home, Overlay }

    // A foreground window alone cannot prove that a game has stopped polling the controller.
    internal sealed class GuideTarget
    {
        public Guid Game;
        public string Profile;
        public IntPtr Window;
        public int ProcessId;
        public bool Borderless;
        public bool InputIsolated;
        public bool Live;
        public bool Ambiguous;
        public TimeSpan? Elapsed;
        public bool Launching;
        public Func<double?> FrameMilliseconds { get; set; }
        public Func<int?> GpuPercent { get; set; }

        public GuideTarget Snapshot() => (GuideTarget)MemberwiseClone();

        public bool CanPresent(IntPtr foreground) =>
            !string.IsNullOrWhiteSpace(Profile) && Game != Guid.Empty && Window != IntPtr.Zero &&
            Window == foreground && ProcessId > 0 && !Ambiguous && Borderless &&
            GamePauser.CanPause(Elapsed, Launching);

        public GuideRoute Route(bool active, bool enabled, bool guidePressed, IntPtr foreground)
        {
            if (!active || !guidePressed || Launching) return GuideRoute.Ignore;
            if (!enabled || !CanPresent(foreground) || !(Live || InputIsolated)) return GuideRoute.Home;
            return GuideRoute.Overlay;
        }

        public bool SameGame(GuideTarget current) => current != null && current.Game == Game &&
            current.Profile == Profile && current.Live == Live && current.Window == Window && current.ProcessId == ProcessId &&
            current.CanPresent(Window);

        // Live is a player-selected compatibility trial, never a claim of exclusive controller access.
        public bool Matches(GuideTarget current) => SameGame(current) && (Live || current.InputIsolated);

        public bool AllowsSession(bool protectedGame, int? connectionOwner) =>
            !protectedGame && connectionOwner.HasValue && (Live || connectionOwner == 0);
    }

    internal sealed class GuideSession
    {
        private readonly GuideTarget target;
        private readonly int slots;
        private bool openingPress = true;
        private bool returning;
        private bool closed;

        public GuideSession(GuideTarget target, int sample = 0)
        {
            slots = sample & XInputWatch.SlotMask;
            this.target = target.Snapshot();
        }

        public bool CanStay(GuideTarget current, int sample = 0) =>
            !closed && (sample & XInputWatch.SlotMask) == slots && target.Matches(current);

        public bool Interactive => !openingPress && !returning && !closed;

        public void Input(PadButton button, InputKind kind)
        {
            if (closed || returning) return;
            if (openingPress)
            {
                if (button == PadButton.Guide && kind == InputKind.Release) openingPress = false;
                return;
            }
            if (kind == InputKind.Press && (button == PadButton.Guide || button == PadButton.A || button == PadButton.B))
                returning = true;
        }

        public bool ReadyToReturn(bool held, int sample = 0) =>
            returning && !held && !closed && sample == slots;

        public bool Close()
        {
            if (closed) return false;
            closed = true;
            return true;
        }
    }
}
