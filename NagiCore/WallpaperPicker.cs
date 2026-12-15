using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    public sealed class WallpaperItem : Observable
    {
        private bool focused, applied, loading, unavailable;
        private BitmapSource thumbnail;
        private string unavailableText;
        internal WallpaperItem(string label, string key = null, string path = null)
        {
            Label = label;
            Key = key;
            Path = path;
        }

        public string Label { get; }
        public string Key { get; }
        public string Path { get; }
        public bool IsFocused { get => focused; internal set => Set(ref focused, value); }
        public bool IsApplied { get => applied; internal set => Set(ref applied, value); }
        public bool IsLoading { get => loading; internal set => Set(ref loading, value); }
        public bool IsUnavailable { get => unavailable; internal set => Set(ref unavailable, value); }
        public BitmapSource Thumbnail { get => thumbnail; internal set => Set(ref thumbnail, value); }
        public ICommand Pick { get; internal set; }
        internal WallhavenPicture Online;
        internal string PreviewPath;
        internal bool Started;
        internal bool Choosing;
        public string UnavailableText { get => unavailableText; internal set => Set(ref unavailableText, value); }
    }

    public sealed class WallpaperGroup
    {
        internal WallpaperGroup(string label, Palette palette = null) { Label = label; Palette = palette; }
        public string Label { get; }
        public ObservableCollection<WallpaperItem> Items { get; } = new ObservableCollection<WallpaperItem>();
        internal Palette Palette { get; }
        internal bool Loaded;
    }

    public sealed class WallpaperPicker
    {
        private readonly Wallhaven online;
        private readonly Action<WallpaperItem> preview;
        private readonly Action<string> use;
        private readonly Func<string, Task<string>> localPath;
        private int focusVersion;
        private readonly Func<bool> networkAvailable;
        private bool active = true;
        private WallpaperItem focused;
        private WallpaperItem applied;
        private readonly List<WallpaperGroup> groups = new List<WallpaperGroup>();
        public IReadOnlyList<WallpaperGroup> Groups => groups;
        public string LoadingText => Words.Say("NagiCoreTextDownloading");
        internal bool AtRowEnd => focused != null && groups.Any(g => g.Items.Contains(focused) &&
            (g.Items.IndexOf(focused) % ThemesMoves.Columns == ThemesMoves.Columns - 1 || focused == g.Items.Last()));
        internal WallpaperItem Focused => focused;
        internal event Action<bool> Changed;
        internal event Action Clicked;

        internal WallpaperPicker(IReadOnlyList<Palette> palettes, string applied, string selected,
            IList<WallpaperSource> own, IList<WallpaperSource> games, Wallhaven online,
            Action<WallpaperItem> preview, Action<string> use, Func<string, Task<string>> localPath = null, Func<bool> networkAvailable = null)
        {
            this.online = online;
            this.networkAvailable = networkAvailable ?? NetworkInterface.GetIsNetworkAvailable;
            this.preview = preview;
            this.use = use;
            this.localPath = localPath ?? Task.FromResult;
            var first = palettes.FirstOrDefault(p => p.Id == applied) ?? palettes.First();
            var current = AddPalette(first);
            Add(current, new WallpaperItem(Words.Say("NagiCoreTextPlainBackdrop"), ""));
            Visible(current);
            var files = AddGroup(Words.Say("NagiCoreTextYourWallpapers"), own);
            Add(files, new WallpaperItem(Words.Say("NagiCoreTextPutPicturesInNagisWallpapersFolder")));
            AddGroup(Words.Say("NagiCoreTextYourGames"), games);
            foreach (var palette in palettes.Where(p => p != first))
            {
                var group = AddPalette(palette);
                if (selected?.StartsWith("online:" + palette.Id + ":", StringComparison.Ordinal) == true) Visible(group);
            }
            var selectedItem = groups.SelectMany(g => g.Items).FirstOrDefault(i => i.Key != null && i.Key == selected);
            Focus(selectedItem ?? current.Items[0]);
            if (selectedItem != null) MarkApplied();
        }

        private WallpaperGroup AddGroup(string label, IList<WallpaperSource> sources)
        {
            var group = new WallpaperGroup(label);
            groups.Add(group);
            foreach (var s in sources) Add(group, new WallpaperItem(s.Label, s.Key, s.Path));
            return group;
        }

        private WallpaperGroup AddPalette(Palette palette)
        {
            var group = new WallpaperGroup(palette.Name, palette);
            groups.Add(group);
            return group;
        }

        internal void Visible(WallpaperGroup group)
        {
            var palette = group.Palette;
            if (!active || palette == null || group.Loaded) return;
            group.Loaded = true;
            foreach (var picture in palette.Wallpapers)
                Add(group, new WallpaperItem(picture.Label(palette.Name), "online:" + palette.Id + ":" + picture.Id) { Online = picture });
            Changed?.Invoke(false);
        }

        private void Add(WallpaperGroup group, WallpaperItem item)
        {
            item.Pick = new ActionCommand(() =>
            {
                if (!active) return;
                Clicked?.Invoke();
                Focus(item);
                _ = Use();
            });
            group.Items.Add(item);
        }

        private void MarkUnavailable(WallpaperItem item)
        {
            item.UnavailableText = networkAvailable() ? Words.Say("NagiCoreTextNotAvailable") : Words.Say("NagiCoreTextNotAvailableOffline");
            item.IsUnavailable = true;
        }

        private Task<string> PathFor(WallpaperItem item, bool full)
        {
            if (item.Online == null) return localPath(item.Path);
            return online?.FileFor(item.Key.Split(':')[1], item.Online, full) ?? Task.FromResult<string>(null);
        }

        internal async Task Visible(WallpaperItem item)
        {
            if (!active || item.Started || item.Key == null || item.Key.Length == 0) return;
            item.Started = true;
            item.IsLoading = true;
            var path = await PathFor(item, false);
            var thumbnail = await Task.Run(() => WallpaperPictures.Thumbnail(path));
            if (!active) return;
            if (thumbnail != null && item.PreviewPath == null) item.PreviewPath = path;
            item.Thumbnail = thumbnail;
            item.IsLoading = item.Choosing;
            if (thumbnail == null && item.PreviewPath == null && !item.Choosing) MarkUnavailable(item);
            if (thumbnail == null && item.Key.StartsWith("file:", StringComparison.Ordinal))
            {
                var group = groups.First(g => g.Items.Contains(item));
                group.Items.Remove(item);
                if (focused == item) Focus(group.Items.First());
                Changed?.Invoke(false);
            }
            else if (focused == item && thumbnail != null && (item.Online != null || item.Path != path)) preview(item);
        }

        private void Focus(WallpaperItem item)
        {
            if (!active || item == null) return;
            if (focused != item) focusVersion++;
            if (focused != null) focused.IsFocused = false;
            focused = item;
            item.IsFocused = true;
            preview(item);
            Changed?.Invoke(true);
        }

        internal void GridFocus(bool value)
        {
            if (focused == null) return;
            focused.IsFocused = value;
            focusVersion++;
        }

        internal void MarkApplied()
        {
            if (applied != null) applied.IsApplied = false;
            applied = focused;
            applied.IsApplied = true;
        }

        internal void Move(int dx, int dy)
        {
            var group = groups.FindIndex(g => g.Items.Contains(focused));
            if (group < 0) return;
            var items = groups[group].Items;
            var index = items.IndexOf(focused);
            var column = index % ThemesMoves.Columns + dx;
            if (column < 0 || column >= ThemesMoves.Columns) return;
            var rowStart = index - index % ThemesMoves.Columns + ThemesMoves.Columns * dy;
            if (rowStart < 0 || rowStart >= items.Count)
            {
                do
                {
                    group += dy;
                    if (group < 0 || group >= groups.Count) return;
                    Visible(groups[group]);
                } while (groups[group].Items.Count == 0);
                items = groups[group].Items;
                rowStart = dy > 0 ? 0 : (items.Count - 1) / ThemesMoves.Columns * ThemesMoves.Columns;
            }
            var next = items[Math.Min(rowStart + column, items.Count - 1)];
            if (next != focused) Focus(next);
        }

        internal async Task Use()
        {
            var item = focused;
            if (!active || item?.Key == null || item.IsUnavailable || item.Choosing) return;
            if (item.Key.Length > 0)
            {
                var version = focusVersion;
                item.Choosing = true;
                item.IsLoading = true;
                var path = await PathFor(item, true);
                var width = await Task.Run(() => path == null ? 0 : WallpaperPictures.Width(path));
                item.Choosing = false;
                item.IsLoading = false;
                if (!active || version != focusVersion) return;
                if (width == 0)
                {
                    MarkUnavailable(item);
                    preview(item);
                    return;
                }
                item.PreviewPath = path;
                preview(item);
            }
            use(item.Key);
        }

        internal void Close() { active = false; }
    }
}
