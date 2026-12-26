using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Nagi.Core
{
    internal sealed partial class StorageScreen
    {
        internal const int Page = 5;
        private const double Edge = 96, SidebarWidth = 424, PanelGap = 80;
        private const double RowHeight = 88, RowGap = 10, RowInset = 8, ScrollWidth = 12;
        private Action updateDrawer, dismissDrawer;
        private readonly List<Button> choices = new List<Button>();
        private readonly Dictionary<string, ImageSource> art = new Dictionary<string, ImageSource>();
        private int artworkVersion;
        private readonly SemaphoreSlim decoders = new SemaphoreSlim(3);
        private Button active;
        private Layer? drawn;
        private static string Size(long bytes) => bytes == 0 ? Words.Say("NagiCoreText0GB", 0) :
            bytes >= 1099511627776L ? Words.Say("NagiCoreTextStorageTB", Words.Number(bytes / 1099511627776d, "0.##")) :
            InstallText.Size((ulong)bytes);

        private static string Unknown => Words.Say("NagiCoreTextStorageUnknown");
        private static string SizeOf(StorageGame item) => InstallText.Size(item.Size) ?? Unknown;
        private static string Played(StorageGame item) => item.Played?.ToLocalTime().ToString("d", Words.Culture)
            ?? Words.Say("NagiCoreTextStorageNever");
        private static string Title(StorageVolume volume) => volume.Root == null ? Words.Say("NagiCoreTextStorageLocation") :
            string.IsNullOrWhiteSpace(volume.Label) ? volume.Root :
            Words.Say("NagiCoreTextStorageDrive", volume.Label, volume.Root);

        private static TextBlock Text(string value, string style = "NagiBodyText")
        {
            var block = new TextBlock { Text = value, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center };
            block.SetResourceReference(FrameworkElement.StyleProperty, style);
            return block;
        }

        private static TextBlock Primary(string value)
        {
            var block = Text(value);
            block.FontWeight = FontWeights.ExtraBold;
            return block;
        }

        private static TextBlock Label(string value, bool muted = false)
        {
            var block = Text(value, "NagiLabelText");
            if (muted) block.SetResourceReference(TextBlock.ForegroundProperty, "NagiMutedInkBrush");
            return block;
        }

        private static Grid Row(params double[] widths)
        {
            var grid = new Grid();
            foreach (var width in widths)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width == 0 ? GridLength.Auto :
                    width < 0 ? new GridLength(-width, GridUnitType.Star) : new GridLength(width) });
            return grid;
        }

        private static T Put<T>(Grid grid, int column, T child) where T : FrameworkElement
        {
            Grid.SetColumn(child, column);
            grid.Children.Add(child);
            return child;
        }

        private static Border PagePanel(UIElement content)
        {
            var panel = new Border { Child = content, Padding = new Thickness(12), VerticalAlignment = VerticalAlignment.Top };
            panel.SetResourceReference(FrameworkElement.StyleProperty, "NagiCardGlassStyle");
            panel.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
            return panel;
        }

        private static Border Card(UIElement content, double padding = 24)
        {
            var card = new Border { Child = content, Padding = new Thickness(padding) };
            card.SetResourceReference(FrameworkElement.StyleProperty, "NagiDialogGlassStyle");
            return card;
        }

        private static Path Icon(string key, double size = 28)
        {
            var icon = new Path { Width = size, Height = size, Stretch = Stretch.Uniform, StrokeThickness = 2,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            icon.SetResourceReference(Path.DataProperty, key);
            icon.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding { Path = new PropertyPath(TextElement.ForegroundProperty), Source = icon });
            return icon;
        }

        private static Button Button(UIElement content, Action click, double height, string tag, string style = "NagiStorageRowStyle")
        {
            var button = new Button { Content = content, Height = height, Tag = tag,
                VerticalAlignment = VerticalAlignment.Center };
            button.SetResourceReference(FrameworkElement.StyleProperty, style);
            button.Click += (s, e) => { e.Handled = true; click(); };
            return button;
        }

        private static Button ActionButton(string title, Action click, string icon = null, bool warning = false, bool dialog = false)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            if (icon != null)
            {
                var glyph = Icon(icon, 24);
                content.Children.Add(glyph);
                glyph.Margin = new Thickness(0, 0, 12, 0);
                if (warning) glyph.SetResourceReference(Shape.StrokeProperty, "NagiWarningBrush");
            }
            content.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
            var button = Button(content, click, 56, null, dialog ? "NagiDialogButtonStyle" : "NagiCompactGlassButtonStyle");
            if (!dialog)
            {
                // Composite content inherits from the button, bypassing the glass template's presenter.
                button.SetResourceReference(Control.ForegroundProperty, "NagiInkBrush");
                button.SetResourceReference(Control.FontFamilyProperty, "NagiFont");
                button.SetResourceReference(Control.FontSizeProperty, "NagiTextBody");
                button.FontWeight = FontWeights.SemiBold;
            }
            return button;
        }

        private static Border Meter(StorageVolume disk, long first, long second, bool preview = false, double height = 16, bool inheritInk = false)
        {
            var bar = new Grid { Height = height };
            var track = new Border { CornerRadius = new CornerRadius(height / 2), Opacity = 0.22 };
            if (inheritInk) track.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding { Path = new PropertyPath(TextElement.ForegroundProperty), Source = track });
            else track.SetResourceReference(Border.BackgroundProperty, "NagiInkBrush");
            bar.Children.Add(track);
            for (int i = 0; i < 2; i++)
            {
                var fill = new Border { CornerRadius = new CornerRadius(height / 2) };
                if (inheritInk) fill.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding { Path = new PropertyPath(TextElement.ForegroundProperty), Source = fill });
                else fill.SetResourceReference(Border.BackgroundProperty, i == 1 ? "NagiAccentBrush" :
                    preview ? "NagiSuccessBrush" : "NagiFocusBrush");
                var parts = Row(-(double)Math.Max(1, i == 0 ? first + second : first),
                    -(double)Math.Max(1, disk.Total - (i == 0 ? first + second : first)));
                if ((i == 0 ? first + second : first) > 0) Put(parts, 0, fill);
                bar.Children.Add(parts);
            }
            return new Border { Child = bar };
        }

        private void FocusCurrent()
        {
            if (layer == Layer.Games && !loading) active = choices.ElementAtOrDefault(gameIndex - gameStart);
            else if (layer != Layer.Drives && !loading) active = choices.ElementAtOrDefault(option);
            if (owner.IsActive && !InDetails)
            {
                if (active == null) host.Focus();
                else
                {
                    // Rebuilt rows need their lift part before MotionPublisher handles focus.
                    active.ApplyTemplate();
                    active.Focus();
                }
            }
            Changed();
        }

        private void Render()
        {
            if (!IsOpen || InDetails) return;
            canvas.Children.Clear();
            updateDrawer = dismissDrawer = null;
            artworkVersion++;
            active = null;
            choices.Clear();
            if (loading)
            {
                var loadingText = Text(Words.Say("NagiCoreTextLoading"));
                loadingText.HorizontalAlignment = HorizontalAlignment.Center;
                canvas.Children.Add(loadingText);
            }
            else
            {
                var page = new DockPanel { Margin = new Thickness(Edge, 28, Edge, 96) };
                var header = new StackPanel();
                DockPanel.SetDock(header, Dock.Top);
                var back = new Button { Content = Words.Say("NagiCoreTextSettings"), HorizontalAlignment = HorizontalAlignment.Left };
                back.SetResourceReference(FrameworkElement.StyleProperty, "NagiSectionBackButtonStyle");
                back.Click += (s, e) => { e.Handled = true; Close(); };
                header.Children.Add(back);
                var title = Text(Words.Say("NagiCoreTextStorageTitle"), "NagiTitleText");
                title.Margin = new Thickness(0, 12, 0, 24);
                header.Children.Add(title);
                page.Children.Add(header);
                var overview = Row(SidebarWidth, PanelGap, -1);
                Put(overview, 0, PagePanel(Sidebar()));
                Put(overview, 2, PagePanel(GamesPanel()));
                page.Children.Add(overview);
                canvas.Children.Add(page);
                if (layer == Layer.Sort) SortPanel();
                if (layer == Layer.Manage || layer == Layer.Confirm) Drawer();
                if (layer == Layer.Confirm) Confirmation();
            }
            if (!loading && !string.IsNullOrEmpty(notice))
            {
                var status = Label(notice);
                status.Margin = new Thickness(96, 0, 980, 32);
                status.VerticalAlignment = VerticalAlignment.Bottom;
                canvas.Children.Add(status);
            }
            drawn = layer;
            FocusCurrent();
        }

        internal static int WindowStart(int previous, int selected, int count, int size) =>
            Math.Max(0, Math.Min(Math.Max(0, count - size), Math.Min(selected, Math.Max(previous, selected - size + 1))));

        private DockPanel Sidebar()
        {
            var left = new DockPanel();
            var refresh = ActionButton(Words.Say("NagiCoreTextStorageRefreshDrives"), () => { notice = null; Refresh(); }, "NagiIconRefreshCw");
            refresh.Margin = new Thickness(0, 12, 0, 0);
            DockPanel.SetDock(refresh, Dock.Bottom);
            left.Children.Add(refresh);
            var stack = new StackPanel();
            left.Children.Add(stack);
            driveStart = WindowStart(driveStart, driveIndex, drives.Count, 4);
            for (var i = driveStart; i < Math.Min(drives.Count, driveStart + 4); i++)
            {
                var at = i;
                var volume = drives[i];
                var row = Row(44, -1);
                Put(row, 0, Icon(volume.Disconnected ? "NagiStoragePlug" : "NagiStorageDrive", 28)).Margin = new Thickness(0, 0, 14, 0);
                var lines = Put(row, 1, new StackPanel());
                lines.Children.Add(Primary(Title(volume)));
                var caption = Row(-1, 0);
                lines.Children.Add(caption);
                var availability = volume.Disconnected ? Words.Say("NagiCoreTextStorageDisconnected") :
                    volume.Known ? Words.Say("NagiCoreTextStorageOf", Size(volume.Available), Size(volume.Total)) : Unknown;
                Put(caption, 0, Label(availability));
                if (volume.Known)
                {
                    var used = volume.Total - volume.Available;
                    Put(caption, 1, Label(Words.Say("NagiCoreTextStoragePercent", Words.Number(100d * used / volume.Total, "0")))).Margin = new Thickness(8, 0, 0, 0);
                    var bar = Meter(volume, used, 0, height: 8, inheritInk: true);
                    bar.Margin = new Thickness(0, 10, 0, 0);
                    lines.Children.Add(bar);
                }
                var button = Button(row, () => SelectDrive(at), 104, at == driveIndex ? "Current" : null);
                button.Margin = new Thickness(0, 0, 0, 8);
                stack.Children.Add(button);
                if (at == driveIndex && layer == Layer.Drives) active = button;
            }
            if (drives.Count > 4)
                stack.Children.Add(Label(Words.Say("NagiCoreTextStoragePosition", driveIndex + 1, drives.Count), muted: true));
            return left;
        }

        private StackPanel GamesPanel()
        {
            var panel = new StackPanel();
            var heading = Row(-1, 0);
            panel.Children.Add(heading);
            heading.Margin = new Thickness(RowInset, 4, RowInset, 0);
            Put(heading, 0, Primary(Disk == null ? Words.Say("NagiCoreTextStorageUnavailable") : Title(Disk)));
            if (Disk == null) return panel;
            Put(heading, 1, Label(Words.Count(Disk.Games.Count, "NagiCoreText0Game", "NagiCoreText0Games"), muted: true));
            var summary = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            if (Disk.Known)
            {
                var capacity = Row(-1, 0);
                Put(capacity, 0, Text(Words.Say("NagiCoreTextStorageFree", Size(Disk.Available))));
                Put(capacity, 1, Label(Words.Say("NagiCoreTextStorageTotal", Size(Disk.Total)), muted: true));
                summary.Children.Add(capacity);
                var used = Disk.Total - Disk.Available;
                var games = Disk.GameBytes;
                var bar = Meter(Disk, games ?? used, games.HasValue ? used - games.Value : 0);
                bar.Margin = new Thickness(0, 10, 0, 10);
                summary.Children.Add(bar);
                var legend = new StackPanel { Orientation = Orientation.Horizontal };
                void Key(string label, long bytes, string color)
                {
                    var dot = new Ellipse { Width = 12, Height = 12, Margin = new Thickness(0, 0, 8, 0) };
                    dot.SetResourceReference(Shape.FillProperty, color);
                    legend.Children.Add(dot);
                    var entry = Label(label + "   " + Size(bytes));
                    entry.Margin = new Thickness(0, 0, 28, 0);
                    legend.Children.Add(entry);
                }
                Key(games.HasValue ? Words.Say("NagiCoreTextGames") : Words.Say("NagiCoreTextStorageUsed"), games ?? used, "NagiAccentBrush");
                if (games.HasValue) Key(Words.Say("NagiCoreTextOther"), used - games.Value, "NagiFocusBrush");
                Key(Words.Say("NagiCoreTextStorageAvailable"), Disk.Available, "NagiMutedInkBrush");
                if (!games.HasValue) legend.Children.Add(Label(Words.Say("NagiCoreTextStoragePartial"), muted: true));
                summary.Children.Add(legend);
            }
            else summary.Children.Add(Label(Words.Say(Disk.Disconnected ? "NagiCoreTextStorageDisconnected" : "NagiCoreTextStorageUnavailable")));
            summary.Margin = new Thickness(RowInset, 10, RowInset, 16);
            panel.Children.Add(summary);
            var tools = Row(-1, 0);
            tools.Margin = new Thickness(RowInset, 0, RowInset, 0);
            Put(tools, 0, Primary(Words.Say("NagiCoreTextStorageInstalled")));
            Put(tools, 1, ActionButton(SortName(sort), OpenSort, "NagiIconArrowUpDown"));
            panel.Children.Add(tools);
            if (Game == null)
            {
                var empty = Label(Words.Say("NagiCoreTextStorageEmpty"), muted: true);
                empty.Margin = new Thickness(RowInset, 12, RowInset, 12);
                panel.Children.Add(empty);
                return panel;
            }
            const double dateWidth = 200, sizeWidth = 140, rowPadding = 21;
            var headers = Row(-1, dateWidth, sizeWidth);
            headers.Margin = new Thickness(RowInset + rowPadding, 10, RowInset + rowPadding + ScrollWidth, 6);
            Put(headers, 0, Label(Words.Say("NagiCoreTextStorageGame"), muted: true));
            Put(headers, 1, Label(Words.Say("NagiCoreTextLastPlayed"), muted: true));
            Put(headers, 2, Label(Words.Say("NagiCoreTextStorageSize"), muted: true)).HorizontalAlignment = HorizontalAlignment.Right;
            panel.Children.Add(headers);
            gameStart = WindowStart(gameStart, gameIndex, Disk.Games.Count, Page);
            var rows = Row(-1, ScrollWidth);
            panel.Children.Add(rows);
            var list = Put(rows, 0, new StackPanel());
            if (Disk.Games.Count > Page)
            {
                const double trackHeight = Page * (RowHeight + RowGap) - RowGap;
                var track = Put(rows, 1, new Grid { Margin = new Thickness(1, RowGap / 2, 1, RowGap / 2) });
                var rail = new Border { CornerRadius = new CornerRadius(5), Opacity = 0.16 };
                rail.SetResourceReference(Border.BackgroundProperty, "NagiInkBrush");
                track.Children.Add(rail);
                double thumb = Math.Max(26, trackHeight * Page / Disk.Games.Count);
                var marker = new Border { VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(5),
                    Height = thumb, Margin = new Thickness(0, (trackHeight - thumb) * gameStart / (Disk.Games.Count - Page), 0, 0) };
                marker.SetResourceReference(Border.BackgroundProperty, "NagiMutedInkBrush");
                track.Children.Add(marker);
            }
            for (int i = gameStart; i < Math.Min(Disk.Games.Count, gameStart + Page); i++)
            {
                int index = i;
                var game = Disk.Games[i];
                var content = Row(108, -1, dateWidth, sizeWidth);
                Put(content, 0, Picture(game.Cover, 88, 64));
                Put(content, 1, Primary(game.Name)).Margin = new Thickness(0, 0, 24, 0);
                Put(content, 2, Label(Played(game)));
                Put(content, 3, Text(SizeOf(game))).HorizontalAlignment = HorizontalAlignment.Right;
                var button = Button(content, () => { gameIndex = index; layer = Layer.Games; Accept(); }, RowHeight,
                    index == gameIndex && (layer == Layer.Manage || layer == Layer.Confirm) ? "SelectedGame" : "Game");
                // The shared Quick item ring extends five units outside the button.
                button.Margin = new Thickness(RowInset, RowGap / 2, RowInset, RowGap / 2);
                list.Children.Add(button);
                if (layer == Layer.Games) choices.Add(button);
            }
            return panel;
        }

        private Grid Picture(string path, double width, double height)
        {
            var box = new Grid { Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Left };
            var radius = host.TryFindResource("NagiCornerSize") is double value ? value : 12;
            box.Clip = new RectangleGeometry(new Rect(0, 0, width, height), radius, radius);
            box.Children.Add(Icon("NagiIconGamepad2", 42));
            if (string.IsNullOrEmpty(path)) return box;
            var image = new Image { Stretch = Stretch.UniformToFill };
            box.Children.Add(image);
            var key = width + "|" + path;
            if (art.TryGetValue(key, out var cached)) image.Source = cached;
            else Decode(image, key, path, (int)width * 2, lifetime.Token, artworkVersion);
            return box;
        }

        private async void Decode(Image image, string key, string path, int width, CancellationToken token, int version)
        {
            await decoders.WaitAsync();
            try
            {
                if (token.IsCancellationRequested || version != artworkVersion) return;
                var local = api.Database.GetFullFilePath(path);
                var source = await Task.Run(() => ArtLoader.Decode(local, width));
                if (token.IsCancellationRequested || version != artworkVersion || source == null) return;
                if (art.Count >= 32) art.Remove(art.Keys.First());
                art[key] = image.Source = source;
            }
            catch (Exception e) { NagiLog.Error("Storage artwork", e); }
            finally { decoders.Release(); }
        }

        private static string SortName(StorageSort value) => Words.Say(value == StorageSort.Largest ?
            "NagiCoreTextStorageLargest" : value == StorageSort.Name ? "NagiCoreTextNameAZ" : "NagiCoreTextLastPlayed");

        private void Overlay(Border card, Layer kind)
        {
            var backing = new Border { Width = card.Width, Margin = card.Margin, HorizontalAlignment = card.HorizontalAlignment,
                VerticalAlignment = card.VerticalAlignment, Child = card };
            backing.SetResourceReference(Border.BackgroundProperty, "NagiBackgroundBrush");
            backing.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
            card.Margin = new Thickness(0);
            var shade = new Grid();
            shade.SetResourceReference(Panel.BackgroundProperty, "NagiScrimSoftBrush");
            shade.MouseLeftButtonDown += (s, e) =>
            {
                if (e.OriginalSource == shade) { e.Handled = true; Back(); }
            };
            var overlay = new Grid { Children = { shade, backing } };
            canvas.Children.Add(overlay);
            var transition = new OverlayMotion(motion, overlay, () => canvas.Children.Remove(overlay));
            if (kind == Layer.Manage)
            {
                transition.Show(backing, x: 40, shade: shade, duration: motion.Profile.QuickMenu,
                    instant: drawn == Layer.Manage || drawn == Layer.Confirm || layer == Layer.Confirm);
                dismissDrawer = () =>
                {
                    // Keep the outgoing drawer above the rebuilt list while focus returns to its game.
                    canvas.Children.Add(overlay);
                    transition.Hide(motion.Profile.QuickMenuExit);
                };
            }
            else if (kind == layer && drawn != kind) transition.Show(backing, y: 18);
        }

        private void PickChoice(int at)
        {
            if (checking || loading) return;
            option = at;
            Accept();
        }

        private Button Choice(string title, string icon = null, bool warning = false)
        {
            int at = choices.Count;
            var button = ActionButton(title, () => PickChoice(at), icon, warning, dialog: true);
            button.Margin = new Thickness(0, 8, 0, 8);
            choices.Add(button);
            return button;
        }

        private void SortPanel()
        {
            var stack = new StackPanel();
            foreach (StorageSort value in Enum.GetValues(typeof(StorageSort)))
                stack.Children.Add(Choice(SortName(value)));
            var card = Card(stack);
            card.Width = 530;
            card.VerticalAlignment = VerticalAlignment.Center;
            Overlay(card, Layer.Sort);
        }

        private Button DrawerChoice(string style, TextBlock label, UIElement content)
        {
            int at = choices.Count;
            // The shared Game settings styles normally bind commands from a GameMenuEntry.
            var button = new Button { Content = content, DataContext = null };
            button.SetResourceReference(FrameworkElement.StyleProperty, style);
            AutomationProperties.SetName(button, label.Text);
            button.Click += (s, e) => { e.Handled = true; PickChoice(at); };
            choices.Add(button);
            return button;
        }

        private static Path MenuIcon(string key)
        {
            var icon = new Path();
            icon.SetResourceReference(FrameworkElement.StyleProperty, "NagiGameMenuIconStyle");
            icon.SetResourceReference(Path.DataProperty, key);
            return icon;
        }

        private Action DrawerActions(StackPanel stack)
        {
            var details = Text(Words.Say("NagiCoreTextStorageDetails"), "NagiDialogActionText");
            var view = DrawerChoice("NagiGameMenuPillStyle", details, new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new Viewbox { Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0), Child = MenuIcon("NagiIconInfo") },
                    details
                }
            });
            if (!canShowDetails()) view.Opacity = 0.5;
            stack.Children.Add(view);

            var open = Label(Words.Say("NagiCoreTextStorageFolder"));
            open.FontWeight = FontWeights.ExtraBold;
            var row = Row(0, -1, 0);
            Put(row, 0, MenuIcon("NagiStorageFolder")).Margin = new Thickness(4, 0, 16, 0);
            Put(row, 1, open);
            var arrow = Put(row, 2, MenuIcon("NagiIconChevronRight"));
            arrow.Width = 12;
            arrow.Height = 20;
            arrow.Stretch = Stretch.Uniform;
            arrow.Margin = new Thickness(12, 0, 4, 0);
            arrow.Opacity = 0.72;
            var folder = DrawerChoice("NagiGameMenuRowStyle", open, row);
            var group = new Border { Child = folder, Margin = new Thickness(8), Padding = new Thickness(8, 6, 8, 6), BorderThickness = new Thickness(1) };
            group.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
            group.SetResourceReference(Border.BackgroundProperty, "NagiQuickSurfaceBrush");
            group.SetResourceReference(Border.BorderBrushProperty, "NagiQuickEdgeBrush");
            stack.Children.Add(group);

            var remove = Label(Words.Say("NagiCoreTextStorageRemove"));
            var package = MenuIcon("NagiIconPackageX");
            package.Margin = new Thickness(0, 0, 12, 0);
            var uninstall = DrawerChoice("NagiGameMenuDangerStyle", remove,
                new StackPanel { Orientation = Orientation.Horizontal, Children = { package, remove } });
            stack.Children.Add(uninstall);
            return () =>
            {
                folder.Opacity = verified ? 1 : 0.5;
                uninstall.Opacity = verified && !Game.Busy ? 1 : 0.5;
            };
        }

        private void Drawer()
        {
            var stack = new StackPanel();
            stack.Children.Add(Text(Words.Say("NagiCoreTextStorageManage"), "NagiHeadingText"));
            var banner = Picture(string.IsNullOrEmpty(Game.Background) ? Game.Cover : Game.Background, 722, 280);
            banner.Margin = new Thickness(0, 22, 0, 22);
            banner.Children.Add(new Border { Background = new LinearGradientBrush(Colors.Transparent, Color.FromArgb(235, 4, 6, 18), 90) });
            var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(22) };
            caption.SetValue(TextElement.ForegroundProperty, Brushes.White);
            caption.Children.Add(Primary(Game.Name));
            if (!string.IsNullOrWhiteSpace(Game.Provider)) caption.Children.Add(Label(Game.Provider));
            banner.Children.Add(caption);
            stack.Children.Add(banner);
            var stats = Row(-1, 185, 202);
            var names = new[] { Words.Say("NagiCoreTextStorageOn"), Words.Say("NagiCoreTextStorageSize"), Words.Say("NagiCoreTextLastPlayed") };
            var location = Title(Disk);
            var values = new[] { location.Length > 19 ? Disk.Root ?? Unknown : location, SizeOf(Game), Played(Game) };
            for (int i = 0; i < 3; i++)
            {
                var group = Put(stats, i, new StackPanel { Margin = new Thickness(6) });
                group.Children.Add(Label(names[i], muted: true));
                group.Children.Add(Primary(values[i]));
            }
            stack.Children.Add(stats);
            var preview = Row(-1, 0);
            preview.Margin = new Thickness(0, 24, 0, 12);
            Put(preview, 0, Label(Words.Say("NagiCoreTextStoragePreview")));
            var estimate = Put(preview, 1, Primary(Unknown));
            stack.Children.Add(preview);
            var meter = new Border { Height = 16 };
            stack.Children.Add(meter);
            var reason = Label("", muted: true);
            reason.Height = 48;
            stack.Children.Add(reason);
            var updateActions = DrawerActions(stack);
            // Probing the folder must not replace the animated panel or steal focus.
            updateDrawer = () =>
            {
                var recovery = verified && !Game.Busy ? Disk.Recovery(Game) : null;
                estimate.Text = recovery.HasValue ? Words.Say("NagiCoreTextStorageAfter", Size(Disk.Available),
                    Size(Disk.Available + recovery.Value)) : Unknown;
                meter.Child = recovery.HasValue ? Meter(Disk, Disk.Available, recovery.Value, preview: true) : null;
                reason.Text = !canShowDetails() ? Words.Say("NagiCoreTextStorageNoDetails") :
                    probingFolder ? "" : !verified ? Words.Say("NagiCoreTextStorageNoFolder") :
                    Game.Busy ? Words.Say("NagiCoreTextStorageBusy") : "";
                updateActions();
            };
            updateDrawer();
            var card = Card(stack, 28);
            card.Width = 782;
            card.Margin = new Thickness(32, 48, 96, 96);
            card.VerticalAlignment = VerticalAlignment.Center;
            card.HorizontalAlignment = HorizontalAlignment.Right;
            Overlay(card, Layer.Manage);
        }

        private void Confirmation()
        {
            choices.Clear();
            var stack = new StackPanel();
            var heading = Row(68, -1);
            Put(heading, 0, Icon("NagiIconPackageX", 46)).SetResourceReference(Shape.StrokeProperty, "NagiWarningBrush");
            var title = Put(heading, 1, Text(Words.Say("NagiCoreTextStorageConfirm", Game.Name), "NagiHeadingText"));
            title.TextWrapping = TextWrapping.Wrap;
            title.MaxHeight = 172;
            stack.Children.Add(heading);
            var body = Text(Words.Say("NagiCoreTextStoragePrompt", string.IsNullOrWhiteSpace(Game.Provider) ? "Playnite" : Game.Provider,
                Title(Disk)));
            body.TextWrapping = TextWrapping.Wrap;
            body.Margin = new Thickness(0, 26, 0, 26);
            stack.Children.Add(body);
            var estimate = Row(60, -1, 0);
            Put(estimate, 0, Icon("NagiStorageDrive", 36));
            Put(estimate, 1, Text(Words.Say("NagiCoreTextStorageEstimate")));
            var bytes = Disk.Recovery(Game);
            Put(estimate, 2, Primary(bytes.HasValue ? Size(bytes.Value) : Unknown));
            stack.Children.Add(Card(estimate, 18));
            var actions = Row(-1, 24, -1);
            actions.Margin = new Thickness(0, 22, 0, 0);
            Put(actions, 0, Choice(Words.Say("NagiCoreTextCancel")));
            Put(actions, 2, Choice(Words.Say("NagiCoreTextStorageUninstall"), "NagiIconPackageX", warning: true));
            stack.Children.Add(actions);
            var card = Card(stack, 42);
            card.Width = 960;
            card.VerticalAlignment = VerticalAlignment.Center;
            Overlay(card, Layer.Confirm);
        }
    }
}
