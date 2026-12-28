using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

using static Nagi.Core.SectionControls;

namespace Nagi.Core
{
    internal sealed partial class CollectionManager
    {
        private Button previewButton;
        private int previewStart;

        private bool restorePreview;

        private async void UpdateTemplateCounts()
        {
            var snapshot = Library.Snapshot;
            if (snapshot == null) return;
            int version = panelVersion;
            int count = templateCounts.Count;
            var counts = await Task.Run(() => Enumerable.Range(0, count)
                .Select(i => snapshot.Evaluate(SmartDefinition.Template(i)).Count).ToArray());
            if (!templates || version != panelVersion || snapshot != Library.Snapshot) return;
            for (int i = 0; i < counts.Length; i++)
                templateCounts[i].Text = SmartLabels.Problem(snapshot, SmartDefinition.Template(i)) == null
                    ? Words.Number(counts[i], "N0") : "—";
        }

        private async void RefreshPreview()
        {
            int version = ++evaluation;
            if (previewButton != null && smartRows.Remove(previewButton))
            {
                restorePreview = smartIndex == smartRows.Count;
                smartIndex = Math.Min(smartIndex, smartRows.Count - 1);
            }
            previewButton = null;
            right.Children.Clear();
            right.RowDefinitions.Clear();
            var snapshot = Library.Snapshot;
            var definition = templates ? SmartDefinition.Template(templateIndex) : Rules.Copy();
            var title = Words.Say(templates ? SmartLabels.Templates[templateIndex] : "NagiCoreTextSmartResults");
            var problemText = SmartLabels.Problem(snapshot, definition);
            if (snapshot == null)
            {
                right.Children.Add(Caption(problemText));
                return;
            }
            var loading = Caption(Words.Say("NagiCoreTextLoading"));
            right.Children.Add(loading);
            await Task.Delay(80);
            if (version != evaluation) return;
            var ids = await Task.Run(() => snapshot.Evaluate(definition));
            if (version != evaluation || !IsOpen) return;
            previewData = snapshot;
            matching = ids;
            right.Children.Clear();
            Rows(right, 56, 50, 0, 84);
            Put(right, 0, PaneTitle(title, problemText == null || ids.Count > 0 ? CountLabel(ids.Count) : "—"));
            var subtitle = Caption(templates ? SmartLabels.Summary(definition) : Words.Say("NagiCoreTextSmartAuto"));
            subtitle.Margin = new Thickness(12, 0, 12, 0);
            Put(right, 1, subtitle);
            if (ids.Count == 0)
            {
                var empty = Label(problemText ?? Words.Say("NagiCoreTextSmartEmpty"));
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                Put(right, 2, empty);
            }
            else Put(right, 2, SmartTiles(0, false));
            var bottom = new DockPanel { Margin = new Thickness(14, 6, 14, 6) };
            if (!templates && ids.Count > 0)
            {
                previewButton = ActionButton(Words.Say("NagiCoreTextSmartPreview"), () => OpenPreview(false));
                DockPanel.SetDock(previewButton, Dock.Right);
                bottom.Children.Add(previewButton);
                smartRows.Add(previewButton);
                if (restorePreview && !overlay.IsVisible)
                {
                    smartIndex = smartRows.Count - 1;
                    Focus(previewButton);
                }
            }
            if (restorePreview && ids.Count == 0 && !overlay.IsVisible) Focus(smartRows[smartIndex]);
            restorePreview = false;
            smartIndex = Math.Min(smartIndex, smartRows.Count - 1);
            var partial = definition.Rules.Any(r => r.Field == SmartField.Story && snapshot.Games.Values.Any(g => g.Seconds <= 0) ||
                r.Field == SmartField.Achievements && snapshot.Games.Values.Any(g => g.Total == 0));
            var summary = Words.Say("NagiCoreTextSortBy") + " · " + Words.Say(SmartLabels.Sorts[(int)definition.Sort]);
            if (partial) summary = Words.Say("NagiCoreTextSmartMissing");
            if (problemText != null && ids.Count > 0) summary = problemText;
            bottom.Children.Add(Caption(summary));
            Put(right, 3, Card(bottom));
        }

        private static DockPanel PaneTitle(string name, string count)
        {
            var title = new DockPanel { Margin = new Thickness(12, 0, 12, 0) };
            var number = Caption(count);
            number.Margin = new Thickness(18, 0, 0, 0);
            DockPanel.SetDock(number, Dock.Right);
            title.Children.Add(number);
            title.Children.Add(Label(name, "NagiSectionHeadingText"));
            return title;
        }

        private Viewbox SmartTiles(int first, bool interactive)
        {
            var faces = new UniformGrid { Columns = 3, Rows = 2 };
            for (int i = first; i < Math.Min(first + 6, matching.Count); i++)
            {
                int at = i;
                var game = api.Database.Games.Get(matching[i]);
                var face = CoverTile(CoverSize);
                face.SetResourceReference(Panel.BackgroundProperty, "NagiQuickSurfaceBrush");
                var name = Label(previewData.Games[matching[i]].Name);
                name.TextWrapping = TextWrapping.Wrap;
                name.TextAlignment = TextAlignment.Center;
                name.Margin = new Thickness(18);
                face.Children.Add(name);
                var image = new Image { Stretch = Stretch.UniformToFill };
                face.Children.Add(image);
                LoadArt(image, game);
                var b = CollectionButton(name.Text, () => SelectPreview(at), "NagiCollectionCoverButton");
                b.Width = b.Height = CoverSize;
                b.Margin = new Thickness(12);
                b.Padding = new Thickness(0);
                b.Content = face;
                b.IsHitTestVisible = b.Focusable = interactive;
                faces.Children.Add(b);
                if (interactive) gameButtons.Add(b);
            }
            return new Viewbox { Child = faces, StretchDirection = StretchDirection.DownOnly };
        }

        private void PreviewSaved()
        {
            if (Library.Snapshot == null || CurrentList.Matches.Count == 0) return;
            previewData = Library.Snapshot;
            matching = CurrentList.Matches.Where(previewData.Games.ContainsKey).ToList();
            if (matching.Count > 0) OpenPreview(true);
        }

        private void OpenPreview(bool saved)
        {
            savedPreview = saved;
            previewing = true;
            int backIndex = smartIndex;
            void Back()
            {
                previewing = false;
                if (saved) { ShowLists(0, false); SetPane(Pane.Header, 1); }
                else { smartIndex = backIndex; restorePreview = true; Editor(); }
            }
            BeginSmart(saved ? "NagiCoreTextManageCollections" : draft.Id == Guid.Empty ? "NagiCoreTextSmartNew" : "NagiCoreTextSmartEdit",
                "NagiCoreTextSmartPreview", Back);
            var item = saved ? CurrentList : draft;
            var stack = new StackPanel { Margin = new Thickness(16) };
            stack.Children.Add(Label(item.Name, "NagiSectionHeadingText"));
            stack.Children.Add(Caption(Words.Say(item.Definition.Any ? "NagiCoreTextSmartAny" : "NagiCoreTextSmartAll")));
            foreach (var r in item.Definition.Rules)
            {
                var label = Label(Words.Say(SmartLabels.Fields[(int)r.Field]) + " · " + SmartLabels.Value(r));
                label.Margin = new Thickness(0, 20, 0, 0);
                stack.Children.Add(label);
            }
            left.Children.Add(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            previewStart = -1;
            smartInput = key =>
            {
                if (key == PadButton.B) { Back(); return; }
                SelectPreview(PreviewPosition(previewAt, matching.Count, key));
            };
            SelectPreview(0);
        }

        internal static int PreviewPosition(int at, int count, PadButton key)
        {
            if (key == PadButton.LB && at >= 6) return at - 6;
            if (key == PadButton.RB && (at / 6 + 1) * 6 < count) return Math.Min(count - 1, at + 6);
            var position = new CollectionOrder(count, at);
            position.Step(key);
            return position.At;
        }

        private void SelectPreview(int at)
        {
            previewAt = at;
            int first = at / 6 * 6;
            if (previewStart != first)
            {
                previewStart = first;
                gameButtons.Clear();
                right.Children.Clear();
                right.RowDefinitions.Clear();
                Rows(right, 54, 0, 100);
                Put(right, 0, PaneTitle(Words.Say("NagiCoreTextSmartResults"), CountLabel(matching.Count)));
                Put(right, 1, SmartTiles(first, true));
                details = new DockPanel { Margin = new Thickness(14, 4, 14, 4) };
                Put(right, 2, Card(details));
            }
            var g = previewData.Games[matching[at]];
            details.Children.Clear();
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Label(g.Name + "   ·   " + Words.Say("NagiCoreTextCollectionPosition", at + 1, matching.Count), "NagiDialogActionText"));
            var facts = Caption(SmartLabels.Facts(previewData, savedPreview ? CurrentList.Definition : Rules, g));
            facts.TextWrapping = TextWrapping.Wrap;
            text.Children.Add(facts);
            details.Children.Add(text);
            Focus(gameButtons[at - first]);
        }
    }
}
