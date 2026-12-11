using System;
using System.Windows.Input;

namespace Nagi.Core
{
    internal static class InputPrompts
    {
        internal static ButtonStyle? Effective(ButtonStyle preference, ButtonStyle? latest) =>
            preference == ButtonStyle.Automatic ? latest : preference;

        internal static ButtonStyle ControllerStyle(string name, string path)
        {
            if (Has(path, "vid_054c") || Has(name, "dualsense") || Has(name, "dualshock") ||
                Has(name, "playstation") || Has(name, "ps3 controller") || Has(name, "ps4 controller") ||
                Has(name, "ps5 controller"))
                return ButtonStyle.PlayStation;

            if (Has(path, "vid_057e") || Has(name, "nintendo") || Has(name, "switch") || Has(name, "joy-con"))
                return ButtonStyle.Nintendo;

            return ButtonStyle.Xbox;
        }

        private static bool Has(string value, string part) =>
            value?.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;

        internal static Key PlayniteKeyCopy(PadButton button)
        {
            switch (button)
            {
                case PadButton.Up: return Key.Up;
                case PadButton.Down: return Key.Down;
                case PadButton.Left: return Key.Left;
                case PadButton.Right: return Key.Right;
                case PadButton.LT: return Key.PageUp;
                case PadButton.RT: return Key.PageDown;
                case PadButton.A:
                case PadButton.B: return Key.Enter;
                default: return Key.None;
            }
        }
    }
}
