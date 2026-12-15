using System;
using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    public sealed class FriendsLayout
    {
        private const int PlayingColumns = 3;
        private const int OnlineColumns = 5;
        private const int OfflineColumns = 6;
        private const double OnlineGap = 24;
        private const double OfflineGap = 16;
        private readonly List<List<Cell>> rows = new List<List<Cell>>();
        private readonly List<Cell> cells = new List<Cell>();

        private sealed class Cell
        {
            public Cell(int index, int row, int column, int columns)
            {
                Index = index;
                Row = row;
                Start = (double)column / columns;
                End = (double)(column + 1) / columns;
                Centre = (column + 0.5) / columns;
            }

            public int Index { get; }
            public int Row { get; }
            public double Start { get; }
            public double End { get; }
            public double Centre { get; }
        }

        public FriendsLayout(int playingCount, int onlineCount, int offlineCount)
        {
            Pack(playingCount, PlayingColumns);
            Pack(onlineCount, OnlineColumns);
            Pack(offlineCount, OfflineColumns);
        }

        internal static double PlayingWidth(double width) => TileWidth(width, PlayingColumns, OnlineGap);
        internal static double OnlineWidth(double width) => TileWidth(width, OnlineColumns, OnlineGap);
        internal static double OfflineWidth(double width) => TileWidth(width, OfflineColumns, OfflineGap);

        private static double TileWidth(double width, int columns, double gap)
        {
            // The WrapPanel includes a trailing gap. Round the column down so a row fits even with layout rounding.
            var column = Math.Floor((width + gap) / columns);
            return Math.Max(0, column - gap);
        }

        private void Pack(int count, int columns)
        {
            for (var i = 0; i < count; i++)
            {
                var column = i % columns;
                if (column == 0) rows.Add(new List<Cell>());

                var cell = new Cell(cells.Count, rows.Count - 1, column, columns);
                rows[cell.Row].Add(cell);
                cells.Add(cell);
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
