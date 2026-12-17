using System.Windows.Input;

namespace Nagi.Core
{
    // A key that Nagi takes as a button can open a text entry; its own character arrives afterwards as text input.
    // The guard drops text until that key is let go, or until another key goes down.
    internal sealed class RoutedKeyGuard
    {
        private Key held = Key.None;

        public bool SwallowsText => held != Key.None;

        public void Seen(Key pressed, bool down)
        {
            if (down ? pressed != held : pressed == held) held = Key.None;
        }

        public void Routed(Key pressed) => held = pressed;
    }
}
