using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    public sealed class CaptureItem : Observable
    {
        private ImageSource picture;
        private bool isFocused;
        private string lengthText;

        public CaptureItem(Capture capture, DateTime today)
        {
            Capture = capture;
            DateText = CaptureText.Date(capture.Taken, today);
            TimeText = capture.Taken.ToString("t", Words.Culture);
        }

        public Capture Capture { get; }
        public bool IsClip => Capture.IsClip;
        public string DateText { get; }
        public string TimeText { get; }
        public bool Requested { get; set; }
        public ImageSource Picture { get => picture; set { Set(ref picture, value); Notify(nameof(HasPicture)); } }
        public bool HasPicture => picture != null;
        public bool IsFocused { get => isFocused; set => Set(ref isFocused, value); }

        public string LengthText
        {
            get => lengthText;
            set
            {
                Set(ref lengthText, value);
                Notify(nameof(KindText));
            }
        }

        // Under a timeline row: "Screenshot", or "Clip · 0:42".
        public string KindText => !IsClip ? Words.Say("NagiCoreTextScreenshot") : lengthText == null ? Words.Say("NagiCoreTextClip") : Words.Say("NagiCoreTextClip") + " · " + lengthText;
    }

    public static class CaptureText
    {
        public static string Date(DateTime taken, DateTime today) => GameTimeline.Title(taken, today) + " · " + taken.ToString("t", Words.Culture);

        public static string Length(TimeSpan length) =>
            length.TotalHours >= 1 ? $"{(int)length.TotalHours}:{length.Minutes:00}:{length.Seconds:00}" : $"{(int)length.TotalMinutes}:{length.Seconds:00}";

        public static string Count(int count) => Words.Count(count, "NagiCoreText0Capture", "NagiCoreText0Captures");
    }

    // The arrows in a grid filled row by row. Null: Up from the first row, which leaves the grid.
    public static class CaptureGrid
    {
        public static int? Move(int index, int count, int columns, NagiAction action)
        {
            if (count == 0) return null;
            var column = index % columns;
            switch (action)
            {
                case NagiAction.MoveUp:
                    return index < columns ? (int?)null : index - columns;
                case NagiAction.MoveDown:
                    if (index + columns < count) return index + columns;
                    return index / columns < (count - 1) / columns ? count - 1 : index;
                case NagiAction.MoveLeft:
                    return column > 0 ? index - 1 : index;
                case NagiAction.MoveRight:
                    return column < columns - 1 && index + 1 < count ? index + 1 : index;
                default:
                    return index;
            }
        }
    }

    public sealed class CaptureViewerModel : Observable
    {
        private IReadOnlyList<CaptureItem> items = new CaptureItem[0];
        private int index;
        private bool isOpen;
        private ImageSource picture;
        private bool failed;

        public bool IsOpen { get => isOpen; private set => Set(ref isOpen, value); }
        public string GameName { get; private set; }
        public CaptureItem Shown => index < items.Count ? items[index] : null;
        public int Index => index;
        public string CountText => items.Count > 0 ? (index + 1) + " / " + items.Count : null;
        public ImageSource Picture { get => picture; set => Set(ref picture, value); }
        public bool Failed { get => failed; set { Set(ref failed, value); Notify(nameof(FailedText)); } }
        public string FailedText => failed ? Words.Say("NagiCoreTextThisCaptureCantBeShown") : null;

        internal void Open(IReadOnlyList<CaptureItem> shown, int at, string gameName)
        {
            items = shown;
            GameName = gameName;
            Notify(nameof(GameName));
            IsOpen = true;
            Show(at);
        }

        internal bool Step(int by)
        {
            var next = Math.Max(0, Math.Min(items.Count - 1, index + by));
            if (next == index) return false;
            Show(next);
            return true;
        }

        internal void Close()
        {
            IsOpen = false;
            Picture = null;
            Failed = false;
        }

        private void Show(int at)
        {
            index = at;
            Picture = Shown?.Picture;
            Failed = false;
            Notify(nameof(Shown));
            Notify(nameof(Index));
            Notify(nameof(CountText));
        }
    }

    // A capture over the whole page, from the Captures tab or a timeline day: Left/Right through the ones it was opened
    // with, A plays a clip in the trailer player, B goes back to where it was opened.
    public sealed class CaptureViewer
    {
        private readonly CapturePictures pictures;
        private Dispatcher dispatcher;
        private Action<int> closed;
        private int shown;

        public CaptureViewer(CapturePictures pictures) => this.pictures = pictures;

        public CaptureViewerModel Model { get; } = new CaptureViewerModel();
        public TrailerPlayer Player { get; set; }
        public bool IsOpen => Model.IsOpen;
        public event Action Changed;

        public HintPlace HintPlace => Model.Shown?.IsClip == true ? HintPlace.CaptureViewerClip : HintPlace.CaptureViewer;

        public void Attach(Dispatcher uiDispatcher) => dispatcher = uiDispatcher;

        public void Open(IReadOnlyList<CaptureItem> items, int at, string gameName, Action<int> onClosed)
        {
            if (items.Count == 0) return;
            closed = onClosed;
            Model.Open(items, Math.Max(0, Math.Min(items.Count - 1, at)), gameName);
            Load();
            Changed?.Invoke();
        }

        public void Close()
        {
            if (!Model.IsOpen) return;
            var at = Model.Index;
            Model.Close();
            shown++;
            var back = closed;
            closed = null;
            back?.Invoke(at);
            Changed?.Invoke();
        }

        public bool Handle(NagiInput input)
        {
            if (!Model.IsOpen) return false;
            var press = input.Kind == InputKind.Press;
            switch (input.Action)
            {
                case NagiAction.QuickMenu:
                    return false;
                case NagiAction.Back:
                    if (press) Close();
                    return true;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    if ((press || input.Kind == InputKind.Repeat) && Model.Step(input.Action == NagiAction.MoveRight ? 1 : -1))
                    {
                        Load();
                        Changed?.Invoke();
                    }
                    return true;
                case NagiAction.Confirm:
                    var item = Model.Shown;
                    if (press && item != null && item.IsClip && Player != null)
                        Player.Open(item.Capture.Path, Model.GameName + " · " + item.DateText, () => Changed?.Invoke());
                    return true;
                default:
                    return true;
            }
        }

        private void Load()
        {
            var item = Model.Shown;
            if (item == null) return;
            var mine = ++shown;
            var ui = dispatcher;
            pictures.Full(item.Capture).ContinueWith(t =>
            {
                var picture = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
                if (t.IsFaulted) NagiLog.Error("Captures: picture failed", t.Exception);
                ui?.BeginInvoke(new Action(() =>
                {
                    if (mine != shown || Model.Shown != item) return;
                    if (picture != null) Model.Picture = picture;
                    else if (!item.IsClip) Model.Failed = true;
                }));
            }, TaskScheduler.Default);
        }
    }

    public enum CapturesState { Waiting, Reading, Items, Empty }

    public sealed class CapturesTabModel : Observable
    {
        private CapturesState state;
        private bool inGrid;

        public CapturesState State
        {
            get => state;
            set
            {
                Set(ref state, value);
                Notify(nameof(HasItems));
                Notify(nameof(IsEmpty));
            }
        }

        public bool HasItems => state == CapturesState.Items;
        public bool IsEmpty => state == CapturesState.Empty;
        public string EmptyTitle => Words.Say("NagiCoreTextNoCapturesYet");
        public string EmptyText => Words.Say("NagiCoreTextTakeAScreenshotWithSteamF12OrXboxGameBarWinAlt");
        public ObservableCollection<CaptureItem> Items { get; } = new ObservableCollection<CaptureItem>();
        public bool InGrid { get => inGrid; set => Set(ref inGrid, value); }
    }

    // The game page's Captures tab: the game's screenshots and clips in a grid, read when the tab is first shown.
    public sealed class CapturesTab
    {
        public const string FocusName = "NagiGamePageCapturesFocus";
        public const string ListName = "NagiGamePageCapturesList";
        public const string ScrollName = "NagiGamePageCapturesScroll";
        public const int Columns = 4;

        private readonly CapturePictures pictures;
        private FrameworkElement details;
        private Dispatcher dispatcher;
        private MotionPublisher motion;
        private ScrollGlide glide;
        private int focus;
        private int build;
        private bool asked;
        private string focusOnRead;

        public CapturesTab(CapturePictures pictures) => this.pictures = pictures;

        public CapturesTabModel Model { get; } = new CapturesTabModel();
        public event Action FocusMoved;
        public event Action LeftGrid;
        public event Action<IReadOnlyList<CaptureItem>, int> Opened;

        public bool InGrid => Model.InGrid;
        public int Focus => focus;
        public HintPlace HintPlace => Model.InGrid ? HintPlace.GamePageCapture : HintPlace.None;

        public void Attach(FrameworkElement detailsView, MotionPublisher pageMotion)
        {
            details = detailsView;
            dispatcher = detailsView.Dispatcher;
            motion = pageMotion;
        }

        private ScrollGlide Glide
        {
            get
            {
                if (glide == null && details != null && motion != null && VisualTree.Named<ScrollViewer>(details, ScrollName) is ScrollViewer scroller)
                    glide = new ScrollGlide(scroller, motion);
                return glide;
            }
        }

        // A new page; the capture to focus once read, when the session card opened it.
        public void Start(string focusPath = null)
        {
            build++;
            asked = false;
            focus = 0;
            focusOnRead = focusPath;
            Model.State = CapturesState.Waiting;
            Model.InGrid = false;
            Model.Items.Clear();
        }

        public void Show(Task<IReadOnlyList<Capture>> read)
        {
            if (asked) return;
            asked = true;
            Model.State = CapturesState.Reading;
            var mine = build;
            read.ContinueWith(t =>
            {
                if (t.IsFaulted) NagiLog.Error("Captures: reading failed", t.Exception);
                var found = t.Status == TaskStatus.RanToCompletion ? t.Result : new Capture[0];
                dispatcher?.BeginInvoke(new Action(() =>
                {
                    if (mine == build) Fill(found);
                }));
            }, TaskScheduler.Default);
            Glide?.Reset();
        }

        public void TabLeft()
        {
            if (!Model.InGrid) return;
            Model.InGrid = false;
            ShowFocus();
        }

        public bool Handle(NagiInput input)
        {
            var press = input.Kind == InputKind.Press;
            var acts = press || input.Kind == InputKind.Repeat;
            switch (input.Action)
            {
                case NagiAction.MoveDown when !Model.InGrid:
                    if (press && Model.Items.Count > 0) Enter(0);
                    return true;
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    if (!Model.InGrid) return false;
                    if (!acts) return true;
                    var next = CaptureGrid.Move(focus, Model.Items.Count, Columns, input.Action);
                    if (next == null) Leave();
                    else if (next != focus) MoveTo(next.Value);
                    return true;
                case NagiAction.Confirm:
                    if (!Model.InGrid) return false;
                    if (press) Opened?.Invoke(Model.Items, focus);
                    return true;
                case NagiAction.GameMenu:
                    return Model.InGrid;
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                    if (press && Model.InGrid) Leave();
                    return false;
                default:
                    return false;
            }
        }

        public void TakeFocus()
        {
            if (details != null) VisualTree.Named<FrameworkElement>(details, FocusName)?.Focus();
        }

        // Back from the viewer on the capture it last showed.
        public void FocusAt(int index)
        {
            if (index < 0 || index >= Model.Items.Count) return;
            Model.InGrid = true;
            focus = index;
            TakeFocus();
            ShowFocus();
        }

        private void Fill(IReadOnlyList<Capture> found)
        {
            var today = DateTime.Now;
            Model.Items.Clear();
            foreach (var capture in found) Model.Items.Add(new CaptureItem(capture, today));
            Model.State = Model.Items.Count > 0 ? CapturesState.Items : CapturesState.Empty;
            NagiLog.Info($"Captures: {found.Count(c => !c.IsClip)} screenshots, {found.Count(c => c.IsClip)} clips");
            CaptureLoads.Pictures(pictures, Model.Items, dispatcher);
            var wanted = focusOnRead;
            focusOnRead = null;
            var at = wanted == null ? -1 : Model.Items.ToList().FindIndex(item => string.Equals(item.Capture.Path, wanted, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) Enter(at);
            else FocusMoved?.Invoke();
        }

        private void Enter(int at)
        {
            focus = at;
            Model.InGrid = true;
            TakeFocus();
            ShowFocus();
        }

        private void Leave()
        {
            Model.InGrid = false;
            ShowFocus();
            Glide?.GlideTo(0);
            LeftGrid?.Invoke();
        }

        private void MoveTo(int index)
        {
            focus = index;
            ShowFocus();
        }

        private void ShowFocus()
        {
            for (var i = 0; i < Model.Items.Count; i++) Model.Items[i].IsFocused = Model.InGrid && i == focus;
            BringIntoView();
            FocusMoved?.Invoke();
        }

        private void BringIntoView()
        {
            if (details == null || !Model.InGrid) return;
            var index = focus;
            details.Dispatcher.BeginInvoke(new Action(() =>
            {
                var list = VisualTree.Named<ItemsControl>(details, ListName);
                var scroller = VisualTree.Named<ScrollViewer>(details, ScrollName);
                if (list == null || !(scroller?.Content is Visual content) || !(list.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement item)) return;
                var top = item.TransformToAncestor(content).Transform(new Point(0, 0)).Y;
                Glide?.GlideTo(index < Columns ? 0 : top - scroller.ViewportHeight * 0.12);
            }), DispatcherPriority.Loaded);
        }
    }

    public static class CaptureLoads
    {
        public static void Pictures(CapturePictures pictures, IEnumerable<CaptureItem> items, Dispatcher dispatcher)
        {
            foreach (var item in items)
            {
                if (item.Requested) continue;
                item.Requested = true;
                pictures.Tile(item.Capture).ContinueWith(t =>
                {
                    if (t.Status == TaskStatus.RanToCompletion && t.Result != null) dispatcher?.BeginInvoke(new Action(() => item.Picture = t.Result));
                }, TaskScheduler.Default);
                if (!item.IsClip) continue;
                pictures.Length(item.Capture).ContinueWith(t =>
                {
                    if (t.Status == TaskStatus.RanToCompletion && t.Result is TimeSpan length)
                        dispatcher?.BeginInvoke(new Action(() => item.LengthText = CaptureText.Length(length)));
                }, TaskScheduler.Default);
            }
        }
    }
}
