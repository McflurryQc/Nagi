using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static Nagi.Core.SectionControls;

namespace Nagi.Core
{
    internal sealed partial class ReplayScreen
    {
        private static StackPanel Metric(string name, string value, string icon = null)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 6, 56, 6) };
            var caption = Caption(name);
            if (icon == null) panel.Children.Add(caption);
            else
            {
                var glyph = Glyph(icon);
                glyph.Width = glyph.Height = 18;
                glyph.Stretch = Stretch.Uniform;
                caption.Margin = new Thickness(8, 0, 0, 0);
                panel.Children.Add(Row(glyph, caption));
            }
            panel.Children.Add(Label(value, "NagiHeadingText"));
            return panel;
        }

        private UniformGrid Totals(bool extended)
        {
            var row = new UniformGrid { Rows = 1 };
            row.Children.Add(Metric(Words.Say("NagiCoreTextSmartPlaytime"), Duration(stats.Total.Seconds), "NagiIconClock"));
            row.Children.Add(Metric(GamesLabel, Number(stats.Games), "NagiIconLibrary"));
            row.Children.Add(Metric(SessionsLabel, Number(stats.Total.Sessions), "NagiIconGamepad2"));
            if (extended && unlocks?.Unlocks != null) row.Children.Add(Metric(AchievementsLabel, Number(unlocks.Unlocks.Value), "NagiIconTrophy"));
            row.Children.Add(extended ? Metric(LongestLabel, Duration(stats.Longest), "NagiIconHourglass")
                : Metric(ActiveLabel, Number(stats.Total.Days), "NagiIconSun"));
            return row;
        }

        private Grid Dashboard()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(220) });
            grid.Children.Add(Card(Totals(true)));
            var middle = new Grid { Margin = new Thickness(0, 20, 0, 20) };
            middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(890) });
            middle.ColumnDefinitions.Add(new ColumnDefinition());
            middle.Children.Add(Card(Rankings(142)));
            var chart = Card(Chart());
            chart.Margin = new Thickness(20, 0, 0, 0);
            Grid.SetColumn(chart, 1);
            middle.Children.Add(chart);
            Grid.SetRow(middle, 1);
            grid.Children.Add(middle);
            var calendar = Calendar();
            Grid.SetRow(calendar, 2);
            grid.Children.Add(calendar);
            sequence.AddRange(grid.Children.OfType<FrameworkElement>());
            return grid;
        }

        private DockPanel Chart()
        {
            bool year = stats.Period.Month == 0;
            var chart = new DockPanel();
            var title = Label(year ? Words.Say("NagiCoreTextReplayByMonth") : Words.Say("NagiCoreTextReplayByDay"), "NagiSectionHeadingText");
            DockPanel.SetDock(title, Dock.Top);
            chart.Children.Add(title);
            var peak = stats.Bars[stats.PeakBar];
            var period = year ? Words.Culture.DateTimeFormat.GetMonthName(stats.PeakBar + 1) : Date(stats.Peak);
            var peakLabel = Label(Words.Say("NagiCoreTextReplayChartPeak", period, Duration(peak)));
            peakLabel.Margin = new Thickness(0, 14, 0, 0);
            DockPanel.SetDock(peakLabel, Dock.Bottom);
            chart.Children.Add(peakLabel);
            var bars = new UniformGrid { Rows = 1, Margin = new Thickness(0, 24, 0, 0) };
            chart.Children.Add(bars);
            for (int i = 0; i < stats.Bars.Length; i++)
            {
                var column = new DockPanel();
                var text = year ? Words.Culture.DateTimeFormat.GetAbbreviatedMonthName(i + 1) : Number(i + 1);
                var caption = Label(text, "NagiCaptionText");
                caption.HorizontalAlignment = HorizontalAlignment.Center;
                caption.Margin = new Thickness(0, 8, 0, 0);
                DockPanel.SetDock(caption, Dock.Bottom);
                column.Children.Add(caption);
                var plot = new Grid();
                double share = stats.Bars[i] / (double)peak;
                plot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1 - share, GridUnitType.Star) });
                plot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(share, GridUnitType.Star) });
                var bar = Fill(i == stats.PeakBar ? "NagiAccentBrush" : "NagiMutedInkBrush");
                bar.Margin = new Thickness(year ? 5 : 2, 0, year ? 5 : 2, 0);
                Grid.SetRow(bar, 1);
                plot.Children.Add(bar);
                this.bars.Add(bar);
                column.Children.Add(plot);
                bars.Children.Add(column);
            }
            return chart;
        }

        private static Border Level(int level)
        {
            var cell = Fill(level < 0 ? "NagiBackgroundBrush" : level == 0 ? "NagiGlassBorderBrush" : "NagiAccentBrush");
            cell.Margin = new Thickness(1.5);
            if (level > 0) cell.Opacity = level / 4.0;
            if (level == -1)
            {
                cell.SetResourceReference(Border.BorderBrushProperty, "NagiMutedInkBrush");
                cell.BorderThickness = new Thickness(1);
            }
            return cell;
        }

        private Border Calendar()
        {
            var body = new DockPanel { Height = 176 };
            var key = new StackPanel { Width = 320, VerticalAlignment = VerticalAlignment.Center };
            key.Children.Add(Label(Words.Say("NagiCoreTextReplayCalendar"), "NagiSectionHeadingText"));
            key.Children.Add(Caption(ActiveLabel + "   " + Number(stats.Total.Days)));
            var legend = Row();
            legend.Margin = new Thickness(0, 10, 0, 0);
            for (int i = 0; i <= 4; i++)
            {
                var box = Level(i);
                box.Width = box.Height = 16;
                var label = Label(i == 0 ? "0" : (i == 1 ? "<1" : i == 4 ? "3+" : Number(i - 1) + "–" + Number(i)), "NagiCaptionText");
                label.Margin = new Thickness(2, 0, 10, 0);
                legend.Children.Add(box);
                legend.Children.Add(label);
            }
            key.Children.Add(legend);
            key.Children.Add(Caption(Words.Say("NagiCoreTextReplayLegend")));
            body.Children.Add(key);
            var details = new StackPanel { Width = 260, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(32, 0, 0, 0) };
            DockPanel.SetDock(details, Dock.Right);
            details.Children.Add(Caption(StreakLabel));
            details.Children.Add(Label(Streak));
            details.Children.Add(Caption(PeakLabel));
            details.Children.Add(Label(Date(stats.Peak) + " · " + Duration(stats.Dates[stats.Peak].Seconds)));
            body.Children.Add(details);
            if (stats.Period.Month != 0)
            {
                body.Children.Add(MonthTiles());
                return Card(body);
            }
            // A year is one column per week, as in the yearly mockup.
            var calendar = new Grid();
            int columns = stats.Columns;
            for (int i = 0; i < columns; i++) calendar.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i <= 7; i++) calendar.RowDefinitions.Add(new RowDefinition());
            void Add(UIElement element, int x, int y, int span = 1)
            {
                Grid.SetColumn(element, x);
                Grid.SetRow(element, y);
                Grid.SetColumnSpan(element, span);
                calendar.Children.Add(element);
            }
            for (int i = 0; i < stats.Levels.Length; i++)
            {
                int position = stats.Offset + i;
                var date = stats.Period.Start.AddDays(i);
                int x = position / 7;
                if (date.Day == 1)
                    Add(Label(date.ToString("MMM", Words.Culture), "NagiCaptionText"), x, 0, Math.Min(4, columns - x));
                Add(Level(stats.Levels[i]), x, 1 + position % 7);
            }
            body.Children.Add(calendar);
            return Card(body);
        }

        // A month reads as numbered day tiles in two rows, as in the monthly mockup.
        private UniformGrid MonthTiles()
        {
            var tiles = new UniformGrid { Rows = 2, Columns = (stats.Levels.Length + 1) / 2, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < stats.Levels.Length; i++)
            {
                var level = stats.Levels[i];
                var cell = Level(level);
                cell.Margin = new Thickness(0);
                cell.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadiusInner");
                var number = Label(Number(i + 1), "NagiLabelText");
                number.HorizontalAlignment = HorizontalAlignment.Center;
                number.FontWeight = FontWeights.SemiBold;
                if (level >= 3) number.SetResourceReference(TextBlock.ForegroundProperty, "NagiBackgroundBrush");
                else if (level < 0) number.SetResourceReference(TextBlock.ForegroundProperty, "NagiMutedInkBrush");
                tiles.Children.Add(new Grid { Height = 48, Margin = new Thickness(3), Children = { cell, number } });
            }
            return tiles;
        }

        private void StoryControls(DockPanel footerPanel)
        {
            var previous = Styled(IconButton("NagiIconChevronLeft", Words.Say("NagiCoreTextBack"), () => Act(NagiAction.MoveLeft), false), GlassStyle);
            previous.Padding = new Thickness(0);
            previous.IsEnabled = nav.Chapter > 0;
            var nextText = nav.Last ? Words.Say("NagiCoreTextReplayFinish") : Words.Say("NagiCoreTextNext");
            next = Styled(ActionButton(nextText, () => Act(NagiAction.Confirm)), MainStyle);
            next.Content = nextText;
            var buttons = Row(previous, next);
            DockPanel.SetDock(buttons, Dock.Right);
            footerPanel.Children.Add(buttons);
            footerPanel.Children.Add(Label(Number(nav.Chapter + 1) + " / " + Number(nav.Chapters.Length) + "   ·   " + ChapterTitle()));
        }

        private string ChapterTitle()
        {
            switch (nav.Chapters[nav.Chapter])
            {
                case ReplayPart.Opening: return Title;
                case ReplayPart.Totals: return Words.Say("NagiCoreTextSmartPlaytime");
                case ReplayPart.Favorite: return Words.Say("NagiCoreTextReplayFavorite");
                case ReplayPart.Rankings: return Words.Say("NagiCoreTextMostPlayed");
                case ReplayPart.Calendar: return PeakLabel;
                case ReplayPart.Habits: return Words.Say("NagiCoreTextReplayHabits");
                case ReplayPart.Achievements: return AchievementsLabel;
                case ReplayPart.Captures: return Words.Say("NagiCoreTextCaptures");
                default: return Words.Say("NagiCoreTextReplaySummary");
            }
        }

        private DockPanel Story()
        {
            var panel = new DockPanel();
            var track = new UniformGrid { Rows = 1, Height = 6 };
            for (int i = 0; i < nav.Chapters.Length; i++)
            {
                var segment = Fill(i <= nav.Chapter ? (i == nav.Chapter ? "NagiAccentBrush" : "NagiInkBrush") : "NagiGlassBorderBrush");
                segment.Margin = new Thickness(0, 0, 10, 0);
                if (i == nav.Chapter)
                {
                    var under = Fill("NagiGlassBorderBrush");
                    under.Margin = segment.Margin;
                    track.Children.Add(new Grid { Children = { under, segment } });
                    progress = segment;
                }
                else track.Children.Add(segment);
            }
            DockPanel.SetDock(track, Dock.Bottom);
            panel.Children.Add(track);
            var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var caption = Label(ChapterTitle(), "NagiBodyText");
            caption.SetResourceReference(TextBlock.ForegroundProperty, "NagiAccentBrush");
            caption.Margin = new Thickness(0, 0, 0, 14);
            body.Children.Add(caption);
            TextBlock Hero(string title)
            {
                var text = Label(title, title.Length > 30 ? "NagiTitleText" : "NagiDisplayText");
                text.TextWrapping = TextWrapping.Wrap;
                text.MaxHeight = 250;
                text.Margin = new Thickness(0, 0, 0, 34);
                body.Children.Add(text);
                return text;
            }
            var top = stats.Top[0];
            UIElement group = null;
            switch (nav.Chapters[nav.Chapter])
            {
                case ReplayPart.Opening:
                    Hero(Words.Say(nav.Period.Month == 0 ? "NagiCoreTextReplayYourYear" : "NagiCoreTextReplayYourMonth"));
                    body.Children.Add(Label(nav.Period + "   ·   " + GameCount, "NagiHeadingText"));
                    break;
                case ReplayPart.Totals:
                    var played = Hero(Words.Say("NagiCoreTextSessionPlayed0", Duration(stats.Total.Seconds)));
                    CountUp(played, stats.Total.Seconds, value => Words.Say("NagiCoreTextSessionPlayed0", Duration(value)));
                    body.Children.Add(Card(Totals(false)));
                    break;
                case ReplayPart.Favorite:
                    var logo = Logo(top.Game.Id);
                    if (logo.IsCompleted && logo.Result != null) body.Children.Add(LogoImage(logo.Result, top.Game.Name));
                    else ShowLogoLater(logo, Hero(top.Game.Name), body, top.Game.Name);
                    body.Children.Add(Row(Metric(Words.Say("NagiCoreTextSmartPlaytime"), Duration(top.Seconds)),
                        Metric(SessionsLabel, Number(top.Sessions)), Metric(ActiveLabel, Number(top.Days)),
                        Metric(Words.Say("NagiCoreTextReplayShare"), (stats.Share / 100d).ToString("P0", Words.Culture))));
                    break;
                case ReplayPart.Rankings:
                    group = Rankings(292, heading: false);
                    body.Children.Add(group);
                    break;
                case ReplayPart.Calendar:
                    Hero(Date(stats.Peak));
                    var peak = stats.Dates[stats.Peak];
                    body.Children.Add(Row(Metric(Words.Say("NagiCoreTextSmartPlaytime"), Duration(peak.Seconds)), Metric(SessionsLabel, Number(peak.Sessions))));
                    body.Children.Add(Calendar());
                    break;
                case ReplayPart.Habits:
                    Hero(StreakLabel + "  ·  " + Streak);
                    var hour = stats.Block * 6;
                    body.Children.Add(Card(new UniformGrid { Rows = 1, Children = {
                        Metric(Words.Say("NagiCoreTextReplayTime"), stats.Period.Start.AddHours(hour).ToString("t", Words.Culture)
                            + " – " + stats.Period.Start.AddHours(hour + 6).ToString("t", Words.Culture)),
                        Metric(LongestLabel, Duration(stats.Longest)), Metric(Words.Say("NagiCoreTextReplayAverage"), Duration(stats.Average)) } }));
                    break;
                case ReplayPart.Achievements:
                    var earned = Hero(Earned);
                    CountUp(earned, (ulong)unlocks.Unlocks.Value,
                        value => Words.Count((long)value, "NagiCoreText0AchievementUnlocked", "NagiCoreText0AchievementsUnlocked"));
                    body.Children.Add(Card(new UniformGrid { Rows = 1, Children = { Metric(GamesLabel, Number(unlocks.Games)),
                        Metric(Words.Say("NagiCoreTextReplayHighest"), Number(unlocks.Highest)),
                        Metric(Words.Say("NagiCoreTextReplayUnlockDays"), Number(unlocks.Days)) } }));
                    break;
                case ReplayPart.Captures:
                    var photos = Row();
                    foreach (var picture in captures.Pictures)
                    {
                        var photo = new StackPanel { Width = 548, Margin = new Thickness(0, 0, 24, 0) };
                        photo.Children.Add(new Image { Source = picture.Value, Height = 320 });
                        photo.Children.Add(Label(picture.Key));
                        photos.Children.Add(photo);
                        rising.Add(photo);
                    }
                    group = photos;
                    body.Children.Add(photos);
                    break;
                case ReplayPart.Summary:
                    var summary = new StackPanel { Width = 960 };
                    summary.Children.Add(Label(Title + "   ·   " + nav.Period, "NagiHeadingText"));
                    summary.Children.Add(Label(Words.Say("NagiCoreTextSessionPlayed0", Duration(stats.Total.Seconds)), "NagiTitleText"));
                    var totals = new UniformGrid { Rows = 1, Children = { Metric(GamesLabel, Number(stats.Games)), Metric(ActiveLabel, Number(stats.Total.Days)) } };
                    if (unlocks?.Unlocks != null) totals.Children.Add(Metric(AchievementsLabel, Number(unlocks.Unlocks.Value)));
                    summary.Children.Add(totals);
                    summary.Children.Add(Rankings(144, true));
                    var card = Card(summary);
                    card.HorizontalAlignment = HorizontalAlignment.Left;
                    body.Children.Add(card);
                    break;
            }
            panel.Children.Add(body);
            // Covers and pictures rise on their own, so their row is left out of the text sequence.
            sequence.AddRange(body.Children.OfType<FrameworkElement>().Where(child => child != group));
            return panel;
        }

        private static Image LogoImage(ImageSource logo, string name)
        {
            var image = new Image { Source = logo, Stretch = Stretch.Uniform, MaxHeight = 220, MaxWidth = 820,
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 34) };
            image.SetResourceReference(UIElement.EffectProperty, "NagiGameLogoShadow");
            AutomationProperties.SetName(image, name);
            return image;
        }

        // The name holds the place until the logo is decoded, then the logo takes over in the same spot.
        private async void ShowLogoLater(Task<ImageSource> logo, TextBlock name, Panel body, string title)
        {
            var picture = await logo;
            if (picture == null || !Open || name.Parent != body) return;
            var image = LogoImage(picture, title);
            body.Children.Insert(body.Children.IndexOf(name), image);
            body.Children.Remove(name);
            motion.Reveal(image, opacity: 0);
        }
    }
}
