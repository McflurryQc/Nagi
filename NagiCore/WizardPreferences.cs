using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Nagi.Core
{
    public sealed class WizardArtOption : Observable
    {
        private bool selected;
        private bool focused;

        internal WizardArtOption(bool fullScreen, ThemePreview preview, Action choose)
        {
            FullScreen = fullScreen;
            Preview = preview;
            Pick = new ActionCommand(choose);
        }

        public bool FullScreen { get; }
        public ThemePreview Preview { get; }
        public ActionCommand Pick { get; }
        public string Label => Words.Say(FullScreen ? "NagiCoreTextWizardFullScreenArt" : "NagiCoreTextWizardStandardArt");
        public string Description => Words.Say(FullScreen ? "NagiCoreTextWizardFullScreenArtDescription" : "NagiCoreTextWizardStandardArtDescription");
        public bool IsSelected { get => selected; internal set => Set(ref selected, value); }
        public bool IsFocused { get => focused; internal set => Set(ref focused, value); }
    }

    public sealed class WizardPreferencesModel : Observable
    {
        private string problem;
        private bool finishFocused;

        internal WizardPreferencesModel(IReadOnlyList<WizardArtOption> artOptions, IReadOnlyList<SettingRow> rows, Action back, Action finish)
        {
            ArtOptions = artOptions;
            Rows = rows;
            Back = new ActionCommand(back);
            Finish = new ActionCommand(finish);
        }

        public IReadOnlyList<WizardArtOption> ArtOptions { get; }
        public IReadOnlyList<SettingRow> Rows { get; }
        public ActionCommand Back { get; }
        public ActionCommand Finish { get; }
        public string FinishLabel => Words.Say("NagiCoreTextFinishSetup");
        public bool FinishFocused { get => finishFocused; internal set => Set(ref finishFocused, value); }
        public string Problem { get => problem; internal set => Set(ref problem, value); }
    }

    public sealed class WizardPreferences
    {
        private readonly LiveState live;
        private readonly SettingsStore settings;
        private readonly Func<ThemePreview> preview;
        private readonly Func<NagiSettings, bool> complete;
        private readonly SettingRow[] rows;
        private NagiSettings draft;
        private WizardPreferencesModel model;
        private ContentControl host;
        private int position;

        internal WizardPreferences(LiveState live, SettingsStore settings, Func<ThemePreview> preview, Func<NagiSettings, bool> complete)
        {
            this.live = live;
            this.settings = settings;
            this.preview = preview;
            this.complete = complete;
            var catalog = SettingsCatalog.Build(Array.Empty<Palette>()).SelectMany(group => group.Rows).ToList();
            rows = new[] { "NagiCoreTextMotion", "NagiCoreTextCoverSize", "NagiCoreTextInterfaceSounds" }
                .Select(key => catalog.Single(row => row.LabelKey == key)).ToArray();
            for (var index = 0; index < rows.Length; index++)
            {
                var at = index;
                rows[at].Pick = new ActionCommand(() => ChangeRow(at, rows[at].Activated()));
            }
        }

        public bool IsOpen { get; private set; }
        internal string HintAction => position == 0 ? "NagiCoreTextNext" :
            position > rows.Length ? "NagiCoreTextFinishSetup" : "NagiCoreTextChange";

        internal event Action FocusMoved;
        internal event Action BackRequested;
        internal event Action Finished;

        internal void Attach(Window window) => host = VisualTree.Named<ContentControl>(window, "NagiWizardPreferencesHost");

        internal bool CanOpen => host != null && !IsOpen;

        internal bool Open(NagiSettings profileDraft = null)
        {
            if (!CanOpen) return false;
            draft = profileDraft ?? draft ?? settings.Current.Clone();
            position = 0;
            var sample = preview() ?? ThemePreview.Empty;
            model = new WizardPreferencesModel(new[]
            {
                new WizardArtOption(false, sample, () => ChooseArt(false)),
                new WizardArtOption(true, sample, () => ChooseArt(true))
            }, rows, Back, Finish);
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
                    position = Math.Max(0, Math.Min(rows.Length + 1, position + (input.Action == NagiAction.MoveDown ? 1 : -1)));
                    ShowFocus();
                    break;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    var right = input.Action == NagiAction.MoveRight;
                    if (position == 0) ChooseArt(right);
                    else if (position <= rows.Length) ChangeRow(position - 1, rows[position - 1].Stepped(right ? 1 : -1));
                    break;
                case NagiAction.Confirm:
                    if (!press) break;
                    if (position == 0)
                    {
                        position = 1;
                        ShowFocus();
                    }
                    else if (position <= rows.Length) ChangeRow(position - 1, rows[position - 1].Activated());
                    else Finish();
                    break;
                case NagiAction.Back:
                    if (press) Back();
                    break;
            }

            return true;
        }

        private void ChooseArt(bool fullScreen)
        {
            if (!IsOpen) return;
            draft.FullScreenGameArt = fullScreen;
            position = 0;
            ShowFocus();
        }

        private void ChangeRow(int index, object value)
        {
            if (!IsOpen) return;
            position = index + 1;
            rows[index].Write(draft, value);
            rows[index].Refresh(draft);
            ShowFocus();
        }

        private void ShowFocus()
        {
            foreach (var option in model.ArtOptions)
            {
                option.IsSelected = option.FullScreen == draft.FullScreenGameArt;
                option.IsFocused = position == 0 && option.IsSelected;
            }
            for (var i = 0; i < rows.Length; i++) rows[i].IsFocused = position == i + 1;
            model.FinishFocused = position > rows.Length;
            FocusMoved?.Invoke();
        }

        private void Back()
        {
            if (IsOpen) BackRequested?.Invoke();
        }

        private void Finish()
        {
            if (!IsOpen) return;
            position = rows.Length + 1;
            ShowFocus();
            if (!complete(draft))
            {
                model.Problem = Words.Say("NagiCoreTextWizardPreferencesSaveFailed");
                return;
            }

            Hide();
            draft = null;
            Finished?.Invoke();
        }

        internal void Hide()
        {
            IsOpen = false;
            live.WizardPreferencesVisibility = Visibility.Collapsed;
        }
    }
}
