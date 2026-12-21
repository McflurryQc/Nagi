using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Nagi.Core
{
    public sealed class WizardPreferencesModel : Observable
    {
        private string problem;
        private string note;
        private bool finishFocused;

        internal WizardPreferencesModel(IReadOnlyList<SettingRow> rows, Action back, Action finish)
        {
            Rows = rows;
            Back = new ActionCommand(back);
            Finish = new ActionCommand(finish);
        }

        public IReadOnlyList<SettingRow> Rows { get; }
        public ActionCommand Back { get; }
        public ActionCommand Finish { get; }
        public string FinishLabel => Words.Say("NagiCoreTextFinishSetup");
        public IReadOnlyList<bool> WizardSteps { get; } = Core.WizardSteps.At(Core.WizardSteps.Settings);
        public bool FinishFocused { get => finishFocused; internal set => Set(ref finishFocused, value); }
        public string Problem { get => problem; internal set => Set(ref problem, value); }

        // Says why Performance mode starts on, when it does; null otherwise.
        public string Note { get => note; internal set => Set(ref note, value); }
    }

    public sealed class WizardPreferences
    {
        private readonly LiveState live;
        private readonly SettingsStore settings;
        private readonly Func<NagiSettings, bool> complete;
        private readonly Func<bool> lowEndPc;
        private readonly SettingRow[] rows;
        private NagiSettings draft;
        private bool performanceChosenForPc;
        private WizardPreferencesModel model;
        private ContentControl host;
        private int position;

        internal WizardPreferences(LiveState live, SettingsStore settings, Func<NagiSettings, bool> complete, Func<bool> lowEndPc = null)
        {
            this.live = live;
            this.settings = settings;
            this.complete = complete;
            this.lowEndPc = lowEndPc;
            var catalog = SettingsCatalog.Build(Array.Empty<Palette>()).SelectMany(group => group.Rows).ToList();
            rows = new[] { "NagiCoreTextDisplayGameArtFullScreen", "NagiCoreTextMotion", "NagiCoreTextCoverSize", "NagiCoreTextInterfaceSounds" }
                .Select(key => catalog.Single(row => row.LabelKey == key)).ToArray();
            for (var index = 0; index < rows.Length; index++)
            {
                var at = index;
                rows[at].Pick = new ActionCommand(() => ChangeRow(at, rows[at].Activated()));
            }
        }

        public bool IsOpen { get; private set; }
        internal string HintAction => position == rows.Length ? "NagiCoreTextFinishSetup" : "NagiCoreTextChange";

        internal event Action FocusMoved;
        internal event Action BackRequested;
        internal event Action Finished;

        internal void Attach(Window window) => host = VisualTree.Named<ContentControl>(window, "NagiWizardPreferencesHost");

        internal bool CanOpen => host != null && !IsOpen;

        internal bool Open(NagiSettings profileDraft = null)
        {
            if (!CanOpen) return false;
            if (profileDraft == null && draft == null)
            {
                // Only the first profile, on first launch: a profile someone already set up keeps its choice.
                draft = settings.Current.Clone();
                performanceChosenForPc = !draft.PerformanceMode && lowEndPc?.Invoke() == true;
                if (performanceChosenForPc) draft.PerformanceMode = true;
            }
            else if (profileDraft != null)
            {
                draft = profileDraft;
                performanceChosenForPc = false;
            }

            position = 0;
            model = new WizardPreferencesModel(rows, Back, Finish)
            {
                Note = performanceChosenForPc ? Words.Say("NagiCoreTextPerformanceModeStartsOn") : null
            };
            foreach (var row in rows) row.Refresh(draft);
            host.Content = model;
            IsOpen = true;
            live.WizardPreferencesVisibility = Visibility.Visible;
            Focus();
            ShowFocus();
            return true;
        }

        internal void Focus() => host?.Focus();

        internal bool Owns(PadButton button) => IsOpen;

        internal bool Handle(NagiInput input)
        {
            if (!IsOpen) return false;
            var press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            switch (input.Action)
            {
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    position = Math.Max(0, Math.Min(rows.Length, position + (input.Action == NagiAction.MoveDown ? 1 : -1)));
                    ShowFocus();
                    break;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    if (position < rows.Length)
                        ChangeRow(position, rows[position].Stepped(input.Action == NagiAction.MoveRight ? 1 : -1));
                    break;
                case NagiAction.Confirm:
                    if (!press) break;
                    if (position < rows.Length) ChangeRow(position, rows[position].Activated());
                    else Finish();
                    break;
                case NagiAction.Back:
                    if (press) Back();
                    break;
            }

            return true;
        }

        private void ChangeRow(int index, object value)
        {
            if (!IsOpen) return;
            position = index;
            rows[index].Write(draft, value);
            rows[index].Refresh(draft);
            ShowFocus();
        }

        private void ShowFocus()
        {
            for (var i = 0; i < rows.Length; i++) rows[i].IsFocused = position == i;
            model.FinishFocused = position == rows.Length;
            FocusMoved?.Invoke();
        }

        private void Back()
        {
            if (IsOpen) BackRequested?.Invoke();
        }

        private void Finish()
        {
            if (!IsOpen) return;
            position = rows.Length;
            ShowFocus();
            if (!complete(draft))
            {
                model.Problem = Words.Say("NagiCoreTextWizardPreferencesSaveFailed");
                return;
            }

            Hide();
            draft = null;
            performanceChosenForPc = false;
            Finished?.Invoke();
        }

        internal void Hide()
        {
            IsOpen = false;
            live.WizardPreferencesVisibility = Visibility.Collapsed;
        }
    }
}
