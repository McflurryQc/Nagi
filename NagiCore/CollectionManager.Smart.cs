using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Web.Script.Serialization;

using static Nagi.Core.SectionControls;

namespace Nagi.Core
{
    internal sealed partial class CollectionManager
    {
        internal SmartLibrary Library { get; set; }
        private bool IsSmart => owner != null && CurrentList?.Smart != null;
        private Action<PadButton> smartInput;
        private readonly List<Button> smartRows = new List<Button>();
        private readonly Grid overlay = new Grid { Visibility = Visibility.Collapsed };
        private int smartIndex, templateIndex, previewAt, evaluation;
        private bool templates, previewing, savedPreview;
        private List<Guid> matching = new List<Guid>();
        private SmartSnapshot previewData;
        private string startState;
        private readonly List<TextBlock> templateCounts = new List<TextBlock>();
        private SmartDefinition Rules => draft.Definition;
        private string SmartEmpty() => SmartLabels.Problem(Library.Snapshot, CurrentList.Definition) ?? Words.Say("NagiCoreTextSmartEmpty");

        internal void SmartUpdated(bool membershipChanged)
        {
            if (membershipChanged) changed();
            if (!IsOpen || dialog || picking || overlay.IsVisible || previewing) return;
            if (templates || (draft?.Definition != null && smartInput != null))
            {
                if (templates) UpdateTemplateCounts();
                RefreshPreview();
            }
            else if (draft == null && !order.Moving && (membershipChanged || IsSmart))
            {
                var oldPane = pane;
                var oldAction = action;
                var oldRow = row;
                var selected = games.ElementAtOrDefault(order.At)?.Id;
                int at = selected.HasValue ? Data.Members(listId)?.IndexOf(selected.Value) ?? -1 : -1;
                ShowLists(at < 0 ? order.At : at, false);
                row = Math.Min(oldRow, listButtons.Count - 1);
                SetPane(oldPane, oldAction);
            }
        }

        private void EndSmart()
        {
            evaluation++;
            smartInput = null;
            restorePreview = false;
            previewButton = null;
            templates = previewing = savedPreview = false;
            overlay.Children.Clear();
            overlay.Visibility = Visibility.Collapsed;
            smartRows.Clear();
            templateCounts.Clear();
            matching.Clear();
            previewData = null;
            Library?.Browse(false);
        }

        private void SmartHints()
        {
            var items = new List<Hint>();
            if (!previewing || overlay.IsVisible) items.Add(Key(PadButton.A, "NagiCoreTextSelect"));
            else if (matching.Count > 6)
            {
                items.Add(Key(PadButton.LB, "NagiCoreTextPreviousPage"));
                items.Add(Key(PadButton.RB, "NagiCoreTextNextPage"));
            }
            items.Add(Key(PadButton.B, "NagiCoreTextBack"));
            ShowHints(items.ToArray());
        }

        private static Button Choice(string title, Action run, string description = null, int icon = -1)
        {
            var b = CollectionButton(title.Length == 0 ? Words.Say("NagiCoreTextCollectionIconNumber", icon + 1) : title, run);
            b.Height = description == null ? 52 : 82;
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var content = new DockPanel();
            if (icon >= 0)
            {
                var symbol = Icon(icon, 28);
                symbol.Margin = new Thickness(4, 0, 16, 0);
                content.Children.Add(symbol);
            }
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(Label(title, "NagiDialogActionText"));
            if (description != null) stack.Children.Add(Label(description, "NagiLabelText"));
            content.Children.Add(stack);
            b.Content = content;
            return b;
        }

        private void Options(string title, List<Button> buttons, Action cancel, int initial = 0, int columns = 1)
        {
            overlay.Children.Clear();
            overlay.Visibility = Visibility.Visible;
            var shade = new Border();
            shade.SetResourceReference(Border.BackgroundProperty, "NagiScrimSoftBrush");
            overlay.Children.Add(shade);
            var stack = new StackPanel { Width = 680 };
            var heading = Label(title, "NagiBodyText");
            heading.Margin = new Thickness(12, 0, 12, 20);
            heading.TextWrapping = TextWrapping.Wrap;
            heading.FontWeight = FontWeights.ExtraBold;
            heading.SetResourceReference(TextBlock.FontSizeProperty, "NagiTextHeading");
            heading.SetResourceReference(TextBlock.ForegroundProperty, "NagiInkBrush");
            stack.Children.Add(heading);
            var grid = new UniformGrid { Columns = columns };
            foreach (var b in buttons) grid.Children.Add(b);
            stack.Children.Add(new ScrollViewer { Content = grid, Focusable = false, MaxHeight = 700,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var card = new Border { Child = stack, Padding = new Thickness(28, 28, 28, 24),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            card.SetResourceReference(FrameworkElement.StyleProperty, "NagiDialogGlassStyle");
            overlay.Children.Add(card);
            int at = Math.Min(initial, buttons.Count - 1);
            smartInput = key =>
            {
                if (key == PadButton.B) { cancel(); return; }
                if (key == PadButton.A) { Click(buttons[at]); return; }
                int delta = key == PadButton.Up ? -columns : key == PadButton.Down ? columns :
                    key == PadButton.Left ? -1 : key == PadButton.Right ? 1 : 0;
                at = Math.Max(0, Math.Min(buttons.Count - 1, at + delta));
                Focus(buttons[at]);
            };
            shade.MouseLeftButtonUp += (s, e) => { e.Handled = true; cancel(); };
            Focus(buttons[at]);
            SmartHints();
        }

        private void ChooseType()
        {
            void Cancel() { ShowLists(0, false); row = 0; Focus(listButtons[0]); }
            Options(Words.Say("NagiCoreTextCreateCollection"), new List<Button>
            {
                Choice(Words.Say("NagiCoreTextSmartManual"), () => { EndSmart(); EditCollection(true); },
                    Words.Say("NagiCoreTextSmartManualHelp"), 14),
                Choice(Words.Say("NagiCoreTextSmartType"), () => { Library.Browse(true); ShowTemplates(0); },
                    Words.Say("NagiCoreTextSmartAuto"), 5)
            }, Cancel);
        }

        private void BeginSmart(string back, string title, Action cancel)
        {
            evaluation++;
            overlay.Children.Clear();
            overlay.Visibility = Visibility.Collapsed;
            smartRows.Clear();
            ClearPanels();
            PageHeader(back, Words.Say(title), cancel);
            smartInput = key =>
            {
                if (key == PadButton.B) { cancel(); return; }
                if (key == PadButton.A) { Click(smartRows[smartIndex]); return; }
                restorePreview = false;
                if (!templates && key == PadButton.Right && previewButton != null && smartRows.Contains(previewButton))
                {
                    smartIndex = smartRows.IndexOf(previewButton);
                    Focus(previewButton);
                    return;
                }
                int delta = key == PadButton.Down || key == PadButton.Right ? 1 :
                    key == PadButton.Up || key == PadButton.Left ? -1 : 0;
                smartIndex = Math.Max(0, Math.Min(smartRows.Count - 1, smartIndex + delta));
                Focus(smartRows[smartIndex]);
                if (templates && templateIndex != smartIndex)
                {
                    templateIndex = smartIndex;
                    RefreshPreview();
                }
            };
            SmartHints();
        }

        private void ShowTemplates(int index)
        {
            draft = null;
            templates = true;
            templateIndex = smartIndex = index;
            void Back() { ShowLists(0, false); ChooseType(); }
            BeginSmart("NagiCoreTextCreateCollection", "NagiCoreTextSmartType", Back);
            templateCounts.Clear();
            var stack = new StackPanel();
            for (int i = 0; i < SmartLabels.Templates.Length; i++)
            {
                int n = i;
                var definition = SmartDefinition.Template(i);
                string name = Words.Say(SmartLabels.Templates[i]);
                bool blank = definition.Rules.Count == 0;
                var b = Choice(name, () =>
                {
                    templateIndex = n;
                    StartSmart(new GameCollection { Name = blank ? "" : name, Icon = SmartLabels.Icons[n], Smart = definition });
                }, blank ? Words.Say("NagiCoreTextSmartBlankHelp") : SmartLabels.Summary(definition), blank ? -1 : SmartLabels.Icons[n]);
                if (blank)
                {
                    var plus = Label("+", "NagiDialogActionText");
                    plus.FontSize = 30;
                    plus.Width = 28;
                    plus.TextAlignment = TextAlignment.Center;
                    plus.Margin = new Thickness(4, 0, 16, 0);
                    ((DockPanel)b.Content).Children.Insert(0, plus);
                }
                if (i < SmartLabels.Templates.Length - 1)
                {
                    var count = Label("…", "NagiLabelText");
                    count.Margin = new Thickness(10, 0, 0, 0);
                    DockPanel.SetDock(count, Dock.Right);
                    ((DockPanel)b.Content).Children.Insert(0, count);
                    templateCounts.Add(count);
                }
                b.MouseEnter += (s, e) =>
                {
                    if (!templates || templateIndex == n || !Equals(host.TryFindResource(MouseFeedback.Key), true)) return;
                    smartIndex = templateIndex = n;
                    RefreshPreview();
                };
                stack.Children.Add(b);
                smartRows.Add(b);
            }
            left.Children.Add(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            Focus(smartRows[smartIndex]);
            UpdateTemplateCounts();
            RefreshPreview();
        }

        private void StartSmart(GameCollection item)
        {
            templates = false;
            if (item.Id != Guid.Empty) Library.Browse(true);
            draft = item;
            startState = DraftState(item);
            // Rows run name, icon, match, then one per rule: start on a rule that still needs the player's setup.
            int unmapped = Library.Snapshot == null ? -1 : item.Definition.Rules.FindIndex(r => !Library.Snapshot.Mapped(r));
            smartIndex = unmapped < 0 ? 0 : 3 + unmapped;
            Editor();
        }

        private static string DraftState(GameCollection item) =>
            new JavaScriptSerializer().Serialize(new { item.Name, item.Icon, item.Smart });

        private void CancelSmart()
        {
            void Leave()
            {
                if (draft.Id == Guid.Empty) ShowTemplates(templateIndex);
                else { ShowLists(0, false); SetPane(Pane.Header, 0); }
            }
            if (DraftState(draft) == startState) { Leave(); return; }
            Options(Words.Say("NagiCoreTextSmartDiscard"), new List<Button>
            {
                Choice(Words.Say("NagiCoreTextSmartKeep"), Editor),
                Choice(Words.Say("NagiCoreTextSmartDiscardAction"), Leave)
            }, Editor);
        }

        private void Editor()
        {
            bool create = draft.Id == Guid.Empty;
            BeginSmart(create ? "NagiCoreTextSmartType" : "NagiCoreTextManageCollections",
                create ? "NagiCoreTextSmartNew" : "NagiCoreTextSmartEdit", CancelSmart);
            Rows(left, 0, 48, 68);
            var stack = new StackPanel();
            Put(left, 0, new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            void Row(string key, string value, Action run, bool groupStart = false)
            {
                var button = Choice(Words.Say(key), run);
                if (groupStart) button.Margin = new Thickness(6, 18, 6, 6);
                var panel = (DockPanel)button.Content;
                var label = Label(value, "NagiLabelText");
                label.MaxWidth = 245;
                DockPanel.SetDock(label, Dock.Right);
                panel.Children.Insert(0, label);
                if (key == "NagiCoreTextIcon")
                {
                    var icon = Icon(draft.Icon, 28);
                    DockPanel.SetDock(icon, Dock.Right);
                    panel.Children.Insert(0, icon);
                }
                var chevron = Label("›", "NagiLabelText");
                chevron.Margin = new Thickness(10, 0, 0, 2);
                DockPanel.SetDock(chevron, Dock.Right);
                panel.Children.Insert(0, chevron);
                stack.Children.Add(button);
                smartRows.Add(button);
            }
            Row("NagiCoreTextCollectionTitle", draft.Name, () =>
            {
                string name = ReadText(Words.Say("NagiCoreTextCollectionTitle"), draft.Name);
                if (!IsOpen || name == null) return;
                draft.Name = name.Trim();
                Editor();
            });
            Row("NagiCoreTextIcon", "", () => Options(Words.Say("NagiCoreTextIcon"),
                Enumerable.Range(0, 15).Select(i => Choice("", () => { draft.Icon = i; Editor(); }, null, i)).ToList(), Editor, draft.Icon, 5));
            Row("NagiCoreTextSmartMatch", Words.Say(Rules.Any ? "NagiCoreTextSmartAny" : "NagiCoreTextSmartAll"),
                () => { Rules.Any = !Rules.Any; Editor(); }, true);
            foreach (var rule in Rules.Rules)
                Row(SmartLabels.Fields[(int)rule.Field], SmartLabels.Value(rule), () => Values(rule));
            if (Rules.Rules.Count < SmartLabels.Fields.Length)
            {
                var add = ActionButton("+  " + Words.Say("NagiCoreTextSmartAdd"), AddRule);
                stack.Children.Add(add);
                smartRows.Add(add);
            }
            Row("NagiCoreTextSortBy", Words.Say(SmartLabels.Sorts[(int)Rules.Sort]), () =>
                Options(Words.Say("NagiCoreTextSortBy"), SmartLabels.Sorts.Select((key, i) =>
                    Choice((i == (int)Rules.Sort ? "✓  " : "") + Words.Say(key), () => { Rules.Sort = (SmartSort)i; Editor(); })).ToList(),
                    Editor, (int)Rules.Sort), true);
            problem = Caption("");
            problem.Margin = new Thickness(14, 0, 8, 0);
            Put(left, 1, problem);
            var actions = new UniformGrid { Rows = 1 };
            var save = ActionButton(Words.Say(create ? "NagiCoreTextSmartCreate" : "NagiCoreTextCollectionSave"), SaveSmart);
            var cancel = ActionButton(Words.Say("NagiCoreTextCancel"), CancelSmart);
            actions.Children.Add(save);
            actions.Children.Add(cancel);
            smartRows.Add(save);
            smartRows.Add(cancel);
            Put(left, 2, actions);
            smartIndex = Math.Min(smartIndex, smartRows.Count - 1);
            Focus(smartRows[smartIndex]);
            RefreshPreview();
        }

        private void SaveSmart()
        {
            if (!Data.Valid(draft.Name, draft.Id))
            {
                problem.Text = Words.Say("NagiCoreTextCollectionNameError");
                smartIndex = 0;
                Focus(smartRows[0]);
                return;
            }
            if (Rules.Rules.Count == 0)
            {
                problem.Text = Words.Say("NagiCoreTextSmartRuleRequired");
                smartIndex = 3;
                Focus(smartRows[smartIndex]);
                return;
            }
            if (Library.Snapshot == null) { problem.Text = Words.Say("NagiCoreTextLoading"); return; }
            var missing = Rules.Rules.FirstOrDefault(r => !Library.Snapshot.Mapped(r));
            if (missing != null) { MapRule(missing, missing.Copy()); return; }
            var item = draft.Copy();
            if (previewData == Library.Snapshot && previewButton != null) item.Matches = matching.ToList();
            else item.Matches.Clear();
            bool created = item.Id == Guid.Empty;
            if (created) item.Id = Guid.NewGuid();
            if (!Save(data =>
            {
                int i = data.Lists.FindIndex(c => c.Id == item.Id);
                if (i < 0) data.Lists.Add(item);
                else data.Lists[i] = item;
            })) return;
            listId = item.Id;
            ShowLists(0, false);
            if (!created) SetPane(Pane.Header, 0);
        }

        private void AddRule()
        {
            var buttons = new List<Button>();
            foreach (SmartField field in Enum.GetValues(typeof(SmartField)))
            {
                if (Rules.Rules.Any(r => r.Field == field)) continue;
                buttons.Add(Choice(Words.Say(SmartLabels.Fields[(int)field]), () => Values(new SmartRule { Field = field })));
            }
            Options(Words.Say("NagiCoreTextSmartAdd"), buttons, Editor);
        }

        private void Values(SmartRule rule)
        {
            var buttons = Enumerable.Range(0, rule.Choices).Select(i =>
            {
                var option = rule.Copy();
                option.Option = i;
                bool current = i == rule.Option && Rules.Rules.Contains(rule);
                return Choice((current ? "✓  " : "") + SmartLabels.Value(option), () =>
                {
                    if (option.NeedsMapping) MapRule(rule, option);
                    else ApplyRule(rule, option);
                });
            }).ToList();
            if (Rules.Rules.Contains(rule)) buttons.Add(ActionButton(Words.Say("NagiCoreTextSmartRemove"), () =>
            {
                Rules.Rules.Remove(rule);
                Editor();
            }));
            Options(Words.Say(rule.Field == SmartField.Story ? "NagiCoreTextSmartStoryHelp" : SmartLabels.Fields[(int)rule.Field]),
                buttons, () => { if (Rules.Rules.Contains(rule)) Editor(); else AddRule(); }, rule.Option);
        }

        private void MapRule(SmartRule original, SmartRule next)
        {
            bool status = next.Field == SmartField.Completion;
            var source = status ? Library.Snapshot?.Statuses : Library.Snapshot?.Features;
            var buttons = new List<Button>();
            if (!status && next.Option != original.Option) next.Mapping.Clear();
            next.Mapping.RemoveAll(id => source?.ContainsKey(id) != true);
            void Build(int index)
            {
                buttons.Clear();
                if (source != null)
                    foreach (var pair in source.OrderBy(p => p.Value))
                    {
                        int at = buttons.Count;
                        buttons.Add(Choice((next.Mapping.Contains(pair.Key) ? "✓  " : "") + pair.Value, () =>
                        {
                            if (!status) { next.Mapping = new List<Guid> { pair.Key }; ApplyRule(original, next); return; }
                            if (!next.Mapping.Remove(pair.Key)) next.Mapping.Add(pair.Key);
                            Build(at);
                        }));
                    }
                if (buttons.Count == 0) buttons.Add(Choice(Words.Say(source == null ? "NagiCoreTextLoading" : "NagiCoreTextSmartUnavailable"), Editor));
                else if (status)
                    buttons.Add(ActionButton(Words.Say("NagiCoreTextDone"), () => { if (next.Mapping.Count > 0) ApplyRule(original, next); }));
                Options(status ? Words.Say("NagiCoreTextSmartStatuses") : SmartLabels.Value(next),
                    buttons, () => Values(original), index);
            }
            Build(0);
        }

        private void ApplyRule(SmartRule original, SmartRule next)
        {
            int index = Rules.Rules.IndexOf(original);
            if (index < 0) Rules.Rules.Add(next);
            else Rules.Rules[index] = next;
            Editor();
        }
    }
}
