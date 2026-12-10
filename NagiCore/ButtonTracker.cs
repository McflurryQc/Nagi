using System;
using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    public enum InputKind { Press, Repeat, Hold, Release }

    public enum InputSource { Controller, Keyboard }

    public struct NagiInput
    {
        public NagiInput(PadButton button, NagiAction action, InputKind kind, InputSource source)
        {
            Button = button;
            Action = action;
            Kind = kind;
            Source = source;
        }

        public PadButton Button { get; }

        public NagiAction Action { get; }

        public InputKind Kind { get; }

        public InputSource Source { get; }

        public override string ToString() => $"{Source} {Button} {Kind} -> {Action}";
    }

    // Turns button downs and ups from any source into Nagi inputs: one press per hold however many sources report it,
    // repeats on the grammar's schedule, and tap-or-hold for buttons with a hold action. Down and Up answer whether the
    // source event was taken by Nagi, so its own copy can be kept from Playnite.
    public sealed class ButtonTracker
    {
        private sealed class Held
        {
            public InputSource Source;
            public double Since;
            public bool Taken;
            public int Repeats;
            public bool HoldSent;
        }

        private readonly Dictionary<PadButton, Held> held = new Dictionary<PadButton, Held>();
        private readonly Func<NagiInput, bool> deliver;
        private readonly Func<PadButton, bool> owned;

        public ButtonTracker(Func<NagiInput, bool> deliver, Func<PadButton, bool> owned)
        {
            this.deliver = deliver;
            this.owned = owned;
        }

        public bool AnyHeld => held.Count > 0;

        public bool Down(PadButton button, InputSource source, double nowMs)
        {
            if (button == PadButton.None) return false;
            if (held.TryGetValue(button, out var already)) return already.Taken;

            var state = new Held { Source = source, Since = nowMs };
            held[button] = state;
            state.Taken = ButtonGrammar.HoldActionFor(button) != NagiAction.None
                ? owned(button)
                : deliver(new NagiInput(button, ButtonGrammar.ActionFor(button), InputKind.Press, source));
            return state.Taken;
        }

        public bool Up(PadButton button, InputSource source, double nowMs)
        {
            if (!held.TryGetValue(button, out var state)) return false;
            if (state.Source != source) return state.Taken;

            Tick(nowMs, false);
            held.Remove(button);
            if (ButtonGrammar.HoldActionFor(button) != NagiAction.None && !state.HoldSent)
                deliver(new NagiInput(button, ButtonGrammar.ActionFor(button), InputKind.Press, source));
            deliver(new NagiInput(button, ButtonGrammar.ActionFor(button), InputKind.Release, source));
            return state.Taken;
        }

        public void Tick(double nowMs) => Tick(nowMs, true);

        // Times are read when an event is handled, so after a slow frame they run late: a release fires no repeats and a
        // late tick fires one, dropping the rest, or a single flick would move several places.
        private void Tick(double nowMs, bool repeat)
        {
            foreach (var pair in held.ToList())
            {
                var button = pair.Key;
                var state = pair.Value;
                var heldMs = nowMs - state.Since;
                var holdAction = ButtonGrammar.HoldActionFor(button);
                if (holdAction != NagiAction.None && !state.HoldSent && heldMs >= ButtonGrammar.HoldMs)
                {
                    state.HoldSent = true;
                    deliver(new NagiInput(button, holdAction, InputKind.Hold, state.Source));
                }

                if (!repeat || !state.Taken || !ButtonGrammar.Repeats(button)) continue;
                var due = ButtonGrammar.RepeatsDue(heldMs);
                if (state.Repeats >= due) continue;
                state.Repeats = due;
                deliver(new NagiInput(button, ButtonGrammar.ActionFor(button), InputKind.Repeat, state.Source));
            }
        }

        // Focus left Playnite: ups would never arrive, so every button counts as let go without acting.
        public void Forget() => held.Clear();
    }
}
