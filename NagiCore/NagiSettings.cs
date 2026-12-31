namespace Nagi.Core
{
    public enum MotionStyle { Fluid, Calm, Snappy, Reduced }

    // Saved by name, so Off goes last and the existing levels keep their numbers.
    public enum WallpaperVeil { Low, Normal, High, Off }

    public enum IdleDelay { Off = 0, FiveMinutes = 5, TenMinutes = 10, TwentyMinutes = 20 }

    public enum IdleStyle { GameArtwork, ThemeWallpaper }
    // Setting rows list these in order and can leave out the last ones: Compact is for the top bar only.
    public enum SectionLabels { Text, TextAndIcon, Icon, Compact }

    public enum CoverSize { Small, Medium, Large }

    public enum LibrarySort { LastPlayed, NameAscending, NameDescending, RecentlyAdded, MostPlayed, HowLongToBeat }

    public enum HltbTimes { MainStory, MainExtras, MainExtrasCompletionist, Completionist, Off }

    public enum ButtonStyle { Xbox, PlayStation, Nintendo, Automatic }

    public enum HomeLayout { BottomShelf, TopShelf, VerticalGrid, LeftShelf }
    public enum TabSource { Nagi, Playnite }

    public enum TrailerAutoplay { Never, Home, GameInfo, Both }
    public enum GameArtStyle { Hidden, Framed, FullScreen }
    public enum TrailerPreviewVideo { FullTrailer, ShortClip }

    public class NagiSettings
    {
        public const int MinCorners = 0;
        public const int MaxCorners = 28;

        public string Palette { get; set; } = Core.Palette.DefaultId;
        public string Wallpaper { get; set; } = "";
        public WallpaperVeil WallpaperVeil { get; set; } = WallpaperVeil.Normal;
        public bool ShuffleWallpapers { get; set; }
        public bool WallpaperBehindLogo { get; set; } = true;

        // Empty means the active palette's own accent.
        public string Accent { get; set; } = "";

        public int Corners { get; set; } = 18;
        public FontChoice Font { get; set; } = FontChoice.Inter;
        public MotionStyle Motion { get; set; } = MotionStyle.Fluid;
        public bool PerformanceMode { get; set; }
        public int WallpaperBlur { get; set; }
        public int GameArtBlur { get; set; }
        public bool FullScreenGameArt { get; set; }
        // Home and Library show the wallpaper instead of the selected game's art. Saved apart from FullScreenGameArt so
        // older files keep their meaning; Hidden always pairs with FullScreenGameArt off.
        public bool HideGameArt { get; set; }
        public bool Clock { get; set; } = true;
        public bool ControllerBattery { get; set; } = true;
        public bool StartupLogo { get; set; } = true;
        public IdleDelay IdleScreenAfter { get; set; }
        public IdleStyle IdleScreenStyle { get; set; }
        public SectionLabels SectionLabels { get; set; } = SectionLabels.Compact;
        public bool ShowHubSection { get; set; } = true;
        public bool HubGreeting { get; set; } = true;
        // Kept while Hub is hidden, which starts on Home, so showing Hub again brings it back as the start.
        public HubStart StartupSection { get; set; } = HubStart.Hub;
        public string LastSection { get; set; } = "";
        public HubPreset HubPreset { get; set; } = HubPreset.Custom;
        public string HubDrive { get; set; } = "";
        public string HubWidgets { get; set; } = "";
        public bool ShowDiscord { get; set; }
        public bool ShowFriendsSection { get; set; } = true;
        public bool ShowAchievementsSection { get; set; } = true;
        public bool ShowStoreSection { get; set; } = true;
        public bool ShowActivitySection { get; set; } = true;
        public TabSource TabSource { get; set; } = TabSource.Nagi;

        // How Playnite's preset tabs read: text, text and the platform's icon, or the icon only.
        public SectionLabels PresetLabels { get; set; } = SectionLabels.Text;

        public string DefaultShelf { get; set; } = "JumpBackIn";
        public HomeLayout HomeLayout { get; set; } = HomeLayout.BottomShelf;
        public bool SquareTiles { get; set; }

        // Sealed with Secret for the Windows user; empty when no key was added.
        public string SteamGridDbKey { get; set; } = "";

        public CoverSize CoverSize { get; set; } = CoverSize.Medium;
        public bool LibrarySquareTiles { get; set; }
        public bool HideLibraryGameHeader { get; set; }
        public bool ShowLibraryCaptures { get; set; }
        public LibrarySort DefaultSort { get; set; } = LibrarySort.LastPlayed;
        public HltbTimes HltbTimes { get; set; } = HltbTimes.MainStory;
        public bool PlayersOnline { get; set; } = true;
        public bool ShowAgeRating { get; set; }
        public bool Timeline { get; set; } = true;
        public bool SteamNews { get; set; } = true;
        public bool SteamDlc { get; set; } = true;
        public TrailerAutoplay TrailerPreviewLocation { get; set; }
        public TrailerPreviewVideo TrailerPreviewVideo { get; set; }
        public bool TrailerPreviewSound { get; set; }
        public bool TrailerPreviewFade { get; set; } = true;
        public TrophyListOrder AchievementsOrder { get; set; } = TrophyListOrder.Default;
        public bool SessionSummary { get; set; } = true;
        public bool PauseOnGuide { get; set; } = true;
        public bool InGameGuide { get; set; }
        public GuidePreset GuidePreset { get; set; }
        public string CustomGuide { get; set; } = "";
        public bool UseSteamProfile { get; set; }
        public bool ShowSteamStatusRing { get; set; }
        public bool FriendOnlinePopUps { get; set; }
        public bool FriendGamePopUps { get; set; } = true;
        public bool FriendMessagePopUps { get; set; } = true;
        public bool DiscordMessagePopUps { get; set; } = true;

        // A Steam price region; empty means Windows' region.
        public string StoreCountry { get; set; } = "";

        public bool KeyshopPrices { get; set; } = true;

        // Sealed with Secret for the Windows user, shared by every profile; empty when no key was added.
        public string GgDealsKey { get; set; } = "";
        public string IsThereAnyDealKey { get; set; } = "";
        public bool ShowButtonHints { get; set; } = true;
        public ButtonStyle ButtonStyle { get; set; } = ButtonStyle.Automatic;
        public bool InterfaceSounds { get; set; } = true;
        public bool StartupSound { get; set; } = true;
        public string SoundPack { get; set; } = SoundPacks.DefaultId;
        public bool GameMusic { get; set; } = true;
        public bool GameMusicOnHome { get; set; } = true;
        public bool GameMusicInLibrary { get; set; } = true;
        public bool GameMusicInGameInformation { get; set; }
        public int GameMusicVolume { get; set; } = 50;

        // Shared by every profile, like the keys.
        public bool CheckForUpdates { get; set; } = true;

        internal bool UsesSquareArt => SquareTiles || LibrarySquareTiles;

        // Preset labels only count while the tabs are Playnite's presets.
        internal SectionLabels ShownPresetLabels => TabSource == TabSource.Playnite ? PresetLabels : SectionLabels.Text;

        public NagiSettings Clone() => (NagiSettings)MemberwiseClone();
    }
}
