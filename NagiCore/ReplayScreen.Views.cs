using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using static Nagi.Core.SectionControls;

namespace Nagi.Core
{
    internal sealed partial class ReplayScreen
    {
        private readonly Dictionary<ReplayFocus, Button> actions = new Dictionary<ReplayFocus, Button>();
        private readonly Dictionary<int, Button> choices = new Dictionary<int, Button>();
        private readonly List<Border> covers = new List<Border>();
        private Button next;
        private UIElement content;
        private ItemsControl footer;

        private static string Number(int n) => n.ToString("N0", Words.Culture);
        private static string Duration(ulong seconds) => MetaText.Duration(seconds);
        private static string Date(DateTime date) => Dates.Day(date, DateTime.Now);
        private static string Title => Words.Say("NagiCoreTextReplay");
        private static string PeakLabel => Words.Say("NagiCoreTextReplayPeak");
        private static string StreakLabel => Words.Say("NagiCoreTextReplayStreak");
        private static string ActiveLabel => Words.Say("NagiCoreTextReplayActive");
        private static string SessionsLabel => Words.Say("NagiCoreTextReplaySessions");
        private static string LongestLabel => Words.Say("NagiCoreTextReplayLongest");
        private static string AchievementsLabel => Words.Say("NagiCoreTextAchievements");
        private static string GamesLabel => Words.Say("NagiCoreTextGames");
        private string Streak => Words.Count(stats.Streak, "NagiCoreTextReplayDay", "NagiCoreTextReplayDays");
        private string GameCount => Words.Count(stats.Games, "NagiCoreText0Game", "NagiCoreText0Games");
        private string Earned => Words.Count(unlocks.Unlocks.Value, "NagiCoreText0AchievementUnlocked", "NagiCoreText0AchievementsUnlocked");

        private static StackPanel Row(params UIElement[] items)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var item in items) row.Children.Add(item);
            return row;
        }

        // A shared icon that takes the button's text colour, so it stays visible on the focused fill.
        private static Path Glyph(string key)
        {
            var glyph = new Path { Width = 24, Height = 24, Stretch = Stretch.None, StrokeThickness = 2, VerticalAlignment = VerticalAlignment.Center,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            glyph.SetResourceReference(Path.DataProperty, key);
            glyph.SetBinding(Shape.StrokeProperty, new Binding { Path = new PropertyPath(TextElement.ForegroundProperty), RelativeSource = RelativeSource.Self });
            return glyph;
        }

        private static Button IconButton(string key, string text, Action run, bool label = true)
        {
            var button = ActionButton(text, run);
            if (!label) { button.Content = Glyph(key); return button; }
            var name = Label(text, "NagiDialogActionText");
            name.Margin = new Thickness(10, 0, 0, 0);
            button.Content = Row(Glyph(key), name);
            return button;
        }

        // Over the art, actions follow the game page: one main action, then glass buttons and glass cards.
        private const string MainStyle = "NagiCompactMainActionStyle";
        private const string GlassStyle = "NagiCompactGlassButtonStyle";

        private static Button Styled(Button button, string style)
        {
            button.ClearValue(FrameworkElement.HeightProperty);
            button.SetResourceReference(FrameworkElement.StyleProperty, style);
            // Labels and icons take the button's colour, which the glass styles leave to the system default.
            if (style != MainStyle) button.SetResourceReference(Control.ForegroundProperty, "NagiInkBrush");
            return button;
        }

        private static Border Card(UIElement child, bool dialog = false)
        {
            var box = new Border { Child = child, Padding = dialog ? new Thickness(36, 32, 36, 32) : new Thickness(26, 20, 26, 20) };
            box.SetResourceReference(FrameworkElement.StyleProperty, dialog ? "NagiDialogGlassStyle" : "NagiCardGlassStyle");
            box.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
            return box;
        }

        private static Border Fill(string brush)
        {
            var box = new Border();
            box.SetResourceReference(Border.BackgroundProperty, brush);
            return box;
        }

        private void ClearControls()
        {
            actions.Clear();
            choices.Clear();
            covers.Clear();
            next = null;
            footer = null;
        }

        internal void Focus()
        {
            if (!Open || !canFocus()) return;
            Button target;
            if (nav.View == ReplayView.Picker) choices.TryGetValue(nav.YearFocus ? -1 : nav.Draft, out target);
            else if (nav.View == ReplayView.Story) target = next;
            else actions.TryGetValue(nav.View == ReplayView.Stats ? ReplayFocus.Period : nav.Focus, out target);
            if (target == null) host.Focus();
            else if (target.IsLoaded) target.Focus();
            else host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (Open && target.IsVisible && canFocus()) target.Focus();
            }), DispatcherPriority.Loaded);
        }

        private void Render()
        {
            if (!Open) return;
            ClearControls();
            StopCounter();
            if (art == null) BuildArt();
            var leaving = content;
            foreach (var stray in host.Children.OfType<UIElement>().Where(child => child != art && child != leaving).ToList())
                host.Children.Remove(stray);
            var view = nav.View == ReplayView.Picker ? nav.PickerOwner : nav.View;
            bool story = view == ReplayView.Story;
            ShowArt(ArtFor(view, nav.Chapter));
            var canvas = new Grid { Width = 1920, Height = 1080 };
            canvas.SetResourceReference(TextBlock.FontFamilyProperty, "NagiFont");
            canvas.SetResourceReference(TextBlock.ForegroundProperty, "NagiInkBrush");
            content = new Viewbox { Child = canvas };
            host.Children.Add(content);
            var page = new DockPanel { Margin = new Thickness(96, 28, 96, 32) };
            canvas.Children.Add(page);
            var header = new Grid { Margin = new Thickness(0, 0, 0, 24) };
            DockPanel.SetDock(header, Dock.Top);
            page.Children.Add(header);
            var bar = new StackPanel();
            header.Children.Add(bar);
            var back = new Button { Content = view == ReplayView.Landing ? leaveName ?? Words.Say("NagiCoreTextActivity") : Title,
                HorizontalAlignment = HorizontalAlignment.Left };
            back.SetResourceReference(FrameworkElement.StyleProperty, "NagiSectionBackButtonStyle");
            back.Click += (s, e) => Act(NagiAction.Back);
            bar.Children.Add(back);
            if (!story)
            {
                // The back pill already reads Nagi Replay on Full stats, so the title names the page itself.
                var title = Label(view == ReplayView.Stats ? Words.Say("NagiCoreTextReplayStats") : Title, "NagiTitleText");
                title.Margin = new Thickness(0, 12, 0, 0);
                bar.Children.Add(title);
            }
            if (history != null && nav.Periods.Length > 0)
            {
                // The period sits over the art's brightest corner, so it is glass, as the mockup gives it.
                FrameworkElement controls;
                if (story)
                {
                    var label = Row(Label(nav.Period.ToString()));
                    label.Margin = new Thickness(22, 12, 22, 12);
                    var pill = new Border { Child = label };
                    pill.SetResourceReference(FrameworkElement.StyleProperty, "NagiGlassStyle");
                    pill.SetResourceReference(Border.CornerRadiusProperty, "NagiPillRadius");
                    controls = pill;
                }
                else
                {
                    controls = PeriodControls();
                    controls.Margin = new Thickness(0, 0, -8, 0);
                }
                controls.HorizontalAlignment = HorizontalAlignment.Right;
                controls.VerticalAlignment = VerticalAlignment.Bottom;
                header.Children.Add(controls);
            }
            var bottom = new DockPanel { Margin = new Thickness(0, 20, 0, 0) };
            DockPanel.SetDock(bottom, Dock.Bottom);
            page.Children.Add(bottom);
            footer = new ItemsControl { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Focusable = false };
            footer.SetResourceReference(ItemsControl.ItemsPanelProperty, "NagiHintsPanel");
            footer.SetResourceReference(ItemsControl.ItemTemplateProperty, "NagiHintTemplate");
            footer.SetResourceReference(UIElement.VisibilityProperty, "NagiFooterHintsVisibility");
            DockPanel.SetDock(footer, Dock.Right);
            bottom.Children.Add(footer);
            ShowHints();
            if (story) StoryControls(bottom);
            var notes = new List<string>();
            // Coverage is told where the period is introduced, not again on every chapter.
            bool opening = !story || nav.Chapters[nav.Chapter] == ReplayPart.Opening;
            if (opening && stats?.First > stats?.Period.Start) notes.Add(Words.Say("NagiCoreTextReplayFirst", Date(stats.First.Value)));
            if (stats?.Incomplete == true) notes.Add(Words.Say("NagiCoreTextSomeSessionHistoryCouldNotBeRead"));
            if (notes.Count > 0)
            {
                var notice = Caption(string.Join("   ·   ", notes));
                notice.Margin = new Thickness(0, 0, 0, 10);
                DockPanel.SetDock(notice, Dock.Top);
                page.Children.Add(notice);
            }
            if (stats == null || stats.Top.Length == 0)
            {
                page.Children.Add(Label(failed ? Words.Say("NagiCoreTextCouldNotReadYourSessionHistory") :
                    stats != null || history != null && history.First == null ? Words.Say("NagiCoreTextReplayEmpty") :
                    Words.Say("NagiCoreTextReadingSessionHistory"), "NagiHeadingText"));
            }
            else page.Children.Add(story ? (UIElement)Story() : view == ReplayView.Stats ? Dashboard() : Landing());
            if (nav.View == ReplayView.Picker)
            {
                page.IsEnabled = false;
                canvas.Children.Add(Picker());
            }
            ShowImages();
            Focus();
            Animate(leaving);
            PreloadArt();
        }

        private void ShowHints()
        {
            if (footer == null) return;
            var items = new List<Hint>();
            string Key(PadButton button) => ButtonLabels.For(button, hints.Style);
            if (nav.View != ReplayView.Story && nav.Periods.Length > 0)
            {
                items.Add(new Hint(Key(PadButton.LB), "NagiCoreTextReplayPeriod", Key(PadButton.RB)));
                items.Add(new Hint(Key(PadButton.A), "NagiCoreTextSelect"));
            }
            items.Add(new Hint(Key(PadButton.B), "NagiCoreTextBack"));
            footer.ItemsSource = items;
        }

        private Button ActionFor(ReplayFocus focus, string text)
        {
            var button = ActionButton(text, () =>
            {
                if (nav.View == ReplayView.Landing) nav.Focus = focus;
                Act(NagiAction.Confirm);
            });
            actions[focus] = button;
            return button;
        }

        private StackPanel PeriodControls()
        {
            var left = IconButton("NagiIconChevronLeft", Words.Say("NagiCoreTextReplayPeriod"), () => Act(NagiAction.PreviousTab), false);
            var right = IconButton("NagiIconChevronRight", Words.Say("NagiCoreTextReplayPeriod"), () => Act(NagiAction.NextTab), false);
            foreach (var arrow in new[] { left, right }) Styled(arrow, GlassStyle).Padding = new Thickness(0);
            left.IsEnabled = nav.Selected > 0;
            right.IsEnabled = nav.Selected + 1 < nav.Periods.Length;
            var period = Styled(ActionFor(ReplayFocus.Period, nav.Period.ToString()), GlassStyle);
            var name = Label(nav.Period.ToString(), "NagiDialogActionText");
            name.Margin = new Thickness(0, 0, 10, 0);
            period.Content = Row(name, Glyph("NagiIconChevronDown"));
            return Row(left, period, right);
        }

        private Grid Picker()
        {
            var overlay = new Grid();
            overlay.SetResourceReference(Panel.BackgroundProperty, "NagiScrimSoftBrush");
            var body = new StackPanel { Width = 780 };
            var dialog = Card(body, true);
            dialog.HorizontalAlignment = HorizontalAlignment.Center;
            dialog.VerticalAlignment = VerticalAlignment.Center;
            overlay.Children.Add(dialog);
            var heading = Label(Words.Say("NagiCoreTextReplayChoose"), "NagiHeadingText");
            heading.Margin = new Thickness(0, 0, 0, 16);
            body.Children.Add(heading);
            int year = nav.Periods[nav.Draft].Year;
            var selector = ActionButton(NumberYear(year), () => { nav.YearFocus = false; Focus(); });
            choices[-1] = selector;
            var years = Row(IconButton("NagiIconChevronLeft", Words.Say("NagiCoreTextReplayPeriod"), () => Act(NagiAction.PreviousTab), false), selector,
                IconButton("NagiIconChevronRight", Words.Say("NagiCoreTextReplayPeriod"), () => Act(NagiAction.NextTab), false));
            years.HorizontalAlignment = HorizontalAlignment.Center;
            body.Children.Add(years);
            var months = new UniformGrid { Columns = 3 };
            for (int i = 0; i < nav.Periods.Length; i++)
            {
                var p = nav.Periods[i];
                if (p.Year != year) continue;
                int index = i;
                var label = p.Month == 0 ? Words.Say("NagiCoreTextReplayYear", NumberYear(year))
                    : Words.Capitalized(Words.Culture.DateTimeFormat.GetMonthName(p.Month));
                var button = ActionButton((i == nav.Selected ? "✓   " : "") + label, () =>
                {
                    nav.YearFocus = false;
                    nav.Draft = index;
                    Act(NagiAction.Confirm);
                });
                choices[i] = button;
                if (p.Month == 0) body.Children.Add(button);
                else months.Children.Add(button);
            }
            body.Children.Add(months);
            body.Children.Add(ActionButton(Words.Say("NagiCoreTextCancel"), () => Act(NagiAction.Back)));
            return overlay;
        }

        private static string NumberYear(int year) => year.ToString("0000", Words.Culture);

        private Grid Landing()
        {
            var panel = new Grid();
            var summary = Words.Say("NagiCoreTextSessionPlayed0", Duration(stats.Total.Seconds)) + "   ·   " + GameCount;
            if (unlocks?.Unlocks != null) summary += "   ·   " + Earned;
            var intro = new StackPanel { Children = { Label(summary, "NagiHeadingText") } };
            var play = Styled(ActionFor(ReplayFocus.Play, Words.Say("NagiCoreTextReplayPlay")), MainStyle);
            play.Content = Words.Say("NagiCoreTextReplayPlay");
            var full = Styled(ActionFor(ReplayFocus.Stats, Words.Say("NagiCoreTextReplayStats")), GlassStyle);
            var name = Label(Words.Say("NagiCoreTextReplayStats"), "NagiDialogActionText");
            name.Margin = new Thickness(10, 0, 0, 0);
            full.Content = Row(Glyph("NagiIconChartColumns"), name);
            var buttons = Row(play, full);
            buttons.Margin = new Thickness(-8, 22, 0, 0);
            intro.Children.Add(buttons);
            panel.Children.Add(intro);
            var lower = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 200, 0, 0) };
            lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1030) });
            lower.ColumnDefinitions.Add(new ColumnDefinition());
            lower.Children.Add(Rankings(180));
            var list = new StackPanel { Margin = new Thickness(20, 0, 0, 0) };
            Grid.SetColumn(list, 1);
            lower.Children.Add(list);
            list.Children.Add(Label(Words.Say("NagiCoreTextReplayHighlights"), "NagiSectionHeadingText"));
            void Highlight(ReplayFocus focus, string icon, string title, string detail)
            {
                var button = Styled(ActionFor(focus, title + "   ·   " + detail), "NagiGlassCardButtonStyle");
                button.Height = 100;
                button.Margin = new Thickness(0, 18, 0, 0);
                var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center,
                    Children = { Label(title, "NagiLabelText"), Label(detail, "NagiDialogActionText") } };
                var row = new DockPanel { Width = 590 };
                var symbol = Glyph(icon);
                symbol.Margin = new Thickness(0, 0, 22, 0);
                DockPanel.SetDock(symbol, Dock.Left);
                row.Children.Add(symbol);
                var arrow = Glyph("NagiIconChevronRight");
                DockPanel.SetDock(arrow, Dock.Right);
                row.Children.Add(arrow);
                row.Children.Add(lines);
                button.Content = row;
                list.Children.Add(button);
            }
            Highlight(ReplayFocus.Peak, "NagiIconClock", PeakLabel, Date(stats.Peak) + " · " + Duration(stats.Dates[stats.Peak].Seconds));
            Highlight(ReplayFocus.Streak, "NagiIconMoonStar", StreakLabel, Streak);
            if (nav.HasUnlocks) Highlight(ReplayFocus.Unlocks, "NagiIconTrophy", AchievementsLabel, Earned);
            panel.Children.Add(lower);
            sequence.Add(intro);
            sequence.Add(list);
            return panel;
        }

        // The rankings chapter already names itself above, so it leaves out the heading.
        private StackPanel Rankings(double width, bool compact = false, bool heading = true)
        {
            var panel = new StackPanel();
            if (!compact && heading) panel.Children.Add(Label(Words.Say("NagiCoreTextMostPlayed"), "NagiSectionHeadingText"));
            var row = Row();
            row.Margin = new Thickness(0, heading ? 18 : 0, 0, 0);
            panel.Children.Add(row);
            foreach (var game in stats.Top)
            {
                var column = new StackPanel { Width = width, Margin = new Thickness(0, 0, 18, 0) };
                var tile = Fill("NagiSurfaceBrush");
                tile.Height = width * 1.5;
                tile.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadiusInner");
                var fallback = Label(game.Game.Name, "NagiLabelText");
                fallback.Margin = new Thickness(12);
                fallback.TextWrapping = TextWrapping.Wrap;
                tile.Child = fallback;
                var badge = Fill("NagiBackgroundBrush");
                badge.SetResourceReference(Border.CornerRadiusProperty, "NagiPillRadius");
                badge.HorizontalAlignment = HorizontalAlignment.Left;
                badge.VerticalAlignment = VerticalAlignment.Top;
                badge.Margin = new Thickness(8);
                badge.Padding = new Thickness(10, 4, 10, 4);
                badge.Child = Label(Number(covers.Count + 1), "NagiLabelText");
                column.Children.Add(new Grid { Children = { tile, badge } });
                covers.Add(tile);
                rising.Add(column);
                if (!compact)
                {
                    var time = Label(Duration(game.Seconds));
                    time.Margin = new Thickness(0, 10, 0, 0);
                    column.Children.Add(time);
                    // Narrow dashboard covers keep one line, so a second line is never cut by the card.
                    var name = Caption(game.Game.Name);
                    if (width >= 180)
                    {
                        name.TextWrapping = TextWrapping.Wrap;
                        name.MaxHeight = 48;
                    }
                    column.Children.Add(name);
                }
                row.Children.Add(column);
            }
            return panel;
        }

        private void ShowImages()
        {
            if (images == null) return;
            for (int i = 0; i < covers.Count; i++)
            {
                if (images[i] == null) continue;
                covers[i].Child = null;
                covers[i].Background = new ImageBrush(images[i]) { Stretch = Stretch.UniformToFill };
            }
        }
    }
}
