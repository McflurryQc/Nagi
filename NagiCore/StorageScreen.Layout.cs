using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Nagi.Core
{
    internal sealed partial class StorageScreen
    {
        internal const int Page = 5;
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

        private static TextBlock Text(string value, double size = 25, bool strong = false, string color = null)
        {
            var block = new TextBlock { Text = value, FontSize = size, VerticalAlignment = VerticalAlignment.Center,
                FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
            if (color != null) block.SetResourceReference(TextBlock.ForegroundProperty, color);
            return block;
        }

        private static TextBlock Heading(string title)
        {
            var block = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center };
            block.SetResourceReference(FrameworkElement.StyleProperty, "NagiHeadingText");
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
            var panel = new Border { Child = content, Padding = new Thickness(24) };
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

        private static Border Meter(StorageVolume disk, long first, long second, bool preview = false, double height = 28, bool inheritInk = false)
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
            artworkVersion++;
            active = null;
            choices.Clear();
            if (loading)
            {
                var loadingText = Text(Words.Say("NagiCoreTextLoading"), 36);
                loadingText.HorizontalAlignment = HorizontalAlignment.Center;
                canvas.Children.Add(loadingText);
            }
            else
            {
                var overview = Row(536, 40, -1);
                overview.Margin = new Thickness(96, 48, 96, 96);
                Put(overview, 0, PagePanel(Sidebar()));
                Put(overview, 2, PagePanel(GamesPanel()));
                canvas.Children.Add(overview);
                if (layer == Layer.Sort) SortPanel();
                if (layer == Layer.Manage || layer == Layer.Confirm) Drawer();
                if (layer == Layer.Confirm) Confirmation();
            }
            if (!loading && !string.IsNullOrEmpty(notice))
            {
                var status = Text(notice, 22);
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
            DockPanel.SetDock(refresh, Dock.Bottom);
            left.Children.Add(refresh);
            var stack = new StackPanel();
            left.Children.Add(stack);
            stack.Children.Add(Text(Words.Say("NagiCoreTextNagiSettings"), 23, false, "NagiAccentBrush"));
            var title = Heading(Words.Say("NagiCoreTextStorageTitle"));
            title.Margin = new Thickness(0, 8, 0, 24);
            stack.Children.Add(title);
            driveStart = WindowStart(driveStart, driveIndex, drives.Count, 4);
            for (var i = driveStart; i < Math.Min(drives.Count, driveStart + 4); i++)
            {
                var at = i;
                var volume = drives[i];
                var row = Row(64, -1);
                Put(row, 0, Icon(volume.Disconnected ? "NagiStoragePlug" : "NagiStorageDrive", 42)).Margin = new Thickness(0, 0, 14, 0);
                var lines = Put(row, 1, new StackPanel());
                lines.Children.Add(Text(Title(volume), 28, true));
                var caption = Row(-1, 0);
                lines.Children.Add(caption);
                var availability = volume.Disconnected ? Words.Say("NagiCoreTextStorageDisconnected") :
                    volume.Known ? Words.Say("NagiCoreTextStorageOf", Size(volume.Available), Size(volume.Total)) : Unknown;
                Put(caption, 0, Text(availability, 22));
                if (volume.Known)
                {
                    var used = volume.Total - volume.Available;
                    Put(caption, 1, Text(Words.Say("NagiCoreTextStoragePercent", Words.Number(100d * used / volume.Total, "0")), 21, true));
                    var bar = Meter(volume, used, 0, height: 16, inheritInk: true);
                    bar.Margin = new Thickness(0, 15, 0, 0);
                    lines.Children.Add(bar);
                }
                var button = Button(row, () => SelectDrive(at), 140, at == driveIndex ? "Current" : null);
                button.Margin = new Thickness(0, 0, 0, 18);
                stack.Children.Add(button);
                if (at == driveIndex && layer == Layer.Drives) active = button;
            }
            if (drives.Count > 4)
                stack.Children.Add(Text(Words.Say("NagiCoreTextStoragePosition", driveIndex + 1, drives.Count), 21));
            return left;
        }

        private StackPanel GamesPanel()
        {
            var panel = new StackPanel();
            var heading = Row(-1, 0);
            panel.Children.Add(heading);
            var name = Row(0, -1);
            Put(heading, 0, name);
            Put(name, 0, Heading(Disk == null ? Words.Say("NagiCoreTextStorageUnavailable") : Title(Disk))).MaxWidth = 850;
            if (Disk != null)
                Put(name, 1, Text(Words.Count(Disk.Games.Count, "NagiCoreText0Game", "NagiCoreText0Games"), 26, false, "NagiMutedInkBrush"))
                    .Margin = new Thickness(15, 0, 36, 0);
            Put(heading, 1, ActionButton(Words.Say("NagiCoreTextBack"), Close));
            if (Disk == null) return panel;
            var summary = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            if (Disk.Known)
            {
                var capacity = Row(-1, 0);
                Put(capacity, 0, Text(Words.Say("NagiCoreTextStorageFree", Size(Disk.Available)), 35, true));
                Put(capacity, 1, Text(Words.Say("NagiCoreTextStorageTotal", Size(Disk.Total)), 28));
                summary.Children.Add(capacity);
                var used = Disk.Total - Disk.Available;
                var games = Disk.GameBytes;
                var bar = Meter(Disk, games ?? used, games.HasValue ? used - games.Value : 0);
                bar.Margin = new Thickness(0, 18, 0, 16);
                summary.Children.Add(bar);
                var legend = new StackPanel { Orientation = Orientation.Horizontal };
                void Key(string label, long bytes, string color)
                {
                    var dot = new Ellipse { Width = 22, Height = 22, Margin = new Thickness(0, 0, 12, 0) };
                    dot.SetResourceReference(Shape.FillProperty, color);
                    legend.Children.Add(dot);
                    legend.Children.Add(new TextBlock { Text = label + "   " + Size(bytes), FontSize = 24, Margin = new Thickness(0, 0, 36, 0) });
                }
                Key(games.HasValue ? Words.Say("NagiCoreTextGames") : Words.Say("NagiCoreTextStorageUsed"), games ?? used, "NagiAccentBrush");
                if (games.HasValue) Key(Words.Say("NagiCoreTextOther"), used - games.Value, "NagiFocusBrush");
                Key(Words.Say("NagiCoreTextStorageAvailable"), Disk.Available, "NagiMutedInkBrush");
                if (!games.HasValue) legend.Children.Add(Text(Words.Say("NagiCoreTextStoragePartial"), 21));
                summary.Children.Add(legend);
            }
            else summary.Children.Add(Text(Words.Say(Disk.Disconnected ? "NagiCoreTextStorageDisconnected" : "NagiCoreTextStorageUnavailable"), 28));
            summary.Height = 148;
            summary.Margin = new Thickness(0, 16, 0, 16);
            panel.Children.Add(summary);
            var tools = Row(-1, 0);
            Put(tools, 0, Heading(Words.Say("NagiCoreTextStorageInstalled")));
            Put(tools, 1, ActionButton(SortName(sort), OpenSort, "NagiIconArrowUpDown"));
            panel.Children.Add(tools);
            var headers = Row(-1, 258, 174);
            headers.Margin = new Thickness(20, 16, 48, 16);
            Put(headers, 0, Text(Words.Say("NagiCoreTextStorageGame"), 22));
            Put(headers, 1, Text(Words.Say("NagiCoreTextLastPlayed"), 22));
            Put(headers, 2, Text(Words.Say("NagiCoreTextStorageSize"), 22)).HorizontalAlignment = HorizontalAlignment.Right;
            panel.Children.Add(headers);
            if (Game == null) panel.Children.Add(Text(Words.Say("NagiCoreTextStorageEmpty"), 26));
            gameStart = WindowStart(gameStart, gameIndex, Disk.Games.Count, Page);
            var rows = Row(-1, 12);
            panel.Children.Add(rows);
            var list = Put(rows, 0, new StackPanel());
            if (Disk.Games.Count > Page)
            {
                var track = Put(rows, 1, new Grid { Margin = new Thickness(1, 0, 1, 15) });
                var rail = new Border { CornerRadius = new CornerRadius(5), Opacity = 0.16 };
                rail.SetResourceReference(Border.BackgroundProperty, "NagiInkBrush");
                track.Children.Add(rail);
                double thumb = Math.Max(26, 520d * Page / Disk.Games.Count);
                var marker = new Border { VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(5),
                    Height = thumb, Margin = new Thickness(0, (520 - thumb) * gameStart / (Disk.Games.Count - Page), 0, 0) };
                marker.SetResourceReference(Border.BackgroundProperty, "NagiMutedInkBrush");
                track.Children.Add(marker);
            }
            for (int i = gameStart; i < Math.Min(Disk.Games.Count, gameStart + Page); i++)
            {
                int index = i;
                var game = Disk.Games[i];
                var content = Row(130, -1, 258, 174);
                Put(content, 0, Picture(game.Cover, 106, 78));
                Put(content, 1, Text(game.Name, 28, true)).Margin = new Thickness(0, 0, 24, 0);
                Put(content, 2, Text(Played(game), 25));
                Put(content, 3, Text(SizeOf(game), 27, true)).HorizontalAlignment = HorizontalAlignment.Right;
                var button = Button(content, () => { gameIndex = index; layer = Layer.Games; Accept(); }, 92,
                    index == gameIndex && (layer == Layer.Manage || layer == Layer.Confirm) ? "SelectedGame" : "Game");
                button.Margin = new Thickness(0, 0, 16, 15);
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
            shade.Children.Add(backing);
            canvas.Children.Add(shade);
            if (kind == layer && drawn != kind)
                new OverlayMotion(motion, shade, () => { }).Show(backing, x: kind == Layer.Manage ? 80 : 0, y: kind == Layer.Manage ? 0 : 18);
        }

        private Button Choice(string title, string icon = null, bool warning = false)
        {
            int at = choices.Count;
            var button = ActionButton(title, () =>
            {
                if (checking || loading) return;
                option = at;
                Accept();
            }, icon, warning, dialog: true);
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

        private void Drawer()
        {
            var stack = new StackPanel();
            stack.Children.Add(Heading(Words.Say("NagiCoreTextStorageManage")));
            var banner = Picture(string.IsNullOrEmpty(Game.Background) ? Game.Cover : Game.Background, 722, 280);
            banner.Margin = new Thickness(0, 22, 0, 22);
            banner.Children.Add(new Border { Background = new LinearGradientBrush(Colors.Transparent, Color.FromArgb(235, 4, 6, 18), 90) });
            var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(22) };
            caption.Children.Add(new TextBlock { Text = Game.Name, FontSize = 36, FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
            if (!string.IsNullOrWhiteSpace(Game.Provider))
                caption.Children.Add(new TextBlock { Text = Game.Provider, FontSize = 24, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis });
            banner.Children.Add(caption);
            stack.Children.Add(banner);
            var stats = Row(-1, 185, 202);
            var names = new[] { Words.Say("NagiCoreTextStorageOn"), Words.Say("NagiCoreTextStorageSize"), Words.Say("NagiCoreTextLastPlayed") };
            var location = Title(Disk);
            var values = new[] { location.Length > 19 ? Disk.Root ?? Unknown : location, SizeOf(Game), Played(Game) };
            for (int i = 0; i < 3; i++)
            {
                var group = Put(stats, i, new StackPanel { Margin = new Thickness(6) });
                group.Children.Add(Text(names[i], 22, false, "NagiMutedInkBrush"));
                group.Children.Add(Text(values[i], 28, true));
            }
            stack.Children.Add(stats);
            var preview = Row(-1, 0);
            preview.Margin = new Thickness(0, 24, 0, 12);
            Put(preview, 0, Text(Words.Say("NagiCoreTextStoragePreview"), 22));
            var recovery = verified && !Game.Busy ? Disk.Recovery(Game) : null;
            Put(preview, 1, Text(recovery.HasValue ? Words.Say("NagiCoreTextStorageAfter", Size(Disk.Available),
                Size(Disk.Available + recovery.Value)) : Unknown, 22, true));
            stack.Children.Add(preview);
            if (recovery.HasValue) stack.Children.Add(Meter(Disk, Disk.Available, recovery.Value, true, 22));
            var reason = Text(!canShowDetails() ? Words.Say("NagiCoreTextStorageNoDetails") : !verified ? Words.Say("NagiCoreTextStorageNoFolder") :
                Game.Busy ? Words.Say("NagiCoreTextStorageBusy") : "", 21, false, "NagiMutedInkBrush");
            reason.Height = 48;
            stack.Children.Add(reason);
            var view = Choice(Words.Say("NagiCoreTextStorageDetails"), "NagiIconInfo");
            if (!canShowDetails()) view.Opacity = 0.5;
            stack.Children.Add(view);
            var folder = Choice(Words.Say("NagiCoreTextStorageFolder"), "NagiStorageFolder");
            var uninstall = Choice(Words.Say("NagiCoreTextStorageRemove"), "NagiIconTrash2", true);
            if (!verified) folder.Opacity = 0.5;
            if (!verified || Game.Busy) uninstall.Opacity = 0.5;
            stack.Children.Add(folder);
            stack.Children.Add(uninstall);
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
            Put(heading, 0, Icon("NagiIconTrash2", 46)).SetResourceReference(Shape.StrokeProperty, "NagiWarningBrush");
            var title = Put(heading, 1, Heading(Words.Say("NagiCoreTextStorageConfirm", Game.Name)));
            title.TextWrapping = TextWrapping.Wrap;
            title.MaxHeight = 172;
            stack.Children.Add(heading);
            var body = Text(Words.Say("NagiCoreTextStoragePrompt", string.IsNullOrWhiteSpace(Game.Provider) ? "Playnite" : Game.Provider,
                Title(Disk)), 28);
            body.TextWrapping = TextWrapping.Wrap;
            body.Margin = new Thickness(0, 26, 0, 26);
            stack.Children.Add(body);
            var estimate = Row(60, -1, 0);
            Put(estimate, 0, Icon("NagiStorageDrive", 36));
            Put(estimate, 1, Text(Words.Say("NagiCoreTextStorageEstimate"), 27));
            var bytes = Disk.Recovery(Game);
            Put(estimate, 2, Text(bytes.HasValue ? Size(bytes.Value) : Unknown, 32, true));
            stack.Children.Add(Card(estimate, 18));
            var actions = Row(-1, 24, -1);
            actions.Margin = new Thickness(0, 22, 0, 0);
            Put(actions, 0, Choice(Words.Say("NagiCoreTextCancel")));
            Put(actions, 2, Choice(Words.Say("NagiCoreTextStorageUninstall"), "NagiIconTrash2", warning: true));
            stack.Children.Add(actions);
            var card = Card(stack, 42);
            card.Width = 960;
            card.VerticalAlignment = VerticalAlignment.Center;
            Overlay(card, Layer.Confirm);
        }
    }
}
