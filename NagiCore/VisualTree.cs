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
    }
}
