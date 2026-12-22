using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nagi.Core
{
    // The pages Manage trailer's Steam and YouTube pickers share inside the widened Game settings menu.
    internal static class TrailerPickerLayout
    {
        // Sized so a header, the media, a status line and one row fit within the game menu's height.
        internal const double VideoWidth = 640;
        internal const double VideoHeight = VideoWidth * 9 / 16;
        private const double ThumbnailWidth = 160;
        private const double ThumbnailHeight = ThumbnailWidth * 9 / 16;
        private const double ListHeight = 520;
        private const double TitleLineHeight = 26;

        internal static StackPanel Page(GameSettingsSubmenu submenu, string caption, string subtitle = null)
        {
            var page = new StackPanel();
            page.Children.Add(submenu.CreateHeader(caption));
            if (!string.IsNullOrEmpty(subtitle))
            {
                var text = submenu.CreateText();
                text.Text = subtitle;
                page.Children.Add(text);
            }
            return page;
        }

        // A muted line over a bar: indeterminate while waiting, filled as a percentage while downloading.
        internal static StackPanel Status(GameSettingsSubmenu submenu, string message, out TextBlock text, out ProgressBar bar)
        {
            var status = new StackPanel { Margin = new Thickness(0, 12, 0, 12) };
            text = submenu.CreateText();
            text.Text = message;
            bar = new ProgressBar
            {
                IsIndeterminate = true,
                Height = 6,
                Margin = new Thickness(24, 6, 24, 0),
                BorderThickness = new Thickness(0),
                Maximum = 100
            };
            bar.SetResourceReference(Control.ForegroundProperty, "NagiAccentBrush");
            bar.SetResourceReference(Control.BackgroundProperty, "NagiGlassBrush");
            status.Children.Add(text);
            status.Children.Add(bar);
            return status;
        }

        internal static ScrollViewer List(Panel rows) => new ScrollViewer
        {
            MaxHeight = ListHeight,
            Content = rows,
            Focusable = false,
            Margin = new Thickness(0, 8, 0, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
        };

        internal static ButtonBase Option(GameSettingsSubmenu submenu, Uri thumbnail, string title, string details, Action act)
        {
            var content = new Grid { Margin = new Thickness(-8, 12, 0, 12) };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.Children.Add(Picture(thumbnail, ThumbnailWidth, ThumbnailHeight));

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 0, 0) };
            Grid.SetColumn(text, 1);
            var heading = RowText(title, "NagiTextBody", FontWeights.SemiBold);
            heading.TextWrapping = TextWrapping.Wrap;
            heading.TextTrimming = TextTrimming.WordEllipsis;
            heading.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            heading.LineHeight = TitleLineHeight;
            heading.MaxHeight = TitleLineHeight * 2;
            text.Children.Add(heading);
            if (!string.IsNullOrEmpty(details))
            {
                var line = RowText(details, "NagiTextLabel", FontWeights.Normal);
                line.Opacity = 0.7;
                line.TextTrimming = TextTrimming.CharacterEllipsis;
                line.Margin = new Thickness(0, 6, 0, 0);
                text.Children.Add(line);
            }
            content.Children.Add(text);

            // Content set from code inherits from the button rather than the row's fill, so it follows the fill's
            // logical focus itself; keyboard focus leaves while a confirmation window is open.
            var row = submenu.CreateRow(content, act);
            void Paint()
            {
                var ink = row.IsFocused ? "NagiOnFocusBrush" : "NagiInkBrush";
                foreach (var line in text.Children.OfType<TextBlock>()) line.SetResourceReference(TextBlock.ForegroundProperty, ink);
            }
            row.GotFocus += (s, e) => Paint();
            row.LostFocus += (s, e) => Paint();
            return row;
        }

        private static TextBlock RowText(string value, string sizeKey, FontWeight weight)
        {
            var text = new TextBlock { Text = value, FontWeight = weight };
            text.SetResourceReference(TextBlock.FontFamilyProperty, "NagiFont");
            text.SetResourceReference(TextBlock.FontSizeProperty, sizeKey);
            text.SetResourceReference(TextBlock.ForegroundProperty, "NagiInkBrush");
            return text;
        }

        internal static Border Picture(Uri image, double width, double height)
        {
            var picture = new Border { Width = width, Height = height, ClipToBounds = true };
            picture.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadiusInner");
            picture.SetResourceReference(Border.BackgroundProperty, "NagiGlassBrush");
            if (image == null) return picture;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = image;
            bitmap.DecodePixelWidth = (int)(width * 2);
            bitmap.EndInit();
            var fill = new Border { Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill } };
            fill.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadiusInner");
            picture.Child = fill;
            return picture;
        }

        private static readonly Thickness MediaMargin = new Thickness(24, 12, 24, 4);

        internal static Border Poster(Uri image)
        {
            var poster = Picture(image, VideoWidth, VideoHeight);
            poster.Margin = MediaMargin;
            return poster;
        }

        internal static Grid Video()
        {
            var frame = new Grid
            {
                Width = VideoWidth,
                Height = VideoHeight,
                Background = Brushes.Black,
                Margin = MediaMargin,
                ClipToBounds = true
            };
            frame.Clip = new RectangleGeometry(new Rect(0, 0, VideoWidth, VideoHeight), 10, 10);
            return frame;
        }
    }
}
