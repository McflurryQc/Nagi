using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Nagi.Core
{
    public sealed class Hint : Observable
    {
        private double holdProgress;

        public Hint(string key, string label, string secondKey = null, PadButton holdButton = PadButton.None)
        {
            Key = key;
            English = label;
            SecondKey = secondKey;
            HoldButton = holdButton;
        }

        public string Key { get; }

        // A pair such as LB and RB, shown as two caps before one label.
        public string SecondKey { get; }

        public string English { get; }

        public string Label => Words.Say(English);

        internal PadButton HoldButton { get; }
        public DoubleCollection HoldDash { get; private set; }

        internal void SetHoldProgress(double progress)
        {
            if (holdProgress == progress) return;
            holdProgress = progress;
            HoldDash = progress > 0 ? TrophyCount.DashFor(progress, size: 38, thickness: 2) : null;
            Notify(nameof(HoldDash));
        }
    }

    public enum HintPlace { None, HomeShelf, HomeActions, TopBar, TopBarCard, Library, LibraryEmpty, LibrarySort, LibraryRail, SettingsGroups, SettingsSwitch, SettingsValue, SettingsLink, SettingsEntry, QuickMenu, QuickVolume, QuickOutput, QuickMusic, QuickConfirm, GamePage, GamePageAbout, RunningGame, SessionCard, WhoIsPlaying, WhoIsPlayingAdd, ProfileName, ProfileAvatar, QuickMenuProfile, ThemesList, ThemesTile, ThemesEditing, Friends, FriendsMe, FriendsSignIn, FriendStatus, FriendProfile, FriendProfileGame, FriendProfileStoreGame, FriendProfileFailed, SteamSignIn, SteamSignInFailed, ChatKeys, ChatReplies, ChatMessages, ChatRetry, ChatLoadAgain, Trophies, TrophiesEmpty, TrophiesOrder, GamePageTrophies, GamePageTrophiesHidden, GamePageTimeline, GamePageTimelineTrophy, GamePageTimelineTrophies, TrophyDetail, TrophyDetailHidden, Store, StorePage, StorePageWishlist, StoreShot, StoreSearchKeys, StoreSearchResults, StorePrices, StorePricesGgDeals, Activity, ActivityEmpty, SettingsInfo, SettingsOpen, AchievementsPage, AchievementsPageHidden, GamePageShot, WallpaperPicker, Trailer, TrailerPaused, TrailerFailed, GamePageCapture, CaptureViewer, CaptureViewerClip, GamePageTimelineCapture }

    public static class ButtonLabels
    {
        public static readonly PadButton[] Published =
        {
            PadButton.A, PadButton.B, PadButton.X, PadButton.Y, PadButton.LB, PadButton.RB, PadButton.LT, PadButton.RT,
            PadButton.Start, PadButton.View, PadButton.L3, PadButton.R3
        };

        public static string PlaynitePromptKey(PadButton button)
        {
            switch (button)
            {
                case PadButton.View: return "ButtonPromptBack";
                case PadButton.L3: return "ButtonPromptLS";
                case PadButton.R3: return "ButtonPromptRS";
                default: return "ButtonPrompt" + button;
            }
        }

        // Playnite reads controllers through SDL 2, which by default names a Nintendo controller's face buttons by their
        // printed letters, so those stay A, B, X, Y and only the shoulders, triggers and menu buttons change.
        public static string For(PadButton button, ButtonStyle? style)
        {
            if (!style.HasValue) return KeyboardLabel(button);
            if (style == ButtonStyle.PlayStation)
            {
                switch (button)
                {
                    case PadButton.A: return "✕";
                    case PadButton.B: return "◯";
                    case PadButton.X: return "▢";
                    case PadButton.Y: return "△";
                    case PadButton.LB: return "L1";
                    case PadButton.RB: return "R1";
                    case PadButton.LT: return "L2";
                    case PadButton.RT: return "R2";
                    case PadButton.L3: return "L3";
                    case PadButton.R3: return "R3";
                }
            }
            else if (style == ButtonStyle.Nintendo)
            {
                switch (button)
                {
                    case PadButton.LB: return "L";
                    case PadButton.RB: return "R";
                    case PadButton.LT: return "ZL";
                    case PadButton.RT: return "ZR";
                    case PadButton.Start: return "+";
                    case PadButton.View: return "−";
                }
            }

            switch (button)
            {
                case PadButton.Start: return "≡";
                case PadButton.View: return "⧉";
                case PadButton.L3: return "LS";
                case PadButton.R3: return "RS";
                default: return button.ToString();
            }
        }

        private static string KeyboardLabel(PadButton button)
        {
            switch (button)
            {
                case PadButton.A: return Words.Say("Enter");
                case PadButton.B: return Words.Say("Esc");
                case PadButton.X: return "M";
                case PadButton.Y: return "F";
                case PadButton.LB: return "Q";
                case PadButton.RB: return "E";
                case PadButton.LT: return Words.Say("PgUp");
                case PadButton.RT: return Words.Say("PgDn");
                case PadButton.Start: return Words.Say("Tab");
                case PadButton.View: return "V";
                case PadButton.L3: return Words.Say("Home");
                case PadButton.R3: return "J";
                case PadButton.Guide: return "G";
                default: return button.ToString();
            }
        }
    }

    // Only buttons that act where focus is. Section switching shows in the top bar itself, so it is not repeated here.
    public static class HintSets
    {
        public const string LeftRight = "←→";
        public const string UpDown = "↑↓";
        public const string GameSettings = "Game settings";

        // On the game page A reads as the focused action ("Play", "Resume", "Game settings").
        public static IList<Hint> For(HintPlace place, ButtonStyle? style, bool canReset = false, string action = null)
        {
            Hint On(PadButton button, string label) => new Hint(ButtonLabels.For(button, style), label);
            Hint Tabs(string label) => new Hint(ButtonLabels.For(PadButton.LB, style), label, ButtonLabels.For(PadButton.RB, style));
            Hint HoldView() => new Hint(ButtonLabels.For(PadButton.View, style), "Home / hold to sort", holdButton: PadButton.View);

            List<Hint> hints;
            switch (place)
            {
                case HintPlace.HomeShelf:
                    hints = new List<Hint>();
                    if (action != null)
                    {
                        hints.Add(On(PadButton.A, action));
                        hints.Add(On(PadButton.X, "Details"));
                        hints.Add(On(PadButton.Y, GameSettings));
                    }
                    hints.Add(Tabs("Shelves"));
                    hints.Add(On(PadButton.View, "Library"));
                    return hints;
                case HintPlace.Library:
                    return new List<Hint>
                    {
                        On(PadButton.A, "Open"), On(PadButton.X, "Search"), On(PadButton.Y, GameSettings), Tabs("Filters"),
                        HoldView()
                    };
                case HintPlace.LibraryEmpty:
                    return new List<Hint> { On(PadButton.X, "Search"), Tabs("Filters"), HoldView() };
                case HintPlace.LibrarySort: return new List<Hint> { On(PadButton.A, "Sort"), On(PadButton.B, "Back") };
                case HintPlace.LibraryRail: return new List<Hint> { On(PadButton.A, "Jump"), On(PadButton.B, "Back") };
                case HintPlace.TopBar:
                case HintPlace.HomeActions: return new List<Hint> { On(PadButton.A, "Select"), On(PadButton.B, "Back") };
                case HintPlace.TopBarCard: return new List<Hint> { On(PadButton.B, "Close") };
                case HintPlace.GamePageShot:
                    return new List<Hint> { On(PadButton.A, action == "Trailer" ? "Trailer" : "View"), On(PadButton.X, GameSettings), Tabs("Tabs"), On(PadButton.B, "Back") };
                case HintPlace.GamePage:
                case HintPlace.GamePageAbout:
                    hints = new List<Hint> { On(PadButton.A, action ?? "Select"), Tabs("Tabs"), On(PadButton.B, "Back") };
                    if (action != GameSettings) hints.Insert(1, On(PadButton.X, GameSettings));
                    if (place == HintPlace.GamePageAbout) hints.Insert(hints.Count - 2, new Hint(UpDown, "Scroll"));
                    return hints;
                case HintPlace.RunningGame:
                    if (action == RunningViewModel.CancelLabel) return new List<Hint> { On(PadButton.B, RunningViewModel.CancelLabel) };
                    hints = new List<Hint> { On(PadButton.A, action ?? RunningViewModel.BackLabel) };
                    if (hints[0].English != RunningViewModel.BackLabel) hints.Add(On(PadButton.B, RunningViewModel.BackLabel));
                    return hints;
                case HintPlace.SessionCard: return new List<Hint> { On(PadButton.A, action ?? "Select"), On(PadButton.B, SessionText.CloseLabel) };
                case HintPlace.WhoIsPlaying: return new List<Hint> { On(PadButton.A, "Sign in"), On(PadButton.X, "Edit") };
                case HintPlace.WhoIsPlayingAdd: return new List<Hint> { On(PadButton.A, "Add profile") };
                case HintPlace.ProfileName:
                case HintPlace.ProfileAvatar: return new List<Hint> { On(PadButton.A, "Select"), On(PadButton.B, "Back") };
                case HintPlace.QuickMenuProfile: return new List<Hint> { On(PadButton.A, "Switch profile"), On(PadButton.B, "Close") };
                case HintPlace.SettingsGroups: return new List<Hint> { On(PadButton.A, "Open"), On(PadButton.B, "Close") };
                case HintPlace.QuickMenu: return new List<Hint> { On(PadButton.A, "Select"), On(PadButton.B, "Close") };
                case HintPlace.QuickVolume: return new List<Hint> { new Hint(LeftRight, "Volume"), On(PadButton.A, action ?? "Mute"), On(PadButton.B, "Close") };
                case HintPlace.QuickMusic: return new List<Hint> { On(PadButton.A, action ?? "Play"), new Hint(LeftRight, "Track"), On(PadButton.B, "Close") };
                case HintPlace.QuickOutput: return new List<Hint> { new Hint(LeftRight, "Output"), On(PadButton.B, "Close") };
                case HintPlace.QuickConfirm: return new List<Hint> { On(PadButton.A, "Select"), On(PadButton.B, "Cancel") };
                case HintPlace.SettingsLink: return new List<Hint> { On(PadButton.A, "Open in browser"), On(PadButton.B, "Back") };
                case HintPlace.SettingsInfo: return new List<Hint> { On(PadButton.B, "Back") };
                case HintPlace.SettingsOpen: return new List<Hint> { On(PadButton.A, "Open"), On(PadButton.B, "Back") };
                case HintPlace.ThemesList: return new List<Hint> { On(PadButton.A, "Choose"), On(PadButton.B, "Back") };
                case HintPlace.ThemesTile: return new List<Hint> { On(PadButton.A, "Change"), On(PadButton.B, "Back") };
                case HintPlace.WallpaperPicker: return new List<Hint> { On(PadButton.A, "Use"), On(PadButton.B, "Back") };
                case HintPlace.ThemesEditing: return new List<Hint> { On(PadButton.A, "Keep"), On(PadButton.B, "Cancel") };
                case HintPlace.Friends: return new List<Hint> { On(PadButton.A, "Open"), On(PadButton.X, "Message"), On(PadButton.View, "Home") };
                case HintPlace.Trophies: return new List<Hint> { On(PadButton.A, "Open"), On(PadButton.View, "Sort") };
                case HintPlace.TrophiesEmpty: return new List<Hint> { On(PadButton.View, "Home") };
                case HintPlace.Activity: return new List<Hint> { On(PadButton.A, "Open"), On(PadButton.View, "Home") };
                case HintPlace.ActivityEmpty: return new List<Hint> { On(PadButton.View, "Home") };
                case HintPlace.TrophiesOrder: return new List<Hint> { On(PadButton.A, "Select"), On(PadButton.B, "Back") };
                case HintPlace.AchievementsPage:
                case HintPlace.AchievementsPageHidden:
                    hints = new List<Hint> { On(PadButton.A, "Details"), On(PadButton.X, "Game page"), On(PadButton.View, "Show"), On(PadButton.B, "Back") };
                    if (place == HintPlace.AchievementsPageHidden) hints.Insert(2, On(PadButton.Y, "Reveal"));
                    return hints;
                case HintPlace.GamePageTrophies:
                case HintPlace.GamePageTrophiesHidden:
                    hints = new List<Hint> { On(PadButton.A, "Details"), On(PadButton.View, "Show"), Tabs("Tabs"), On(PadButton.B, "Back") };
                    if (place == HintPlace.GamePageTrophiesHidden) hints.Insert(1, On(PadButton.Y, "Reveal"));
                    return hints;
                case HintPlace.GamePageTimelineCapture:
                    return new List<Hint> { On(PadButton.A, "Open"), new Hint(UpDown, "Days"), Tabs("Tabs"), On(PadButton.B, "Back") };
                case HintPlace.GamePageTimeline:
                case HintPlace.GamePageTimelineTrophy:
                case HintPlace.GamePageTimelineTrophies:
                    hints = new List<Hint> { new Hint(UpDown, "Days"), Tabs("Tabs"), On(PadButton.B, "Back") };
                    if (place == HintPlace.GamePageTimelineTrophies) hints.Insert(0, new Hint(LeftRight, "Achievements"));
                    if (place != HintPlace.GamePageTimeline) hints.Insert(0, On(PadButton.A, "Details"));
                    return hints;
                case HintPlace.Store: return new List<Hint> { On(PadButton.A, "Open"), On(PadButton.X, "Steam store"), On(PadButton.Y, "Search"), Tabs("Tabs"), On(PadButton.View, "Home") };
                case HintPlace.StorePage: return new List<Hint> { On(PadButton.A, action ?? "Select"), On(PadButton.B, "Back") };
                case HintPlace.StorePageWishlist: return new List<Hint> { On(PadButton.A, action ?? "Select"), On(PadButton.Y, "Wishlist"), On(PadButton.B, "Back") };
                case HintPlace.StoreShot: return new List<Hint> { new Hint(LeftRight, "Browse"), On(PadButton.B, "Back") };
                case HintPlace.GamePageCapture:
                    return new List<Hint> { On(PadButton.A, "Open"), On(PadButton.X, GameSettings), Tabs("Tabs"), On(PadButton.B, "Back") };
                case HintPlace.CaptureViewer: return new List<Hint> { new Hint(LeftRight, "Browse"), On(PadButton.B, "Back") };
                case HintPlace.CaptureViewerClip: return new List<Hint> { On(PadButton.A, "Play"), new Hint(LeftRight, "Browse"), On(PadButton.B, "Back") };
                case HintPlace.Trailer: return new List<Hint> { On(PadButton.A, "Pause"), new Hint(LeftRight, "10 s"), On(PadButton.B, "Back") };
                case HintPlace.TrailerPaused: return new List<Hint> { On(PadButton.A, "Resume"), new Hint(LeftRight, "10 s"), On(PadButton.B, "Back") };
                case HintPlace.TrailerFailed: return new List<Hint> { On(PadButton.B, "Back") };
                case HintPlace.StoreSearchKeys: return new List<Hint> { On(PadButton.A, "Type"), On(PadButton.X, "Erase"), On(PadButton.Y, "Space"), On(PadButton.B, "Close") };
                case HintPlace.StoreSearchResults: return new List<Hint> { On(PadButton.A, "Open"), On(PadButton.X, "Erase"), On(PadButton.Y, "Space"), On(PadButton.B, "Close") };
                case HintPlace.StorePrices: return new List<Hint> { new Hint(UpDown, "Shops"), On(PadButton.A, "Open shop"), On(PadButton.B, "Back") };
                case HintPlace.StorePricesGgDeals:
                    return new List<Hint> { new Hint(UpDown, "Shops"), On(PadButton.A, "Open shop"), On(PadButton.Y, "GG.deals"), On(PadButton.B, "Back") };
                case HintPlace.TrophyDetail: return new List<Hint> { On(PadButton.B, "Back") };
                case HintPlace.TrophyDetailHidden: return new List<Hint> { On(PadButton.Y, "Reveal"), On(PadButton.B, "Back") };
                case HintPlace.FriendsMe: return new List<Hint> { On(PadButton.A, "Status") };
                case HintPlace.FriendsSignIn: return new List<Hint> { On(PadButton.A, "Sign in") };
                case HintPlace.FriendStatus: return new List<Hint> { On(PadButton.A, "Select"), On(PadButton.B, "Back") };
                case HintPlace.FriendProfile: return new List<Hint> { On(PadButton.X, "Message"), On(PadButton.B, "Back") };
                case HintPlace.FriendProfileGame: return new List<Hint> { On(PadButton.A, "Open game page"), On(PadButton.X, "Message"), On(PadButton.B, "Back") };
                case HintPlace.FriendProfileStoreGame: return new List<Hint> { On(PadButton.A, "Open Store page"), On(PadButton.X, "Message"), On(PadButton.B, "Back") };
                case HintPlace.FriendProfileFailed: return new List<Hint> { On(PadButton.A, "Try again"), On(PadButton.X, "Message"), On(PadButton.B, "Back") };
                case HintPlace.SteamSignIn: return new List<Hint> { On(PadButton.B, "Cancel") };
                case HintPlace.SteamSignInFailed: return new List<Hint> { On(PadButton.A, "Try again"), On(PadButton.B, "Cancel") };
                case HintPlace.ChatKeys: return new List<Hint> { On(PadButton.A, "Select"), On(PadButton.View, "Open in Steam"), On(PadButton.B, "Back") };
                case HintPlace.ChatReplies: return new List<Hint> { On(PadButton.A, "Send"), On(PadButton.View, "Open in Steam"), On(PadButton.B, "Back") };
                case HintPlace.ChatMessages: return new List<Hint> { On(PadButton.LB, "Older"), On(PadButton.RB, "Newer"), On(PadButton.B, "Back") };
                case HintPlace.ChatRetry: return new List<Hint> { On(PadButton.A, "Send again"), On(PadButton.B, "Back") };
                case HintPlace.ChatLoadAgain: return new List<Hint> { On(PadButton.A, "Try again"), On(PadButton.B, "Back") };
                case HintPlace.SettingsSwitch:
                    hints = new List<Hint> { On(PadButton.A, "Switch"), On(PadButton.B, "Back") };
                    break;
                case HintPlace.SettingsValue:
                    hints = new List<Hint> { new Hint(LeftRight, "Change"), On(PadButton.B, "Back") };
                    break;
                case HintPlace.SettingsEntry:
                    hints = new List<Hint> { On(PadButton.A, action ?? (canReset ? "Change" : "Add")), On(PadButton.B, "Back") };
                    break;
                default: return new List<Hint>();
            }

            if (canReset) hints.Insert(1, On(PadButton.X, place == HintPlace.SettingsEntry ? "Remove" : "Reset"));
            return hints;
        }
    }

    // Publishes the hints for the place that has focus; Playnite shows its own footer prompts only when no Nagi place
    // has focus.
    public sealed class HintBar
    {
        private readonly ResourceDictionary resources;
        private readonly LiveState live;
        private readonly HintList hints = new HintList();
        private ButtonStyle preference = ButtonStyle.Automatic;
        private ButtonStyle? inputStyle = ButtonStyle.Xbox;
        private double holdProgress;
        private bool reducedMotion;
        private HintPlace place;
        private bool canReset;
        private string action;
        internal ButtonStyle? Style { get; private set; } = ButtonStyle.Xbox;
        internal event System.Action StyleChanged;

        public HintBar(ResourceDictionary resources, LiveState live)
        {
            this.resources = resources;
            this.live = live;
            ResourceWriter.Set(resources, "NagiHints", hints);
            Publish();
        }

        public void Apply(NagiSettings settings)
        {
            preference = settings.ButtonStyle;
            reducedMotion = settings.Motion == MotionStyle.Reduced;
            if (!UpdateStyle()) Publish();
        }

        internal void ObserveInput(ButtonStyle? style)
        {
            if (inputStyle == style) return;
            inputStyle = style;
            UpdateStyle();
        }

        private bool UpdateStyle()
        {
            var next = InputPrompts.Effective(preference, inputStyle);
            if (next == Style) return false;
            Style = next;
            foreach (var button in ButtonLabels.Published)
                ResourceWriter.Set(resources, "NagiKey" + button, ButtonLabels.For(button, Style));
            ResourceWriter.Set(resources, "NagiKeyKeyboardPaste", Style.HasValue
                ? ButtonLabels.For(PadButton.R3, Style) : Words.Say("Ctrl+V"));
            Publish();
            StyleChanged?.Invoke();
            return true;
        }

        // With its Button Prompts setting on PlayStation, Playnite puts its default theme's prompt templates over the
        // theme's. Nagi takes the keys back so its own Button style decides every prompt.
        public void ClaimPlaynitePrompts()
        {
            foreach (var button in ButtonLabels.Published) ResourceWriter.Set(resources, ButtonLabels.PlaynitePromptKey(button), KeyCap(button));
        }

        internal void SetHoldProgress(PadButton button, double progress)
        {
            if (button == PadButton.None) return;
            holdProgress = progress;
            var hint = hints.OfType<Hint>().FirstOrDefault(item => item.HoldButton == button);
            hint?.SetHoldProgress(reducedMotion && progress > 0 ? 1 : progress);
        }

        private static DataTemplate KeyCap(PadButton button)
        {
            var cap = new FrameworkElementFactory(typeof(ContentControl));
            cap.SetResourceReference(FrameworkElement.StyleProperty, "NagiKeyCapStyle");
            cap.SetResourceReference(ContentControl.ContentProperty, "NagiKey" + button);
            var template = new DataTemplate { VisualTree = cap };
            template.Seal();
            return template;
        }

        public void Show(HintPlace next, bool reset = false, string nextAction = null)
        {
            if (next == place && reset == canReset && nextAction == action) return;
            place = next;
            if (place != HintPlace.Library) holdProgress = 0;
            canReset = reset;
            action = nextAction;
            Publish();
        }

        private void Publish()
        {
            hints.ReplaceAll(HintSets.For(place, Style, canReset, action));
            if (holdProgress > 0) SetHoldProgress(PadButton.View, holdProgress);
            live.PlayniteHintsVisibility = place == HintPlace.None ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
