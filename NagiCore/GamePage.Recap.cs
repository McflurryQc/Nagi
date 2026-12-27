using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Nagi.Core
{
    public sealed partial class GamePageModel
    {
        internal const string RecapMain = "NagiRecapMain";
        internal const string RecapTimeline = "NagiRecapTimeline";
        internal const string RecapCaptures = "NagiRecapCaptures";
        internal const string RecapDismiss = "NagiRecapDismiss";
        internal const string RecapBack = "NagiRecapBack";

        private bool hasRecap;
        private bool recapOpen;
        private bool saveError;
        internal ProfileRecord Owner { get; set; }
        public WelcomeBack Recap { get; internal set; }
        public bool HasRecap => hasRecap;
        public bool ShowsHighlight => HasHighlight && !hasRecap;
        public bool OffersRecap => hasRecap && Tab == GamePageTab.Overview;
        public bool RecapOpen => recapOpen;
        public bool RecapFailed => saveError;
        public bool CanVisitTimeline { get; private set; }
        public bool CanVisitCaptures { get; private set; }
        internal string RecapChoice { get; set; }

        public string ViewRecap => Words.Say("NagiCoreTextViewRecap");
        public string DismissRecap => Words.Say("NagiCoreTextDismissRecap");
        public string RecapError => Words.Say("NagiCoreTextCollectionSaveError");
        public string TimelineLabel => Words.Say("NagiCoreTextTimeline");
        public string CapturesLabel => Words.Say("NagiCoreTextCaptures");
        public string BackText => Words.Say("NagiCoreTextBack");
        public string RecapSubtitle => Recap == null ? null : Info.Name + " · " + Recap.Away;

        internal int ActionAt(int index) => Math.Max(0, Math.Min(OffersRecap ? 2 : 1, index));

        internal void UpdateRecap(ProfileRecord current, bool news)
        {
            if (RecapOpen) return;
            Recap?.UpdateNews(news ? News.Items.Select(i => i.Post) : null, DateTime.UtcNow);
            var game = Info.Game;
            hasRecap = Recap?.HasDetails == true && Owner != null && Owner == current &&
                !game.IsRunning && !game.IsLaunching && !Owner.Personal.Dismissed(game.Id, Recap.EndUtc);
            Notify(nameof(Recap));
            Notify(nameof(RecapSubtitle));
            Notify(nameof(HasRecap));
            Notify(nameof(ShowsHighlight));
            Notify(nameof(OffersRecap));
        }

        internal void OpenRecap()
        {
            CanVisitTimeline = TabOrder.Contains(GamePageTab.Timeline);
            CanVisitCaptures = TabOrder.Contains(GamePageTab.Captures);
            Notify(nameof(CanVisitTimeline));
            Notify(nameof(CanVisitCaptures));
            RecapChoice = RecapMain;
            Set(ref recapOpen, true, nameof(RecapOpen));
        }

        internal void CloseRecap(bool failed = false)
        {
            Set(ref saveError, failed, nameof(RecapFailed));
            if (!failed) Set(ref recapOpen, false, nameof(RecapOpen));
        }

        internal string StepRecap(int direction)
        {
            var choices = new[] { RecapMain, CanVisitTimeline ? RecapTimeline : null,
                CanVisitCaptures ? RecapCaptures : null, RecapDismiss }.Where(c => c != null).ToArray();
            return choices[Math.Max(0, Math.Min(choices.Length - 1, Array.IndexOf(choices, RecapChoice) + direction))];
        }
    }

    public sealed partial class GamePage
    {
        private const string RecapName = "NagiGamePageRecap";
        internal ProfileKeeper Profiles { get; set; }

        private async void LoadRecapPicture(CaptureItem item)
        {
            try { item.Picture = await capturePictures.Tile(item.Capture); }
            catch (Exception e) { NagiLog.Error("Game page: recap picture unavailable", e); }
        }

        private void RefreshRecap(GamePageModel shown)
        {
            if (shown != model || shown.RecapOpen) return;
            var wasVisible = shown.HasRecap;
            shown.UpdateRecap(Profiles?.SignedIn, ShowsNews(shown.Info.Game));
            if (!wasVisible && shown.OffersRecap)
                motion.Reveal(VisualTree.Named<FrameworkElement>(page, "NagiRecapCard"), opacity: 0, duration: motion.Profile.Chip);
            if (!shown.OffersRecap && actionIndex == 2) FocusAction(0);
        }

        private void FocusRecap(string name)
        {
            model.RecapChoice = name;
            VisualTree.Named<Control>(page, name)?.Focus();
            FocusMoved?.Invoke();
        }

        private void HandleRecap(NagiAction action, bool press, bool acts)
        {
            if (press && action == NagiAction.Back) ChooseRecap(GamePageModel.RecapBack);
            else if (press && action == NagiAction.Confirm) ChooseRecap(model.RecapChoice);
            else if (acts && (action == NagiAction.MoveLeft || action == NagiAction.MoveRight))
                FocusRecap(model.StepRecap(action == NagiAction.MoveLeft ? -1 : 1));
        }

        private void ChooseRecap(string name)
        {
            var shown = model;
            if (!shown.RecapOpen) return;
            switch (name)
            {
                case GamePageModel.RecapDismiss:
                    if (!PersonalGames.Edit(Profiles.Store, shown.Owner,
                        data => data.RecapDismissals[shown.Info.Game.Id.ToString()] = shown.Recap.EndUtc.Ticks))
                    {
                        shown.CloseRecap(failed: true);
                        return;
                    }
                    break;
                case GamePageModel.RecapTimeline:
                    if (!shown.CanVisitTimeline) return;
                    break;
                case GamePageModel.RecapCaptures:
                    if (!shown.CanVisitCaptures) return;
                    break;
                case GamePageModel.RecapMain:
                case GamePageModel.RecapBack:
                    break;
                default: return;
            }
            shown.CloseRecap();
            RefreshRecap(shown);
            FocusAction(name == GamePageModel.RecapBack && shown.OffersRecap ? 2 : 0);
            if (name == GamePageModel.RecapMain) Activate(MainName);
            else if (name == GamePageModel.RecapTimeline) ShowTab(GamePageTab.Timeline);
            else if (name == GamePageModel.RecapCaptures) ShowTab(GamePageTab.Captures);
            trailerPreview?.Refresh();
        }
    }
}
