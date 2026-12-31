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
            LabelKey = label;
            SecondKey = secondKey;
            HoldButton = holdButton;
        }

        public string Key { get; }

        // A pair such as LB and RB, shown as two caps before one label.
        public string SecondKey { get; }

        public string English => Words.English(LabelKey);
        internal string LabelKey { get; }

        public string Label => Words.Say(LabelKey);

        internal PadButton HoldButton { get; }
        public DoubleCollection HoldDash { get; private set; }

        internal static DoubleCollection RingFor(double progress) =>
            progress > 0 ? TrophyCount.DashFor(progress, size: 38, thickness: 2) : null;

        internal void SetHoldProgress(double progress)
        {
            if (holdProgress == progress) return;
            holdProgress = progress;
            HoldDash = RingFor(progress);
            Notify(nameof(HoldDash));
        }
    }

    public enum HintPlace { None, Hub, HubPlay, HubNext, HubEdit, HubMove, HubPick, HubLayouts, HubEmpty, HubHidden, Gallery, GalleryEmpty, GalleryClear, HomeShelf, HomeActions, TopBar, TopBarCard, Library, LibraryEmpty, LibrarySort, LibraryRail, SettingsGroups, SettingsSwitch, SettingsValue, SettingsLink, SettingsEntry, QuickMenu, QuickVolume, QuickOutput, QuickMusic, QuickConfirm, GamePage, GamePageAbout, RunningGame, WhoIsPlaying, WhoIsPlayingAdd, FirstProfileName, ProfileName, ProfileAvatar, ProfileAvatarPages, QuickMenuProfile, WizardTheme, WizardPreferences, CompanionAddons, CompanionAddonsFromSettings, ThemesList, ThemesTile, ThemesEditing, Friends, FriendsMe, FriendsSignIn, FriendStatus, FriendProfile, FriendProfileGame, FriendProfileStoreGame, FriendProfileFailed, SteamSignIn, SteamSignInFailed, ChatKeys, ChatReplies, ChatMessages, ChatRetry, ChatLoadAgain, Trophies, TrophiesEmpty, TrophiesOrder, GamePageTrophies, GamePageTrophiesHidden, GamePageTimeline, GamePageTimelineTrophy, GamePageTimelineTrophies, TrophyDetail, TrophyDetailHidden, Store, StoreWishlistEmpty, StoreAlert, AlertAmount, AlertActions, StorePage, StorePageWishlist, StoreShot, StoreSearchKeys, StoreSearchResults, StorePrices, StorePricesGgDeals, Activity, ActivityEmpty, SettingsInfo, SettingsOpen, AchievementsPage, AchievementsPageHidden, GamePageShot, WallpaperPicker, CustomWallpaper, WallpaperBrowserPages, Trailer, TrailerPaused, TrailerFailed, GamePageCapture, CaptureViewer, CaptureViewerClip, GamePageTimelineCapture, StorePricesEmpty, StorePricesEmptyGgDeals, LibraryFilters, ProfileNameWithDelete, Confirmation, GameMenu, GameMenuList, Keyboard, LibraryFiltersList, GamePageNews, NewsReader, GamePageOneTab, GamePageShotOneTab, GamePageDlc, GamePageDlcOneTab, GamePageSimilar, GamePageSimilarOneTab, Discord, DiscordWrite, DiscordNavigation, IncomingCall, IncomingCallFailed, StorageDrives, StorageGames }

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
                case PadButton.A: return Words.Say("NagiCoreTextEnter");
                case PadButton.B: return Words.Say("NagiCoreTextEsc");
                case PadButton.X: return "M";
                case PadButton.Y: return "F";
                case PadButton.LB: return "Q";
                case PadButton.RB: return "E";
                case PadButton.LT: return Words.Say("NagiCoreTextPgUp");
                case PadButton.RT: return Words.Say("NagiCoreTextPgDn");
                case PadButton.Start: return Words.Say("NagiCoreTextTab");
                case PadButton.View: return "V";
                case PadButton.L3: return Words.Say("NagiCoreTextHome");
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
        public const string GameSettings = "NagiCoreTextGameSettings";

        // Home's shelf and the first level of each section offer no B: there is nothing to go back to.
        internal static bool BackGoesNowhere(HintPlace place)
        {
            switch (place)
            {
                case HintPlace.HomeShelf:
                case HintPlace.Library:
                case HintPlace.LibraryEmpty:
                case HintPlace.Friends:
                case HintPlace.FriendsMe:
                case HintPlace.FriendsSignIn:
                case HintPlace.Trophies:
                case HintPlace.TrophiesEmpty:
                case HintPlace.Activity:
                case HintPlace.Hub:
                case HintPlace.HubPlay:
                case HintPlace.HubNext:
                case HintPlace.HubEmpty:
                case HintPlace.ActivityEmpty:
                case HintPlace.StoreWishlistEmpty:
                case HintPlace.StoreAlert:
                case HintPlace.Store:
                    return true;
                default:
                    return false;
            }
        }

        // On the game page A reads as the focused action.
        public static IList<Hint> For(HintPlace place, ButtonStyle? style, bool canReset = false, string action = null, string trailerAudio = null)
        {
            Hint On(PadButton button, string label) => new Hint(ButtonLabels.For(button, style), label);
            Hint Tabs(string label) => new Hint(ButtonLabels.For(PadButton.LB, style), label, ButtonLabels.For(PadButton.RB, style));
            Hint HoldView() => new Hint(ButtonLabels.For(PadButton.View, style), "NagiCoreTextHomeHoldToSort", holdButton: PadButton.View);
            List<Hint> WithTrailerAudio(List<Hint> pageHints, int trailingHints = 2)
            {
                if (trailerAudio != null) pageHints.Insert(pageHints.Count - trailingHints, On(PadButton.R3, trailerAudio));
                return pageHints;
            }

            List<Hint> hints;
            switch (place)
            {
                case HintPlace.HomeShelf:
                    hints = new List<Hint>();
                    if (action == "NagiCoreTextManageCollections") hints.Add(On(PadButton.A, action));
                    else if (action != null)
                    {
                        hints.Add(On(PadButton.A, action));
                        hints.Add(On(PadButton.X, "NagiCoreTextDetails"));
                        hints.Add(On(PadButton.Y, GameSettings));
                    }
                    hints.Add(Tabs("NagiCoreTextShelves"));
                    hints.Add(On(PadButton.View, "NagiCoreTextLibrary"));
                    return WithTrailerAudio(hints);
                case HintPlace.Library:
                case HintPlace.LibraryEmpty:
                    hints = new List<Hint>();
                    if (place == HintPlace.Library)
                        hints.Add(On(PadButton.A, style.HasValue ? "NagiCoreTextOpen" : action ?? "NagiCoreTextOpen"));
                    hints.Add(On(PadButton.X, "NagiCoreTextSearch"));
                    if (place == HintPlace.Library)
                        hints.Add(On(PadButton.Y, GameSettings));
                    hints.Add(Tabs("NagiCoreTextTabs"));
                    if (style.HasValue)
                        hints.Add(new Hint(ButtonLabels.For(PadButton.L3, style), "NagiCoreTextFiltersHoldForQuick", holdButton: PadButton.L3));
                    // The keyboard has no hold for Home, so P opens the quick filters; both keys share one hint to stay within
                    // five hints plus View.
                    else hints.Add(new Hint(ButtonLabels.For(PadButton.L3, style), "NagiCoreTextFilters", "P"));
                    hints.Add(HoldView());
                    return hints;
                case HintPlace.LibraryFilters:
                    return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextClose") };
                case HintPlace.StorageDrives:
                case HintPlace.StorageGames:
                    return new List<Hint> {
                        On(PadButton.A, place == HintPlace.StorageGames ? "NagiCoreTextStorageManage" : "NagiCoreTextSelect"),
                        On(PadButton.Y, "NagiCoreTextStorageRefresh"), On(PadButton.View, "NagiCoreTextSort"),
                        On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.LibraryFiltersList:
                    return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.Gallery:
                case HintPlace.GalleryEmpty:
                case HintPlace.GalleryClear:
                    hints = new List<Hint>();
                    if (place != HintPlace.GalleryEmpty)
                        hints.Add(On(PadButton.A, place == HintPlace.GalleryClear ? "NagiCoreTextGalleryClear" : "NagiCoreTextView"));
                    hints.Add(On(PadButton.X, "NagiCoreTextGalleryOptions"));
                    hints.Add(On(PadButton.Y, "NagiCoreTextGalleryFilter"));
                    hints.Add(Tabs("NagiCoreTextTabs"));
                    hints.Add(On(PadButton.B, "NagiCoreTextBack"));
                    return hints;
                case HintPlace.LibrarySort: return new List<Hint> { On(PadButton.A, "NagiCoreTextSort"), On(PadButton.B, "NagiCoreTextClose") };
                case HintPlace.LibraryRail: return new List<Hint> { On(PadButton.A, "NagiCoreTextJump"), On(PadButton.B, "NagiCoreTextClose") };
                case HintPlace.TopBar:
                    return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.HomeActions:
                    return WithTrailerAudio(new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextBack") }, trailingHints: 1);
                case HintPlace.TopBarCard: return new List<Hint> { On(PadButton.B, "NagiCoreTextClose") };
                case HintPlace.GamePageSimilar:
                case HintPlace.GamePageSimilarOneTab:
                    hints = new List<Hint> { On(PadButton.A, "NagiCoreTextSimilarDetails") };
                    if (place == HintPlace.GamePageSimilar) hints.Add(Tabs("NagiCoreTextTabs"));
                    hints.Add(On(PadButton.B, "NagiCoreTextBack"));
                    return hints;
                case HintPlace.GamePageShot:
                case HintPlace.GamePageShotOneTab:
                case HintPlace.GamePageDlc:
                case HintPlace.GamePageDlcOneTab:
                case HintPlace.GamePage:
                case HintPlace.GamePageOneTab:
                case HintPlace.GamePageAbout:
                    var shot = place == HintPlace.GamePageShot || place == HintPlace.GamePageShotOneTab;
                    var dlc = place == HintPlace.GamePageDlc || place == HintPlace.GamePageDlcOneTab;
                    var confirmAction = action ?? "NagiCoreTextSelect";
                    if (shot)
                        confirmAction = action == "NagiCoreTextTrailer" || action == "Trailer" ? "NagiCoreTextTrailer" : "NagiCoreTextView";
                    if (dlc) confirmAction = "NagiCoreTextOpen";
                    hints = new List<Hint> { On(PadButton.A, confirmAction) };
                    if (action != GameSettings || shot || dlc) hints.Add(On(PadButton.Y, GameSettings));
                    if (place == HintPlace.GamePageAbout) hints.Add(new Hint(UpDown, "NagiCoreTextScroll"));
                    if (place != HintPlace.GamePageOneTab && place != HintPlace.GamePageShotOneTab && place != HintPlace.GamePageDlcOneTab) hints.Add(Tabs("NagiCoreTextTabs"));
                    hints.Add(On(PadButton.B, "NagiCoreTextBack"));
                    return WithTrailerAudio(hints);
                case HintPlace.RunningGame:
                    if (action == RunningViewModel.CancelLabel) return new List<Hint> { On(PadButton.B, RunningViewModel.CancelLabel) };
                    hints = new List<Hint> { On(PadButton.A, action ?? RunningViewModel.BackLabel) };
                    if (hints[0].LabelKey != RunningViewModel.BackLabel) hints.Add(On(PadButton.B, RunningViewModel.BackLabel));
                    return hints;
                case HintPlace.WhoIsPlaying: return new List<Hint> { On(PadButton.A, "NagiCoreTextSignIn"), On(PadButton.X, "NagiCoreTextEdit") };
                case HintPlace.WhoIsPlayingAdd: return new List<Hint> { On(PadButton.A, "NagiCoreTextAddProfile") };
                case HintPlace.FirstProfileName: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect") };
                case HintPlace.ProfileAvatarPages:
                    return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), Tabs("NagiCoreTextSwitchPage"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.ProfileNameWithDelete: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.Y, "NagiCoreTextRemove"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.ProfileName:
                case HintPlace.ProfileAvatar: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.QuickMenuProfile: return new List<Hint> { On(PadButton.A, "NagiCoreTextSwitchProfile"), On(PadButton.B, "NagiCoreTextClose") };
                case HintPlace.SettingsGroups: return new List<Hint> { On(PadButton.A, "NagiCoreTextOpen"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.QuickMenu: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextClose") };
                case HintPlace.QuickVolume: return new List<Hint> { new Hint(LeftRight, "NagiCoreTextVolume"), On(PadButton.A, action ?? "NagiCoreTextMute"), On(PadButton.B, "NagiCoreTextClose") };
                case HintPlace.QuickMusic: return new List<Hint> { On(PadButton.A, action ?? "NagiCoreTextMediaPlay"), new Hint(LeftRight, "NagiCoreTextTrack"), On(PadButton.B, "NagiCoreTextClose") };
                case HintPlace.QuickOutput: return new List<Hint> { new Hint(LeftRight, "NagiCoreTextOutput"), On(PadButton.B, "NagiCoreTextClose") };
                case HintPlace.QuickConfirm:
                case HintPlace.Confirmation:
                case HintPlace.Keyboard: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextCancel") };
                case HintPlace.GameMenu: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextClose") };
                case HintPlace.GameMenuList: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.SettingsLink: return new List<Hint> { On(PadButton.A, "NagiCoreTextOpenInBrowser"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.SettingsInfo: return new List<Hint> { On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.SettingsOpen: return new List<Hint> { On(PadButton.A, action ?? "NagiCoreTextOpen"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.WizardTheme: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect") };
                case HintPlace.IncomingCall: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect") };
                case HintPlace.IncomingCallFailed: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextNotNow") };
                case HintPlace.CompanionAddons:
                case HintPlace.CompanionAddonsFromSettings:
                    var addonAction = action ?? (place == HintPlace.CompanionAddons ? "NagiCoreTextContinue" : "NagiCoreTextClose");
                    if (addonAction == "NagiCoreTextClose") addonAction = "NagiCoreTextSelect";
                    return new List<Hint> { On(PadButton.A, addonAction), On(PadButton.B, "NagiCoreTextClose") };
                case HintPlace.WizardPreferences:
                    var setup = new List<Hint>();
                    if (action == "NagiCoreTextChange") setup.Add(new Hint(LeftRight, action));
                    setup.Add(On(PadButton.A, action ?? "NagiCoreTextNext"));
                    setup.Add(On(PadButton.B, "NagiCoreTextBack"));
                    return setup;
                case HintPlace.ThemesList: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.ThemesTile:
                    if (action == "NagiCoreTextDone") return new List<Hint> { On(PadButton.A, action), On(PadButton.B, "NagiCoreTextWallpapers") };
                    return new List<Hint> { On(PadButton.A, "NagiCoreTextChange"), On(PadButton.X, "NagiCoreTextDone"), On(PadButton.B, "NagiCoreTextWallpapers") };
                case HintPlace.WallpaperBrowserPages:
                    return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), new Hint(LeftRight, "NagiCoreTextSwitchPage"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.CustomWallpaper:
                case HintPlace.WallpaperPicker:
                    var wallpaper = new List<Hint> { On(PadButton.A, "NagiCoreTextUse") };
                    if (action != null) wallpaper.Add(On(PadButton.X, action));
                    if (place == HintPlace.CustomWallpaper) wallpaper.Add(On(PadButton.Y, "NagiCoreTextDeleteWallpaperAction"));
                    wallpaper.Add(On(PadButton.B, "NagiCoreTextBack"));
                    return wallpaper;
                case HintPlace.ThemesEditing: return new List<Hint> { On(PadButton.A, "NagiCoreTextKeep"), On(PadButton.B, "NagiCoreTextCancel") };
                case HintPlace.DiscordNavigation:
                case HintPlace.Discord:
                case HintPlace.DiscordWrite:
                    var discord = new List<Hint>();
                    if (action != null) discord.Add(On(PadButton.A, action));
                    if (place == HintPlace.DiscordWrite) discord.Add(On(PadButton.X, "NagiCoreTextMessage"));
                    if (place != HintPlace.DiscordNavigation) discord.Add(On(PadButton.B, "NagiCoreTextBack"));
                    return discord;
                case HintPlace.Friends: return new List<Hint> { On(PadButton.A, "NagiCoreTextOpen"), On(PadButton.X, "NagiCoreTextMessage"), On(PadButton.View, "NagiCoreTextHome") };
                case HintPlace.Trophies: return new List<Hint> { On(PadButton.A, "NagiCoreTextOpen"), HoldView() };
                case HintPlace.TrophiesEmpty: return new List<Hint> { On(PadButton.View, "NagiCoreTextHome") };
                case HintPlace.Hub:
                case HintPlace.HubPlay:
                case HintPlace.HubNext:
                    hints = new List<Hint> { On(PadButton.A, action ?? "NagiCoreTextOpen") };
                    if (place == HintPlace.HubPlay) hints.Add(On(PadButton.X, "NagiCoreTextDetails"));
                    if (place == HintPlace.HubNext) hints.Add(On(PadButton.X, "NagiCoreTextNext"));
                    hints.Add(On(PadButton.Y, "NagiCoreTextCustomize"));
                    return hints;
                // The empty Hub's A is the focused button, so Customize shows once.
                case HintPlace.HubEmpty:
                    hints = new List<Hint> { On(PadButton.A, action ?? "NagiCoreTextCustomize") };
                    if (action != null && action != "NagiCoreTextCustomize") hints.Add(On(PadButton.Y, "NagiCoreTextCustomize"));
                    return hints;
                case HintPlace.HubHidden: return new List<Hint> { On(PadButton.A, action ?? "NagiCoreTextCustomize"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.HubMove: return new List<Hint> { On(PadButton.A, "NagiCoreTextHubPlace"), On(PadButton.B, "NagiCoreTextCancel") };
                case HintPlace.HubEdit: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.X, "NagiCoreTextHubMove"), On(PadButton.Y, "NagiCoreTextHubResize"), Tabs("NagiCoreTextTabs"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.HubPick: return new List<Hint> { Tabs("NagiCoreTextHubCategory"), On(PadButton.Y, "NagiCoreTextHubResize"), On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.HubLayouts: return new List<Hint> { Tabs("NagiCoreTextTabs"), On(PadButton.A, "NagiCoreTextHubApply"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.Activity:
                case HintPlace.ActivityEmpty:
                    hints = new List<Hint>();
                    if (place == HintPlace.Activity) hints.Add(On(PadButton.A, "NagiCoreTextOpen"));
                    if (action != null) hints.Add(On(PadButton.X, action));
                    hints.Add(On(PadButton.View, "NagiCoreTextHome"));
                    return hints;
                case HintPlace.TrophiesOrder: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextClose") };
                case HintPlace.AchievementsPage:
                case HintPlace.AchievementsPageHidden:
                    hints = new List<Hint> { On(PadButton.A, "NagiCoreTextDetails"), On(PadButton.X, "NagiCoreTextGamePage"), On(PadButton.View, "NagiCoreTextShow"), On(PadButton.B, "NagiCoreTextBack") };
                    if (place == HintPlace.AchievementsPageHidden) hints.Insert(2, On(PadButton.Y, "NagiCoreTextReveal"));
                    return hints;
                case HintPlace.GamePageTrophies:
                case HintPlace.GamePageTrophiesHidden:
                    hints = new List<Hint> { On(PadButton.A, "NagiCoreTextDetails"), On(PadButton.View, "NagiCoreTextShow"), Tabs("NagiCoreTextTabs"), On(PadButton.B, "NagiCoreTextBack") };
                    if (place == HintPlace.GamePageTrophiesHidden) hints.Insert(1, On(PadButton.Y, "NagiCoreTextReveal"));
                    return WithTrailerAudio(hints);
                case HintPlace.GamePageTimelineCapture:
                    return WithTrailerAudio(new List<Hint> { On(PadButton.A, "NagiCoreTextOpen"), new Hint(UpDown, "NagiCoreTextDays"), Tabs("NagiCoreTextTabs"), On(PadButton.B, "NagiCoreTextBack") });
                case HintPlace.GamePageTimeline:
                case HintPlace.GamePageTimelineTrophy:
                case HintPlace.GamePageTimelineTrophies:
                    hints = new List<Hint> { new Hint(UpDown, "NagiCoreTextDays"), Tabs("NagiCoreTextTabs"), On(PadButton.B, "NagiCoreTextBack") };
                    if (place == HintPlace.GamePageTimelineTrophies) hints.Insert(0, new Hint(LeftRight, "NagiCoreTextAchievements"));
                    if (place != HintPlace.GamePageTimeline) hints.Insert(0, On(PadButton.A, "NagiCoreTextDetails"));
                    return WithTrailerAudio(hints);
                case HintPlace.AlertAmount: return new List<Hint> { new Hint(LeftRight, "NagiCoreTextAlertAdjust"), Tabs("NagiCoreTextAlertFine"), On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.AlertActions: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.StoreWishlistEmpty: return new List<Hint> { On(PadButton.X, "NagiCoreTextSearch"), Tabs("NagiCoreTextTabs"), On(PadButton.View, "NagiCoreTextHome") };
                case HintPlace.StoreAlert: return new List<Hint> { On(PadButton.A, "NagiCoreTextOpen"), On(PadButton.X, "NagiCoreTextSearch"), On(PadButton.Y, action ?? "NagiCoreTextAlertSet"), Tabs("NagiCoreTextTabs"), On(PadButton.View, "NagiCoreTextHome") };
                case HintPlace.Store: return new List<Hint> { On(PadButton.A, "NagiCoreTextOpen"), On(PadButton.X, "NagiCoreTextSearch"), On(PadButton.Y, "NagiCoreTextSteamStore"), Tabs("NagiCoreTextTabs"), On(PadButton.View, "NagiCoreTextHome") };
                case HintPlace.StorePage: return new List<Hint> { On(PadButton.A, action ?? "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.StorePageWishlist: return new List<Hint> { On(PadButton.A, action ?? "NagiCoreTextSelect"), On(PadButton.Y, "NagiCoreTextWishlist"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.StoreShot: return new List<Hint> { new Hint(LeftRight, "NagiCoreTextBrowse"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.GamePageCapture:
                    return WithTrailerAudio(new List<Hint> { On(PadButton.A, "NagiCoreTextOpen"), On(PadButton.Y, GameSettings), Tabs("NagiCoreTextTabs"), On(PadButton.B, "NagiCoreTextBack") });
                case HintPlace.GamePageNews:
                    return WithTrailerAudio(new List<Hint> { On(PadButton.A, "NagiCoreTextRead"), Tabs("NagiCoreTextTabs"), On(PadButton.B, "NagiCoreTextBack") });
                case HintPlace.NewsReader:
                    return new List<Hint> { new Hint(UpDown, "NagiCoreTextScroll"), On(PadButton.Y, "NagiCoreTextPhone"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.CaptureViewer: return new List<Hint> { new Hint(LeftRight, "NagiCoreTextBrowse"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.CaptureViewerClip: return new List<Hint> { On(PadButton.A, "NagiCoreTextMediaPlay"), new Hint(LeftRight, "NagiCoreTextBrowse"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.Trailer: return new List<Hint> { On(PadButton.A, "NagiCoreTextPause"), new Hint(LeftRight, "NagiCoreText10S"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.TrailerPaused: return new List<Hint> { On(PadButton.A, "NagiCoreTextResume"), new Hint(LeftRight, "NagiCoreText10S"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.TrailerFailed: return new List<Hint> { On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.StoreSearchKeys: return new List<Hint> { On(PadButton.A, "NagiCoreTextType"), On(PadButton.X, "NagiCoreTextErase"), On(PadButton.Y, "NagiCoreTextSpace"), On(PadButton.B, "NagiCoreTextClose") };
                case HintPlace.StoreSearchResults: return new List<Hint> { On(PadButton.A, "NagiCoreTextOpen"), On(PadButton.X, "NagiCoreTextErase"), On(PadButton.Y, "NagiCoreTextSpace"), On(PadButton.B, "NagiCoreTextClose") };
                case HintPlace.StorePricesEmpty: return new List<Hint> { On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.StorePricesEmptyGgDeals:
                    return new List<Hint> { On(PadButton.Y, "NagiCoreTextGGDeals"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.StorePrices: return new List<Hint> { new Hint(UpDown, "NagiCoreTextShops"), On(PadButton.A, "NagiCoreTextOpenShop"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.StorePricesGgDeals:
                    return new List<Hint> { new Hint(UpDown, "NagiCoreTextShops"), On(PadButton.A, "NagiCoreTextOpenShop"), On(PadButton.Y, "NagiCoreTextGGDeals"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.TrophyDetail: return new List<Hint> { On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.TrophyDetailHidden: return new List<Hint> { On(PadButton.Y, "NagiCoreTextReveal"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.FriendsMe: return new List<Hint> { On(PadButton.A, "NagiCoreTextStatus") };
                case HintPlace.FriendsSignIn: return new List<Hint> { On(PadButton.A, "NagiCoreTextSignIn"), On(PadButton.View, "NagiCoreTextHome") };
                case HintPlace.FriendStatus: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.FriendProfile: return new List<Hint> { On(PadButton.X, "NagiCoreTextMessage"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.FriendProfileGame: return new List<Hint> { On(PadButton.A, "NagiCoreTextOpenGamePage"), On(PadButton.X, "NagiCoreTextMessage"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.FriendProfileStoreGame: return new List<Hint> { On(PadButton.A, "NagiCoreTextOpenStorePage"), On(PadButton.X, "NagiCoreTextMessage"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.FriendProfileFailed: return new List<Hint> { On(PadButton.A, "NagiCoreTextTryAgain"), On(PadButton.X, "NagiCoreTextMessage"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.SteamSignIn: return new List<Hint> { On(PadButton.B, "NagiCoreTextCancel") };
                case HintPlace.SteamSignInFailed: return new List<Hint> { On(PadButton.A, "NagiCoreTextTryAgain"), On(PadButton.B, "NagiCoreTextCancel") };
                case HintPlace.ChatKeys: return new List<Hint> { On(PadButton.A, "NagiCoreTextSelect"), On(PadButton.View, "NagiCoreTextOpenInSteam"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.ChatReplies: return new List<Hint> { On(PadButton.A, "NagiCoreTextSend"), On(PadButton.View, "NagiCoreTextOpenInSteam"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.ChatMessages: return new List<Hint> { On(PadButton.LB, "NagiCoreTextOlder"), On(PadButton.RB, "NagiCoreTextNewer"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.ChatRetry: return new List<Hint> { On(PadButton.A, "NagiCoreTextSendAgain"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.ChatLoadAgain: return new List<Hint> { On(PadButton.A, "NagiCoreTextTryAgain"), On(PadButton.B, "NagiCoreTextBack") };
                case HintPlace.SettingsSwitch:
                    hints = new List<Hint> { On(PadButton.A, "NagiCoreTextSwitch"), On(PadButton.B, "NagiCoreTextBack") };
                    break;
                case HintPlace.SettingsValue:
                    hints = new List<Hint> { new Hint(LeftRight, "NagiCoreTextChange"), On(PadButton.B, "NagiCoreTextBack") };
                    break;
                case HintPlace.SettingsEntry:
                    hints = new List<Hint> { On(PadButton.A, action ?? (canReset ? "NagiCoreTextChange" : "NagiCoreTextAdd")), On(PadButton.B, "NagiCoreTextBack") };
                    break;
                default: return new List<Hint>();
            }

            if (canReset) hints.Insert(1, On(PadButton.X, place == HintPlace.SettingsEntry ? "NagiCoreTextRemove" : "NagiCoreTextReset"));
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
        private readonly HintList quickMenuHints = new HintList();
        private readonly HintList settingsHints = new HintList();
        private readonly HintList themesHints = new HintList();
        private ButtonStyle preference = ButtonStyle.Automatic;
        private ResourceDictionary buttonLabels;
        private ButtonStyle? inputStyle = ButtonStyle.Xbox;
        private readonly Dictionary<PadButton, double> heldHints = new Dictionary<PadButton, double>();
        private bool showFooterHints = true;
        private bool reducedMotion;
        private HintPlace place;
        private bool canReset;
        private HintList overlayHints;
        private readonly List<HintPlace> modals = new List<HintPlace>();
        private string action;
        private string trailerAudioAction;
        internal ButtonStyle? Style { get; private set; } = ButtonStyle.Xbox;
        internal event System.Action StyleChanged;

        public HintBar(ResourceDictionary resources, LiveState live)
        {
            this.resources = resources;
            this.live = live;
            ResourceWriter.Set(resources, "NagiHints", hints);
            ResourceWriter.Set(resources, "NagiQuickMenuHints", quickMenuHints);
            ResourceWriter.Set(resources, "NagiSettingsHints", settingsHints);
            ResourceWriter.Set(resources, "NagiThemesHints", themesHints);
            Publish();
        }

        public void Apply(NagiSettings settings)
        {
            showFooterHints = settings.ShowButtonHints;
            ResourceWriter.Set(resources, "NagiFooterHintsVisibility", showFooterHints ? Visibility.Visible : Visibility.Collapsed);
            var footerHeight = new GridLength(showFooterHints ? 80 : 0);
            ResourceWriter.Set(resources, "NagiFooterRowHeight", footerHeight);
            ResourceWriter.Set(resources, "NagiLibraryFooterRowHeight", showFooterHints ? footerHeight : GridLength.Auto);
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
            // WPF walks the visual tree on each application resource change. Swap all the prompts in one pass.
            var labels = new ResourceDictionary();
            foreach (var button in ButtonLabels.Published)
                labels["NagiKey" + button] = ButtonLabels.For(button, Style);
            labels["NagiKeyKeyboardPaste"] = Style.HasValue
                ? ButtonLabels.For(PadButton.R3, Style) : Words.Say("NagiCoreTextCtrlV");
            var dictionaries = resources.MergedDictionaries;
            var index = buttonLabels == null ? -1 : dictionaries.IndexOf(buttonLabels);
            if (index < 0) dictionaries.Add(labels);
            else dictionaries[index] = labels;
            buttonLabels = labels;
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

        internal bool BackGoesNowhere => modals.Count == 0 && HintSets.BackGoesNowhere(place);

        internal void SetHoldProgress(PadButton button, double progress)
        {
            if (button == PadButton.None) return;
            if (progress > 0) heldHints[button] = progress;
            else heldHints.Remove(button);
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

        public void Show(HintPlace next, bool reset = false, string nextAction = null, string trailerAudio = null) =>
            Show(next, reset, nextAction, null, trailerAudio);

        internal void ShowQuickMenu(HintPlace next, string nextAction = null, bool gallery = false) => Show(next, gallery, nextAction, quickMenuHints);

        internal void ShowSettings(HintPlace next, bool reset, string nextAction) => Show(next, reset, nextAction, settingsHints);

        internal void ShowThemes(HintPlace next, string nextAction = null) => Show(next, false, nextAction, themesHints);

        // A Playnite window (confirmation, game menu, list or keyboard) covers the screen; its hints replace the
        // screen's until it closes. Windows can stack, so the newest one wins.
        internal void ShowModal(HintPlace modal, bool open)
        {
            if (open) modals.Add(modal);
            else
            {
                var index = modals.LastIndexOf(modal);
                if (index < 0) return;
                modals.RemoveAt(index);
            }
            Publish();
        }

        private void Show(HintPlace next, bool reset, string nextAction, HintList overlay, string trailerAudio = null)
        {
            if (next == place && reset == canReset && nextAction == action && overlay == overlayHints
                && trailerAudio == trailerAudioAction) return;
            place = next;
            overlayHints = overlay;
            if (place != HintPlace.Library && place != HintPlace.LibraryEmpty) heldHints.Clear();
            canReset = reset;
            action = nextAction;
            trailerAudioAction = trailerAudio;
            Publish();
        }

        // Reset makes every screen rebuild its footer. Replace items in place so WPF retains the presenters.
        private void UpdateFooter(IEnumerable<Hint> next)
        {
            var index = 0;
            foreach (var hint in next)
            {
                if (index < hints.Count) hints[index] = hint;
                else hints.Add(hint);
                index++;
            }
            while (hints.Count > index) hints.RemoveAt(hints.Count - 1);
        }

        private void Publish()
        {
            var next = !showFooterHints ? Enumerable.Empty<Hint>()
                : modals.Count > 0 ? HintSets.For(modals[modals.Count - 1], Style)
                : HintSets.For(place, Style, canReset, action, trailerAudioAction);
            if (showFooterHints && modals.Count == 0 && overlayHints == quickMenuHints && canReset)
                next = next.Concat(new[] { new Hint(ButtonLabels.For(PadButton.X, Style), "NagiCoreTextCaptures") });
            // A Playnite window draws the main list over itself, even when it opens from Nagi settings or Themes.
            if (overlayHints == null || overlayHints == quickMenuHints || modals.Count > 0) UpdateFooter(next);
            overlayHints?.ReplaceAll(next);
            foreach (var hint in hints.OfType<Hint>())
                if (heldHints.TryGetValue(hint.HoldButton, out var progress))
                    hint.SetHoldProgress(reducedMotion ? 1 : progress);
            live.PlayniteHintsVisibility = showFooterHints && place == HintPlace.None && modals.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
