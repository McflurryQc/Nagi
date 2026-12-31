using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    public sealed class WallpaperEntry : Observable
    {
        private bool focused;
        private BitmapSource thumbnail;
        internal string Path { get; }
        public string Label { get; }
        public bool Folder { get; }
        public bool Video => !Folder && Path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
        public bool IsFocused { get => focused; internal set => Set(ref focused, value); }
        public BitmapSource Thumbnail { get => thumbnail; internal set => Set(ref thumbnail, value); }
        public ActionCommand Pick { get; internal set; }

        internal WallpaperEntry(string path, string label, bool folder = true)
        {
            Path = path;
            Label = label;
            Folder = folder;
        }
    }

    public sealed class WallpaperBrowser : Observable
    {
        private const int PageSize = 6;
        private readonly Stack<Tuple<string, int>> history = new Stack<Tuple<string, int>>();
        private readonly bool? video;
        private readonly Action<string, bool> select;
        private readonly Action exit;
        private readonly Func<WallpaperEntry[]> locations;
        private readonly CancellationToken lifetime;
        private WallpaperEntry[] entries = Array.Empty<WallpaperEntry>();
        private string folder;
        private int index, generation;
        private CancellationTokenSource reading;
        private bool loading;
        public string Title { get; }
        public string Location
        {
            get
            {
                if (folder == null) return Words.Say("NagiCoreTextWallpaperLocations");
                var path = video == null
                    ? string.Join("  ›  ", history.Reverse().Select(parent => Path.GetFileName(parent.Item1))
                        .Concat(new[] { Path.GetFileName(folder) }))
                    : folder;
                if (path.Length <= 54) return path;
                var tail = path.Substring(path.Length - 50);
                var start = tail.IndexOf(Path.DirectorySeparatorChar);
                return "…" + (start < 0 ? tail : tail.Substring(start));
            }
        }
        public string Status { get; private set; }
        public string Counter => entries.Length == 0 ? "" : $"{index + 1} / {entries.Length}";
        public string BackLabel => Words.Say("NagiCoreTextBack");
        public WallpaperEntry[] Rows { get; private set; } = Array.Empty<WallpaperEntry>();
        public ActionCommand Previous { get; }
        public ActionCommand Next { get; }
        public ActionCommand Back { get; }
        public bool HasPages => entries.Length > PageSize;
        public bool BackFocused => !loading && entries.Length == 0;
        internal event Action FolderChanged;

        internal WallpaperBrowser(bool? video, Func<WallpaperEntry[]> locations, CancellationToken lifetime,
            Action<string, bool> select, Action exit)
        {
            this.video = video;
            this.locations = locations ?? Locations;
            this.lifetime = lifetime;
            this.select = select;
            this.exit = exit;
            Title = Words.Say(video == null ? "NagiCoreTextYourWallpapers" :
                video.Value ? "NagiCoreTextAddLiveWallpaper" : "NagiCoreTextAddPicture");
            Previous = new ActionCommand(() => Move(-PageSize));
            Next = new ActionCommand(() => Move(PageSize));
            Back = new ActionCommand(GoBack);
        }

        private static WallpaperEntry[] Locations()
        {
            var result = new List<WallpaperEntry>();
            void Add(string path, string key)
            {
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                    result.Add(new WallpaperEntry(path, Words.Say(key)));
            }
            Add(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "NagiCoreTextWallpaperPictures");
            Add(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "NagiCoreTextWallpaperVideos");
            Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), "NagiCoreTextWallpaperDownloads");
            Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "NagiCoreTextDesktop");
            foreach (var drive in Directory.GetLogicalDrives()) result.Add(new WallpaperEntry(drive, drive));
            return result.ToArray();
        }

        private WallpaperEntry[] List(string path, CancellationToken token)
        {
            if (path == null) return locations();
            var result = new List<WallpaperEntry>();
            foreach (var file in new DirectoryInfo(path).EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                if ((file.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                var directory = file is DirectoryInfo;
                if (directory || WallpaperSources.Accepts(file.Extension, video))
                    result.Add(new WallpaperEntry(file.FullName, file.Name, directory));
            }
            return result.OrderByDescending(row => row.Folder).ThenBy(row => row.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        internal async Task Open(string path, int position = 0)
        {
            var version = ++generation;
            reading?.Cancel();
            folder = path;
            loading = true;
            entries = Array.Empty<WallpaperEntry>();
            index = 0;
            Status = Words.Say("NagiCoreTextLoading");
            using (var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime))
            {
                reading = request;
                try
                {
                    var listing = Task.Run(() => List(path, request.Token), request.Token);
                    // Avoid shrinking the card to its loading state between fast local folders.
                    if (await Task.WhenAny(listing, Task.Delay(120)) != listing &&
                        version == generation && !lifetime.IsCancellationRequested)
                        Render();
                    var files = await listing;
                    if (version != generation || lifetime.IsCancellationRequested) return;
                    entries = files;
                    index = Math.Max(0, Math.Min(position, files.Length - 1));
                    Status = entries.Length == 0 ? Words.Say("NagiCoreTextWallpaperEmpty") : null;
                }
                catch (OperationCanceledException) { return; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                    e is System.Security.SecurityException || e is ArgumentException || e is NotSupportedException)
                {
                    if (version != generation) return;
                    Status = Words.Say("NagiCoreTextWallpaperFolderUnavailable");
                }
                finally { if (reading == request) reading = null; }
            }
            loading = false;
            Render();
            FolderChanged?.Invoke();
        }

        private void Render()
        {
            foreach (var previous in Rows)
            {
                previous.Thumbnail = null;
                previous.Pick = null;
            }
            var page = Rows = entries.Skip(index / PageSize * PageSize).Take(PageSize).ToArray();
            foreach (var row in page)
            {
                row.IsFocused = row == entries[index];
                row.Pick = new ActionCommand(() =>
                {
                    if (loading || Rows != page || lifetime.IsCancellationRequested) return;
                    if (row.Folder)
                    {
                        history.Push(Tuple.Create(folder, Array.IndexOf(entries, row)));
                        _ = Open(row.Path);
                    }
                    else select(row.Path, row.Video);
                });
            }
            Notify(nameof(Location));
            Notify(nameof(Rows));
            Notify(nameof(Status));
            Notify(nameof(Counter));
            Notify(nameof(HasPages));
            Notify(nameof(BackFocused));
            _ = Thumbnails(page);
        }

        private async Task Thumbnails(WallpaperEntry[] page)
        {
            foreach (var row in page)
            {
                if (loading || Rows != page || lifetime.IsCancellationRequested) return;
                if (row.Folder || row.Video || row.Thumbnail != null) continue;
                var image = await Task.Run(() => WallpaperPictures.Thumbnail(row.Path));
                if (Rows == page && !lifetime.IsCancellationRequested) row.Thumbnail = image;
            }
        }

        private void GoBack()
        {
            reading?.Cancel();
            if (history.Count == 0) { generation++; exit(); return; }
            var parent = history.Pop();
            _ = Open(parent.Item1, parent.Item2);
        }

        private void Move(int delta)
        {
            if (entries.Length == 0 || (!HasPages && Math.Abs(delta) == PageSize)) return;
            var old = index;
            index = Math.Max(0, Math.Min(entries.Length - 1, index + delta));
            if (old == index) return;
            entries[old].IsFocused = false;
            if (old / PageSize != index / PageSize) Render();
            else
            {
                entries[index].IsFocused = true;
                Notify(nameof(Counter));
            }
        }

        internal void Handle(NagiAction action, bool press)
        {
            if (action == NagiAction.Back && press) GoBack();
            else if (action == NagiAction.Confirm && press && !loading)
            {
                if (entries.Length > 0) entries[index].Pick.Execute(null);
                else GoBack();
            }
            else if (action == NagiAction.MoveUp) Move(-1);
            else if (action == NagiAction.MoveDown) Move(1);
            else if (action == NagiAction.MoveLeft) Move(-PageSize);
            else if (action == NagiAction.MoveRight) Move(PageSize);
        }
    }
}
