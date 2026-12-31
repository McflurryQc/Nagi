using System;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace Nagi.Core
{
    // Playnite's fullscreen view blurs and darkens the theme's main background by its own Visuals settings and applies them
    // again whenever they change. Library's art takes Nagi's game art blur instead, drawn as Home and the game page draw it.
    internal static class PlayniteArtEffects
    {
        internal const string LibraryArtHolder = "NagiLibraryArtZoom";
        private static readonly ConditionalWeakTable<FrameworkElement, object> Cleared = new ConditionalWeakTable<FrameworkElement, object>();
        private static bool warned;

        internal static void Clear(FrameworkElement fade)
        {
            if (!(VisualTreeHelper.GetParent(fade) is FrameworkElement holder) || holder.Name != LibraryArtHolder) return;
            if (Cleared.TryGetValue(fade, out _)) return;
            var blur = Property(fade, "IsBlurEnabledProperty");
            var darkening = Property(fade, "ImageDarkeningBrushProperty");
            if (blur == null || darkening == null)
            {
                if (!warned) NagiLog.Info("Art: FadeImage blur or darkening not found; Library keeps Playnite's background effects");
                warned = true;
            }
            Cleared.Add(fade, null);
            Keep(fade, blur, false);
            Keep(fade, darkening, null);
        }

        private static DependencyProperty Property(FrameworkElement fade, string name) =>
            fade.GetType().GetField(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null) as DependencyProperty;

        private static void Keep(FrameworkElement fade, DependencyProperty property, object value)
        {
            if (property == null) return;
            void Reset()
            {
                if (!Equals(fade.GetValue(property), value)) fade.SetValue(property, value);
            }

            // Property descriptors keep their targets alive until the same handler is removed.
            var descriptor = DependencyPropertyDescriptor.FromProperty(property, fade.GetType());
            EventHandler changed = (s, e) => Reset();
            var watching = false;
            void Watch()
            {
                if (watching) return;
                descriptor?.AddValueChanged(fade, changed);
                watching = true;
                Reset();
            }

            fade.Loaded += (s, e) => Watch();
            fade.Unloaded += (s, e) =>
            {
                if (!watching) return;
                descriptor?.RemoveValueChanged(fade, changed);
                watching = false;
            };
            if (fade.IsLoaded) Watch();
            else Reset();
        }
    }
}
