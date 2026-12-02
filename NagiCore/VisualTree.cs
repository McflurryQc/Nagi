using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Nagi.Core
{
    internal static class VisualTree
    {
        public static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            var queue = new Queue<DependencyObject>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                yield return node;
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
            }
        }

        public static IEnumerable<DependencyObject> InAllWindows() =>
            Application.Current.Windows.Cast<Window>().SelectMany(Descendants);

        public static T Named<T>(DependencyObject root, string name) where T : FrameworkElement =>
            Descendants(root).OfType<T>().FirstOrDefault(e => e.Name == name);

        public static bool IsInside(DependencyObject ancestor, DependencyObject node)
        {
            for (var at = node; at != null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            {
                if (ReferenceEquals(at, ancestor)) return true;
            }

            return false;
        }
    }
}
