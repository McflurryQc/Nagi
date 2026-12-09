using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    public sealed class WallpaperItem : Observable
    {
        private bool focused, loading, unavailable;
        private BitmapSource thumbnail;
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
        public bool IsLoading { get => loading; internal set => Set(ref loading, value); }
        public bool IsUnavailable { get => unavailable; internal set => Set(ref unavailable, value); }
        public BitmapSource Thumbnail { get => thumbnail; internal set => Set(ref thumbnail, value); }
        public ICommand Pick { get; internal set; }
        internal WallhavenPicture Online;
        internal string PreviewPath;
        internal bool Started;
        internal bool Choosing;
        internal WallpaperItem Replacement;
    }

    public sealed class WallpaperGroup
    {
        internal WallpaperGroup(string label, Palette palette = null) { Label = label; Palette = palette; }
        public string Label { get; }
        public ObservableCollection<WallpaperItem> Items { get; } = new ObservableCollection<WallpaperItem>();
        internal Palette Palette { get; }
        internal bool Started;
    }

    public sealed class WallpaperPicker
    {
        private readonly Wallhaven online;
        private readonly Action<WallpaperItem> preview;
        private readonly Action<string> use;
        private readonly Func<string, Task<string>> localPath;
        private int focusVersion;
        private string initial;
        private bool active = true;
        private WallpaperItem focused;
        private readonly List<WallpaperGroup> groups = new List<WallpaperGroup>();
        public IReadOnlyList<WallpaperGroup> Groups => groups;
        public string LoadingText => Words.Say("Downloading…");
        public string UnavailableText => Words.Say("Not available offline");
        internal WallpaperItem Focused => focused;
        internal event Action<bool> Changed;

        internal WallpaperPicker(IReadOnlyList<Palette> palettes, string applied, string selected,
            IList<WallpaperSource> own, IList<WallpaperSource> games, string folder, Wallhaven online,
            Action<WallpaperItem> preview, Action<string> use, Func<string, Task<string>> localPath = null)
        {
            this.online = online;
            this.preview = preview;
            this.use = use;
            this.localPath = localPath ?? Task.FromResult;
            var first = palettes.FirstOrDefault(p => p.Id == applied) ?? palettes.First();
            var current = AddPalette(first, true);
            var files = AddGroup(Words.Say("Your wallpapers"), own);
            Add(files, new WallpaperItem(Words.Say("Put pictures in Nagi's Wallpapers folder") + Environment.NewLine + folder));
            AddGroup(Words.Say("Your games"), games);
            foreach (var palette in palettes.Where(p => p != first)) AddPalette(palette, false);
            var selectedItem = groups.SelectMany(g => g.Items).FirstOrDefault(i => i.Key == selected);
            var owner = groups.FirstOrDefault(g => g.Palette != null && selected?.StartsWith("online:" + g.Palette.Id + ":") == true);
            initial = owner == null ? null : selected;
            Focus(selectedItem ?? (owner == null ? current.Items[0] : owner.Items.Last()), false);
        }

        private WallpaperGroup AddGroup(string label, IList<WallpaperSource> sources)
        {
            var group = new WallpaperGroup(label);
            groups.Add(group);
            foreach (var s in sources) Add(group, new WallpaperItem(s.Label, s.Key, s.Path));
            return group;
        }

        private WallpaperGroup AddPalette(Palette palette, bool backdrop)
        {
            var group = new WallpaperGroup(palette.Name, palette);
            groups.Add(group);
            if (backdrop) Add(group, new WallpaperItem(Words.Say("Palette's backdrop"), ""));
            Add(group, new WallpaperItem(LoadingText) { IsLoading = true });
            return group;
        }

        private void Add(WallpaperGroup group, WallpaperItem item)
        {
            group.Items.Add(item);
            item.Pick = new ActionCommand(() => { Focus(item); _ = Use(); });
        }

        internal async Task Visible(WallpaperGroup group)
        {
            if (!active || group.Palette == null || group.Started) return;
            group.Started = true;
            var placeholder = group.Items.Last();
            var pictures = await online.Search(group.Palette);
            if (!active) return;
            group.Items.Remove(placeholder);
            var prefix = "online:" + group.Palette.Id + ":";
            var available = pictures.ToList();
            foreach (var p in available)
                Add(group, new WallpaperItem(p.Label(group.Label), prefix + p.Id) { Online = p });
            if (focused == placeholder && initial?.StartsWith(prefix) == true && available.All(p => prefix + p.Id != initial))
            {
                var saved = online.Saved(group.Palette.Id, initial.Substring(prefix.Length));
                if (saved != null)
                {
                    var held = new WallpaperItem(saved.Label(group.Label), initial) { Online = saved };
                    var prior = group.Items.FirstOrDefault(i => i.Online?.Number == saved.Number);
                    Add(group, held);
                    if (prior != null)
                    {
                        var at = group.Items.IndexOf(prior);
                        group.Items.Remove(prior);
                        group.Items.Move(group.Items.IndexOf(held), at);
                        held.Replacement = prior;
                    }
                }
            }
            if (!group.Items.Any(i => i.Online != null)) Add(group, new WallpaperItem(UnavailableText) { IsUnavailable = true });
            if (focused == placeholder)
                Focus(group.Items.FirstOrDefault(i => initial != null && i.Key == initial) ??
                    group.Items.FirstOrDefault(i => i.Online != null) ?? group.Items[0]);
            Changed?.Invoke(false);
        }

        internal async Task Visible(WallpaperItem item)
        {
            if (!active || item.Started || item.Key == null || item.Key.Length == 0) return;
            item.Started = true;
            item.IsLoading = true;
            var path = item.Online == null ? await localPath(item.Path) : await online.FileFor(item.Key.Split(':')[1], item.Online, false);
            var thumbnail = await Task.Run(() => WallpaperPictures.Thumbnail(path));
            if (!active) return;
            item.PreviewPath = path;
            item.Thumbnail = thumbnail;
            item.IsLoading = false;
            item.IsUnavailable = thumbnail == null;
            if (thumbnail == null && item.Key.StartsWith("file:", StringComparison.Ordinal))
            {
                var group = groups.First(g => g.Items.Contains(item));
                group.Items.Remove(item);
                if (focused == item) Focus(group.Items.First());
                Changed?.Invoke(false);
            }
            else if (focused == item && thumbnail != null && (item.Online != null || item.Path != path)) preview(item);
        }

        private void Focus(WallpaperItem item, bool moved = true)
        {
            if (!active || item == null) return;
            if (focused != item)
            {
                focusVersion++;
                if (moved) initial = null;
            }
            if (focused != null)
            {
                focused.IsFocused = false;
                if (focused != item && focused.Replacement != null)
                {
                    var items = groups.First(g => g.Items.Contains(focused)).Items;
                    items[items.IndexOf(focused)] = focused.Replacement;
                }
            }
            focused = item;
            item.IsFocused = true;
            preview(item);
            Changed?.Invoke(true);
        }

        internal void Move(int dx, int dy)
        {
            var group = groups.FindIndex(g => g.Items.Contains(focused));
            if (group < 0) return;
            var items = groups[group].Items;
            var index = items.IndexOf(focused);
            var column = index % 2 + dx;
            if (column < 0 || column > 1) return;
            var rowStart = index - index % 2 + 2 * dy;
            if (rowStart < 0 || rowStart >= items.Count)
            {
                do { group += dy; } while (group >= 0 && group < groups.Count && groups[group].Items.Count == 0);
                if (group < 0 || group >= groups.Count) return;
                items = groups[group].Items;
                rowStart = dy > 0 ? 0 : (items.Count - 1) / 2 * 2;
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
                var path = item.Online == null ? await localPath(item.Path) : await online.FileFor(item.Key.Split(':')[1], item.Online, true);
                var width = await Task.Run(() => path == null ? 0 : WallpaperPictures.Width(path));
                item.Choosing = false;
                item.IsLoading = false;
                if (width == 0) item.IsUnavailable = true;
                if (!active || version != focusVersion || item.IsUnavailable) return;
            }
            use(item.Key);
        }

        internal void Close() { active = false; }
    }
}
