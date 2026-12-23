using System.Windows;

namespace Nagi.Core
{
    internal static class DialogBackdrop
    {
        internal const string ShadeResource = "NagiScrimSoftBrush";
        internal const string NativeDimmerName = "BorderDim";

        internal static Window PageWindow(Window window)
        {
            if (window == null) return null;
            var owner = window.Owner;
            if (owner == null) return Application.Current?.MainWindow ?? window;
            while (owner.Owner != null) owner = owner.Owner;
            return owner;
        }
    }
}
