using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Nagi.Core
{
    internal sealed class MouseFeedback
    {
        internal const string Key = "NagiMouseActive";
        private const double MoveSlack = 3;
        private readonly ResourceDictionary resources;
        private Point pointerAt;
        private bool suppressed;
        private bool cursorHidden;

        internal MouseFeedback(ResourceDictionary resources, Point pointerAt)
        {
            this.resources = resources;
            this.pointerAt = pointerAt;
        }

        internal void Navigate(Point position, bool controller)
        {
            if (controller && !cursorHidden)
            {
                cursorHidden = true;
                Mouse.OverrideCursor = Cursors.None;
            }
            if (suppressed) return;
            suppressed = true;
            pointerAt = position;
            if (resources != null) resources[Key] = false;

            // Disabling ToolTipService prevents the next popup, but an open one has its own presentation source.
            foreach (PresentationSource source in PresentationSource.CurrentSources)
            {
                if (!source.CheckAccess() || source.RootVisual == null || source.RootVisual is Window) continue;
                foreach (var tip in VisualTree.Descendants(source.RootVisual).OfType<ToolTip>().ToList())
                    tip.IsOpen = false;
            }
        }

        internal bool Observe(Point position, bool clickOrScroll)
        {
            if (!clickOrScroll && Math.Abs(position.X - pointerAt.X) <= MoveSlack &&
                Math.Abs(position.Y - pointerAt.Y) <= MoveSlack) return false;

            pointerAt = position;
            Restore();
            return true;
        }

        internal void Restore()
        {
            if (!suppressed) return;
            suppressed = false;
            if (resources != null) resources.Remove(Key);
            if (cursorHidden && Mouse.OverrideCursor == Cursors.None) Mouse.OverrideCursor = null;
            cursorHidden = false;
        }
    }
}
