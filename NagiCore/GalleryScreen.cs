using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Nagi.Core
{
    internal sealed partial class GalleryScreen
    {
        private readonly Func<CancellationToken, Task<List<GalleryFile>>> readFiles;
        private GalleryModel model = new GalleryModel();
        private readonly CapturePictures pictures = new CapturePictures();
        private readonly CaptureViewer viewer;
        private Grid host, canvas;
        private ContentControl full;
        private Button shortcut;
        private bool shortcutFocused;
        private CancellationTokenSource scan;
        private bool reading;
        private Action returnToOrigin;
        internal Action RestoreGames, FocusTopBar, Changed;
        public bool Available => host != null && canvas != null && full != null;
        public bool Open { get; private set; }
        public bool ShortcutVisible => shortcut?.Visibility == Visibility.Visible;
        public bool Active => Open || shortcutFocused;
        public bool Modal => viewer.IsOpen || panel != null;
        public HintPlace Hints => viewer.IsOpen ? viewer.HintPlace : shortcutFocused || panel != null ? HintPlace.LibraryFiltersList :
            reading || model.Current == null ? (model.Filtered && !reading ? HintPlace.GalleryClear : HintPlace.GalleryEmpty) : HintPlace.Gallery;

        public GalleryScreen(MotionPublisher motion, Func<CancellationToken, Task<List<GalleryFile>>> readFiles)
        {
            this.motion = motion;
            this.readFiles = readFiles;
            viewer = new CaptureViewer(pictures);
        }

        public Button Attach(Window window, TrailerPlayer player)
        {
            host = VisualTree.Named<Grid>(window, "NagiGalleryHost");
            canvas = VisualTree.Named<Grid>(window, "NagiGalleryCanvas");
            full = VisualTree.Named<ContentControl>(window, "NagiGalleryViewer");
            if (!Available) return null;
            viewer.Player = player;
            viewer.Attach(window.Dispatcher);
            full.Content = viewer.Model;
            window.PreviewMouseDown += (s, e) =>
            {
                if (shortcutFocused && e.OriginalSource is DependencyObject target &&
                    !VisualTree.IsInside(shortcut, target)) shortcutFocused = false;
            };
            viewer.Changed += () =>
            {
                full.Visibility = viewer.IsOpen ? Visibility.Visible : Visibility.Collapsed;
                Changed();
            };
            full.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                if (viewer.Model.Shown?.IsClip == true)
                    viewer.Handle(new NagiInput(PadButton.A, NagiAction.Confirm, InputKind.Press, InputSource.Keyboard));
                else viewer.Close();
            };
            full.MouseRightButtonDown += (s, e) => { e.Handled = true; viewer.Close(); };
            host.PreviewMouseWheel += (s, e) =>
            {
                e.Handled = true;
                if (panel != null) StepPanel(e.Delta < 0 ? 1 : -1);
                else if (!reading) Move(0, e.Delta < 0 ? 1 : -1);
            };
            Build();
            shortcut = CreateShortcut();
            shortcut.Click += (s, e) => Enter(NagiScreen.Library, RestoreGames);
            return shortcut;
        }

        internal static Button CreateShortcut()
        {
            var icon = new System.Windows.Shapes.Path();
            icon.SetResourceReference(FrameworkElement.StyleProperty, "NagiIconStyle");
            icon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, "NagiIconImage");
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "NagiAccentBrush");
            var button = new Button
            {
                Content = icon, Width = 36, Height = 36, Padding = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 0, 0),
                Visibility = Visibility.Collapsed,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            button.SetResourceReference(FrameworkElement.StyleProperty, "NagiCompactGlassButtonStyle");
            var label = Words.Say("NagiCoreTextCaptures");
            AutomationProperties.SetName(button, label);
            var tip = new ToolTip { Content = label, PlacementTarget = button, Placement = PlacementMode.Bottom };
            button.ToolTip = tip;
            button.SetResourceReference(ToolTipService.IsEnabledProperty, "NagiMouseActive");
            button.GotKeyboardFocus += (s, e) => tip.IsOpen = true;
            button.LostKeyboardFocus += (s, e) => tip.IsOpen = false;
            return button;
        }

        public bool ShowShortcut(bool show)
        {
            if (shortcut == null || show == ShortcutVisible) return false;
            if (!show) shortcutFocused = false;
            shortcut.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            return true;
        }

        public void FocusShortcut()
        {
            if (!ShortcutVisible) return;
            shortcutFocused = true;
            Focus();
        }

        public void Enter(NagiScreen origin, Action restore)
        {
            if (!Available || Open) return;
            back.Content = TopBar.Name(origin);
            returnToOrigin = restore;
            shortcutFocused = false;
            Open = true;
            host.Visibility = Visibility.Visible;
            host.Focus();
            Refresh();
        }

        private void Back()
        {
            var restore = returnToOrigin;
            Leave();
            restore?.Invoke();
        }

        public void Leave()
        {
            shortcutFocused = Open = reading = false;
            returnToOrigin = null;
            scan?.Cancel();
            if (!Available) return;
            viewer.Close();
            ClosePanel();
            ClearTiles();
            pictures.Clear();
            host.Visibility = Visibility.Collapsed;
        }

        public void Reset()
        {
            Leave();
            model = new GalleryModel();
        }

        private async void Refresh()
        {
            scan?.Cancel();
            var request = scan = new CancellationTokenSource();
            var token = request.Token;
            reading = true;
            ClearTiles();
            pictures.Clear();
            Render();
            List<GalleryFile> files;
            try { files = await readFiles(token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                NagiLog.Error("Captures: gallery scan failed", e);
                files = new List<GalleryFile>();
            }
            finally
            {
                if (scan == request) scan = null;
                request.Dispose();
            }
            if (token.IsCancellationRequested || !Open) return;
            model.Replace(files);
            reading = false;
            Render(host.IsKeyboardFocusWithin);
        }

        public void Focus()
        {
            if (shortcutFocused) shortcut.Focus();
            else if (Open && !viewer.IsOpen)
            {
                if (panel != null) panelItems[panelIndex].Focus();
                else if (!reading && tiles.TryGetValue(model.Index, out var tile)) tile.Focus();
                else if (clear != null) clear.Focus();
                else host.Focus();
            }
            Changed();
        }

        private void Move(int dx, int dy)
        {
            if (model.Move(dx, dy)) Render();
        }

        public bool Handle(NagiInput input)
        {
            if (viewer.IsOpen) { viewer.Handle(input); return true; }
            var key = input.Button;
            bool press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            if (panel != null)
            {
                if (press && key == PadButton.B) { ClosePanel(); Focus(); }
                else if (press && key == PadButton.A) PickPanel(panelIndex);
                else if (key == PadButton.Down || key == PadButton.Up) StepPanel(key == PadButton.Down ? 1 : -1);
                return true;
            }
            if (shortcutFocused)
            {
                if (!press) return true;
                if (key == PadButton.A) Enter(NagiScreen.Library, RestoreGames);
                else if (key == PadButton.Up || key == PadButton.Down || key == PadButton.B)
                {
                    shortcutFocused = false;
                    if (key == PadButton.Up) FocusTopBar();
                    else RestoreGames();
                }
                return true;
            }
            if (press && key == PadButton.B) Back();
            else if (reading) return true;
            else if (key == PadButton.Up || key == PadButton.Down) Move(0, key == PadButton.Down ? 1 : -1);
            else if (key == PadButton.Left || key == PadButton.Right) Move(key == PadButton.Right ? 1 : -1, 0);
            else if (key == PadButton.LB || key == PadButton.RB) Media(model.Type + (key == PadButton.RB ? 1 : -1));
            else if (press && key == PadButton.A) View();
            else if (press && key == PadButton.Y) Menu(true);
            else if (press && (key == PadButton.X || input.Action == NagiAction.SortFilter)) Menu(false, key != PadButton.X);
            else if (press && key == PadButton.L3) { model.Select(0); Render(); }
            return true;
        }

        private void View()
        {
            if (model.Current == null)
            {
                if (model.Filtered) Apply(0, null, model.Oldest);
                return;
            }
            var items = new GalleryItems(model.Files, DateTime.Today);
            viewer.Open(items, model.Index, model.Current.Game.Name, index =>
            {
                if (!Open) return;
                model.Select(index);
                Render();
            });
        }

        private void Media(int type)
        {
            if (type >= 0 && type <= 2 && type != model.Type) Apply(type, model.Game, model.Oldest);
        }

        private void Apply(int type, Guid? game, bool oldest)
        {
            model.Filter(type, game, oldest);
            ClearTiles();
            Render();
        }
    }
}
