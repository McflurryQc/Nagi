using System;
using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    public sealed class FriendsLayout
    {
        private const int OnlineColumns = 5;
        private const int OfflineColumns = 6;
        private readonly List<List<Cell>> rows = new List<List<Cell>>();
        private readonly List<Cell> cells = new List<Cell>();

        private sealed class Cell
        {
            public Cell(int index, int row, int column, int span, int columns)
            {
                Index = index;
                Row = row;
                Start = (double)column / columns;
                End = (double)(column + span) / columns;
                Centre = (column + span / 2.0) / columns;
            }

            public int Index { get; }
            public int Row { get; }
            public double Start { get; }
            public double End { get; }
            public double Centre { get; }
        }

        public FriendsLayout(IEnumerable<int> onlineSpans, int offlineCount)
        {
            Pack(onlineSpans, OnlineColumns);
            Pack(Enumerable.Repeat(1, offlineCount), OfflineColumns);
        }

        private void Pack(IEnumerable<int> spans, int columns)
        {
            var column = columns;
            foreach (var span in spans)
            {
                if (column + span > columns)
                {
                    rows.Add(new List<Cell>());
                    column = 0;
                }

                var cell = new Cell(cells.Count, rows.Count - 1, column, span, columns);
                rows[cell.Row].Add(cell);
                cells.Add(cell);
                column += span;
            }
        }

        public int Step(int index, NagiAction action)
        {
            if (index < 0 || index >= cells.Count) return -1;
            var current = cells[index];
            switch (action)
            {
                case NagiAction.MoveLeft:
                    return index > 0 && cells[index - 1].Row == current.Row ? index - 1 : index;
                case NagiAction.MoveRight:
                    return index + 1 < cells.Count && cells[index + 1].Row == current.Row ? index + 1 : index;
                case NagiAction.MoveUp:
                    return current.Row == 0 ? -1 : Closest(rows[current.Row - 1], current.Centre);
                case NagiAction.MoveDown:
                    return current.Row + 1 == rows.Count ? index : Closest(rows[current.Row + 1], current.Centre);
                default:
                    return index;
            }
        }

        private static int Closest(List<Cell> row, double centre)
        {
            var covering = row.FirstOrDefault(cell => cell.Start <= centre && centre < cell.End);
            return (covering ?? row.OrderBy(cell => Math.Abs(cell.Centre - centre)).First()).Index;
        }
    }
}
