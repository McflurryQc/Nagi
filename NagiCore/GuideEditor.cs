using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Nagi.Core
{
    internal sealed class GuideEditor
    {
        private static readonly string[] Presets = { "NagiCoreTextGuideCompact", "NagiCoreTextGuideBalanced", "NagiCoreTextGuideExpanded", "NagiCoreTextGuideCustom" };
        private static readonly string[] Sizes = { "NagiCoreTextSmall", "NagiCoreTextMedium", "NagiCoreTextLarge" };
        private static readonly string[] Help = { "NagiCoreTextGuideSessionHelp", "NagiCoreTextGuideAudioHelp", "NagiCoreTextGuideAchievementsHelp",
            "NagiCoreTextGuideDiscordHelp", "NagiCoreTextGuidePerformanceHelp", "NagiCoreTextGuideCapturesHelp", "NagiCoreTextGuideMessagesHelp" };
        private static readonly string[] Geometry = { "NagiCoreTextGuidePosition", "NagiCoreTextGuideWidth", "NagiCoreTextGuideOpacity" };
        private readonly SettingsStore store;
        private readonly GuideDraft draft;
        private readonly string profile;
        private readonly ButtonStyle? style;
        private int at;
        private bool layout;
        private bool preview;
        private GuideLayout moving;
        private int origin;
        private string prompt;
        private string accept;
        private Action confirm;
        private bool yes;
        private bool failed;
        private Action draw;
        private Action close;
        private ImageSource image;

        public GuideEditor(SettingsStore store, string profile, ButtonStyle? style)
        {
            this.store = store;
            this.profile = profile;
            this.style = style;
            draft = new GuideDraft(store);
        }

        internal GuideLayout Shown => moving ?? (preview ? draft.Preview((GuidePreset)at) : draft.Layout);
        internal bool Closed { get; private set; }
        internal bool Confirming => confirm != null;

        public void Open(ContentControl host, InputRouter input, SettingsScreen settings, MotionPublisher motion, NagiShell shell)
        {
            if (host == null || host.Visibility == Visibility.Visible || host.ContentTemplate == null) return;
            shell.GuideEditor = this;
            var listener = input.Listen(value =>
            {
                if (value.Button == PadButton.Guide) return false;
                if (value.Kind == InputKind.Press || value.Kind == InputKind.Repeat &&
                    (value.Button == PadButton.Up || value.Button == PadButton.Down ||
                     value.Button == PadButton.Left || value.Button == PadButton.Right)) Press(value.Button);
                return true;
            });
            store.ProfileChanging += Exit;
            settings.Closed += Exit;
            close = () =>
            {
                shell.GuideEditor = null;
                store.ProfileChanging -= Exit;
                settings.Closed -= Exit;
                listener.Dispose();
                host.Visibility = Visibility.Collapsed;
                host.Content = null;
            };
            draw = () =>
            {
                host.Content = Model();
                GuideView.RevealRow(host, motion);
            };
            host.Visibility = Visibility.Visible;
            draw();
            motion.Reveal(host);
            LoadPicture(settings);
        }

        private async void LoadPicture(SettingsScreen settings)
        {
            if (settings.LoadGameArt == null) return;
            try
            {
                image = await settings.LoadGameArt();
                if (!Closed) draw();
            }
            catch (Exception e) { NagiLog.Error("Guide preview artwork", e); }
        }

        private void Exit()
        {
            if (Closed) return;
            Closed = true;
            close?.Invoke();
        }

        private void Ask(string question, string action, Action run)
        {
            prompt = question;
            accept = action;
            confirm = run;
            yes = false;
        }

        internal bool ConfirmGuideExit(Action leave)
        {
            if (Confirming) return true;
            if (!draft.Dirty && (moving == null || at == origin)) return false;
            Ask("NagiCoreTextGuideDiscard", "NagiCoreTextGuideDrop", () => { Exit(); leave(); });
            draw?.Invoke();
            return true;
        }

        private void Apply(GuideLayout next)
        {
            if (draft.Edit(next)) return;
            var destination = at;
            Ask("NagiCoreTextGuideReplace", "NagiCoreTextSelect", () =>
            {
                draft.Edit(next, true);
                at = destination;
            });
        }

        internal void Press(PadButton button)
        {
            if (Closed) return;
            failed = false;
            int dy = button == PadButton.Up ? -1 : button == PadButton.Down ? 1 : 0;
            int dx = button == PadButton.Left ? -1 : button == PadButton.Right ? 1 : 0;
            bool a = button == PadButton.A;
            bool b = button == PadButton.B;
            if (Confirming)
            {
                if (dx != 0 || dy != 0) yes = dx > 0 || dy > 0;
                if (a || b)
                {
                    var run = confirm;
                    confirm = null;
                    if (a && yes) run();
                }
            }
            else if (moving != null)
            {
                if (b) { at = origin; moving = null; }
                else if (a)
                {
                    var next = moving;
                    moving = null;
                    Apply(next);
                    if (Confirming) at = origin;
                }
                else if (dy != 0 && at + dy >= 1 && at + dy <= 6)
                {
                    var cards = moving.Cards.ToList();
                    var card = cards[at];
                    cards.RemoveAt(at);
                    at += dy;
                    cards.Insert(at, card);
                    moving = new GuideLayout(cards, moving.Left, moving.Width, moving.Opacity);
                }
            }
            else if (button == PadButton.LB || button == PadButton.RB)
            {
                layout = !layout;
                at = layout ? (int)draft.Preset : 0;
                preview = false;
            }
            else if (dy != 0)
            {
                at = Math.Max(0, Math.Min(8, at + dy));
                preview = layout && at < 4 && at != (int)draft.Preset;
            }
            else if (b)
            {
                if (preview) { preview = false; at = (int)draft.Preset; }
                else if (draft.Dirty) Ask("NagiCoreTextGuideDiscard", "NagiCoreTextGuideDrop", Exit);
                else Exit();
            }
            else if (at == 7 && a)
            {
                if (draft.Save()) Exit();
                else failed = true;
            }
            else if (at == 8 && a) Ask("NagiCoreTextGuideResetAsk", "NagiCoreTextReset", () => draft.Select(GuidePreset.Compact));
            else if (at < 7)
            {
                var current = draft.Layout;
                bool x = button == PadButton.X;
                if (layout && at < 4)
                {
                    if (a) { draft.Select((GuidePreset)at); preview = false; }
                }
                else if (layout && (x || dx != 0))
                {
                    Apply(new GuideLayout(current.Cards, at == 4 ? !x && dx < 0 : current.Left,
                        at == 5 ? (x ? 35 : current.Width + dx * 5) : current.Width,
                        at == 6 ? (x ? 85 : current.Opacity + dx * 5) : current.Opacity));
                }
                else if (!layout && at > 0)
                {
                    var cards = current.Cards.ToArray();
                    var card = cards[at];
                    if (x) { origin = at; moving = current; }
                    if (a || button == PadButton.Y)
                    {
                        var size = card.Size;
                        if (!a)
                            do { size = (GuideSize)(((int)size + 1) % 3); } while (!GuideCard.Supports(card.Id, size));
                        cards[at] = new GuideCard(card.Id, a ? !card.Enabled : card.Enabled, size);
                        Apply(new GuideLayout(cards, current.Left, current.Width, current.Opacity));
                    }
                }
            }
            if (!Closed) draw?.Invoke();
        }

        private ICommand Key(PadButton button) => new ActionCommand(() => Press(button));

        private ICommand Click(int index, PadButton button) => new ActionCommand(() =>
        {
            if (Confirming || moving != null && at != index) return;
            at = index;
            preview = false;
            Press(button);
        });

        private void Answer(bool answer)
        {
            yes = answer;
            Press(PadButton.A);
        }

        internal object Model()
        {
            var rows = new List<GuideRow>();
            var shown = Shown;
            GuideSection? focused = !layout && at < 7 ? shown.Cards[at].Id : (GuideSection?)null;
            for (int i = 0; i < 9; i++)
            {
                var row = new GuideRow { Selected = at == i, Click = Click(i, PadButton.A) };
                if (i >= 7)
                {
                    row.Label = Words.Say(i == 7 ? "NagiCoreTextDone" : "NagiCoreTextGuideReset");
                    row.Primary = true;
                }
                else if (!layout)
                {
                    var card = shown.Cards[i];
                    row.Label = Words.Say(GuidePanel.Labels[(int)card.Id]);
                    row.Icon = GuidePanel.SectionIcon(card.Id);
                    if (i > 0) row.Toggle = card.Enabled;
                    row.Value = i == 0 ? "🔒" : moving != null && at == i ? "↕" : "⠿";
                }
                else if (i < 4)
                {
                    row.Label = Words.Say(Presets[i]);
                    row.Checked = (int)draft.Preset == i;
                    row.Diagram = Math.Min(5, draft.Preview((GuidePreset)i).Cards.Count(c => c.Enabled));
                }
                else
                {
                    row.Label = Words.Say(Geometry[i - 4]);
                    row.Value = i == 4 ? Words.Say(shown.Left ? "NagiCoreTextGuideLeft" : "NagiCoreTextGuideRight") :
                        Words.Say("NagiCoreTextGuidePercent", i == 5 ? shown.Width : shown.Opacity);
                    row.Previous = Click(i, PadButton.Left);
                    row.Next = Click(i, PadButton.Right);
                }
                rows.Add(row);
            }

            var hints = new List<Hint>();
            void HintFor(PadButton key, string label) => hints.Add(new Hint(ButtonLabels.For(key, style), label));
            bool move = focused.HasValue && at > 0;
            bool resize = move && focused != GuideSection.Messages && moving == null;
            if (store.Current.ShowButtonHints)
            {
                if (moving != null)
                    HintFor(PadButton.A, "NagiCoreTextGuidePlace");
                else
                {
                    if (move || at >= 7 || layout && at < 4)
                        HintFor(PadButton.A, move ? "NagiCoreTextGuideToggle" : "NagiCoreTextSelect");
                    if (move) HintFor(PadButton.X, "NagiCoreTextGuideMove");
                    if (resize) HintFor(PadButton.Y, "NagiCoreTextGuideResize");
                    if (layout && at >= 4 && at <= 6)
                    {
                        hints.Add(new Hint("‹ ›", "NagiCoreTextGuideAdjust"));
                        HintFor(PadButton.X, "NagiCoreTextReset");
                    }
                    hints.Add(new Hint(ButtonLabels.For(PadButton.LB, style), "NagiCoreTextTabs", ButtonLabels.For(PadButton.RB, style)));
                }
                HintFor(PadButton.B, "NagiCoreTextBack");
            }
            var help = failed ? "NagiCoreTextGuideFailed" : moving != null ? "NagiCoreTextGuideMoving" :
                focused.HasValue ? Help[(int)focused.Value] : at >= 7 ? "NagiCoreTextGuideDoneHelp" : at < 4 ? "NagiCoreTextGuidePresetHelp" :
                at == 4 ? "NagiCoreTextGuidePositionHelp" : at == 5 ? "NagiCoreTextGuideWidthHelp" : "NagiCoreTextGuideOpacityHelp";
            return new
            {
                Rows = rows, Layout = layout, Profile = profile, Hints = hints, Image = image,
                Title = Words.Say("NagiCoreTextGuideCustomize"), Sections = Words.Say("NagiCoreTextGuideSections"), LayoutTab = Words.Say("NagiCoreTextGuideLayout"),
                PreviewLabel = Words.Say("NagiCoreTextGuidePreview"), Back = Words.Say("NagiCoreTextSettings"), GoBack = Key(PadButton.B),
                Preview = GuidePanel.Example(shown, profile, focused, store.Current.ShowButtonHints, style, image),
                SectionTab = new ActionCommand(() => { if (layout) Press(PadButton.LB); }),
                PresetTab = new ActionCommand(() => { if (!layout) Press(PadButton.RB); }),
                HelpTitle = rows[at].Label, Help = Words.Say(help),
                ShowRange = layout && (at == 5 || at == 6) ? Visibility.Visible : Visibility.Collapsed,
                RangeFill = at == 5 ? (shown.Width - 25) / 15.0 : (shown.Opacity - 60) / 40.0,
                RangeValue = rows[at].Value,
                MoveVis = move ? Visibility.Visible : Visibility.Collapsed, Move = Words.Say(moving == null ? "NagiCoreTextGuideMove" : "NagiCoreTextGuidePlace"),
                MoveCommand = Key(moving == null ? PadButton.X : PadButton.A),
                SizeVis = resize ? Visibility.Visible : Visibility.Collapsed,
                Size = resize ? Words.Say("NagiCoreTextGuideSize") + "  ‹ " + Words.Say(Sizes[(int)shown.Cards[at].Size]) + " ›" : "",
                Resize = Key(PadButton.Y), Moving = moving != null ? Visibility.Visible : Visibility.Collapsed,
                Up = Key(PadButton.Up), Down = Key(PadButton.Down),
                Confirm = Confirming ? Visibility.Visible : Visibility.Collapsed,
                Question = Confirming ? Words.Say(prompt) : "", Yes = yes,
                Cancel = Words.Say(prompt == "NagiCoreTextGuideDiscard" ? "NagiCoreTextGuideKeep" : "NagiCoreTextCancel"),
                Accept = Confirming ? Words.Say(accept) : "",
                NoCommand = new ActionCommand(() => Answer(false)), YesCommand = new ActionCommand(() => Answer(true))
            };
        }
    }
}
