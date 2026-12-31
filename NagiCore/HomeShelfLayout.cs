using System;
using System.Windows;

namespace Nagi.Core
{
    public sealed class HomeShelfLayout
    {
        internal const double Gap = 24;
        internal double TileHeight => IsLeft ? 80 : IsGrid ? 216 : IsTop ? 240 : 276;
        internal const double Inset = 96;
        internal double RowStride => TileHeight + Gap;

        internal HomeShelfLayout(HomeLayout mode, bool square, double width = 1920)
        {
            Mode = mode;
            Square = square;
            var screenWidth = width > 2 * Inset ? width : 1920;
            var available = screenWidth - 2 * Inset;
            // Leave the right side of the grid for the existing title, badges and actions.
            if (IsLeft) Columns = 1;
            else if (IsGrid) Columns = Math.Max(1, (int)((Math.Min(696, available * 0.42) + Gap) / Stride));
            else Columns = (int)Math.Ceiling((available + Gap) / Stride);

            InfoMargin = IsGrid ? new Thickness(PanelWidth + 64, 120, Inset, 0)
                : IsLeft ? new Thickness(TileWidth + screenWidth * 0.07, 0, Inset, 0)
                : IsTop ? new Thickness(0, 120, 0, 0) : new Thickness(0, 0, 0, 40);
        }

        internal HomeLayout Mode { get; }
        public bool IsGrid => Mode == HomeLayout.VerticalGrid;
        public bool IsLeft => Mode == HomeLayout.LeftShelf;
        public bool IsVertical => IsGrid || IsLeft;
        public bool IsTop => Mode == HomeLayout.TopShelf;
        public bool Square { get; }
        internal double TileWidth => IsLeft ? 520 : Square ? TileHeight : TileHeight * 2 / 3;
        internal double Stride => TileWidth + Gap;
        internal int Columns { get; }
        private int Rows => IsLeft ? 6 : IsGrid ? 3 : 1;
        internal int Capacity => Columns * Rows;
        public double PanelWidth => IsVertical ? Columns * Stride : double.NaN;

        // Top shelf mirrors the frame vertically. The second row clears the chips, covers and focus ring.
        private const double TopArtGap = 480;
        public GridLength ArtGap => IsTop ? new GridLength(TopArtGap) : new GridLength(25, GridUnitType.Star);
        public GridLength ArtWidth => IsTop ? new GridLength((1080 - TopArtGap) * 16 / 9) : new GridLength(65, GridUnitType.Star);

        public int InfoRow => IsTop ? 2 : IsVertical ? 1 : 0;
        public int TabsRow => IsTop || IsVertical ? 0 : 1;
        public int CoversRow => TabsRow + 1;
        public double CoversHeight => Rows * RowStride - Gap + (IsLeft ? 96 : 0);
        public VerticalAlignment InfoAlignment => IsVertical ? VerticalAlignment.Center : VerticalAlignment.Bottom;
        public Thickness InfoMargin { get; }
        public VerticalAlignment Alignment => IsVertical ? VerticalAlignment.Center
            : IsTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        public Thickness ContentMargin => new Thickness(0, IsTop || IsVertical ? 140 : 0, 0, 32);

        internal int FirstVisible(int index, int count, int previous)
        {
            if (!IsVertical) return Math.Max(0, Math.Min(index - 1, count - Columns));
            if (count == 0) return 0;
            var row = index / Columns;
            var lastStart = Math.Max(0, (count - 1) / Columns + 1 - Rows);
            var first = IsLeft ? Math.Max(0, row - 2) : Math.Max(row - Rows + 1, Math.Min(row, previous / Columns));
            return Math.Min(lastStart, first) * Columns;
        }

        internal bool AtTop(int index, int count, bool actions) =>
            count == 0 || (actions ? !IsTop : IsTop || IsVertical && index < Columns);

        internal bool EnterActions(int index, int count, NagiAction move, InputKind kind)
        {
            if (kind != InputKind.Press || count == 0) return false;
            if (!IsVertical) return move == (IsTop ? NagiAction.MoveDown : NagiAction.MoveUp);
            return move == NagiAction.MoveRight && (index == count - 1 || (index + 1) % Columns == 0);
        }

        internal bool ReturnToCover(HomeAction action, NagiAction move, InputKind kind)
        {
            if (kind != InputKind.Press) return false;
            if (move == NagiAction.Back) return true;
            if (IsVertical) return action == HomeAction.Main && move == NagiAction.MoveLeft;
            return move == (IsTop ? NagiAction.MoveUp : NagiAction.MoveDown);
        }

        internal int Move(int index, int count, NagiAction move)
        {
            if (count == 0) return index;
            switch (move)
            {
                case NagiAction.MoveLeft:
                    return index > 0 && (!IsVertical || index % Columns != 0) ? index - 1 : index;
                case NagiAction.MoveRight:
                    return index + 1 < count && (!IsVertical || (index + 1) % Columns != 0) ? index + 1 : index;
                case NagiAction.MoveUp:
                    return IsVertical && index >= Columns ? index - Columns : index;
                case NagiAction.MoveDown:
                    return IsVertical && (index / Columns + 1) * Columns < count ? Math.Min(index + Columns, count - 1) : index;
                default:
                    return index;
            }
        }
    }
}
