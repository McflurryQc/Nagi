using System;
using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    public enum InputKind { Press, Repeat, Release }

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
        public Func<bool> CanSwitchShelves { get; set; }
        internal Func<bool> RepeatShoulders { get; set; }
        private const int HoldMs = 600;

        private sealed class Held
        {
            public InputSource Source;
            public double Since;
            public bool Taken;
            public int Repeats;
            public Func<bool> CanHold;
            public bool Resolved;
        }

        private readonly Dictionary<PadButton, Held> held = new Dictionary<PadButton, Held>();
        private readonly Func<NagiInput, bool> deliver;

        private readonly Func<bool> canHoldView;
        private readonly Func<bool> canHoldLibraryFilters;

        public ButtonTracker(Func<NagiInput, bool> deliver, Func<bool> canHoldView = null, Func<bool> canHoldLibraryFilters = null)
        {
            this.deliver = deliver;
            this.canHoldView = canHoldView;
            this.canHoldLibraryFilters = canHoldLibraryFilters;
        }

        public bool AnyHeld => held.Count > 0;

        internal event Action<PadButton, double> HoldProgressChanged;

        public bool Down(PadButton button, InputSource source, double nowMs)
        {
            if (button == PadButton.None) return false;
            if (held.TryGetValue(button, out var already)) return already.Taken;

            var state = new Held { Source = source, Since = nowMs };
            held[button] = state;
            if (button == PadButton.Y && CanSwitchShelves?.Invoke() == true) state.CanHold = CanSwitchShelves;
            if (button == PadButton.View && canHoldView?.Invoke() == true) state.CanHold = canHoldView;
            if (button == PadButton.L3 && source == InputSource.Controller && canHoldLibraryFilters?.Invoke() == true)
                state.CanHold = canHoldLibraryFilters;
            state.Taken = state.CanHold != null || deliver(new NagiInput(button, ButtonGrammar.ActionFor(button), InputKind.Press, source));
            return state.Taken;
        }

        internal void ReleaseShelfButton(double releasedAt)
        {
            // Ignore a late copy of the release if the routed event already finished this gesture.
            if (held.TryGetValue(PadButton.Y, out var state) && state.Source == InputSource.Controller &&
                state.CanHold != null && state.Since <= releasedAt)
                Up(PadButton.Y, InputSource.Controller, releasedAt);
        }

        public bool Up(PadButton button, InputSource source, double nowMs)
        {
            if (!held.TryGetValue(button, out var state)) return false;
            if (state.Source != source) return state.Taken;

            held.Remove(button);
            if (state.CanHold != null) ResolveHold(button, state, nowMs, released: true);
            else deliver(new NagiInput(button, ButtonGrammar.ActionFor(button), InputKind.Release, source));
            return state.Taken;
        }

        // Times are read when an event is handled, so after a slow frame they run late: a release fires no repeats and a
        // late tick fires one, dropping the rest, or a single flick would move several places.
        public void Tick(double nowMs)
        {
            foreach (var pair in held.ToList())
            {
                var button = pair.Key;
                var state = pair.Value;
                if (state.CanHold != null)
                {
                    ResolveHold(button, state, nowMs, released: false);
                    continue;
                }

                var heldMs = nowMs - state.Since;
                if (!state.Taken || !ButtonGrammar.Repeats(button) &&
                    !((button == PadButton.LB || button == PadButton.RB) && RepeatShoulders?.Invoke() == true)) continue;
                var due = ButtonGrammar.RepeatsDue(heldMs);
                if (state.Repeats >= due) continue;
                state.Repeats = due;
                deliver(new NagiInput(button, ButtonGrammar.ActionFor(button), InputKind.Repeat, state.Source));
            }
        }

        private void ResolveHold(PadButton button, Held state, double nowMs, bool released)
        {
            if (state.Resolved) return;
            if (!state.CanHold())
            {
                state.Resolved = true;
                HoldProgressChanged?.Invoke(button, 0);
                return;
            }

            var fraction = Math.Max(0, nowMs - state.Since) / HoldMs;
            var longPress = fraction >= 1;
            if (!longPress && !released)
            {
                HoldProgressChanged?.Invoke(button, fraction);
                return;
            }

            state.Resolved = true;
            HoldProgressChanged?.Invoke(button, 0);
            var action = button == PadButton.Y ? (longPress ? NagiAction.SwitchShelves : ButtonGrammar.ActionFor(button))
                : button == PadButton.View
                ? (longPress ? NagiAction.SortFilter : NagiAction.SwitchScreen)
                : (longPress ? NagiAction.LibraryFilterPresets : NagiAction.LibraryFilters);
            deliver(new NagiInput(button, action, InputKind.Press, state.Source));
        }

        // Focus left Playnite: ups would never arrive, so every button counts as let go without acting.
        public void Forget()
        {
            var pending = held.Where(pair => pair.Value.CanHold != null && !pair.Value.Resolved).Select(pair => pair.Key).ToArray();
            held.Clear();
            foreach (var button in pending) HoldProgressChanged?.Invoke(button, 0);
        }
    }
}
