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

        internal bool Custom => Key != null && (Key.StartsWith("file:", StringComparison.Ordinal) || Key.StartsWith("live:", StringComparison.Ordinal));
        internal WallpaperClip Clip { get; set; }
        public string Duration => Clip == null ? null : $"{Clip.Seconds / 60}:{Clip.Seconds % 60:00}";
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
        internal string ValidatedVersion;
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
        private readonly ObservableCollection<WallpaperGroup> groups = new ObservableCollection<WallpaperGroup>();
        private WallpaperGroup live;
        private readonly WallpaperGroup files;
        internal event Action AddRequested;
        internal Func<WallpaperClip, bool> CanUseClip { get; set; }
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
            files = AddGroup(Words.Say("NagiCoreTextYourWallpapers"), own);
            Add(files, new WallpaperItem(Words.Say("NagiCoreTextAddWallpaper")));
            AddGroup(Words.Say("NagiCoreTextYourGames"), games);
            foreach (var palette in palettes.Where(p => p != first))
            {
                var group = AddPalette(palette);
                if (selected?.StartsWith("online:" + palette.Id + ":", StringComparison.Ordinal) == true) Visible(group);
            }
            var selectedItem = groups.SelectMany(g => g.Items).FirstOrDefault(i => i.Key != null && i.Key == selected);
            var waitingForClip = selected?.StartsWith("live:", StringComparison.Ordinal) == true;
            Focus(selectedItem ?? current.Items[0], !waitingForClip);
            if (selectedItem != null) MarkApplied();
        }

        internal void AddClip(WallpaperClip clip, string selected)
        {
            if (!active || clip?.Source == null) return;
            if (live == null)
            {
                live = new WallpaperGroup(Words.Say("NagiCoreTextLiveWallpapers"));
                groups.Insert(1, live);
            }
            var source = clip.Source;
            if (Find(live, source.Key) != null) return;
            var item = new WallpaperItem(source.Label, source.Key, clip.Poster) { Clip = clip, PreviewPath = clip.Poster };
            Add(live, item);
            if (selected == item.Key && (applied == null || applied.Key == selected))
            {
                if (focusVersion == 1 && focused.IsFocused) Focus(item);
                applied = item;
                item.IsApplied = true;
            }
            Changed?.Invoke(true);
        }

        private static WallpaperItem Find(WallpaperGroup group, string key) =>
            group.Items.FirstOrDefault(i => string.Equals(i.Key, key, StringComparison.OrdinalIgnoreCase));

        internal void Imported(WallpaperImport result)
        {
            if (!active) return;
            var source = result.Source;
            if (result.Clip != null) AddClip(result.Clip, null);
            var item = Find(result.Clip == null ? files : live, source.Key);
            if (item == null)
            {
                item = new WallpaperItem(source.Label, source.Key, source.Path);
                Add(files, item, files.Items.Count - 1);
            }
            item.ValidatedVersion = result.Version;
            item.Thumbnail = result.Thumbnail;
            item.PreviewPath = item.Path;
            item.Started = true;
            item.IsLoading = false;
            item.IsUnavailable = false;
            Focus(item);
        }

        internal void Removed(WallpaperItem item)
        {
            var group = item.Clip == null ? files : live;
            var index = group.Items.IndexOf(item);
            if (index < 0) return;
            group.Items.RemoveAt(index);
            if (group == live && group.Items.Count == 0)
            {
                groups.Remove(live);
                live = null;
            }
            if (item == applied)
            {
                applied = groups[0].Items[0];
                applied.IsApplied = true;
            }
            var next = group.Items.Count == 0 ? files.Items[0] : group.Items[Math.Min(index, group.Items.Count - 1)];
            Focus(next);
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

        private void Add(WallpaperGroup group, WallpaperItem item, int? index = null)
        {
            item.Pick = new ActionCommand(() =>
            {
                if (!active) return;
                Clicked?.Invoke();
                Focus(item);
                _ = Use();
            });
            group.Items.Insert(index ?? group.Items.Count, item);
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
            if (!active || item.ValidatedVersion != null) return;
            if (thumbnail != null && item.PreviewPath == null) item.PreviewPath = path;
            item.Thumbnail = thumbnail;
            item.IsLoading = item.Choosing;
            if (thumbnail == null && item.PreviewPath == null && !item.Choosing) MarkUnavailable(item);
            if (thumbnail == null && item.Key.StartsWith("file:", StringComparison.Ordinal))
            {
                var group = groups.FirstOrDefault(g => g.Items.Contains(item));
                if (group == null) return;
                group.Items.Remove(item);
                if (focused == item) Focus(group.Items.First());
                Changed?.Invoke(false);
            }
            else if (focused == item && thumbnail != null && (item.Online != null || item.Path != path)) preview(item);
        }

        internal void FinishClipScan()
        {
            if (active && applied == null && focusVersion == 1 && focused.Key == "") preview(focused);
        }

        private void Focus(WallpaperItem item, bool show = true)
        {
            if (!active || item == null) return;
            if (focused != item) focusVersion++;
            if (focused != null) focused.IsFocused = false;
            focused = item;
            item.IsFocused = true;
            if (show) preview(item);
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
            var group = groups.IndexOf(groups.FirstOrDefault(g => g.Items.Contains(focused)));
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
            if (!active || item == null || item.IsUnavailable || item.Choosing) return;
            if (item.Key == null)
            {
                AddRequested?.Invoke();
                return;
            }
            if (item.Key.Length > 0)
            {
                // An imported tile already has a decoded image. Commit it before a following Back can close the picker.
                if (item.ValidatedVersion != null && item.ValidatedVersion == WallpaperClips.Version(item.Clip?.Source.Path ?? item.Path)
                    && (item.Clip == null || item.Clip.Available && CanUseClip?.Invoke(item.Clip) != false))
                {
                    use(item.Key);
                    return;
                }
                var version = focusVersion;
                item.Choosing = true;
                item.IsLoading = true;
                var path = await PathFor(item, true);
                var width = await Task.Run(() => path == null ? 0 : WallpaperPictures.Width(path));
                item.Choosing = false;
                item.IsLoading = false;
                if (!active || version != focusVersion) return;
                if (item.Clip != null && (!item.Clip.Available || CanUseClip?.Invoke(item.Clip) == false))
                {
                    item.UnavailableText = Words.Say("NagiCoreTextNotAvailable");
                    item.IsUnavailable = true;
                    preview(item);
                    return;
                }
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
