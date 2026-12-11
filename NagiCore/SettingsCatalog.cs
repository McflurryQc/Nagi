using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Input;

namespace Nagi.Core
{
    public enum RowKind { Switch, Choice, Slider, Link, Entry, Info, Action }

    public sealed class SettingOption
    {
        private readonly Func<string> shown;

        public SettingOption(object value, string label, Func<string> shown = null)
        {
            Value = value;
            Key = label;
            this.shown = shown;
        }

        public object Value { get; }

        public string Key { get; }

        public string Label => shown?.Invoke() ?? Words.Say(Key);
    }

    public sealed class SettingRow : Observable
    {
        private static readonly NagiSettings Defaults = new NagiSettings();

        private readonly Func<object, object> get;
        private readonly Action<object, object> set;
        private object value;
        private string valueText;
        private bool isChanged;
        private bool isFocused;
        private double fill;

        private readonly string baseDescription;
        private string description;

        private SettingRow(string label, string description, RowKind kind, Func<object, object> get, Action<object, object> set)
        {
            Key = label;
            baseDescription = description;
            this.description = description;
            Kind = kind;
            this.get = get;
            this.set = set;
        }

        internal static SettingRow ForSource<T>(string label, string description, RowKind kind, T source,
            Func<T, object> get, Action<T, object> set, SettingOption[] options, bool restart)
        {
            return new SettingRow(label, description, kind, s => get((T)s), (s, v) => set((T)s, v))
            {
                Options = options ?? new SettingOption[0], openingValue = get(source), external = true, RestartNeeded = restart
            };
        }

        internal Func<object, string> UnlistedLabel { get; set; }
        private bool external;
        private object openingValue;
        internal Func<bool> Visible { get; set; }
        public bool RestartNeeded { get; private set; }
        public bool ShowRestartNote => RestartNeeded && IsChanged;
        public string RestartNote => Words.Say("Applies after Playnite restarts");

        public static SettingRow Switch(string label, string description, Func<NagiSettings, bool> get, Action<NagiSettings, bool> set) =>
            new SettingRow(label, description, RowKind.Switch, s => get((NagiSettings)s), (s, v) => set((NagiSettings)s, (bool)v));

        public static SettingRow Choice<T>(string label, string description, Func<NagiSettings, T> get, Action<NagiSettings, T> set,
            params SettingOption[] options) =>
            new SettingRow(label, description, RowKind.Choice, s => get((NagiSettings)s), (s, v) => set((NagiSettings)s, (T)v)) { Options = options };

        public static SettingRow Slider(string label, string description, Func<NagiSettings, int> get, Action<NagiSettings, int> set,
            int min, int max, int step, string unit) =>
            new SettingRow(label, description, RowKind.Slider, s => get((NagiSettings)s), (s, v) => set((NagiSettings)s, (int)v))
            { Min = min, Max = max, Step = step, Unit = unit };

        public static SettingRow PaletteChoice(IEnumerable<Palette> palettes)
        {
            var options = palettes.Select(p => new SettingOption(p.Id, p.Name)).ToArray();
            var row = Choice("Palette", "The colours of every screen. A opens Themes.", s => s.Palette, (s, v) => s.Palette = v, options);
            row.OpensThemes = true;
            return row;
        }

        // A link is not a setting: A opens its address.
        public static SettingRow Link(string label, string description, string url) =>
            new SettingRow(label, description, RowKind.Link, s => null, (s, v) => { }) { Url = url };

        // An entry row's value is a status worked out from the settings; A asks for text through Open, and writing any
        // value clears what was entered.
        public static SettingRow Entry(string label, string description, Func<NagiSettings, string> status, Func<NagiSettings, bool> isSet,
            Action<NagiSettings> clear) =>
            new SettingRow(label, description, RowKind.Entry, s => status((NagiSettings)s), (s, v) => clear((NagiSettings)s)) { isSet = isSet };

        public static SettingRow Info(string label, string description, Func<string> status) =>
            new SettingRow(label, description, RowKind.Info, s => status(), (s, v) => { });

        public static SettingRow ActionRow(Func<string> label, Func<string> status, Action open) =>
            new SettingRow("", "Device preferences", RowKind.Action, s => status(), (s, v) => { })
            {
                labelText = label,
                Open = open
            };

        public SettingRow UseDeviceValue(object defaultValue, Action<object> save)
        {
            deviceDefault = defaultValue;
            SaveDeviceValue = save;
            return this;
        }

        private Func<NagiSettings, bool> isSet;
        private Func<string> labelText;
        private object deviceDefault;

        public Action<object> SaveDeviceValue { get; private set; }

        // The English label, which names the row in code whatever the language.
        public string Key { get; }

        public string Label => labelText?.Invoke() ?? Words.Say(Key);

        public string Description
        {
            get => Words.Say(description);
            private set => Set(ref description, value);
        }

        // A description that depends on more than this row's own value.
        public Func<NagiSettings, string> Explain { get; set; }

        public Action Open { get; set; }

        // What A does on an entry row, when it is not Add or Change.
        public Func<string> ActionLabel { get; set; }

        public RowKind Kind { get; }

        public string Url { get; private set; }

        public IReadOnlyList<SettingOption> Options { get; private set; } = new SettingOption[0];

        public int Min { get; private set; }

        public int Max { get; private set; }

        public int Step { get; private set; } = 1;

        public string Unit { get; private set; } = "";

        public bool IsSwitch => Kind == RowKind.Switch;

        public bool IsChoice => Kind == RowKind.Choice;

        public bool IsSlider => Kind == RowKind.Slider;

        public bool IsLink => Kind == RowKind.Link;

        public bool IsEntry => Kind == RowKind.Entry;

        public bool IsAction => Kind == RowKind.Action;

        public bool IsInfo => Kind == RowKind.Info;

        public bool ShowsStatus => IsEntry || IsAction || IsInfo;

        public ICommand Pick { get; set; }

        // A opens the Themes screen instead of moving to the next palette.
        public bool OpensThemes { get; private set; }

        public object Value => value;

        public bool IsOn => IsOnValue(value);

        public string ValueText
        {
            get => valueText;
            private set => Set(ref valueText, value);
        }

        public bool IsChanged
        {
            get => isChanged;
            private set => Set(ref isChanged, value);
        }

        public bool IsFocused
        {
            get => isFocused;
            set => Set(ref isFocused, value);
        }

        // How full a slider's track is, 0 to 1.
        public double Fill
        {
            get => fill;
            private set => Set(ref fill, value);
        }

        public void Refresh(object settings)
        {
            var now = get(settings);
            var changedValue = !Equals(now, value);
            value = now;
            IsChanged = !IsInfo && !IsAction && (isSet?.Invoke((NagiSettings)settings) ?? !Equals(now, DefaultValue));
            Notify(nameof(ShowRestartNote));
            ValueText = TextOf(now);
            Description = Explain?.Invoke((NagiSettings)settings) ?? baseDescription;
            Fill = Kind == RowKind.Slider && Max > Min ? (Convert.ToInt32(now, CultureInfo.InvariantCulture) - Min) / (double)(Max - Min) : 0;
            if (changedValue) Notify(nameof(IsOn));
            if (labelText != null) Notify(nameof(Label));
        }

        // Until the next refresh, for an entry row's outcome ("Key not accepted").
        public void Say(string text) => ValueText = Words.Say(text);

        // Left and Right: a switch turns off or on, a choice moves to its neighbour, a slider moves one step; all stop at
        // their ends.
        public object Stepped(int by)
        {
            switch (Kind)
            {
                case RowKind.Switch:
                    return by > 0;
                case RowKind.Choice:
                    var at = IndexOfValue();
                    if (at < 0 && value is double level && Options.All(o => o.Value is double))
                    {
                        var next = by > 0 ? Options.FirstOrDefault(o => (double)o.Value > level)
                            : Options.LastOrDefault(o => (double)o.Value < level);
                        return next?.Value ?? value;
                    }
                    return Options.Count == 0 ? value : Options[Math.Max(0, Math.Min(Options.Count - 1, at + by))].Value;
                case RowKind.Link:
                case RowKind.Entry:
                case RowKind.Info:
                case RowKind.Action:
                    return value;
                default:
                    var number = Convert.ToInt32(value, CultureInfo.InvariantCulture);
                    return Math.Max(Min, Math.Min(Max, number + by * Step));
            }
        }

        // A: a switch flips and a choice moves on, coming back round to the first; a slider has nothing to do.
        public object Activated()
        {
            switch (Kind)
            {
                case RowKind.Switch:
                    return !IsOn;
                case RowKind.Choice:
                    if (IndexOfValue() < 0 && value is double) return Stepped(1);
                    return Options.Count == 0 ? value : Options[(IndexOfValue() + 1) % Options.Count].Value;
                default:
                    return value;
            }
        }

        public object DefaultValue => external ? openingValue : SaveDeviceValue == null ? get(Defaults) : deviceDefault;

        public object ValueIn(NagiSettings settings) => get(settings);

        public void Write(object settings, object newValue) => set(settings, newValue);

        private int IndexOfValue()
        {
            for (var i = 0; i < Options.Count; i++)
            {
                if (Equals(Options[i].Value, value)) return i;
            }

            return external ? -1 : 0;
        }

        private string TextOf(object now)
        {
            switch (Kind)
            {
                case RowKind.Switch:
                    return Words.Say(IsOnValue(now) ? "On" : "Off");
                case RowKind.Choice:
                    return Options.FirstOrDefault(o => Equals(o.Value, now))?.Label ?? UnlistedLabel?.Invoke(now) ?? (external ? Words.Say("Other") : Convert.ToString(now, CultureInfo.InvariantCulture));
                case RowKind.Link:
                    return Url.Replace("https://", "");
                case RowKind.Entry:
                case RowKind.Info:
                case RowKind.Action:
                    return Words.Say(now as string);
                default:
                    return Convert.ToString(now, CultureInfo.InvariantCulture) + Unit;
            }
        }

        private static bool IsOnValue(object now) => now is bool on && on;
    }

    public sealed class SettingsGroup : Observable
    {
        private bool isCurrent;
        private bool isFocused;
        private readonly Func<string> name;

        public SettingsGroup(string name, params SettingRow[] rows) : this(name, (IReadOnlyList<SettingRow>)rows) { }

        public SettingsGroup(string name, IReadOnlyList<SettingRow> rows, Func<string> label = null)
        {
            Key = name;
            AllRows = rows;
            Rows = rows;
            this.name = label;
        }

        public string Key { get; }

        public string Name => name?.Invoke() ?? Words.Say(Key);

        public void RefreshName() => Notify(nameof(Name));

        internal IReadOnlyList<SettingRow> AllRows { get; }
        public IReadOnlyList<SettingRow> Rows { get; private set; }

        internal void RefreshVisibility()
        {
            if (!AllRows.Any(r => r.Visible != null)) return;
            var visible = AllRows.Where(r => r.Visible == null || r.Visible()).ToList();
            if (visible.SequenceEqual(Rows)) return;
            Rows = visible;
            Notify(nameof(Rows));
        }

        // Only the About group has this; the theme shows the mark, wordmark, version and thanks around its rows.
        public AboutInfo About { get; set; }

        public ICommand Pick { get; set; }

        public bool IsCurrent
        {
            get => isCurrent;
            set => Set(ref isCurrent, value);
        }

        public bool IsFocused
        {
            get => isFocused;
            set => Set(ref isFocused, value);
        }
    }

    public sealed class AboutInfo
    {
        private readonly string thanks;

        public AboutInfo(string version, string thanks)
        {
            Version = version;
            this.thanks = thanks;
        }

        public string Version { get; }

        public string Thanks => Words.Say(thanks);
    }

    // The settings screen's groups and rows. Rows whose effect belongs to a later screen (shelves, Library, HowLongToBeat)
    // are saved now and read when that screen lands.
    public static class SettingsCatalog
    {
        public static readonly SettingOption[] Accents =
        {
            new SettingOption("", "From palette"),
            new SettingOption("#9CCBFF", "Sky"),
            new SettingOption("#7FD1AE", "Jade"),
            new SettingOption("#F2B66D", "Amber"),
            new SettingOption("#F28C7A", "Coral"),
            new SettingOption("#B9A3F5", "Lilac")
        };

        public const string RepositoryUrl = "https://github.com/McflurryQc/Nagi";

        public const string Thanks =
            "Playnite by Josef Nemec, which Nagi lives in. Selene by Matthew Silva, which showed the way. " +
            "Manrope and Zen Kaku Gothic New for the letters and the mark, Lucide and Simple Icons for the icons, " +
            "and the people behind Catppuccin, Tokyo Night, Nord, Gruvbox, Rosé Pine, Kanagawa and Everforest for the palettes.";

        public const string SquareTilesNeedAKey = "Needs a SteamGridDB key (Games) for square art; until then tiles show the top of each cover.";

        public static List<SettingsGroup> Build(IEnumerable<Palette> palettes, string version = "", Func<NagiSettings, KeySource> keys = null,
            Func<string> steamAccount = null, Func<SecretPurpose, bool> keyRefused = null, Func<NagiSettings> current = null)
        {
            var behindLogo = SettingRow.Switch("Wallpaper behind the logo", "Show your wallpaper behind the start-up logo.",
                s => s.WallpaperBehindLogo, (s, v) => s.WallpaperBehindLogo = v);
            behindLogo.Visible = () => current?.Invoke().StartupLogo ?? true;
            var keySource = keys ?? (s => SquareKeys.OwnKey(s) != null ? KeySource.Own : KeySource.None);
            var squareTiles = SettingRow.Switch("Square tiles", "Square art on Home's shelf, from SteamGridDB. Library keeps its covers.",
                s => s.SquareTiles, (s, v) => s.SquareTiles = v);
            squareTiles.Explain = s => s.SquareTiles && keySource(s) == KeySource.None ? SquareTilesNeedAKey : null;
            return new List<SettingsGroup>
            {
                new SettingsGroup("Look",
                    SettingRow.PaletteChoice(palettes),
                    SettingRow.Choice("Accent", "The colour of focus rings and highlights.", s => s.Accent, (s, v) => s.Accent = v, Accents),
                    SettingRow.Slider("Corners", "How round covers, panels and buttons are.", s => s.Corners, (s, v) => s.Corners = v,
                        NagiSettings.MinCorners, NagiSettings.MaxCorners, 2, " px"),
                    SettingRow.Choice("Motion", "How things move: Calm is slower, Reduced only fades.", s => s.Motion, (s, v) => s.Motion = v,
                        Options<MotionStyle>("Fluid", "Calm", "Snappy", "Reduced")),
                    SettingRow.Switch("Performance mode", "Solid panels instead of blurred glass, for streaming or older PCs.",
                        s => s.PerformanceMode, (s, v) => s.PerformanceMode = v),
                    SettingRow.Switch("Display game art full screen", "Fill the screen with the selected game's artwork.",
                        s => s.FullScreenGameArt, (s, v) => s.FullScreenGameArt = v),
                    SettingRow.Switch("Clock", "Show the time in the top bar.", s => s.Clock, (s, v) => s.Clock = v),
                    SettingRow.Switch("Controller battery", "Show the controller's charge in the top bar.", s => s.ControllerBattery,
                        (s, v) => s.ControllerBattery = v),
                    SettingRow.Switch("Start-up logo", "Show the Nagi logo for a moment when Playnite starts.", s => s.StartupLogo,
                        (s, v) => s.StartupLogo = v), behindLogo),
                new SettingsGroup("Home",
                    SettingRow.Choice("Tabs", "Sets Home's shelves and Library's filters. Playnite's presets are those marked 'Show in fullscreen'.",
                        s => s.TabSource, (s, v) => s.TabSource = v,
                        new SettingOption(TabSource.Nagi, "Nagi's"), new SettingOption(TabSource.Playnite, "Playnite's presets")),
                    SettingRow.Choice("Default shelf", "The shelf Home opens on.", s => s.DefaultShelf, (s, v) => s.DefaultShelf = v,
                        new SettingOption("JumpBackIn", "Recent"), new SettingOption("Installed", "Installed"),
                        new SettingOption("Favorites", "Favorites"), new SettingOption("NeverPlayed", "Unplayed")),
                    squareTiles),
                new SettingsGroup("Library",
                    SettingRow.Choice("Cover size", "How many covers fit on a row.", s => s.CoverSize, (s, v) => s.CoverSize = v,
                        Options<CoverSize>("Small", "Medium", "Large")),
                    SettingRow.Choice("Default sort", "The order Library opens in.", s => s.DefaultSort, (s, v) => s.DefaultSort = v,
                        Options<LibrarySort>("Last played", "Name A–Z", "Name Z–A", "Recently added", "Most played", "HowLongToBeat"))),
                new SettingsGroup("Games",
                    SettingRow.Choice("HowLongToBeat times", "Which times show on covers and on Home.", s => s.HltbTimes, (s, v) => s.HltbTimes = v,
                        Options<HltbTimes>("Main story", "Main + extras", "Main · extras · 100%", "Completionist", "Off")),
                    SettingRow.Switch("Players online", "How many people play a Steam game right now.", s => s.PlayersOnline, (s, v) => s.PlayersOnline = v),
                    SettingRow.Switch("Timeline", "The game page's day-by-day history, from GameActivity and Playnite Achievements.", s => s.Timeline,
                        (s, v) => s.Timeline = v),
                    SettingRow.Switch("Pause games on Guide", "Mutes the game and freezes it while Nagi is in front. Online games are only muted.",
                        s => s.PauseOnGuide, (s, v) => s.PauseOnGuide = v),
                    SettingRow.Entry("SteamGridDB key", "Your free API key from steamgriddb.com, for square tiles.",
                        s => KeyStatus(keySource(s)), s => SquareKeys.OwnKey(s) != null, s => s.SteamGridDbKey = "")),
                new SettingsGroup("Friends",
                    SettingRow.Entry("Steam account", "Sign in with the Steam app on your phone to see your friends in Nagi.",
                        s => steamAccount?.Invoke() ?? "Not signed in", s => false, s => { }),
                    SettingRow.Switch("Use Steam avatar and name", "Use your Steam picture and display name for this profile.",
                        s => s.UseSteamProfile, (s, v) => s.UseSteamProfile = v),
                    SettingRow.Switch("Show Steam status ring", "Show your Steam status around your profile icon in the top bar and Quick menu.",
                        s => s.ShowSteamStatusRing, (s, v) => s.ShowSteamStatusRing = v),
                    SettingRow.Switch("Friend comes online", "A pop-up when a Steam friend comes online.", s => s.FriendOnlinePopUps,
                        (s, v) => s.FriendOnlinePopUps = v),
                    SettingRow.Switch("Friend starts a game", "A pop-up when a Steam friend starts playing.", s => s.FriendGamePopUps,
                        (s, v) => s.FriendGamePopUps = v),
                    SettingRow.Switch("Friend sends a message", "A pop-up with the start of a Steam friend's message; L3 replies.",
                        s => s.FriendMessagePopUps, (s, v) => s.FriendMessagePopUps = v)),
                new SettingsGroup("Store",
                    SettingRow.Choice("Currency", "The country whose Steam prices the Store shows.",
                        s => StoreCurrencies.For(s.StoreCountry, StoreCurrencies.WindowsRegion()).Country, (s, v) => s.StoreCountry = (string)v == RegionCountry() ? "" : (string)v, CurrencyOptions),
                    SettingRow.Entry("GG.deals key", "Your free API key from gg.deals (Settings > API), for keyshop prices and prices in your currency.",
                        s => StoreKeyStatus(s.GgDealsKey, SecretPurpose.GgDeals, "GG.deals", keyRefused), s => s.GgDealsKey.Length > 0, s => s.GgDealsKey = ""),
                    SettingRow.Entry("IsThereAnyDeal key", "Your free API key from isthereanydeal.com (Settings > API), for every shop's price in your currency.",
                        s => StoreKeyStatus(s.IsThereAnyDealKey, SecretPurpose.IsThereAnyDeal, "IsThereAnyDeal", keyRefused), s => s.IsThereAnyDealKey.Length > 0,
                        s => s.IsThereAnyDealKey = ""),
                    SettingRow.Switch("Keyshop prices", "Prices from key resellers in the price check, always marked as keyshops.", s => s.KeyshopPrices,
                        (s, v) => s.KeyshopPrices = v)),
                new SettingsGroup("Controls",
                    SettingRow.Choice("Button style", "The button names in hints.", s => s.ButtonStyle, (s, v) => s.ButtonStyle = v,
                        new SettingOption(ButtonStyle.Automatic, "Automatic"),
                        new SettingOption(ButtonStyle.Xbox, "Xbox"),
                        new SettingOption(ButtonStyle.PlayStation, "PlayStation"),
                        new SettingOption(ButtonStyle.Nintendo, "Nintendo"))),
                new SettingsGroup("Sound",
                    SettingRow.Switch("Interface sounds", "A soft sound for every move, A and B.", s => s.InterfaceSounds, (s, v) => s.InterfaceSounds = v),
                    SettingRow.Switch("Start-up sound", "A short chime when Playnite starts.", s => s.StartupSound, (s, v) => s.StartupSound = v)),
                new SettingsGroup("About",
                    SettingRow.Link("Repository", "Source code, issues and releases, in your browser.", RepositoryUrl))
                {
                    About = new AboutInfo(Words.Say("Version {0}", version), Thanks)
                }
            };
        }

        public static string KeyStatus(KeySource source)
        {
            switch (source)
            {
                case KeySource.Own: return "Key added";
                case KeySource.Addon: return "Using the SteamGridDB add-on's key";
                default: return "No key";
            }
        }

        public static string StoreKeyStatus(string sealedKey, SecretPurpose purpose, string service, Func<SecretPurpose, bool> refused)
        {
            var key = Secret.Unprotect(sealedKey, purpose);
            if (string.IsNullOrEmpty(key)) return "No key";
            if (refused != null && refused(purpose)) return Words.Say("{0} didn't accept the key", service);
            return Words.Say("Key added ({0})", Secret.LastFour(key));
        }

        // The region's own country is saved empty, so the Store keeps following Windows' region if it changes.
        private static string RegionCountry() => StoreCurrencies.For("", StoreCurrencies.WindowsRegion()).Country;

        public static readonly SettingOption[] CurrencyOptions = StoreCurrencies.All.Select(c => new SettingOption(c.Country, c.CountryName, () => c.Label)).ToArray();

        private static SettingOption[] Options<T>(params string[] labels) where T : struct =>
            ((T[])Enum.GetValues(typeof(T))).Select((v, i) => new SettingOption(v, labels[i])).ToArray();
    }
}
