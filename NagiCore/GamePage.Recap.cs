using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace Nagi.Core
{
    public sealed partial class GamePageModel
    {
        internal const string RecapMain = "NagiRecapMain";
        internal const string RecapTimeline = "NagiRecapTimeline";
        internal const string RecapCaptures = "NagiRecapCaptures";
        internal const string RecapNews = "NagiRecapNews";
        internal const string RecapDismiss = "NagiRecapDismiss";
        internal const string RecapBack = "NagiRecapBack";

        private bool hasRecap;
        private bool recapOpen;
        private bool saveError;
        internal ProfileRecord Owner { get; set; }
        public WelcomeBack Recap { get; internal set; }
        public bool HasRecap => hasRecap;
        public bool OffersRecap => hasRecap && Tab == GamePageTab.Overview;
        public bool RecapOpen => recapOpen;
        public bool HasRecapArt => Artwork != null || Recap?.Preview != null;
        public bool RecapFailed => saveError;
        public bool CanVisitTimeline { get; private set; }
        public bool CanVisitCaptures { get; private set; }
        public bool CanVisitNews { get; private set; }
        internal string RecapChoice { get; set; }

        public string ViewRecap => Words.Say("NagiCoreTextViewRecap");
        public string DismissRecap => Words.Say("NagiCoreTextDismissRecap");
        public string RecapError => Words.Say("NagiCoreTextCollectionSaveError");
        public string TimelineLabel => Words.Say("NagiCoreTextTimeline");
        public string CapturesLabel => Words.Say("NagiCoreTextCaptures");
        public string NewsLabel => Words.Say("NagiCoreTextNews");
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
            Notify(nameof(HasRecapArt));
            Notify(nameof(HasRecap));
            Notify(nameof(OffersRecap));
        }

        internal void OpenRecap()
        {
            CanVisitTimeline = TabOrder.Contains(GamePageTab.Timeline);
            CanVisitCaptures = TabOrder.Contains(GamePageTab.Captures);
            CanVisitNews = Recap?.HasPatch == true && TabOrder.Contains(GamePageTab.News);
            Notify(nameof(CanVisitTimeline));
            Notify(nameof(CanVisitCaptures));
            Notify(nameof(CanVisitNews));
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
                CanVisitCaptures ? RecapCaptures : null, CanVisitNews ? RecapNews : null, RecapDismiss }.Where(c => c != null).ToArray();
            return choices[Math.Max(0, Math.Min(choices.Length - 1, Array.IndexOf(choices, RecapChoice) + direction))];
        }
    }

    public sealed partial class GamePage
    {
        // The Welcome back card: the third action, reached with Down from the action row rather than Right.
        private const string RecapName = "NagiRecapCard";
        private const int RecapIndex = 2;
        private const double RecapRise = 24;
        internal ProfileKeeper Profiles { get; set; }
        private DispatcherTimer recapCounter;

        // The dialog fades in as its panel rises; with Fluid, Calm or Snappy motion its groups follow one by one and
        // the days away count up. Reduced motion only fades, and Performance shows the groups at once.
        private void AnimateRecap()
        {
            var profile = motion.Profile;
            motion.Reveal(VisualTree.Named<FrameworkElement>(page, "NagiRecapDialog"), opacity: 0, duration: profile.Details);
            motion.Reveal(VisualTree.Named<FrameworkElement>(page, "NagiRecapPanel"), y: RecapRise, opacity: 1, duration: profile.Details);
            if (profile.Slide) follow?.Invoke(profile.Details.TimeSpan);
            if (!profile.Zoom) return;
            details.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (model?.RecapOpen != true) return;
                if (VisualTree.Named<Panel>(page, "NagiRecapGroups") is Panel groups)
                {
                    var at = profile.TextDelay;
                    foreach (FrameworkElement group in groups.Children)
                    {
                        if (group.Visibility != Visibility.Visible) continue;
                        motion.Enter(group, at, y: RecapRise / 2);
                        at += profile.Stagger + profile.Stagger;
                    }
                }
                CountDays(VisualTree.Named<TextBlock>(page, "NagiRecapDays"), model.Recap?.DaysAway ?? 0);
            }), DispatcherPriority.Loaded);
        }

        // SetCurrentValue keeps the binding, which gives the exact figure back at the end.
        private void CountDays(TextBlock text, int days)
        {
            recapCounter?.Stop();
            if (text == null || days <= 0) return;
            var length = motion.Profile.Scene.TimeSpan.TotalMilliseconds;
            var began = DateTime.UtcNow;
            var counter = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            recapCounter = counter;
            counter.Tick += (s, e) =>
            {
                var done = (DateTime.UtcNow - began).TotalMilliseconds / length;
                if (done >= 1 || model?.RecapOpen != true)
                {
                    counter.Stop();
                    BindingOperations.GetBindingExpression(text, TextBlock.TextProperty)?.UpdateTarget();
                    return;
                }
                text.SetCurrentValue(TextBlock.TextProperty, ((int)(days * motion.MoveEase.Ease(done))).ToString("N0", Words.Culture));
            };
            text.SetCurrentValue(TextBlock.TextProperty, 0.ToString("N0", Words.Culture));
            counter.Start();
        }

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
            if (!shown.OffersRecap && actionIndex == RecapIndex) FocusAction(0);
        }

        // Down from Play or Game settings stops on the card; Up from it goes back to Play.
        private bool HandleRecapCard(NagiInput input, bool acts)
        {
            if (input.Action == NagiAction.MoveDown && actionIndex < RecapIndex && model.OffersRecap
                && VisualTree.Named<FrameworkElement>(details, RecapName)?.IsVisible == true)
            {
                if (acts) FocusAction(RecapIndex);
                return true;
            }
            if (input.Action == NagiAction.MoveUp && actionIndex == RecapIndex)
            {
                if (acts) FocusAction(0);
                return true;
            }
            return false;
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
                case GamePageModel.RecapNews:
                    if (!shown.CanVisitNews) return;
                    break;
                case GamePageModel.RecapMain:
                case GamePageModel.RecapBack:
                    break;
                default: return;
            }
            shown.CloseRecap();
            RefreshRecap(shown);
            FocusAction(name == GamePageModel.RecapBack && shown.OffersRecap ? RecapIndex : 0);
            if (name == GamePageModel.RecapMain) Activate(MainName);
            else if (name == GamePageModel.RecapTimeline) ShowTab(GamePageTab.Timeline);
            else if (name == GamePageModel.RecapCaptures) ShowTab(GamePageTab.Captures);
            else if (name == GamePageModel.RecapNews) ShowTab(GamePageTab.News);
            trailerPreview?.Refresh();
        }
    }
}
