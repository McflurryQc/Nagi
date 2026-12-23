using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Nagi.Core
{
    // Glass without live blur: the picture Playnite's FadeImage shows behind the theme is blurred once from its file
    // (GlassPicture), and every glass border paints its own slice of one shared scene under the glass tint. The scene
    // crossfades to a new picture when the background does, over the same time, so the glass changes in one step.
    public sealed class GlassSurfaces
    {
        public const string GlassTag = "NagiGlass";
        internal const string CardTag = "NagiCardGlass";
        internal const string ModalTag = "NagiModalGlass";
        internal const string DialogTag = "NagiDialogGlass";
        private const string ListTag = "NagiGlassCards";

        private const string BackdropName = "NagiBackdrop";
        private const string CardBackdropName = "NagiCardBackdrop";
        private const string LocalBackdropName = "NagiGlassBackdrop";
        private bool homeTrailerVisible;
        internal const string StatusRowName = "NagiStatusRow";
        private const int CacheSize = 32;

        // FadeImage loads a picture on its own task before crossfading; if no crossfade is seen by then, the glass moves on.
        private static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(1);
        private const double Opaque = 0.999;
        private const double LateFollow = 0.25;
        private static readonly object TrackedSurface = new object();
        private static readonly DependencyPropertyDescriptor ImageSourceProperty =
            DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));
        private static readonly DependencyPropertyDescriptor ImageOpacityProperty =
            DependencyPropertyDescriptor.FromProperty(UIElement.OpacityProperty, typeof(Image));

        private readonly Dispatcher dispatcher;
        private readonly MotionPublisher motion;
        private readonly Func<string, string> fullPath;
        private readonly ConditionalWeakTable<Border, object> tracked = new ConditionalWeakTable<Border, object>();
        private readonly HashSet<Border> visibleSurfaces = new HashSet<Border>();
        private readonly Dictionary<Border, Painted> painted = new Dictionary<Border, Painted>();
        private readonly ConditionalWeakTable<FrameworkElement, DialogBackdrop> dialogScenes =
            new ConditionalWeakTable<FrameworkElement, DialogBackdrop>();
        private readonly HashSet<Border> dialogs = new HashSet<Border>();
        private readonly ConditionalWeakTable<ScrollViewer, GlassCardList> cardLists =
            new ConditionalWeakTable<ScrollViewer, GlassCardList>();
        private readonly List<WeakReference<GlassCardList>> cardViews = new List<WeakReference<GlassCardList>>();
        private readonly List<FrameworkElement> fades = new List<FrameworkElement>();
        private readonly HashSet<FrameworkElement> watchedChildren = new HashSet<FrameworkElement>();
        private readonly PictureCache<BitmapSource> cache = new PictureCache<BitmapSource>(CacheSize);
        private readonly HashSet<string> unreadable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> loggedSources = new HashSet<string>();
        private readonly SolidColorBrush groundBrush = new SolidColorBrush(Colors.Black);
        private readonly RectangleGeometry groundShape = new RectangleGeometry();
        private readonly GeometryDrawing groundFill;
        private readonly DrawingGroup ground = new DrawingGroup();
        private readonly DrawingGroup scene = new DrawingGroup();
        private readonly Image sceneSurface;
        private readonly Drawing sharedScene;
        private readonly DrawingGroup art = new DrawingGroup();
        private readonly DrawingGroup current = new DrawingGroup();
        private readonly DrawingGroup next = new DrawingGroup { Opacity = 0 };
        private readonly DrawingGroup overlays = new DrawingGroup();
        private readonly DispatcherTimer startLimit;
        private readonly DispatcherTimer followLimit;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private FrameworkElement backdrop;
        private readonly List<Grid> visiblePages = new List<Grid>();
        private FrameworkElement front;
        private string wanted;
        private string ahead;
        private string shown;
        private bool shownKnown;
        private bool started;
        private bool instant;
        private Image incoming;
        private bool incomingLow;
        private int followToken;
        private TimeSpan startedAt;
        private string blurring;
        private int fadeToken;
        private bool arranging;
        private bool pagePaintQueued;
        private TimeSpan followUntil;
        private bool following;
        private bool enabled = true;
        private GlassTone tone = GlassTone.None;
        private readonly ConditionalWeakTable<ImageDrawing, BitmapSource> untoned = new ConditionalWeakTable<ImageDrawing, BitmapSource>();
        private ConditionalWeakTable<BitmapSource, BitmapSource> tonedPictures = new ConditionalWeakTable<BitmapSource, BitmapSource>();
        private int toneVersion;

        // fullPath turns a path relative to Playnite's library files into a full one.
        public GlassSurfaces(Dispatcher dispatcher, MotionPublisher motion, Func<string, string> fullPath)
        {
            this.dispatcher = dispatcher;
            this.motion = motion;
            this.fullPath = fullPath;
            groundFill = new GeometryDrawing(groundBrush, null, groundShape);
            ground.Children.Add(groundFill);
            scene.Children.Add(ground);
            art.Children.Add(current);
            art.Children.Add(next);
            scene.Children.Add(art);
            scene.Children.Add(overlays);
            sharedScene = scene;
            if (RenderCapability.Tier >> 16 >= 2)
            {
                // Composite the blurred backdrop once for every glass surface in the main window. Keep placement and tint per surface.
                sceneSurface = new Image { Source = new DrawingImage(scene) };
                var sceneBrush = new BitmapCacheBrush(sceneSurface)
                {
                    BitmapCache = new BitmapCache(0.5),
                    AutoLayoutContent = false
                };
                sharedScene = new GeometryDrawing(sceneBrush, null, groundShape);
            }
            startLimit = new DispatcherTimer(StartLimit, DispatcherPriority.Normal, (s, e) => Start(), dispatcher);
            startLimit.Stop();
            followLimit = new DispatcherTimer(StartLimit, DispatcherPriority.Normal, (s, e) => Settle(), dispatcher);
            followLimit.Stop();
            // Loaded only reaches elements that have their own handlers, but every border raises SizeChanged on its first layout.
            EventManager.RegisterClassHandler(typeof(Border), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(OnBorderSized));
            EventManager.RegisterClassHandler(typeof(Grid), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, e) => WatchPage((Grid)s)));
            EventManager.RegisterClassHandler(typeof(ScrollViewer), FrameworkElement.SizeChangedEvent,
                new SizeChangedEventHandler((s, e) => TrackList((ScrollViewer)s)));
            EventManager.RegisterClassHandler(typeof(UserControl), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(OnUserControlSized));
        }

        public bool Enabled
        {
            get => enabled;
            set
            {
                if (enabled == value) return;
                enabled = value;
                if (enabled) Snap();
                PaintAll();
            }
        }

        public GlassTone Tone
        {
            get => tone;
            set
            {
                var wantedTone = value ?? GlassTone.None;
                if (tone.Equals(wantedTone)) return;
                tone = wantedTone;
                tonedPictures = new ConditionalWeakTable<BitmapSource, BitmapSource>();
                PageGlass.Tone.Use(tone);
                var version = ++toneVersion;
                foreach (var drawing in current.Children.Concat(next.Children).OfType<DrawingGroup>().SelectMany(l => l.Children.OfType<ImageDrawing>()))
                {
                    if (untoned.TryGetValue(drawing, out var picture)) Retone(drawing, picture, tone, version);
                }
            }
        }

        // Toning goes over every pixel of the picture, some forty milliseconds: the Themes screen changes palette on the
        // move, so it is done off the UI thread and the newest palette wins.
        private async void Retone(ImageDrawing drawing, BitmapSource picture, GlassTone wanted, int version)
        {
            var toned = await Task.Run(() => wanted.Toned(picture));
            if (version == toneVersion)
                drawing.ImageSource = tonedPictures.GetValue(picture, _ => toned);
        }

        public void Refresh()
        {
            groundBrush.Color = Application.Current?.TryFindResource(Palette.ResourceKey("Background")) is Color ground ? ground : Colors.Black;
            PaintAll();
        }

        // Render transforms move a surface without a layout pass; while one runs, the glass checks every frame.
        public void Follow(TimeSpan duration)
        {
            var until = clock.Elapsed + duration;
            if (until > followUntil) followUntil = until;
            if (following) return;
            following = true;
            CompositionTarget.Rendering += OnRendering;
        }

        // Borders laid out before Nagi Core started raised their first SizeChanged too early to be seen.
        public void AdoptExisting()
        {
            var found = 0;
            foreach (var border in VisualTree.InAllWindows().OfType<Border>().Where(IsGlassSurface))
            {
                OnBorderSized(border, null);
                found++;
            }

            foreach (var grid in VisualTree.InAllWindows().OfType<Grid>()) WatchPage(grid);
            foreach (var list in VisualTree.InAllWindows().OfType<ScrollViewer>()) TrackList(list);
            NagiLog.Info($"Glass: {found} surfaces on screen at start");
        }

        private void WatchPage(Grid grid)
        {
            if (!dispatcher.CheckAccess()) return;
            if (grid.Name != CardBackdropName && grid.Name != LocalBackdropName) return;
            grid.IsVisibleChanged -= OnPageVisibility;
            grid.IsVisibleChanged += OnPageVisibility;
            grid.Loaded -= OnPageLoaded;
            grid.Loaded += OnPageLoaded;
            UpdatePage(grid);
        }

        private void OnPageLoaded(object sender, RoutedEventArgs e) => UpdatePage((Grid)sender);

        private void OnPageVisibility(object sender, DependencyPropertyChangedEventArgs e) => UpdatePage((Grid)sender);

        private void UpdatePage(Grid grid)
        {
            if (grid.IsVisible && grid.IsLoaded)
            {
                if (visiblePages.Contains(grid)) return;
                visiblePages.Add(grid);
            }
            else if (!visiblePages.Remove(grid)) return;
            if (pagePaintQueued) return;
            pagePaintQueued = true;
            dispatcher.BeginInvoke(new Action(() =>
            {
                pagePaintQueued = false;
                PaintSurfaces();
            }), DispatcherPriority.Render);
        }

        private GlassCardList TrackList(ScrollViewer list)
        {
            if (!dispatcher.CheckAccess()) return null;
            if (!Equals(list.Tag, ListTag)) return null;
            return cardLists.GetValue(list, viewer =>
            {
                var cards = new GlassCardList(viewer, () => Enabled);
                viewer.IsVisibleChanged += (s, e) => { if (Enabled && viewer.IsVisible) Follow(motion.Profile.Move.TimeSpan); };
                cardViews.Add(new WeakReference<GlassCardList>(cards));
                return cards;
            });
        }

        private static bool IsGlassSurface(Border border) => Equals(border.Tag, GlassTag)
            || Equals(border.Tag, ModalTag)
            || Equals(border.Tag, DialogTag)
            || IsLocalBackdrop(border.Tag)
            || Equals(border.Tag, CardTag);

        private static bool IsLocalBackdrop(object tag) => tag is Grid grid && grid.Name == LocalBackdropName;

        private static Grid LocalBackdrop(Border border)
        {
            var tag = Equals(border.Tag, CardTag)
                ? Ancestors(border).OfType<ItemsControl>().FirstOrDefault()?.Tag
                : border.Tag;
            return IsLocalBackdrop(tag) ? (Grid)tag : null;
        }

        private static IEnumerable<FrameworkElement> Ancestors(Border border)
        {
            for (var at = VisualTreeHelper.GetParent(border); at != null; at = VisualTreeHelper.GetParent(at))
                if (at is FrameworkElement element) yield return element;
        }

        private static FrameworkElement OverlayHost(Border border) =>
            Ancestors(border).FirstOrDefault(parent => parent.Name == QuickMenu.HostName || parent.Name == PopUps.HostName ||
                parent.Name == SessionCard.HostName);

        private static bool IsFadeImage(object element) => element.GetType().FullName == "Playnite.Controls.FadeImage";

        private void OnBorderSized(object sender, SizeChangedEventArgs e)
        {
            if (!dispatcher.CheckAccess()) return;
            var border = (Border)sender;
            if (!IsGlassSurface(border)) return;
            if (Equals(border.Tag, CardTag))
            {
                var list = Ancestors(border).OfType<ScrollViewer>().FirstOrDefault(viewer => Equals(viewer.Tag, ListTag));
                if (list != null)
                {
                    TrackList(list).CardSized(border);
                    return;
                }
            }
            Track(border);
        }

        private void OnUserControlSized(object sender, SizeChangedEventArgs e)
        {
            if (!dispatcher.CheckAccess()) return;
            if (backdrop != null && IsFadeImage(sender) && VisualTree.IsInside(backdrop, (DependencyObject)sender)) TrackFade((FrameworkElement)sender);
        }

        private void Track(Border border)
        {
            if (!tracked.TryGetValue(border, out _))
            {
                tracked.Add(border, TrackedSurface);
                border.Loaded += (s, a) => { AttachBackdrop(border); SetSurfaceVisibility(border); };
                border.IsVisibleChanged += (s, a) =>
                {
                    // A collapsed pill can return at its old size without raising SizeChanged.
                    if (border.IsVisible) border.Dispatcher.BeginInvoke(new Action(() => SetSurfaceVisibility(border)), DispatcherPriority.Loaded);
                    else RemoveSurface(border);
                };
                border.Unloaded += (s, a) => RemoveSurface(border);
                AttachBackdrop(border);
            }

            SetSurfaceVisibility(border);
        }

        private void SetSurfaceVisibility(Border border)
        {
            if (!border.IsVisible || !border.IsLoaded) return;
            visibleSurfaces.Add(border);
            Paint(border);
        }

        private void RemoveSurface(Border border)
        {
            visibleSurfaces.Remove(border);
            UnwatchDialog(border);
            ClearPaint(border);
        }

        internal void TrackModalSurface(Border border)
        {
            border.Tag = ModalTag;
            Track(border);
        }

        internal void TrackDialogSurface(Border border)
        {
            border.Tag = DialogTag;
            Track(border);
        }

        private void AttachBackdrop(Border border)
        {
            if (Equals(border.Tag, ModalTag) || Equals(border.Tag, DialogTag)) return;
            var found = ResolveBackdrop(border, OverlayHost(border));
            if (found == null || ReferenceEquals(found, backdrop)) return;

            if (backdrop != null)
            {
                backdrop.SizeChanged -= OnBackdropSized;
                backdrop.LayoutUpdated -= OnLayoutUpdated;
            }

            backdrop = found;
            SizeScene();
            backdrop.SizeChanged += OnBackdropSized;
            backdrop.LayoutUpdated += OnLayoutUpdated;
            NagiLog.Info($"Glass backdrop: {backdrop.Name} ({backdrop.GetType().Name})");
            foreach (var fade in VisualTree.Descendants(backdrop).OfType<FrameworkElement>().Where(IsFadeImage)) TrackFade(fade);
            Refresh();
            Rearrange();
        }

        private void TrackFade(FrameworkElement fade)
        {
            if (fades.Contains(fade)) return;
            fades.Add(fade);
            DependencyPropertyDescriptor.FromName("Source", fade.GetType(), fade.GetType())?.AddValueChanged(fade, (s, e) => OnFadeSource(fade));
            // FadeImage fades an Image in from the moment it gives it the loaded picture; the glass follows that Image's opacity.
            foreach (var image in VisualTree.Descendants(fade).OfType<Image>())
            {
                ImageSourceProperty.AddValueChanged(image, (s, e) =>
                {
                    if (image.Source != null) OnCrossfade(fade, image);
                });
                ImageOpacityProperty.AddValueChanged(image, (s, e) => OnIncomingOpacity(image));
            }

            fade.IsVisibleChanged += (s, e) => Rearrange();
            Rearrange();
        }

        // Which picture is in front changes with the screen (Home's art covers Library's).
        private void Rearrange()
        {
            if (arranging) return;
            arranging = true;
            CompositionTarget.Rendering += ArrangeBeforeFrame;
            dispatcher.BeginInvoke(new Action(Arrange), DispatcherPriority.Loaded);
        }

        // Done before the frame that first shows the new screen: the Loaded queue runs after that frame, and the glass
        // would show the last screen's art for it.
        private void ArrangeBeforeFrame(object sender, EventArgs e)
        {
            backdrop?.UpdateLayout();
            Arrange();
        }

        private void Arrange()
        {
            CompositionTarget.Rendering -= ArrangeBeforeFrame;
            if (!arranging) return;
            arranging = false;
            if (backdrop == null) return;
            fades.RemoveAll(f => !VisualTree.IsInside(backdrop, f));
            var children = IsFadeImage(backdrop) ? new List<FrameworkElement>() : Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(backdrop))
                .Select(i => VisualTreeHelper.GetChild(backdrop, i)).OfType<FrameworkElement>().ToList();
            foreach (var child in children.Where(c => watchedChildren.Add(c))) child.IsVisibleChanged += (s, e) => Rearrange();

            var top = fades.Where(f => f.IsVisible).OrderBy(f => children.FindIndex(c => VisualTree.IsInside(c, f))).LastOrDefault();
            var frontAt = top == null ? -1 : children.FindIndex(c => VisualTree.IsInside(c, top));
            var backdropBase = children.FirstOrDefault(c => c.Name == "NagiBackdropBase");
            var glassSource = children.FirstOrDefault(c => c.Name == "NagiGlassSource");
            var glassBase = glassSource == null ? children.FirstOrDefault(c => c.Name == "NagiGlassBase") ?? backdropBase
                : VisualTree.Named<FrameworkElement>(glassSource, "NagiGlassBase");
            groundFill.Brush = glassBase == null ? groundBrush : (Brush)PageGlass.Brush(glassBase);
            overlays.Children.Clear();
            foreach (var child in children.Skip(frontAt + 1).Where(c => c != backdropBase && c != glassSource && c != glassBase && c.IsVisible && c.ActualWidth > 0 && c.ActualHeight > 0))
            {
                var brush = new VisualBrush(child) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(child.RenderSize) };
                overlays.Children.Add(new GeometryDrawing(brush, null, new RectangleGeometry(BoundsOf(child))));
            }

            var behind = fades.FirstOrDefault(f => !ReferenceEquals(f, top));
            if (behind != null)
            {
                ahead = PathOf(behind);
                Blur();
            }

            // SectionMotion keeps the outgoing host visible until its last frame. Fade the whole
            // masked blend with it, independently of any game-to-game fade inside the host.
            var section = frontAt >= 0 && !fades.Any(f => f != top && f.IsVisible) ? children[frontAt] : null;
            FollowSectionArt(art, section);
            if (ReferenceEquals(top, front)) return;
            front = top;
            NagiLog.Info("Glass: following the art in " + (frontAt < 0 ? "nothing" : NameOf(children[frontAt])));
            Snap();
        }

        internal static void FollowSectionArt(DrawingGroup layer, FrameworkElement section)
        {
            if (section == null)
                BindingOperations.ClearBinding(layer, DrawingGroup.OpacityProperty);
            else
                BindingOperations.SetBinding(layer, DrawingGroup.OpacityProperty,
                    new Binding(nameof(UIElement.Opacity)) { Source = section, Mode = BindingMode.OneWay });
        }

        private static string NameOf(FrameworkElement element) => string.IsNullOrEmpty(element.Name) ? element.GetType().Name : element.Name;

        private void OnBackdropSized(object sender, SizeChangedEventArgs e)
        {
            SizeScene();
            foreach (var layer in current.Children.Concat(next.Children).OfType<DrawingGroup>())
            {
                if (layer.Children.FirstOrDefault() is ImageDrawing drawing) PlacePicture(layer, drawing);
            }
            UpdateArtMask();
            Rearrange();
        }

        private void SizeScene()
        {
            var size = backdrop.RenderSize;
            var bounds = new Rect(size);
            groundShape.Rect = bounds;
            if (sceneSurface == null) return;
            sceneSurface.Width = size.Width;
            sceneSurface.Height = size.Height;
            sceneSurface.Measure(size);
            sceneSurface.Arrange(bounds);
        }

        // The art of a screen not in front (Library's while Home shows) is blurred ahead, so switching screens finds its
        // glass ready instead of showing the last screen's blur until the new one is done.
        private void OnFadeSource(FrameworkElement fade)
        {
            if (!ReferenceEquals(fade, front))
            {
                ahead = PathOf(fade);
                Blur();
                return;
            }

            Want(PathOf(fade));
            if (wanted == null) Start();
        }

        private void OnCrossfade(FrameworkElement fade, Image image)
        {
            if (!ReferenceEquals(fade, front)) return;
            incoming = image;
            incomingLow = false;
            Start();
        }

        // FadeImage gives the Image its picture at full opacity and drops it to zero in the same pass, so the fade counts
        // from the first drop.
        private void OnIncomingOpacity(Image image)
        {
            if (!ReferenceEquals(image, incoming)) return;
            var opacity = image.Opacity;
            if (!incomingLow)
            {
                if (opacity >= Opaque) return;
                incomingLow = true;
            }

            if (followToken == 0 || followToken != fadeToken) return;
            next.Opacity = opacity;
            if (opacity >= Opaque) Settle();
        }

        private void Want(string path)
        {
            wanted = path;
            incoming = null;
            started = false;
            instant = false;
            startLimit.Stop();
            startLimit.Start();
            Blur();
        }

        // A screen change (or the glass coming back) shows the front picture at once, as the screen itself does.
        private void Snap()
        {
            wanted = front == null ? null : PathOf(front);
            shownKnown = false;
            startLimit.Stop();
            started = true;
            instant = true;
            startedAt = TimeSpan.Zero;
            Blur();
            Show();
        }

        private void Start()
        {
            startLimit.Stop();
            if (started) return;
            started = true;
            startedAt = clock.Elapsed;
            Show();
        }

        private string Target => wanted != null && unreadable.Contains(wanted) ? null : wanted;

        private void Show()
        {
            if (!started || !enabled || backdrop == null) return;
            var target = Target;
            if (shownKnown && string.Equals(target, shown, StringComparison.OrdinalIgnoreCase)) return;
            var picture = target == null ? null : cache.Get(target);
            if (target != null && picture == null) return;

            // A blur ready before the art is well under way follows the art's own fade; one that comes late finishes with it.
            var follow = !instant && incoming != null && (!incomingLow || incoming.Opacity < LateFollow);
            var least = motion.Profile.Focus.TimeSpan;
            var left = motion.Profile.Scene.TimeSpan - (clock.Elapsed - startedAt);
            Crossfade(picture, target, instant ? TimeSpan.Zero : left < least ? least : left, follow);
            instant = false;
        }

        // Only one picture is blurred at a time; when it is done, the one wanted by then goes next. A quick run of new
        // pictures so blurs only the last.
        private void Blur()
        {
            var path = Unblurred(Target) ?? Unblurred(ahead);
            if (!enabled || path == null || blurring != null) return;
            blurring = path;
            var wantedTone = tone;
            var version = toneVersion;
            Task.Run(() =>
            {
                var picture = GlassPicture.Blur(path);
                return new { Picture = picture, Toned = wantedTone.Toned(picture) };
            }).ContinueWith(t =>
            {
                if (t.IsFaulted) NagiLog.Error("Glass blur failed", t.Exception);
                var result = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (result?.Picture != null && version == toneVersion)
                        tonedPictures.GetValue(result.Picture, _ => result.Toned);
                    Blurred(path, result?.Picture);
                }));
            });
        }

        private string Unblurred(string path) =>
            path != null && !unreadable.Contains(path) && cache.Get(path) == null ? path : null;

        private void Blurred(string path, BitmapSource picture)
        {
            blurring = null;
            if (picture != null) cache.Add(path, picture);
            else unreadable.Add(path);

            Show();
            Blur();
        }

        private void Crossfade(BitmapSource picture, string path, TimeSpan duration, bool follow)
        {
            var token = ++fadeToken;
            Settle();
            // The incoming frame includes the ground so transparent or uncovered pixels also replace the old art.
            next.Children.Add(ground);
            if (picture != null)
            {
                var layer = new DrawingGroup();
                var drawing = new ImageDrawing { ImageSource = tonedPictures.GetValue(picture, tone.Toned) };
                untoned.Add(drawing, picture);
                PlacePicture(layer, drawing);
                layer.Children.Add(drawing);
                next.Children.Add(layer);
                UpdateArtMask();
            }
            shown = path;
            shownKnown = true;
            if (follow)
            {
                followToken = token;
                next.Opacity = incomingLow ? incoming.Opacity : 0;
                followLimit.Interval = motion.Profile.Scene.TimeSpan + StartLimit;
                followLimit.Start();
                return;
            }

            if (duration <= TimeSpan.Zero)
            {
                Settle();
                return;
            }

            var animation = motion.Paced(new DoubleAnimation(0, 1, new Duration(duration)) { EasingFunction = motion.MoveEase });
            animation.Completed += (s, e) =>
            {
                if (token == fadeToken) Settle();
            };
            next.BeginAnimation(DrawingGroup.OpacityProperty, animation);
        }

        // The incoming layer becomes the one shown; a crossfade cut short by a newer picture ends at once.
        private void Settle()
        {
            followToken = 0;
            followLimit.Stop();
            if (next.Children.Count == 0) return;
            current.Children.Clear();
            if (next.Children.Count > 1)
            {
                foreach (var drawing in next.Children) current.Children.Add(drawing);
            }
            next.Children.Clear();

            next.BeginAnimation(DrawingGroup.OpacityProperty, null);
            next.Opacity = 0;
        }

        // The picture is laid out as the front FadeImage lays out its own Images; the slow zoom on Home is taken as it is
        // at that moment.
        private void PlacePicture(DrawingGroup layer, ImageDrawing drawing)
        {
            var whole = backdrop == null ? Rect.Empty : new Rect(backdrop.RenderSize);
            var image = front == null ? null : VisualTree.Descendants(front).OfType<Image>().FirstOrDefault();
            var holder = image == null ? null : VisualTreeHelper.GetParent(image) as FrameworkElement;
            var slot = holder == null ? whole : BoundsOf(holder);
            var picture = drawing.ImageSource;
            drawing.Rect = GlassPicture.Place(new Size(picture.Width, picture.Height), slot, image?.Stretch ?? Stretch.UniformToFill,
                image?.HorizontalAlignment ?? HorizontalAlignment.Center, image?.VerticalAlignment ?? VerticalAlignment.Center);

            // The holder moves with the slow zoom, while the outer frame clips it in screen coordinates.
            for (DependencyObject at = front; at != null && at != backdrop; at = VisualTreeHelper.GetParent(at))
            {
                if (at is FrameworkElement element && element.ClipToBounds) slot.Intersect(BoundsOf(element));
            }
            layer.ClipGeometry = new RectangleGeometry(slot);
        }

        // Mask the blend once, so the old art contributes nothing when the incoming frame reaches full opacity.
        private void UpdateArtMask()
        {
            Drawing mask = null;
            Rect maskBounds = Rect.Empty;
            for (DependencyObject at = front; at != null && at != backdrop; at = VisualTreeHelper.GetParent(at))
            {
                if (!(at is FrameworkElement element) || element.OpacityMask == null) continue;
                maskBounds = BoundsOf(element);
                var fade = new DrawingGroup { OpacityMask = element.OpacityMask };
                fade.Children.Add(mask ?? new GeometryDrawing(Brushes.White, null, new RectangleGeometry(maskBounds)));
                mask = fade;
            }
            art.OpacityMask = mask == null ? null : new DrawingBrush(mask)
            {
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = maskBounds
            };
        }

        private Rect BoundsOf(FrameworkElement element)
        {
            try
            {
                return element.TransformToVisual(backdrop).TransformBounds(new Rect(element.RenderSize));
            }
            catch (InvalidOperationException)
            {
                return new Rect(backdrop.RenderSize);
            }
        }

        // Home hands FadeImage a path; Playnite's own background may be a path, a Uri, a picture or its load properties.
        private string PathOf(FrameworkElement fade)
        {
            var source = DependencyPropertyDescriptor.FromName("Source", fade.GetType(), fade.GetType())?.GetValue(fade);
            string path;
            switch (source)
            {
                case null:
                    return null;
                case string text:
                    path = text;
                    break;
                case Uri uri:
                    path = uri.IsAbsoluteUri && uri.IsFile ? uri.LocalPath : null;
                    break;
                case BitmapImage bitmap:
                    var from = bitmap.UriSource != null && !bitmap.UriSource.IsAbsoluteUri && bitmap.BaseUri != null
                        ? new Uri(bitmap.BaseUri, bitmap.UriSource) : bitmap.UriSource;
                    path = from != null && from.IsAbsoluteUri && from.IsFile ? from.LocalPath : null;
                    break;
                default:
                    // Playnite's BitmapLoadProperties names its file in Source.
                    path = source.GetType().GetProperty("Source")?.GetValue(source) as string;
                    break;
            }

            if (!string.IsNullOrEmpty(path) && !path.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !Path.IsPathRooted(path)) path = fullPath?.Invoke(path);
            if (ArtLoader.IsLocalFile(path)) return path;
            if (loggedSources.Add(source.GetType().Name)) NagiLog.Info($"Glass: a background given as {source.GetType().Name} has no local file; the glass shows the palette background");
            return null;
        }

        private void PaintAll()
        {
            PaintSurfaces();
            cardViews.RemoveAll(r => !r.TryGetTarget(out _));
            foreach (var weak in cardViews) if (weak.TryGetTarget(out var cards)) cards.Refresh();
        }

        internal void ShowHomeTrailerGlass(bool visible)
        {
            if (homeTrailerVisible == visible) return;
            homeTrailerVisible = visible;
            if (!Enabled) return;
            foreach (var border in visibleSurfaces.Where(IsHomeTrailerGlass)) Paint(border);
        }

        private static bool IsHomeTrailerGlass(Border border) =>
            Ancestors(border).Any(parent => parent.Name == TopBar.ElementName
                || parent.Name == HomeScreen.InfoName || parent.Name == HomeScreen.ChipsName);

        private void PaintSurfaces()
        {
            foreach (var border in visibleSurfaces) Paint(border);
        }

        private Grid VisiblePageBackdrop(Border border, bool modal)
        {
            // The linked backdrop also serves the back pill and the whole status row (update, notifications, friends,
            // battery and clock) above the Store detail template.
            var usesStoreBackdrop = border.Name == "BackPill"
                || Ancestors(border).Any(parent => parent.Name == StatusRowName);
            var window = modal ? Application.Current.MainWindow : Window.GetWindow(border);
            return visiblePages.LastOrDefault(page => page.IsVisible && Window.GetWindow(page) == window
                && (page.Name == CardBackdropName || usesStoreBackdrop) && SamplesPage(page, border));
        }

        private static bool SamplesPage(FrameworkElement page, Border border)
        {
            if (VisualTreeHelper.GetParent(page) is FrameworkElement backing && backing.Name == SettingsScreen.BackdropName)
                return VisualTree.IsInside(VisualTreeHelper.GetParent(backing), border);
            return !(page.TemplatedParent is FrameworkElement host) || host.Name != GamePage.DetailsName
                || host.IsHitTestVisible || VisualTree.IsInside(host, border);
        }

        private void Paint(Border border)
        {
            if (Equals(border.Tag, DialogTag))
            {
                PaintDialog(border);
                return;
            }
            var modal = Equals(border.Tag, ModalTag);
            var page = LocalBackdrop(border) ?? VisiblePageBackdrop(border, modal);
            if (page == null && homeTrailerVisible && !modal && IsHomeTrailerGlass(border)) page = backdrop as Grid;
            var source = page ?? backdrop;
            var placement = enabled ? Placement(border, source, modal) : null;
            var host = modal ? null : OverlayHost(border);
            if (placement == null || border.ActualWidth < 1 || border.ActualHeight < 1
                || (!modal && page == null && !ReferenceEquals(ResolveBackdrop(border, host), backdrop)))
            {
                border.ClearValue(Border.BackgroundProperty);
                painted.Remove(border);
                return;
            }

            var transform = new MatrixTransform(placement.Value);
            var behind = new DrawingGroup { Transform = transform };
            if (page == null) behind.Children.Add(sharedScene);
            else behind.Children.Add(PageGlass.Surface(page));
            if (modal && border.TryFindResource("NagiScrimSoftBrush") is Brush scrim)
                behind.Children.Add(new GeometryDrawing(scrim, null, new RectangleGeometry(new Rect(source.RenderSize))));
            else if (host != null) AddOverlayFills(border, host, source, behind);
            border.Background = MaterialBrush(border, behind);
            painted[border] = new Painted { Source = source, Transform = transform, Modal = modal };
        }

        private void PaintDialog(Border border)
        {
            if (!enabled)
            {
                UnwatchDialog(border);
                ClearPaint(border);
                return;
            }

            if (dialogs.Add(border)) border.LayoutUpdated += OnDialogLayoutUpdated;

            var overlay = DialogBackdrop.FindOverlay(border);
            var window = Window.GetWindow(border);
            var source = overlay != null ? window : DialogBackdrop.PageWindow(window);
            if (source == null || ReferenceEquals(source, window) && overlay == null) return;
            if (overlay == null) overlay = VisualTree.Named<Border>(source, DialogBackdrop.NativeDimmerName) ?? (FrameworkElement)source;

            var placement = Placement(border, source, true);
            if (!placement.HasValue || border.ActualWidth < 1 || border.ActualHeight < 1) return;
            var scene = dialogScenes.GetValue(overlay, key => new DialogBackdrop(source, key));
            scene.UsePalette(border, tone);
            scene.ComposeIfNeeded();
            var transform = new MatrixTransform(placement.Value);
            var behind = new DrawingGroup { Transform = transform, Children = { scene.Surface } };
            border.Background = MaterialBrush(border, behind);
            painted[border] = new Painted { Source = source, Transform = transform, Modal = true, Dialog = scene };
        }

        private void OnDialogLayoutUpdated(object sender, EventArgs e)
        {
            foreach (var border in dialogs)
            {
                if (!painted.TryGetValue(border, out var surface))
                {
                    PaintDialog(border);
                    continue;
                }
                surface.Dialog.ComposeIfNeeded();
                FollowSurface(border, surface);
            }
        }

        private void UnwatchDialog(Border border)
        {
            if (dialogs.Remove(border)) border.LayoutUpdated -= OnDialogLayoutUpdated;
        }

        private void ClearPaint(Border border)
        {
            if (!painted.TryGetValue(border, out var surface)) return;
            painted.Remove(border);
            if (surface.Dialog != null && !painted.Values.Any(p => p.Dialog == surface.Dialog))
                dialogScenes.Remove(surface.Dialog.Overlay);
            border.ClearValue(Border.BackgroundProperty);
        }

        internal static DrawingBrush MaterialBrush(Border border, DrawingGroup behind)
        {
            var bounds = new Rect(border.RenderSize);
            var shape = new RectangleGeometry(bounds);
            var layers = new DrawingGroup { ClipGeometry = shape };
            layers.Children.Add(behind);
            var dialog = Equals(border.Tag, DialogTag);
            var card = dialog || Equals(border.Tag, CardTag);
            var tintKey = card ? "NagiCardGlassColor" : "NagiLightGlassColor";
            var overlay = card ? null : border.TryFindResource("NagiLightGlassBrush") as Brush;
            var tint = border.TryFindResource(tintKey) is Color color ? color : Colors.Transparent;
            if (dialog) tint.A = Math.Min(tint.A, (byte)204);
            layers.Children.Add(new GeometryDrawing(overlay ?? new SolidColorBrush(tint), null, shape));
            return new DrawingBrush(layers)
            {
                Stretch = Stretch.Fill,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = bounds,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = bounds
            };
        }

        // LayoutUpdated fires after any layout pass in the window and has no sender, so one handler (on the backdrop)
        // checks every surface for a move; there are only a handful.
        private void OnLayoutUpdated(object sender, EventArgs e)
        {
            foreach (var at in painted)
                if (at.Value.Dialog == null) FollowSurface(at.Key, at.Value);
        }

        private void OnRendering(object sender, EventArgs e)
        {
            FollowSurfaces();
            foreach (var weak in cardViews) if (weak.TryGetTarget(out var cards)) cards.Position();
            if (clock.Elapsed < followUntil) return;
            CompositionTarget.Rendering -= OnRendering;
            following = false;
        }

        private void FollowSurfaces()
        {
            foreach (var at in painted) FollowSurface(at.Key, at.Value);
        }

        private static void FollowSurface(Border border, Painted surface)
        {
            if (border.IsVisible && Placement(border, surface.Source, surface.Modal) is Matrix now && now != surface.Transform.Matrix)
                surface.Transform.Matrix = now;
        }

        internal static Matrix? Placement(FrameworkElement border, FrameworkElement source, bool modal)
        {
            if (source == null || !border.IsLoaded || !source.IsLoaded) return null;
            try
            {
                if (!modal)
                {
                    var offset = border.TransformToVisual(source).Transform(new Point(0, 0));
                    return new Matrix(1, 0, 0, 1, -offset.X, -offset.Y);
                }

                // Modal surfaces can use a separate window or Viewbox, so account for both scale and position.
                var width = source.ActualWidth;
                var height = source.ActualHeight;
                if (width < 1 || height < 1) return null;
                var sharedRoot = PresentationSource.FromVisual(source) == PresentationSource.FromVisual(border);
                var toPanel = sharedRoot ? source.TransformToVisual(border) : null;
                Point Map(Point point) => toPanel?.Transform(point) ?? border.PointFromScreen(source.PointToScreen(point));
                var origin = Map(new Point());
                var x = (Map(new Point(width, 0)) - origin) / width;
                var y = (Map(new Point(0, height)) - origin) / height;
                var matrix = new Matrix(x.X, x.Y, y.X, y.Y, origin.X, origin.Y);
                return matrix.HasInverse ? matrix : (Matrix?)null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static void AddOverlayFills(Border border, FrameworkElement host, FrameworkElement source, DrawingGroup behind)
        {
            if (host.Name == QuickMenu.HostName && VisualTree.Named<Border>(host, QuickMenu.ScrimName)?.Background is Brush scrim)
                behind.Children.Add(new GeometryDrawing(scrim, null, new RectangleGeometry(new Rect(source.RenderSize))));
            var fills = new Stack<GeometryDrawing>();
            foreach (var parent in Ancestors(border))
            {
                var brush = (parent as Panel)?.Background ?? (parent as Border)?.Background ?? (parent as Control)?.Background;
                if (brush != null && brush.Opacity > 0 && !(brush is SolidColorBrush solid && solid.Color.A == 0)
                    && !(brush is GradientBrush gradient && gradient.GradientStops.All(stop => stop.Color.A == 0)))
                {
                    var bounds = parent.TransformToVisual(source).TransformBounds(new Rect(parent.RenderSize));
                    fills.Push(new GeometryDrawing(brush, null, new RectangleGeometry(bounds)));
                }

                if (parent != host) continue;
                foreach (var fill in fills) behind.Children.Add(fill);
                return;
            }
        }

        private static FrameworkElement ResolveBackdrop(Border border, FrameworkElement host)
        {
            var found = FindBackdrop(border);
            if (found != null || host == null) return found;
            var window = Window.GetWindow(border);
            return window == null ? null : VisualTree.Named<FrameworkElement>(window, BackdropName);
        }

        // The art behind a surface is the nearest element named NagiBackdrop (Playnite's art and Home's together), or
        // Playnite's FadeImage (which renames itself, so a theme's PART_ImageBackground name is lost), found among the
        // siblings of the surface's ancestors.
        private static FrameworkElement FindBackdrop(DependencyObject surface)
        {
            var child = surface;
            for (var parent = VisualTreeHelper.GetParent(surface); parent != null; child = parent, parent = VisualTreeHelper.GetParent(parent))
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                {
                    if (VisualTreeHelper.GetChild(parent, i) is FrameworkElement sibling && !ReferenceEquals(sibling, child)
                        && (sibling.Name == BackdropName || IsFadeImage(sibling)))
                    {
                        return sibling;
                    }
                }
            }

            return null;
        }

        private sealed class Painted
        {
            public FrameworkElement Source;
            public MatrixTransform Transform;
            public bool Modal;
            public DialogBackdrop Dialog;
        }
    }
}
