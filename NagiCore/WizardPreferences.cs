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
        private bool backFocused;
        private bool finishFocused;

        internal WizardPreferencesModel(IReadOnlyList<SettingRow> rows, int page, Action back, Action finish)
        {
            Rows = rows;
            WizardSteps = Core.WizardSteps.At(Core.WizardSteps.Settings + page);
            FinishKey = page + Core.WizardSteps.Settings == Core.WizardSteps.Count ? "NagiCoreTextFinishSetup" : "NagiCoreTextNext";
            Title = Words.Say(Titles[page]);
            Back = new ActionCommand(back);
            Finish = new ActionCommand(finish);
        }

        internal static readonly string[] Titles =
            { "NagiCoreTextSetupLook", "NagiCoreTextSetupHome", "NagiCoreTextSetupHubGuide", "NagiCoreTextSetupControls" };

        public IReadOnlyList<SettingRow> Rows { get; }
        public ActionCommand Back { get; }
        public ActionCommand Finish { get; }
        public string Title { get; }
        internal string FinishKey { get; }
        public string FinishLabel => Words.Say(FinishKey);
        public IReadOnlyList<bool> WizardSteps { get; }
        public bool BackFocused { get => backFocused; internal set => Set(ref backFocused, value); }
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
        private readonly Func<IEnumerable<NagiScreen>> missingSections;
        private readonly SettingRow[][] pages;
        private readonly SettingRow startup;
        private readonly SettingOption[] startupChoices;
        private int page;
        private SettingRow[] Rows => pages[page];
        private NagiSettings draft;
        private bool additional;
        private bool performanceChosenForPc;
        private WizardPreferencesModel model;
        private ContentControl host;
        private int position;

        internal WizardPreferences(LiveState live, SettingsStore settings, Func<NagiSettings, bool> complete, Func<bool> lowEndPc = null,
            Func<IEnumerable<NagiScreen>> missingSections = null)
        {
            this.live = live;
            this.settings = settings;
            this.complete = complete;
            this.lowEndPc = lowEndPc;
            this.missingSections = missingSections;
            var catalog = SettingsCatalog.Build(Array.Empty<Palette>(), guideSupported: true).SelectMany(group => group.Rows).ToList();
            SettingRow Row(string key) => catalog.Single(row => row.LabelKey == key);
            SettingRow[] Page(params string[] keys) => keys.Select(Row).ToArray();
            Row("NagiCoreTextHomeLayout").WithDiagram(value => value.ToString());
            startup = Row("NagiCoreTextHubStartup");
            startupChoices = startup.Options.ToArray();
            startup.UnlistedLabel = _ => Words.Say("NagiCoreTextHome");
            pages = new[]
            {
                Page("NagiCoreTextDisplayGameArtFullScreen", "NagiCoreTextMotion", "NagiCoreTextPerformanceMode", "NagiCoreTextIdleScreenAfter"),
                Page("NagiCoreTextHomeLayout", "NagiCoreTextDefaultShelf", "NagiCoreTextCoverSize", "NagiCoreTextSectionLabels",
                    "NagiCoreTextAutoplayTrailerPreviews"),
                Page("NagiCoreTextHubShow", "NagiCoreTextHubStartup", "NagiCoreTextInGameGuide"),
                Page("NagiCoreTextShowButtonHint", "NagiCoreTextButtonStyle", "NagiCoreTextInterfaceSounds", "NagiCoreTextStartUpSound",
                    "NagiCoreTextGameMusic")
            };
        }

        // As in Nagi settings, Where to start offers only sections this profile will show.
        private void NarrowStartup()
        {
            var missing = missingSections?.Invoke() ?? Enumerable.Empty<NagiScreen>();
            startup.SetOptions(startupChoices.Where(o => HubLayout.CanStart((HubStart)o.Value, draft, missing)).ToArray());
        }

        public bool IsOpen { get; private set; }
        internal string HintAction => position < Rows.Length ? "NagiCoreTextChange"
            : model.BackFocused ? "NagiCoreTextSelect" : model.FinishKey;

        internal event Action<NagiSettings> Preview;
        internal event Action FocusMoved;
        internal event Action BackRequested;
        internal event Action Finished;

        internal void Attach(Window window) => host = VisualTree.Named<ContentControl>(window, "NagiWizardPreferencesHost");

        internal bool CanOpen => host != null && !IsOpen;

        internal NagiSettings FirstLook()
        {
            if (draft == null)
            {
                draft = ProfileDraft.CreateSettings(settings.Current);
                performanceChosenForPc = !draft.PerformanceMode && lowEndPc?.Invoke() == true;
                if (performanceChosenForPc) draft.PerformanceMode = true;
            }

            draft.Palette = settings.Current.Palette;
            draft.Wallpaper = settings.Current.Wallpaper;
            var look = settings.Current.Clone();
            look.PerformanceMode = draft.PerformanceMode;
            return look;
        }

        // Keep edits like hiding hints and starting trailers out of the live display until Finish.
        internal static NagiSettings AdditionalLook(NagiSettings source)
        {
            var look = new NagiSettings();
            look.Palette = source.Palette;
            look.Wallpaper = source.Wallpaper;
            look.PerformanceMode = source.PerformanceMode;
            return look;
        }

        private void PreviewLook()
        {
            var look = additional ? AdditionalLook(draft) : FirstLook();
            Preview?.Invoke(look);
        }

        internal bool Open(NagiSettings profileDraft = null)
        {
            if (!CanOpen) return false;
            additional = profileDraft != null;
            if (additional)
            {
                draft = profileDraft;
                performanceChosenForPc = false;
            }
            PreviewLook();
            IsOpen = true;
            live.WizardPreferencesVisibility = Visibility.Visible;
            ShowPage(0);
            return true;
        }

        private void ShowPage(int index, bool returning = false)
        {
            page = index;
            position = returning ? Rows.Length : 0;
            model = new WizardPreferencesModel(Rows, page, Back, Finish)
            {
                Note = page == 0 && performanceChosenForPc ? Words.Say("NagiCoreTextPerformanceModeStartsOn") : null
            };
            NarrowStartup();
            for (var i = 0; i < Rows.Length; i++)
            {
                var at = i;
                var row = Rows[i];
                row.Refresh(draft);
                SettingsScreen.BindRow(row, step => ChangeRow(at, step == 0 ? row.Activated() : row.Stepped(step)));
            }
            host.Content = model;
            Focus();
            ShowFocus();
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
                    position = Math.Max(0, Math.Min(Rows.Length, position + (input.Action == NagiAction.MoveDown ? 1 : -1)));
                    ShowFocus();
                    break;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    if (position < Rows.Length)
                        ChangeRow(position, Rows[position].Stepped(input.Action == NagiAction.MoveRight ? 1 : -1));
                    else
                    {
                        model.BackFocused = input.Action == NagiAction.MoveLeft;
                        ShowFocus();
                    }
                    break;
                case NagiAction.Confirm:
                    if (!press) break;
                    if (position < Rows.Length) ChangeRow(position, Rows[position].Activated());
                    else if (model.BackFocused) Back();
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
            var performance = draft.PerformanceMode;
            Rows[index].Write(draft, value);
            if (performance != draft.PerformanceMode)
            {
                performanceChosenForPc = false;
                model.Note = null;
                PreviewLook();
            }
            // Show Hub changes what Where to start offers on the same page.
            NarrowStartup();
            foreach (var row in Rows) row.Refresh(draft);
            ShowFocus();
        }

        private void ShowFocus()
        {
            for (var i = 0; i < Rows.Length; i++) Rows[i].IsFocused = position == i;
            if (position < Rows.Length) model.BackFocused = false;
            model.FinishFocused = position == Rows.Length && !model.BackFocused;
            FocusMoved?.Invoke();
        }

        private void Back()
        {
            if (!IsOpen) return;
            if (page > 0) ShowPage(page - 1, returning: true);
            else BackRequested?.Invoke();
        }

        private void Finish()
        {
            if (!IsOpen) return;
            if (page + 1 < pages.Length)
            {
                ShowPage(page + 1);
                return;
            }

            position = Rows.Length;
            model.BackFocused = false;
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
            // ProfilesScreen owns the additional profile across avatar and wallpaper revisits.
            if (additional) draft = null;
            IsOpen = false;
            live.WizardPreferencesVisibility = Visibility.Collapsed;
        }
    }
}
