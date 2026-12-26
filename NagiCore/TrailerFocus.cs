using System;

namespace Nagi.Core
{
    // When Home's interface steps aside so a full-screen trailer plays unobstructed, and which presses bring it back.
    // The owner restarts its idle timer while Waiting and calls Elapsed when it fires.
    internal sealed class TrailerFocus
    {
        internal static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(4);

        private readonly IdleWakeGesture<PadButton> reveal = new IdleWakeGesture<PadButton>();
        private bool enabled;
        private bool playing;

        internal event Action Changed;

        internal bool Hidden { get; private set; }

        internal bool Waiting => enabled && playing && !Hidden;

        internal void Update(bool enabled, bool playing)
        {
            this.enabled = enabled;
            this.playing = playing;
            if (!enabled || !playing) Show();
        }

        // The press that brings the interface back does nothing else, through to its release, so A cannot start a game
        // and Left or Right cannot change games out of sight. R3 only changes the trailer's sound.
        internal bool Take(NagiInput input)
        {
            if (input.Button == PadButton.R3) return false;
            // Tap-or-hold buttons deliver one press without a release. A fresh press starts a new gesture.
            if (input.Kind == InputKind.Press) reveal.Take(input.Button, false, null);
            return reveal.Take(input.Button, input.Kind != InputKind.Release, () =>
            {
                if (!Hidden) return false;
                Show();
                return true;
            });
        }

        internal void Activity() => Show();

        internal void Elapsed()
        {
            if (!Waiting) return;
            Hidden = true;
            Changed?.Invoke();
        }

        private void Show()
        {
            if (!Hidden) return;
            Hidden = false;
            Changed?.Invoke();
        }
    }
}
