using System;
using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    internal sealed class GalleryFile
    {
        public CaptureGame Game { get; }
        public Capture Media { get; }
        public bool Steam { get; }
        public GalleryFile(CaptureGame game, Capture media, bool steam)
        {
            Game = game;
            Media = media;
            Steam = steam;
        }
    }

    // The viewer only needs the current entry, even in a library with thousands of files.
    internal sealed class GalleryItems : IReadOnlyList<CaptureItem>
    {
        private readonly IReadOnlyList<GalleryFile> files;
        private readonly DateTime today;
        private int current = -1;
        private CaptureItem item;

        public GalleryItems(IReadOnlyList<GalleryFile> files, DateTime today)
        {
            this.files = files;
            this.today = today;
        }

        public int Count => files.Count;
        public CaptureItem this[int index]
        {
            get
            {
                if (current == index) return item;
                var file = files[index];
                current = index;
                return item = new CaptureItem(file.Media, today) { OwnerName = file.Game.Name };
            }
        }

        public IEnumerator<CaptureItem> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    internal sealed class GalleryModel
    {
        public const int Columns = 4;
        public const int PageRows = 2;
        public const int BufferedRows = PageRows + 1;
        private readonly List<int> rows = new List<int>();
        private List<GalleryFile> source = new List<GalleryFile>();
        public List<GalleryFile> Files { get; private set; } = new List<GalleryFile>();
        public List<CaptureGame> Games { get; private set; } = new List<CaptureGame>();
        public Guid? Game { get; private set; }
        public int Type { get; private set; }
        public bool Oldest { get; private set; }
        public int Index { get; private set; }
        public int FirstRow { get; private set; }
        public int RowCount => rows.Count;
        public GalleryFile Current => Files.Count == 0 ? null : Files[Index];
        public bool Filtered => Game.HasValue || Type != 0;
        public int Start(int row) => row >= rows.Count ? Files.Count : rows[row];
        public bool Heading(int row) => row == 0 || Files[Start(row)].Media.Taken.Date != Files[Start(row) - 1].Media.Taken.Date;

        public void Replace(List<GalleryFile> files)
        {
            source = files;
            Games = files.Select(f => f.Game).GroupBy(g => g.Id).Select(g => g.First())
                .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (!Games.Any(g => g.Id == Game)) Game = null;
            Filter(Type, Game, Oldest);
        }

        public void Filter(int type, Guid? game, bool oldest)
        {
            var path = Current?.Media.Path;
            Type = type;
            Game = game;
            Oldest = oldest;
            var selected = source.Where(f => (!game.HasValue || game == f.Game.Id) &&
                (type == 0 || f.Media.IsClip == (type == 2)));
            Files = (oldest ? selected.OrderBy(f => f.Media.Taken) : selected.OrderByDescending(f => f.Media.Taken))
                .ThenBy(f => f.Media.Path, StringComparer.OrdinalIgnoreCase).ToList();
            rows.Clear();
            for (int i = 0; i < Files.Count; i++)
                if (i == 0 || i - rows[rows.Count - 1] == Columns || Files[i].Media.Taken.Date != Files[i - 1].Media.Taken.Date)
                    rows.Add(i);
            int found = Files.FindIndex(f => string.Equals(path, f.Media.Path, StringComparison.OrdinalIgnoreCase));
            Select(found < 0 ? Index : found);
        }

        private int Row
        {
            get
            {
                var value = rows.BinarySearch(Index);
                return value < 0 ? ~value - 1 : value;
            }
        }

        public void Select(int index)
        {
            Index = Math.Max(0, Math.Min(index, Files.Count - 1));
            FirstRow = Math.Max(0, Math.Min(Math.Min(FirstRow, rows.Count - PageRows), Row));
            if (Row >= FirstRow + PageRows) FirstRow = Row - PageRows + 1;
        }

        public bool Move(int dx, int dy)
        {
            if (Current == null) return dy >= 0;
            var row = Row;
            var next = row + dy;
            if (next < 0) return false;
            if (next < rows.Count)
                Select(Math.Max(Start(next), Math.Min(Start(next + 1) - 1, Start(next) + Index - Start(row) + dx)));
            return true;
        }
    }
}
