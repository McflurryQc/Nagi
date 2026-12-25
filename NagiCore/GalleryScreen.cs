using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Nagi.Core
{
    internal sealed partial class GalleryScreen
    {
        private readonly IPlayniteAPI api;
        private GalleryModel model = new GalleryModel();
        private readonly CapturePictures pictures = new CapturePictures();
        private readonly CaptureViewer viewer;
        private Grid host, canvas;
        private ContentControl full;
        private readonly Button[,] tabs = new Button[2, 2];
        private int choice;
        private CancellationTokenSource scan;
        private bool reading;
        private Action returnToOrigin;
        internal Action RestoreGames, TopBar, Changed;
        public bool Available => host != null && canvas != null && full != null;
        public bool Open { get; private set; }
        public bool Choosing { get; private set; }
        public bool Active => Open || Choosing;
        public bool Modal => viewer.IsOpen || panel != null;
        public HintPlace Hints => viewer.IsOpen ? viewer.HintPlace : Choosing || panel != null ? HintPlace.LibraryFiltersList :
            reading || model.Current == null ? (model.Filtered && !reading ? HintPlace.GalleryClear : HintPlace.GalleryEmpty) : HintPlace.Gallery;

        public GalleryScreen(IPlayniteAPI api, MotionPublisher motion)
        {
            this.motion = motion;
            this.api = api;
            viewer = new CaptureViewer(pictures);
        }

        public FrameworkElement Attach(Window window, TrailerPlayer player)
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
                if (Choosing && e.OriginalSource is DependencyObject target &&
                    !VisualTree.IsInside(tabs[Open ? 1 : 0, choice], target)) Choosing = false;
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
                else if (!reading && !Choosing) Move(0, e.Delta < 0 ? 1 : -1);
            };
            Build();
            return Switch(false);
        }

        private FrameworkElement Switch(bool gallery)
        {
            var group = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 20, 0) };
            for (int i = 0; i < 2; i++)
            {
                bool captures = i == 1;
                var button = Pill(Words.Say(captures ? "NagiCoreTextCaptures" : "NagiCoreTextGames"), () => Choose(captures));
                var label = (TextBlock)button.Content;
                button.Content = null;
                var icon = new System.Windows.Shapes.Path { Width = 24, Height = 24, Stretch = Stretch.Uniform,
                    StrokeThickness = 2, Margin = new Thickness(0, 0, 10, 0) };
                icon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, captures ? "NagiIconImage" : "NagiIconGamepad2");
                icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { Source = button });
                button.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, label } };
                button.Tag = captures == gallery ? "Selected" : null;
                tabs[gallery ? 1 : 0, i] = button;
                group.Children.Add(button);
            }
            var divider = new Border { Width = 1, Height = 30, Margin = new Thickness(10, 0, 0, 0), Opacity = 0.4 };
            divider.SetResourceReference(Border.BackgroundProperty, "NagiInkBrush");
            group.Children.Add(divider);
            return group;
        }

        public void PickView()
        {
            Choosing = true;
            choice = Open ? 1 : 0;
            Focus();
        }

        private void Choose(bool captures)
        {
            Choosing = false;
            if (captures && !Open) Enter(null);
            else if (!captures)
            {
                Leave();
                RestoreGames();
            }
            else Focus();
        }

        public void Enter(Action origin)
        {
            if (!Available) return;
            returnToOrigin = origin;
            Choosing = false;
            Open = true;
            host.Visibility = Visibility.Visible;
            host.Focus();
            Refresh();
        }

        public void Leave()
        {
            Choosing = Open = reading = false;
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
            try { files = await Task.Run(CaptureIndex.GalleryReader(api, token), token); }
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
            if (Choosing) tabs[Open ? 1 : 0, choice].Focus();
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
            if (!model.Move(dx, dy)) { PickView(); return; }
            Render();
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
            if (Choosing)
            {
                if (key == PadButton.Right || key == PadButton.Left) { choice = key == PadButton.Right ? 1 : 0; Focus(); }
                else if (key == PadButton.Up && press) { Choosing = false; TopBar(); }
                else if (key == PadButton.Down || key == PadButton.B && press) Choose(Open);
                else if (key == PadButton.A && press) Choose(choice == 1);
                return true;
            }
            if (press && key == PadButton.B)
            {
                var origin = returnToOrigin;
                Leave();
                (origin ?? RestoreGames)();
            }
            else if (reading)
            {
                if (key == PadButton.Up) PickView();
            }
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
            Choosing = false;
            model.Filter(type, game, oldest);
            ClearTiles();
            Render();
        }
    }
}
