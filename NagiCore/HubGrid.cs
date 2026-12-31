using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Nagi.Core
{
    internal static class HubGrid
    {
        public static Rect[] Pack(IList<HubSlot> items, double width = 1728, double gap = 22)
        {
            var scale = width / 1728;
            gap *= scale;
            var cells = new Rect[items.Count];
            double y = 0;
            for (int i = 0; i < items.Count;)
            {
                int start = i, columns = 0;
                double height = 0;
                while (i < items.Count)
                {
                    var size = items[i].Size;
                    int span = size == CoverSize.Large ? 2 : 1;
                    if (columns + span > 3) break;
                    height = Math.Max(height, size == CoverSize.Large ? 290 : size == CoverSize.Small ? 180 : 222);
                    columns += span;
                    i++;
                }

                double x = 0;
                height *= scale;
                for (int j = start; j < i; j++)
                {
                    int span = items[j].Size == CoverSize.Large ? 2 : 1;
                    double w = j == i - 1 ? width - x :
                        (width + gap) * span / (i == items.Count ? columns : 3) - gap;
                    cells[j] = new Rect(x, y, w, height);
                    x += w + gap;
                }
                y += height + gap;
            }
            return cells;
        }

        public static int Restore(List<HubSlot> slots, Widget id, int index)
        {
            var found = slots.FindIndex(slot => slot.Id == id);
            return found >= 0 ? found : Math.Max(0, Math.Min(index, slots.Count - 1));
        }

        public static int Neighbor(Rect[] cells, int index, PadButton direction)
        {
            if (index < 0 || index >= cells.Length) return index;
            var current = cells[index];
            var best = index;
            var distance = double.MaxValue;
            for (int i = 0; i < cells.Length; i++)
            {
                var next = cells[i];
                var dx = Math.Abs(next.Left + next.Width / 2 - current.Left - current.Width / 2);
                double score;
                if (direction == PadButton.Left && next.Top == current.Top && next.Right <= current.Left)
                    score = current.Left - next.Right;
                else if (direction == PadButton.Right && next.Top == current.Top && next.Left >= current.Right)
                    score = next.Left - current.Right;
                else if ((direction == PadButton.Up && next.Bottom <= current.Top) ||
                         (direction == PadButton.Down && next.Top >= current.Bottom))
                    score = Math.Abs(next.Top - current.Top) * 10000 + dx;
                else continue;
                if (score < distance) { best = i; distance = score; }
            }
            return best;
        }

        public static int Swap(List<HubSlot> slots, int at, PadButton direction, bool preview)
        {
            var cells = Pack(slots);
            int target = Neighbor(cells, at, direction);
            if (at == target) return at;
            var lifted = slots[at];
            slots[at] = slots[target];
            slots[target] = lifted;
            var before = cells[at];
            var after = Pack(slots)[target];
            var legal = direction == PadButton.Left ? after.Left < before.Left && before.Top == after.Top :
                direction == PadButton.Right ? after.Left > before.Left && before.Top == after.Top :
                direction == PadButton.Up ? after.Top < before.Top : after.Top > before.Top;
            if (preview || !legal)
            {
                slots[target] = slots[at];
                slots[at] = lifted;
            }
            return legal ? target : at;
        }
    }
}
