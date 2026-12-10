using System.Windows.Input;
using Playnite.SDK.Events;

namespace Nagi.Core
{
    public enum PadButton { None, A, B, X, Y, LB, RB, LT, RT, Start, View, Guide, L3, R3, Up, Down, Left, Right }

    public enum NagiAction
    {
        None, Confirm, Back, GameMenu, Search, PreviousTab, NextTab, PreviousSection, NextSection, SortFilter, SwitchScreen,
        QuickMenu, JumpToFirst, LetterJump, MoveUp, MoveDown, MoveLeft, MoveRight
    }

    public static class ButtonGrammar
    {
        public const int HoldMs = 500;
        public const int FastRepeatMs = 50;

        public static NagiAction ActionFor(PadButton button)
        {
            switch (button)
            {
                case PadButton.A: return NagiAction.Confirm;
                case PadButton.B: return NagiAction.Back;
                case PadButton.X: return NagiAction.GameMenu;
                case PadButton.Y: return NagiAction.Search;
                case PadButton.LB: return NagiAction.PreviousTab;
                case PadButton.RB: return NagiAction.NextTab;
                case PadButton.LT: return NagiAction.PreviousSection;
                case PadButton.RT: return NagiAction.NextSection;
                case PadButton.Start: return NagiAction.SortFilter;
                case PadButton.View: return NagiAction.SwitchScreen;
                case PadButton.Guide: return NagiAction.QuickMenu;
                case PadButton.L3: return NagiAction.JumpToFirst;
                case PadButton.R3: return NagiAction.LetterJump;
                case PadButton.Up: return NagiAction.MoveUp;
                case PadButton.Down: return NagiAction.MoveDown;
                case PadButton.Left: return NagiAction.MoveLeft;
                case PadButton.Right: return NagiAction.MoveRight;
                default: return NagiAction.None;
            }
        }

        // A button with a hold action acts on release (a tap) or once held for HoldMs, never on press.
        public static NagiAction HoldActionFor(PadButton button) => button == PadButton.Start ? NagiAction.QuickMenu : NagiAction.None;

        public static bool Repeats(PadButton button) =>
            button == PadButton.Up || button == PadButton.Down || button == PadButton.Left || button == PadButton.Right;

        // Held directions repeat after 400 ms, every 100 ms, then every 50 ms once held for 600 ms.
        public static int RepeatsDue(double heldMs)
        {
            if (heldMs < 400) return 0;
            if (heldMs < 600) return 1 + (int)((heldMs - 400) / 100);
            return 3 + (int)((heldMs - 600) / FastRepeatMs);
        }

        public static PadButton FromController(ControllerInput input)
        {
            switch (input)
            {
                case ControllerInput.A: return PadButton.A;
                case ControllerInput.B: return PadButton.B;
                case ControllerInput.X: return PadButton.X;
                case ControllerInput.Y: return PadButton.Y;
                case ControllerInput.LeftShoulder: return PadButton.LB;
                case ControllerInput.RightShoulder: return PadButton.RB;
                case ControllerInput.TriggerLeft: return PadButton.LT;
                case ControllerInput.TriggerRight: return PadButton.RT;
                case ControllerInput.Start: return PadButton.Start;
                case ControllerInput.Back: return PadButton.View;
                case ControllerInput.Guide: return PadButton.Guide;
                case ControllerInput.LeftStick: return PadButton.L3;
                case ControllerInput.RightStick: return PadButton.R3;
                case ControllerInput.DPadUp:
                case ControllerInput.LeftStickUp: return PadButton.Up;
                case ControllerInput.DPadDown:
                case ControllerInput.LeftStickDown: return PadButton.Down;
                case ControllerInput.DPadLeft:
                case ControllerInput.LeftStickLeft: return PadButton.Left;
                case ControllerInput.DPadRight:
                case ControllerInput.LeftStickRight: return PadButton.Right;
                default: return PadButton.None;
            }
        }

        // While text is being written, keys that type stay text; only these still act as buttons.
        public static PadButton FromKeyWhileTyping(Key key, ModifierKeys modifiers)
        {
            switch (key)
            {
                case Key.Escape:
                case Key.Up:
                case Key.Down:
                case Key.Left:
                case Key.Right:
                case Key.PageUp:
                case Key.PageDown:
                case Key.Tab:
                case Key.Home:
                    return FromKey(key, modifiers);
                default:
                    return PadButton.None;
            }
        }

        // Keyboard keys reach every button; Ctrl and Alt combinations stay Windows' and Playnite's.
        public static PadButton FromKey(Key key, ModifierKeys modifiers)
        {
            if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0) return PadButton.None;
            var shift = (modifiers & ModifierKeys.Shift) != 0;
            switch (key)
            {
                case Key.Enter:
                case Key.Space: return PadButton.A;
                case Key.Escape:
                case Key.Back:
                case Key.BrowserBack: return PadButton.B;
                case Key.M:
                case Key.Apps: return PadButton.X;
                case Key.F:
                case Key.F3:
                case Key.BrowserSearch: return PadButton.Y;
                case Key.Q: return PadButton.LB;
                case Key.E: return PadButton.RB;
                case Key.PageUp: return PadButton.LT;
                case Key.PageDown: return PadButton.RT;
                case Key.Tab: return shift ? PadButton.None : PadButton.Start;
                case Key.V: return PadButton.View;
                case Key.G: return PadButton.Guide;
                case Key.Home: return PadButton.L3;
                case Key.J: return PadButton.R3;
                case Key.Up: return PadButton.Up;
                case Key.Down: return PadButton.Down;
                case Key.Left: return PadButton.Left;
                case Key.Right: return PadButton.Right;
                default: return PadButton.None;
            }
        }
    }
}
