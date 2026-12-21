using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed class NewsItem : Observable
    {
        private ImageSource picture;
        private bool isFocused;

        public NewsItem(NewsPost post, DateTime today)
        {
            Post = post;
            KindText = NewsWords.Kind(post.Kind);
            DateText = GameTimeline.Title(post.Date, today);
        }

        public NewsPost Post { get; }
        public string Title => Post.Title;
        public string Summary => Post.Summary;
        public string KindText { get; }
        public string DateText { get; }
        public string KindAndDate => KindText + " · " + DateText;
        public bool Requested { get; set; }
        public ImageSource Picture { get => picture; set { Set(ref picture, value); Notify(nameof(HasPicture)); } }
        public bool HasPicture => picture != null;
        public bool IsFocused { get => isFocused; set => Set(ref isFocused, value); }
    }

    public sealed class NewsBlockItem : Observable
    {
        private ImageSource picture;

        public NewsBlockItem(NewsBlock block) => Block = block;

        public NewsBlock Block { get; }
        public string Text => Block.Text;
        public bool IsHeading => Block.Kind == NewsBlockKind.Heading;
        public bool IsParagraph => Block.Kind == NewsBlockKind.Paragraph;
        public bool IsItem => Block.Kind == NewsBlockKind.Item;
        public bool IsPicture => Block.Kind == NewsBlockKind.Picture || Block.Kind == NewsBlockKind.Video;
        public bool IsVideo => Block.Kind == NewsBlockKind.Video;
        public string VideoText => Words.Say("NagiCoreTextVideo");
        public ImageSource Picture { get => picture; set { Set(ref picture, value); Notify(nameof(HasPicture)); } }
        public bool HasPicture => picture != null;
    }

    public static class NewsWords
    {
        public static string Kind(NewsKind kind) =>
            Words.Say(kind == NewsKind.PatchNotes ? "NagiCoreTextPatchNotes" : "NagiCoreTextNews");

        // The post's own blocks under the reader's picture, without that picture a second time.
        public static IEnumerable<NewsBlock> ReaderBlocks(NewsPost post)
        {
            var first = true;
            foreach (var block in post.Blocks)
            {
                var media = block.Kind == NewsBlockKind.Picture || block.Kind == NewsBlockKind.Video;
                if (media && first && block.PictureUrl == post.PictureUrl)
                {
                    first = false;
                    continue;
                }
                if (media) first = false;
                yield return block;
            }
        }
    }

    public sealed class NewsTabModel : Observable
    {
        private NewsState state = NewsState.Loading;
        private bool inList;

        public NewsState State
        {
            get => state;
            set
            {
                Set(ref state, value);
                Notify(nameof(HasItems));
                Notify(nameof(Note));
            }
        }

        public bool HasItems => state == NewsState.Posts;

        public string Note =>
            state == NewsState.Loading ? Words.Say("NagiCoreTextLookingForNews")
            : state == NewsState.Empty ? Words.Say("NagiCoreTextNoNewsForThisGame")
            : state == NewsState.Offline ? Words.Say("NagiCoreTextNewsIsUnavailableOffline")
            : null;

        public ObservableCollection<NewsItem> Items { get; } = new ObservableCollection<NewsItem>();
        public bool InList { get => inList; set => Set(ref inList, value); }
    }

    public sealed class NewsReaderModel : Observable
    {
        private bool isOpen;
        private bool isShown;
        private bool qrShown;
        private NewsItem item;
        private ImageSource picture;
        private ImageSource qr;

        public bool IsOpen { get => isOpen; set => Set(ref isOpen, value); }
        public bool IsShown { get => isShown; set => Set(ref isShown, value); }
        public bool QrShown { get => qrShown; set => Set(ref qrShown, value); }
        public NewsItem Item { get => item; set => Set(ref item, value); }
        public ImageSource Picture { get => picture; set { Set(ref picture, value); Notify(nameof(HasPicture)); } }
        public bool HasPicture => picture != null;
        public ImageSource Qr { get => qr; set => Set(ref qr, value); }
        public string QrText => Words.Say("NagiCoreTextScanToReadOnYourPhone");
        public IList<NewsBlockItem> Blocks { get; set; } = new NewsBlockItem[0];
    }

    // The game page's News tab: the game's Steam posts, newest first, and the reader over the page for one of them.
    public sealed class NewsTab
    {
        public const string FocusName = "NagiGamePageNewsFocus";
        public const string ListName = "NagiGamePageNewsList";
        public const string ScrollName = "NagiGamePageNewsScroll";
        public const string ReaderName = "NagiNewsReader";
        private const string ReaderCardName = "NagiNewsReaderCard";
        private const string ReaderShadeName = "NagiNewsReaderShade";
        private const string ReaderScrollName = "NagiNewsReaderScroll";
        private const int RowPictureWidth = 480;
        private const int ReaderPictureWidth = 1280;
        private const int PicturesAhead = 3;

        private readonly GameNews news;
        private readonly Func<string, int, Task<ImageSource>> pictures;
        private readonly Action<TimeSpan> followGlass;
        private FrameworkElement details;
        private Dispatcher dispatcher;
        private MotionPublisher motion;
        private ScrollGlide glide;
        private ScrollGlide readerGlide;
        private OverlayMotion readerMotion;
        private NewsRead displayed;
        private NewsRead deferred;
        private int focus;
        private int build;
        private int reading;

        public NewsTab(GameNews news, Func<string, int, Task<ImageSource>> pictures, Action<TimeSpan> followGlass = null)
        {
            this.news = news;
            this.pictures = pictures;
            this.followGlass = followGlass;
        }

        public NewsTabModel Model { get; } = new NewsTabModel();
        public NewsReaderModel Reader { get; } = new NewsReaderModel();
        public event Action FocusMoved;
        public event Action LeftList;
        public event Action<NewsItem> Arrived;

        public bool InList => Model.InList;
        public bool ReaderOpen => Reader.IsOpen;

        public HintPlace HintPlace =>
            Reader.IsOpen ? HintPlace.NewsReader
            : Model.InList ? HintPlace.GamePageNews
            : HintPlace.None;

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

        // A new page: its news is asked for at once, for the Latest news card, when the game may have any.
        public void Start(Game game, bool shown)
        {
            build++;
            focus = 0;
            displayed = null;
            deferred = null;
            CloseReader(instant: true);
            Model.InList = false;
            Model.Items.Clear();
            Model.State = NewsState.Loading;
            Glide?.Reset();
            if (shown && game != null) Refresh(game);
        }

        public async void Refresh(Game game)
        {
            var mine = ++build;
            Task Publish(NewsRead read) => dispatcher.InvokeAsync(() => Show(mine, read)).Task;
            try
            {
                var read = await news.For(game, Publish);
                await Publish(read);
            }
            catch (Exception e)
            {
                NagiLog.Error("Steam news: reading failed", e);
                if (displayed == null) Show(mine, new NewsRead(NewsState.Empty));
            }
        }

        private void Show(int mine, NewsRead read)
        {
            if (mine != build || displayed == read) return;
            if (Model.InList || Reader.IsOpen) deferred = read;
            else Fill(read);
        }

        public void Stop()
        {
            build++;
            deferred = null;
            CloseReader(instant: true);
            Model.InList = false;
        }

        public void TabLeft()
        {
            if (!Model.InList) return;
            Model.InList = false;
            ShowFocus();
            if (deferred != null) Fill(deferred);
        }

        public bool Handle(NagiInput input)
        {
            if (Reader.IsOpen) return HandleReader(input);
            var press = input.Kind == InputKind.Press;
            var acts = press || input.Kind == InputKind.Repeat;
            switch (input.Action)
            {
                case NagiAction.MoveDown when !Model.InList:
                    if (press && Model.Items.Count > 0) Enter(0);
                    return true;
                case NagiAction.MoveUp when !Model.InList:
                    return true;
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    if (!acts) return true;
                    var next = focus + (input.Action == NagiAction.MoveDown ? 1 : -1);
                    if (next < 0) Leave();
                    else if (next < Model.Items.Count) MoveTo(next);
                    return true;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                case NagiAction.Search:
                case NagiAction.GameMenu:
                    return Model.InList;
                case NagiAction.Confirm:
                    if (!Model.InList) return false;
                    if (press) OpenReader(Model.Items[focus]);
                    return true;
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                    if (press && Model.InList) Leave();
                    return false;
                default:
                    return false;
            }
        }

        public void TakeFocus()
        {
            if (details != null) VisualTree.Named<FrameworkElement>(details, FocusName)?.Focus();
        }

        private bool HandleReader(NagiInput input)
        {
            var press = input.Kind == InputKind.Press;
            switch (input.Action)
            {
                case NagiAction.QuickMenu:
                    return false;
                case NagiAction.Back:
                    if (!press) return true;
                    if (Reader.QrShown) ShowQr(false);
                    else CloseReader();
                    return true;
                case NagiAction.Search:
                    if (press) ShowQr(!Reader.QrShown);
                    return true;
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    if ((press || input.Kind == InputKind.Repeat) && !Reader.QrShown)
                        readerGlide?.Step(input.Action == NagiAction.MoveDown ? 1 : -1, !press);
                    return true;
                default:
                    return true;
            }
        }

        private void Fill(NewsRead read)
        {
            displayed = read;
            deferred = null;
            focus = 0;
            var today = DateTime.Now;
            Model.Items.Clear();
            foreach (var post in read.Posts) Model.Items.Add(new NewsItem(post, today));
            Model.State = read.State;
            NagiLog.Info($"Steam news: {read.State}, {read.Posts.Count} posts");
            LoadPictures();
            var latest = GameNews.Latest(read.Posts, today);
            var card = latest == null ? null : Model.Items.FirstOrDefault(i => i.Post == latest);
            if (card != null) Load(card, RowPictureWidth);
            Arrived?.Invoke(card);
            FocusMoved?.Invoke();
        }

        private void Enter(int at)
        {
            focus = at;
            Model.InList = true;
            TakeFocus();
            ShowFocus();
        }

        private void Leave()
        {
            TabLeft();
            Glide?.GlideTo(0);
            LeftList?.Invoke();
        }

        private void MoveTo(int index)
        {
            focus = index;
            ShowFocus();
        }

        private void ShowFocus()
        {
            for (var i = 0; i < Model.Items.Count; i++) Model.Items[i].IsFocused = Model.InList && i == focus;
            LoadPictures();
            BringIntoView();
            FocusMoved?.Invoke();
        }

        private void LoadPictures()
        {
            var last = Math.Min(Model.Items.Count - 1, focus + PicturesAhead + (Model.InList ? 0 : 2));
            for (var i = Math.Max(0, focus - PicturesAhead); i <= last; i++) Load(Model.Items[i], RowPictureWidth);
        }

        private void Load(NewsItem item, int width)
        {
            if (item.Requested) return;
            item.Requested = true;
            Picture(item.Post, width, picture => item.Picture = picture);
        }

        // The post's picture, or the game's header art when that picture is gone from Steam or can't be decoded.
        private void Picture(NewsPost post, int width, Action<ImageSource> show) =>
            Picture(post.PictureUrl, width, show, () => Picture(post.HeaderUrl == post.PictureUrl ? null : post.HeaderUrl, width, show));

        private void Picture(string url, int width, Action<ImageSource> show, Action failed = null)
        {
            if (url == null)
            {
                failed?.Invoke();
                return;
            }
            pictures(url, width).ContinueWith(t =>
            {
                if (t.Status == TaskStatus.RanToCompletion && t.Result != null) dispatcher?.BeginInvoke(new Action(() => show(t.Result)));
                else failed?.Invoke();
            }, TaskScheduler.Default);
        }

        private void BringIntoView()
        {
            if (details == null || !Model.InList) return;
            var index = focus;
            details.Dispatcher.BeginInvoke(new Action(() =>
            {
                var list = VisualTree.Named<ItemsControl>(details, ListName);
                var scroller = VisualTree.Named<ScrollViewer>(details, ScrollName);
                if (list == null || !(scroller?.Content is Visual content) || !(list.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement item)) return;
                var top = item.TransformToAncestor(content).Transform(new Point(0, 0)).Y;
                Glide?.GlideTo(index == 0 ? 0 : top - scroller.ViewportHeight * 0.12);
            }), DispatcherPriority.Loaded);
        }

        private void OpenReader(NewsItem item)
        {
            var mine = ++reading;
            Reader.Item = item;
            Reader.Picture = item.Picture;
            Reader.Qr = null;
            Reader.QrShown = false;
            Reader.Blocks = NewsWords.ReaderBlocks(item.Post).Select(b => new NewsBlockItem(b)).ToList();
            Reader.IsOpen = true;
            Reader.IsShown = true;
            Picture(item.Post, ReaderPictureWidth, picture =>
            {
                if (mine == reading) Reader.Picture = picture;
            });
            foreach (var block in Reader.Blocks.Where(b => b.IsPicture))
                Picture(block.Block.PictureUrl, ReaderPictureWidth, picture => block.Picture = picture);
            details?.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (mine != reading || !Reader.IsOpen) return;
                var host = VisualTree.Named<FrameworkElement>(details, ReaderName);
                if (host == null) return;
                readerGlide = VisualTree.Named<ScrollViewer>(host, ReaderScrollName) is ScrollViewer scroller ? new ScrollGlide(scroller, motion) : null;
                readerGlide?.Reset();
                readerMotion = new OverlayMotion(motion, host, () => Reader.IsShown = false);
                readerMotion.Show(VisualTree.Named<FrameworkElement>(host, ReaderCardName), y: 24,
                    shade: VisualTree.Named<FrameworkElement>(host, ReaderShadeName), duration: motion.Profile.Details);
                if (motion.Profile.Slide) followGlass?.Invoke(motion.Profile.Details.TimeSpan);
            }), DispatcherPriority.Loaded);
            NagiLog.Info("Steam news: reading " + item.Title);
            FocusMoved?.Invoke();
        }

        private void CloseReader(bool instant = false)
        {
            if (!Reader.IsOpen) return;
            reading++;
            Reader.IsOpen = false;
            Reader.QrShown = false;
            if (instant || readerMotion == null) Reader.IsShown = false;
            else
            {
                readerMotion.Hide(motion.Profile.DetailsExit);
                if (motion.Profile.Slide) followGlass?.Invoke(motion.Profile.DetailsExit.TimeSpan);
            }
            readerGlide?.Stop();
            if (!instant && Model.InList)
            {
                TakeFocus();
                ShowFocus();
            }
            else FocusMoved?.Invoke();
        }

        private void ShowQr(bool show)
        {
            if (show && Reader.Qr == null && Reader.Item?.Post.Url is string url)
            {
                try { Reader.Qr = new QrCode(url).Picture(); }
                catch (Exception e) { NagiLog.Error("Steam news: QR code failed", e); }
            }
            Reader.QrShown = show && Reader.Qr != null;
            FocusMoved?.Invoke();
        }
    }
}
