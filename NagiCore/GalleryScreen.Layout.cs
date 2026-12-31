using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Nagi.Core
{
    internal sealed partial class GalleryScreen
    {
        private sealed class MediaTab : IconTab, ICurrentItem
        {
            private bool current;
            public string Label { get; set; }
            public System.Windows.Input.ICommand Pick { get; set; }
            public bool IsCurrent { get => current; set => Set(ref current, value); }
        }

        private readonly MotionPublisher motion;
        private readonly MediaTab[] types = new MediaTab[3];
        private readonly ContentControl mediaRow = new ContentControl { Focusable = false, HorizontalAlignment = HorizontalAlignment.Left };
        private readonly Grid grid = new Grid();
        private readonly Dictionary<int, Button> tiles = new Dictionary<int, Button>();
        private readonly SemaphoreSlim workers = new SemaphoreSlim(3);
        private readonly StackPanel footer = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(96, 0, 0, 22), MaxWidth = 750 };
        private readonly List<Button> panelItems = new List<Button>();
        private Button back, games, order, clear;
        private readonly TextBlock gameLabel = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock orderLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        private Grid panel;
        private int panelIndex;
        private Action<int> panelAction;
        private int drawnRow = -1;

        private static TextBlock Label(string value, double size = 21) => new TextBlock
        {
            Text = value, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, FontWeight = size > 24 ? FontWeights.SemiBold : FontWeights.Normal
        };

        private static Button Pill(string title, Action click)
        {
            var button = new Button { Content = Label(title), MaxWidth = 390 };
            button.SetResourceReference(FrameworkElement.StyleProperty, "NagiGalleryPill");
            button.Click += (s, e) => click();
            return button;
        }

        // The compact sort pill shared with Manage games.
        internal static Button ToolbarButton(TextBlock text, string iconKey, Dock side = Dock.Left)
        {
            var icon = new System.Windows.Shapes.Path { Margin = side == Dock.Left ? new Thickness(0, 0, 8, 0) : new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(FrameworkElement.StyleProperty, "NagiIconStyle");
            icon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, iconKey);
            DockPanel.SetDock(icon, side);
            text.SetResourceReference(FrameworkElement.StyleProperty, "NagiLabelText");
            text.SetResourceReference(TextBlock.ForegroundProperty, "NagiInkBrush");
            var button = new Button { Content = new DockPanel { Children = { icon, text } } };
            button.SetResourceReference(FrameworkElement.StyleProperty, "NagiGalleryToolbarButton");
            return button;
        }

        private void Build()
        {
            var wallpaper = new Control { Focusable = false };
            wallpaper.SetResourceReference(Control.TemplateProperty, "NagiBackdropTemplate");
            host.Children.Insert(0, new Grid { Name = "NagiCardBackdrop", IsHitTestVisible = false, Children = { wallpaper } });

            var page = new DockPanel { Margin = new Thickness(96, 28, 96, 108) };
            var header = new StackPanel();
            back = new Button { HorizontalAlignment = HorizontalAlignment.Left };
            back.SetResourceReference(FrameworkElement.StyleProperty, "NagiSectionBackButtonStyle");
            back.Click += (s, e) => { e.Handled = true; Back(); };
            header.Children.Add(back);
            var title = new TextBlock { Text = Words.Say("NagiCoreTextCaptures"), Margin = new Thickness(0, 12, 0, 24) };
            title.SetResourceReference(FrameworkElement.StyleProperty, "NagiTitleText");
            header.Children.Add(title);
            DockPanel.SetDock(header, Dock.Top);
            page.Children.Add(header);

            var bar = new DockPanel { LastChildFill = false };
            DockPanel.SetDock(bar, Dock.Top);
            order = ToolbarButton(orderLabel, "NagiIconArrowUpDown");
            order.Click += (s, e) => Menu(false, true);
            games = ToolbarButton(gameLabel, "NagiIconChevronDown", Dock.Right);
            games.Click += (s, e) => Menu(true);
            games.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(order, Dock.Right);
            DockPanel.SetDock(games, Dock.Right);
            bar.Children.Add(order);
            bar.Children.Add(games);
            var names = new[] { "NagiCoreTextAll", "NagiCoreTextScreenshots", "NagiCoreTextGalleryClips" };
            for (int i = 0; i < names.Length; i++)
            {
                var at = i;
                types[i] = new MediaTab { Label = Words.Say(names[i]), Pick = new ActionCommand(() => Media(at)) };
            }
            mediaRow.Content = types;
            mediaRow.SetResourceReference(ContentControl.ContentTemplateProperty, "NagiGalleryMediaTemplate");
            mediaRow.SizeChanged += (s, e) => SlidingPill.In(mediaRow, SlidingPill.ChipPillName, motion)?.Follow();
            bar.Children.Add(mediaRow);
            page.Children.Add(bar);
            var card = new Border { Child = grid, Padding = new Thickness(24), Margin = new Thickness(0, 16, 0, 0) };
            card.SetResourceReference(FrameworkElement.StyleProperty, "NagiCardGlassStyle");
            card.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
            page.Children.Add(card);
            canvas.Children.Add(page);
            grid.SizeChanged += (s, e) =>
            {
                if (Open && !reading && model.Current != null) Draw();
            };
            canvas.Children.Add(footer);
        }

        private void ClearTiles()
        {
            foreach (var button in tiles.Values) pictures.Forget((string)button.Tag);
            tiles.Clear();
            grid.Children.Clear();
            clear = null;
            drawnRow = -1;
        }

        private void Render(bool focus = true)
        {
            if (!types[model.Type].IsCurrent)
            {
                for (int i = 0; i < types.Length; i++) types[i].IsCurrent = i == model.Type;
                if (mediaRow.ActualWidth > 0) SlidingPill.In(mediaRow, SlidingPill.ChipPillName, motion)?.Follow();
            }
            mediaRow.IsEnabled = games.IsEnabled = order.IsEnabled = !reading;
            gameLabel.Text = model.Games.Find(g => g.Id == model.Game)?.Name ?? Words.Say("NagiCoreTextGalleryAllGames");
            orderLabel.Text = Words.Say(model.Oldest ? "NagiCoreTextGalleryOldest" : "NagiCoreTextGalleryNewest");
            footer.Children.Clear();
            if (reading || model.Current == null)
            {
                ClearTiles();
                var empty = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                empty.Children.Add(Label(Words.Say(reading ? "NagiCoreTextLoading" : model.Filtered ?
                    "NagiCoreTextGalleryNone" : "NagiCoreTextNoCapturesYet"), 32));
                if (!reading)
                {
                    if (model.Filtered)
                    {
                        clear = Pill(Words.Say("NagiCoreTextGalleryClear"), View);
                        clear.Margin = new Thickness(0, 24, 0, 0);
                        empty.Children.Add(clear);
                    }
                    else empty.Children.Add(Label(Words.Say("NagiCoreTextTakeAScreenshotWithSteamF12OrXboxGameBarWinAlt")));
                }
                grid.Children.Add(empty);
            }
            else
            {
                if (drawnRow == -1) grid.Children.Clear();
                if (drawnRow != model.FirstRow) Draw();
                var file = model.Current;
                // The focus line of the other grids: the name in full ink, then its facts muted.
                var name = new TextBlock { Text = file.Game.Name, TextTrimming = TextTrimming.CharacterEllipsis };
                name.SetResourceReference(FrameworkElement.StyleProperty, "NagiBodyText");
                name.FontWeight = FontWeights.ExtraBold;
                footer.Children.Add(name);
                var facts = Label(Words.Say(file.Steam ? "NagiCoreTextGallerySteam" : "NagiCoreTextGalleryGameBar",
                    Words.Say(file.Media.IsClip ? "NagiCoreTextClip" : "NagiCoreTextScreenshot"),
                    Dates.Time(file.Media.Taken)));
                facts.SetResourceReference(TextBlock.ForegroundProperty, "NagiMutedInkBrush");
                footer.Children.Add(facts);
            }
            if (focus) Focus();
            else Changed();
        }

        private void Draw()
        {
            drawnRow = model.FirstRow;
            int start = model.Start(drawnRow);
            int end = model.Start(drawnRow + GalleryModel.BufferedRows);
            foreach (int at in tiles.Keys.Where(i => i < start || i >= end).ToList())
            {
                pictures.Forget((string)tiles[at].Tag);
                grid.Children.Remove(tiles[at]);
                tiles.Remove(at);
            }
            foreach (var heading in grid.Children.OfType<TextBlock>().ToList()) grid.Children.Remove(heading);
            const double gap = 24, headingHeight = 56;
            // Reserve a date above every visible row so tiles keep their size across day boundaries.
            double columnWidth = (grid.ActualWidth - gap * (GalleryModel.Columns - 1)) / GalleryModel.Columns;
            double rowHeight = (grid.ActualHeight - gap * (GalleryModel.PageRows - 1)) / GalleryModel.PageRows - headingHeight;
            double width = Math.Max(1, Math.Min(columnWidth, rowHeight * 16 / 9));
            double height = width * 9 / 16;
            double y = 0;
            int limit = Math.Min(model.RowCount, drawnRow + GalleryModel.BufferedRows);
            for (int row = drawnRow; row < limit; row++)
            {
                bool visible = row < drawnRow + GalleryModel.PageRows;
                if (visible && (row == drawnRow || model.Heading(row)))
                {
                    var title = new TextBlock { Text = GameTimeline.Title(model.Files[model.Start(row)].Media.Taken.Date, DateTime.Today),
                        TextTrimming = TextTrimming.CharacterEllipsis };
                    title.SetResourceReference(FrameworkElement.StyleProperty, "NagiSectionHeadingText");
                    title.Margin = new Thickness(0, y, 0, 0);
                    title.VerticalAlignment = VerticalAlignment.Top;
                    grid.Children.Add(title);
                    y += headingHeight;
                }
                for (int at = model.Start(row); at < model.Start(row + 1); at++)
                {
                    if (!tiles.TryGetValue(at, out var button)) button = Tile(at);
                    button.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                    if (!visible) continue;
                    button.Width = width;
                    button.Height = height;
                    double radius = canvas.TryFindResource("NagiCornerSize") is double value ? value : 18;
                    ((Grid)button.Content).Clip = new RectangleGeometry(new Rect(0, 0, width, height), radius, radius);
                    button.Margin = new Thickness((at - model.Start(row)) * (width + gap), y, 0, 0);
                }
                y += height + gap;
            }
        }

        private Button Tile(int at)
        {
            var capture = model.Files[at].Media;
            var button = new Button { HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top, Tag = capture.Path };
            tiles.Add(at, button);
            button.SetResourceReference(FrameworkElement.StyleProperty, "NagiGalleryTile");
            var content = new Grid();
            content.SetResourceReference(Panel.BackgroundProperty, "NagiSurfaceBrush");
            var placeholder = Label(Words.Say("NagiCoreTextLoading"));
            placeholder.HorizontalAlignment = HorizontalAlignment.Center;
            var image = new Image { Stretch = Stretch.UniformToFill };
            content.Children.Add(placeholder);
            content.Children.Add(image);
            var badge = Label("▶", 19);
            badge.Foreground = Brushes.White;
            if (capture.IsClip)
                content.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(210, 10, 12, 21)),
                    CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(14),
                    VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right, Child = badge });
            button.Content = content;
            button.Click += (s, e) => { model.Select(at); View(); };
            grid.Children.Add(button);
            Load(at, button, capture, image, placeholder, badge);
            return button;
        }

        private async void Load(int at, Button button, Capture capture, Image image, TextBlock placeholder, TextBlock badge)
        {
            bool Current() => tiles.TryGetValue(at, out var visible) && visible == button;
            await workers.WaitAsync();
            try
            {
                if (!Current()) return;
                var picture = await pictures.Tile(capture);
                if (!Current()) return;
                image.Source = picture;
                placeholder.Text = picture == null ? Words.Say("NagiCoreTextGalleryUnavailable") : "";
                if (!capture.IsClip) return;
                var length = await pictures.Length(capture);
                if (Current() && length.HasValue) badge.Text = "▶  " + CaptureText.Length(length.Value);
            }
            catch (Exception e)
            {
                if (Current()) placeholder.Text = Words.Say("NagiCoreTextGalleryUnavailable");
                NagiLog.Error("Captures: thumbnail failed", e);
            }
            finally { workers.Release(); }
        }

        private void Menu(bool byGame, bool sortOnly = false)
        {
            if (reading || panel != null) return;
            var labels = new List<string>();
            if (byGame)
            {
                labels.Add(Words.Say("NagiCoreTextGalleryAllGames"));
                labels.AddRange(model.Games.Select(g => g.Name));
                panelIndex = model.Games.FindIndex(g => g.Id == model.Game) + 1;
                panelAction = i => Apply(model.Type, i == 0 ? (Guid?)null : model.Games[i - 1].Id, model.Oldest);
            }
            else
            {
                labels.Add(Words.Say("NagiCoreTextGalleryNewest"));
                labels.Add(Words.Say("NagiCoreTextGalleryOldest"));
                if (!sortOnly) labels.Add(Words.Say("NagiCoreTextGalleryRefresh"));
                panelIndex = model.Oldest ? 1 : 0;
                panelAction = i => { if (i == 2) Refresh(); else Apply(model.Type, model.Game, i == 1); };
            }
            panel = new Grid();
            panel.SetResourceReference(Panel.BackgroundProperty, "NagiScrimSoftBrush");
            var list = new StackPanel { Margin = new Thickness(16) };
            for (int i = 0; i < labels.Count; i++)
            {
                int at = i;
                var button = Pill(labels[i], () => PickPanel(at));
                button.Tag = at == panelIndex ? "Selected" : null;
                button.Margin = new Thickness(6);
                list.Children.Add(button);
                panelItems.Add(button);
            }
            var card = new Border { Child = new ScrollViewer { Content = list, MaxHeight = 720,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false }, Width = 456,
                VerticalAlignment = VerticalAlignment.Center };
            card.SetResourceReference(Border.BackgroundProperty, "NagiBackgroundBrush");
            card.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
            panel.Children.Add(card);
            panel.MouseDown += (s, e) => { if (e.OriginalSource == panel) { ClosePanel(); Focus(); } };
            canvas.Children.Add(panel);
            panel.UpdateLayout();
            StepPanel(0);
        }

        private void StepPanel(int by)
        {
            panelIndex = Math.Max(0, Math.Min(panelItems.Count - 1, panelIndex + by));
            Focus();
            panelItems[panelIndex].BringIntoView();
        }

        private void PickPanel(int index)
        {
            var action = panelAction;
            ClosePanel();
            action(index);
        }

        private void ClosePanel()
        {
            if (panel == null) return;
            canvas.Children.Remove(panel);
            panelItems.Clear();
            panelAction = null;
            panel = null;
        }
    }
}
