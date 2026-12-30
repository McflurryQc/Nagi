using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Nagi.Core
{
    public enum RowKind { Switch, Choice, Slider, Link, Entry, Info, Action }

    public sealed class SettingOption
    {
        private readonly Func<string> shown;

        public SettingOption(object value, string label, Func<string> shown = null)
        {
            Value = value;
            LabelKey = label;
            this.shown = shown;
        }

        public object Value { get; }

        public string Key => Words.English(LabelKey);
        internal string LabelKey { get; }

        public string Label => shown?.Invoke() ?? Words.Say(LabelKey);
    }

    public sealed class SettingRow : Observable
    {
        private static readonly NagiSettings Defaults = new NagiSettings();

        private readonly Func<object, object> get;
        private readonly Action<object, object> set;
        private object value;
        private string valueText;
        private bool isChanged;
        private bool isEnabled = true;
        private bool isFocused;
        private double fill;

        private readonly string baseDescription;
        private string description;

        private SettingRow(string label, string description, RowKind kind, Func<object, object> get, Action<object, object> set)
        {
            LabelKey = label;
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
        internal Func<NagiSettings, bool> EnabledWhen { get; set; }

        // For a choice whose options depend on other settings, such as accents that would vanish on a light palette.
        internal Func<NagiSettings, IReadOnlyList<SettingOption>> OptionsWhen { get; set; }

        // For rows whose values are not NagiSettings, such as Playnite settings that depend on another one.
        internal Func<bool> AvailableWhen { get; set; }

        // Indented under the row it depends on.
        public bool IsChild { get; private set; }

        internal SettingRow AsChild()
        {
            IsChild = true;
            return this;
        }
        public bool RestartNeeded { get; private set; }
        public bool ShowRestartNote => RestartNeeded && IsChanged;
        public string RestartNote => Words.Say("NagiCoreTextAppliesAfterPlayniteRestarts");

        public static SettingRow Switch(string label, string description, Func<NagiSettings, bool> get, Action<NagiSettings, bool> set,
            Func<NagiSettings, bool> enabledWhen = null) =>
            new SettingRow(label, description, RowKind.Switch, s => get((NagiSettings)s), (s, v) => set((NagiSettings)s, (bool)v))
            { EnabledWhen = enabledWhen };

        public static SettingRow Choice<T>(string label, string description, Func<NagiSettings, T> get, Action<NagiSettings, T> set,
            params SettingOption[] options) =>
            new SettingRow(label, description, RowKind.Choice, s => get((NagiSettings)s), (s, v) => set((NagiSettings)s, (T)v)) { Options = options };

        public static SettingRow Slider(string label, string description, Func<NagiSettings, int> get, Action<NagiSettings, int> set,
            int min, int max, int step, Func<int, string> format) =>
            new SettingRow(label, description, RowKind.Slider, s => get((NagiSettings)s), (s, v) => set((NagiSettings)s, (int)v))
            { Min = min, Max = max, Step = step, sliderText = format };

        public static SettingRow PaletteChoice(IEnumerable<Palette> palettes)
        {
            var options = palettes.Select(p => new SettingOption(p.Id, p.Name, () => p.Name)).ToArray();
            var row = Choice("NagiCoreTextPalette", "NagiCoreTextPaletteDescription", s => s.Palette, (s, v) => s.Palette = v, options);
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
            new SettingRow("", "NagiCoreTextDevicePreferences", RowKind.Action, s => status(), (s, v) => { })
            {
                labelText = label,
                Open = open
            };

        // A row that does something on A and shows its outcome as its value.
        public static SettingRow Command(string label, string description, Func<string> status) =>
            new SettingRow(label, description, RowKind.Action, s => status(), (s, v) => { });

        // A row whose A opens a page or a pop-up; it shows › after its value.
        public static SettingRow Page(string label, string description, Func<string> status = null)
        {
            var row = Command(label, description, status ?? (() => ""));
            row.OpensPage = true;
            return row;
        }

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

        // The English name used for diagnostics.
        public string Key => Words.English(LabelKey);
        internal string LabelKey { get; }

        public string Label => labelText?.Invoke() ?? Words.Say(LabelKey);

        public string Description
        {
            get => Words.Say(description);
            private set => Set(ref description, value);
        }

        // A description that depends on more than this row's own value.
        public Func<NagiSettings, string> Explain { get; set; }

        public Action Open { get; set; }

        // What A does on an entry or action row, when it is not Add, Change or Open.
        public Func<string> ActionLabel { get; set; }

        public RowKind Kind { get; }

        public string Url { get; private set; }

        private string iconKey;

        // Drawn before the label; most rows have none.
        public Geometry Icon => iconKey == null ? null : Application.Current?.TryFindResource(iconKey) as Geometry;

        internal SettingRow WithIcon(string key)
        {
            iconKey = key;
            return this;
        }

        private Func<object, string> diagramOf;
        private string diagram;

        // Names the small picture the theme draws beside the value; most rows have none.
        public string Diagram
        {
            get => diagram;
            private set => Set(ref diagram, value);
        }

        internal SettingRow WithDiagram(Func<object, string> of)
        {
            diagramOf = of;
            return this;
        }

        public IReadOnlyList<SettingOption> Options { get; private set; } = new SettingOption[0];

        internal void SetOptions(IReadOnlyList<SettingOption> options) => Options = options;

        public int Min { get; private set; }

        public int Max { get; private set; }

        public int Step { get; private set; } = 1;

        private Func<int, string> sliderText;

        public bool IsSwitch => Kind == RowKind.Switch;

        public bool IsChoice => Kind == RowKind.Choice;

        public bool IsSlider => Kind == RowKind.Slider;

        public bool IsLink => Kind == RowKind.Link;

        public bool IsEntry => Kind == RowKind.Entry;

        public bool IsAction => Kind == RowKind.Action;

        public bool IsInfo => Kind == RowKind.Info;

        public bool ShowsStatus => IsEntry || IsAction || IsInfo;

        public ICommand Pick { get; set; }
        public ICommand PreviousValue { get; internal set; }
        public ICommand NextValue { get; internal set; }

        // A opens the Themes screen instead of moving to the next palette.
        public bool OpensThemes { get; private set; }

        public bool OpensPage { get; private set; }

        public bool ShowsChevron => OpensPage || OpensThemes;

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

        public bool IsEnabled
        {
            get => isEnabled;
            private set => Set(ref isEnabled, value);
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
            if (OptionsWhen != null && settings is NagiSettings nagi) Options = OptionsWhen(nagi);
            var now = get(settings);
            var changedValue = !Equals(now, value);
            value = now;
            IsEnabled = Applies(settings);
            IsChanged = !IsInfo && !IsAction && (isSet?.Invoke((NagiSettings)settings) ?? !Equals(now, DefaultValue));
            Notify(nameof(ShowRestartNote));
            ValueText = TextOf(now);
            Diagram = diagramOf?.Invoke(now);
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
            if (!IsEnabled || OpensThemes) return value;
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
            if (!IsEnabled) return value;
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

        public void Write(object settings, object newValue)
        {
            if (Applies(settings)) set(settings, newValue);
        }

        private bool Applies(object settings) =>
            (AvailableWhen?.Invoke() ?? true) && (EnabledWhen?.Invoke((NagiSettings)settings) ?? true);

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
                    return Words.Say(IsOnValue(now) ? "NagiCoreTextOn" : "NagiCoreTextOff");
                case RowKind.Choice:
                    return Options.FirstOrDefault(o => Equals(o.Value, now))?.Label ?? UnlistedLabel?.Invoke(now) ?? (external ? Words.Say("NagiCoreTextOther") : Convert.ToString(now, CultureInfo.InvariantCulture));
                case RowKind.Link:
                    return Url.Replace("https://", "");
                case RowKind.Entry:
                case RowKind.Info:
                case RowKind.Action:
                    return Words.Say(now as string);
                case RowKind.Slider:
                    return sliderText((int)now);
                default:
                    return Convert.ToString(now, CultureInfo.InvariantCulture);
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
            : this(name, new[] { new SettingsSection(null, rows) }, label) { }

        public SettingsGroup(string name, params SettingsSection[] sections) : this(name, sections, null) { }

        private SettingsGroup(string name, SettingsSection[] sections, Func<string> label)
        {
            LabelKey = name;
            Sections = sections;
            this.name = label;
            for (var i = 0; i < sections.Length; i++)
            {
                sections[i].IsFirst = i == 0;
                sections[i].RowsChanged += RebuildRows;
            }
            Rows = sections.Length == 1 ? sections[0].Rows : sections.SelectMany(s => s.Rows).ToList();
        }

        public string Key => Words.English(LabelKey);
        internal string LabelKey { get; }

        public string Name => name?.Invoke() ?? Words.Say(LabelKey);

        public void RefreshName() => Notify(nameof(Name));

        public IReadOnlyList<SettingsSection> Sections { get; }

        // Every row in order, across sections: what Up and Down walk through.
        public IReadOnlyList<SettingRow> Rows { get; private set; }

        private void RebuildRows()
        {
            if (Sections.Count == 1) return;
            Rows = Sections.SelectMany(s => s.Rows).ToList();
            Notify(nameof(Rows));
        }

        // Only the About group has this; the theme shows the mark, wordmark and version above its rows.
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

    // Rows under a header inside a group. A section without a name, or without rows, shows no header.
    public sealed class SettingsSection : Observable
    {
        public SettingsSection(string name, params SettingRow[] rows) : this(name, (IReadOnlyList<SettingRow>)rows) { }

        public SettingsSection(string name, IReadOnlyList<SettingRow> rows)
        {
            LabelKey = name;
            Rows = rows;
            if (rows is INotifyCollectionChanged changing)
                changing.CollectionChanged += (s, e) =>
                {
                    Notify(nameof(ShowsHeader));
                    RowsChanged?.Invoke();
                };
        }

        internal string LabelKey { get; }

        public string Name => LabelKey == null ? null : Words.Say(LabelKey);

        public IReadOnlyList<SettingRow> Rows { get; }

        public bool ShowsHeader => LabelKey != null && Rows.Count > 0;

        public bool IsFirst { get; internal set; }

        internal event Action RowsChanged;
    }

    public sealed class AboutInfo
    {
        public AboutInfo(string version)
        {
            Version = version;
        }

        public string Version { get; }
    }

    // The settings screen's groups and rows. Rows whose effect belongs to a later screen (shelves, Library, HowLongToBeat)
    // are saved now and read when that screen lands.
    public static class SettingsCatalog
    {
        public static readonly SettingOption[] Accents =
        {
            new SettingOption("", "NagiCoreTextFromPalette"),
            new SettingOption("#9CCBFF", "NagiCoreTextSky"),
            new SettingOption("#7FD1AE", "NagiCoreTextJade"),
            new SettingOption("#F2B66D", "NagiCoreTextAmber"),
            new SettingOption("#F28C7A", "NagiCoreTextCoral"),
            new SettingOption("#F0605D", "NagiCoreTextRed"),
            new SettingOption("#F2A0C4", "NagiCoreTextRose"),
            new SettingOption("#B9A3F5", "NagiCoreTextLilac"),
            new SettingOption(WhiteAccent, "NagiCoreTextWhite")
        };

        internal const string WhiteAccent = "#E8EAF0";

        // White would vanish on a light palette's surfaces: there it is not offered, and the palette's own accent shows
        // instead. The saved choice stays, so it comes back with a dark palette.
        internal static bool HidesAccent(string accent, bool lightPalette) =>
            lightPalette && string.Equals(accent, WhiteAccent, StringComparison.OrdinalIgnoreCase);

        public const string RepositoryUrl = "https://github.com/McflurryQc/Nagi";
        public const string SupportUrl = "https://ko-fi.com/mcflurryqc";
        internal const string CompanionAddonsRow = "NagiCoreTextCompanionAddons";
        internal const string HowLongToBeatTimesRow = "NagiCoreTextHowLongToBeatTimes";
        internal const string DefaultSortRow = "NagiCoreTextDefaultSort";
        internal const string ShowAchievementsRow = "NagiCoreTextShowAchievementsSection";
        internal const string ShowActivityRow = "NagiCoreTextShowActivitySection";

        // Rows that depend on a missing add-on stay in place but greyed out, saying which add-on they need; their saved
        // values are kept for when it returns. Default sort also skips HowLongToBeat, and a saved HowLongToBeat order
        // reads as Last played, which is what Library opens with.
        internal static void FollowAddons(IEnumerable<SettingsGroup> groups, IReadOnlyCollection<CompanionAddonCheck> checks)
        {
            var rows = groups.SelectMany(group => group.Rows).ToList();
            SettingRow Row(string label) => rows.FirstOrDefault(row => row.LabelKey == label);
            void NeedAddon(string label, string addon, string explainKey)
            {
                var row = Row(label);
                if (row == null || CompanionAddons.IsReady(checks, addon)) return;
                row.EnabledWhen = s => false;
                row.Explain = s => explainKey;
            }

            NeedAddon(HowLongToBeatTimesRow, CompanionAddons.HowLongToBeat, "NagiCoreTextNeedsHowLongToBeat");
            NeedAddon(ShowAchievementsRow, CompanionAddons.PlayniteAchievements, "NagiCoreTextNeedsPlayniteAchievements");
            NeedAddon(ShowActivityRow, CompanionAddons.GameActivity, "NagiCoreTextNeedsGameActivity");

            var sort = Row(DefaultSortRow);
            if (sort == null || CompanionAddons.IsReady(checks, CompanionAddons.HowLongToBeat)) return;
            sort.SetOptions(sort.Options.Where(option => !Equals(option.Value, LibrarySort.HowLongToBeat)).ToArray());
            sort.UnlistedLabel = value => Equals(value, LibrarySort.HowLongToBeat) ? Words.Say("NagiCoreTextLastPlayed") : null;
        }

        private const string SquareTilesNeedAKeyKey = "NagiCoreTextSquareArtKeyRequired";
        public static string SquareTilesNeedAKey => Words.English(SquareTilesNeedAKeyKey);

        public static List<SettingsGroup> Build(IEnumerable<Palette> palettes, string version = "", Func<NagiSettings, KeySource> keys = null,
            Func<string> steamAccount = null, Func<SecretPurpose, bool> keyRefused = null,
            Func<string> updateStatus = null, Func<string> companionStatus = null, bool guideSupported = false)
        {
            var behindLogo = SettingRow.Switch("NagiCoreTextWallpaperBehindTheLogo", "NagiCoreTextWallpaperBehindTheLogoDescription",
                s => s.WallpaperBehindLogo, (s, v) => s.WallpaperBehindLogo = v, enabledWhen: s => s.StartupLogo).AsChild();
            var keySource = keys ?? (s => SquareKeys.OwnKey(s) != null ? KeySource.Own : KeySource.None);
            var paletteList = palettes.ToList();
            bool LightPalette(NagiSettings s) =>
                (paletteList.FirstOrDefault(p => p.Id == s.Palette) ?? paletteList.FirstOrDefault(p => p.Id == Palette.DefaultId))?.IsLight == true;
            var darkAccents = Accents;
            var lightAccents = Accents.Where(o => !HidesAccent((string)o.Value, true)).ToArray();
            var accent = SettingRow.Choice("NagiCoreTextAccent", "NagiCoreTextAccentDescription",
                s => HidesAccent(s.Accent, LightPalette(s)) ? "" : s.Accent, (s, v) => s.Accent = v, Accents);
            accent.OptionsWhen = s => LightPalette(s) ? lightAccents : darkAccents;
            var squareTiles = SettingRow.Switch("NagiCoreTextSquareTiles", "NagiCoreTextSquareTilesDescription",
                s => s.SquareTiles, (s, v) => s.SquareTiles = v);
            squareTiles.Explain = s => s.SquareTiles && keySource(s) == KeySource.None ? SquareTilesNeedAKeyKey : null;
            var librarySquareTiles = SettingRow.Switch("NagiCoreTextSquareTiles", "NagiCoreTextLibrarySquareTilesDescription",
                s => s.LibrarySquareTiles, (s, v) => s.LibrarySquareTiles = v);
            librarySquareTiles.Explain = s => s.LibrarySquareTiles && keySource(s) == KeySource.None ? SquareTilesNeedAKeyKey : null;
            var presetLabels = SettingRow.Choice("NagiCoreTextPresetLabels", "NagiCoreTextPresetLabelsDescription",
                s => s.PresetLabels, (s, v) => s.PresetLabels = v,
                Options<SectionLabels>("NagiCoreTextTextOnly", "NagiCoreTextTextAndIcon", "NagiCoreTextIconOnly"));
            presetLabels.EnabledWhen = s => s.TabSource == TabSource.Playnite;
            presetLabels.AsChild();
            var fadeInterface = SettingRow.Switch("NagiCoreTextFadeTheInterface", "NagiCoreTextFadeTheInterfaceDescription",
                s => s.TrailerPreviewFade, (s, v) => s.TrailerPreviewFade = v, enabledWhen: TrailerFadeApplies).AsChild();
            fadeInterface.Explain = s => TrailerFadeApplies(s) ? null : "NagiCoreTextFadeTheInterfaceNeeds";
            var previewVideo = SettingRow.Choice("NagiCoreTextPreviewVideo", "NagiCoreTextPreviewVideoDescription",
                s => s.TrailerPreviewVideo, (s, v) => s.TrailerPreviewVideo = v,
                Options<TrailerPreviewVideo>("NagiCoreTextPreviewFullTrailer", "NagiCoreTextPreviewShortClip"));
            previewVideo.EnabledWhen = s => s.TrailerPreviewLocation != TrailerAutoplay.Never;
            previewVideo.AsChild();
            var gameArtBlur = SettingRow.Slider("NagiCoreTextGameArtBlur", "NagiCoreTextGameArtBlurDescription",
                s => s.GameArtBlur, (s, v) => s.GameArtBlur = v, 0, 100, 5, v => Words.Say("NagiCoreTextPercent", v));
            gameArtBlur.EnabledWhen = s => !s.HideGameArt;
            gameArtBlur.Explain = s => s.HideGameArt ? "NagiCoreTextGameArtBlurNeedsArt" : null;
            var discordMessages = SettingRow.Switch("NagiCoreTextDiscordMessagePopUps", "NagiCoreTextDiscordMessagePopUpsDescription",
                s => s.DiscordMessagePopUps, (s, v) => s.DiscordMessagePopUps = v, enabledWhen: s => s.ShowDiscord).AsChild();
            return new List<SettingsGroup>
            {
                new SettingsGroup("NagiCoreTextLook",
                    new SettingsSection("NagiCoreTextStyle",
                        SettingRow.PaletteChoice(palettes),
                        accent,
                        SettingRow.Slider("NagiCoreTextCorners", "NagiCoreTextCornersDescription", s => s.Corners, (s, v) => s.Corners = v,
                            NagiSettings.MinCorners, NagiSettings.MaxCorners, 2, v => v.ToString(CultureInfo.InvariantCulture) + " px"),
                        SettingRow.Choice("NagiCoreTextFont", "NagiCoreTextFontDescription", s => s.Font, (s, v) => s.Font = v,
                            FontChoices.All.Select(font => new SettingOption(font, FontChoices.Name(font))).ToArray()),
                        SettingRow.Choice("NagiCoreTextGameArt", "NagiCoreTextGameArtDescription", GameArtOf, SetGameArt,
                            Options<GameArtStyle>("NagiCoreTextGameArtHidden", "NagiCoreTextGameArtFramed", "NagiCoreTextGameArtFullScreen")),
                        gameArtBlur),
                    new SettingsSection("NagiCoreTextMotion",
                        SettingRow.Choice("NagiCoreTextMotion", "NagiCoreTextMotionDescription", s => s.Motion, (s, v) => s.Motion = v,
                            Options<MotionStyle>("NagiCoreTextFluid", "NagiCoreTextCalm", "NagiCoreTextSnappy", "NagiCoreTextReduced")),
                        SettingRow.Switch("NagiCoreTextPerformanceMode", "NagiCoreTextPerformanceModeDescription",
                            s => s.PerformanceMode, (s, v) => s.PerformanceMode = v)),
                    new SettingsSection("NagiCoreTextStartupAndIdle",
                        SettingRow.Choice("NagiCoreTextHubStartup", "NagiCoreTextHubStartupHelp",
                            s => HubLayout.CanStart(s.StartupSection, s) ? s.StartupSection : HubStart.Home,
                            (s, v) => s.StartupSection = v,
                            Options<HubStart>("NagiCoreTextHome", "NagiCoreTextHub", "NagiCoreTextLibrary", "NagiCoreTextHubLast",
                                "NagiCoreTextFriends", "NagiCoreTextAchievements", "NagiCoreTextStore", "NagiCoreTextActivity")),
                        SettingRow.Switch("NagiCoreTextStartUpLogo", "NagiCoreTextStartUpLogoDescription", s => s.StartupLogo,
                            (s, v) => s.StartupLogo = v), behindLogo,
                        SettingRow.Choice("NagiCoreTextIdleScreenAfter", "NagiCoreTextIdleScreenAfterDescription",
                            s => s.IdleScreenAfter, (s, v) => s.IdleScreenAfter = v,
                            Options<IdleDelay>("NagiCoreTextOff", "NagiCoreTextIdleFiveMinutes", "NagiCoreTextIdleTenMinutes", "NagiCoreTextIdleTwentyMinutes")),
                        SettingRow.Choice("NagiCoreTextIdleScreenStyle", "NagiCoreTextIdleScreenStyleDescription",
                            s => s.IdleScreenStyle, (s, v) => s.IdleScreenStyle = v,
                            Options<IdleStyle>("NagiCoreTextIdleGameArtwork", "NagiCoreTextIdleThemeWallpaper")))),
                new SettingsGroup("NagiCoreTextTopBar",
                    new SettingsSection("NagiCoreTextSections",
                        SettingRow.Choice("NagiCoreTextSectionLabels", "NagiCoreTextSectionLabelsDescription", s => s.SectionLabels, (s, v) => s.SectionLabels = v,
                            Options<SectionLabels>("NagiCoreTextTextOnly", "NagiCoreTextTextAndIcon", "NagiCoreTextIconOnly", "NagiCoreTextCompact")),
                        SettingRow.Switch("NagiCoreTextHubShow", "NagiCoreTextHubShowHelp",
                            s => s.ShowHubSection, (s, v) => s.ShowHubSection = v),
                        SettingRow.Switch("NagiCoreTextHubGreeting", "NagiCoreTextHubGreetingHelp",
                            s => s.HubGreeting, (s, v) => s.HubGreeting = v, enabledWhen: s => s.ShowHubSection).AsChild(),
                        SettingRow.Switch("NagiCoreTextShowFriendsSection", "NagiCoreTextShowFriendsSectionDescription",
                            s => s.ShowFriendsSection, (s, v) => s.ShowFriendsSection = v),
                        SettingRow.Switch(ShowAchievementsRow, "NagiCoreTextShowAchievementsSectionDescription",
                            s => s.ShowAchievementsSection, (s, v) => s.ShowAchievementsSection = v),
                        SettingRow.Switch("NagiCoreTextShowStoreSection", "NagiCoreTextShowStoreSectionDescription",
                            s => s.ShowStoreSection, (s, v) => s.ShowStoreSection = v),
                        SettingRow.Switch(ShowActivityRow, "NagiCoreTextShowActivitySectionDescription",
                            s => s.ShowActivitySection, (s, v) => s.ShowActivitySection = v)),
                    new SettingsSection("NagiCoreTextStatusItems",
                        SettingRow.Switch("NagiCoreTextClock", "NagiCoreTextClockDescription", s => s.Clock, (s, v) => s.Clock = v),
                        SettingRow.Switch("NagiCoreTextControllerBattery", "NagiCoreTextControllerBatteryDescription", s => s.ControllerBattery,
                            (s, v) => s.ControllerBattery = v))),
                new SettingsGroup("NagiCoreTextHome",
                    SettingRow.Choice("NagiCoreTextHomeLayout", "NagiCoreTextHomeLayoutDescription",
                        s => s.HomeLayout, (s, v) => s.HomeLayout = v,
                        new SettingOption(HomeLayout.BottomShelf, "NagiCoreTextBottomShelf"),
                        new SettingOption(HomeLayout.TopShelf, "NagiCoreTextTopShelf"),
                        new SettingOption(HomeLayout.VerticalGrid, "NagiCoreTextVerticalGrid"),
                        new SettingOption(HomeLayout.LeftShelf, "NagiCoreTextLeftShelf")),
                    SettingRow.Choice("NagiCoreTextTabs", "NagiCoreTextTabsDescription",
                        s => s.TabSource, (s, v) => s.TabSource = v,
                        new SettingOption(TabSource.Nagi, "NagiCoreTextNagis"), new SettingOption(TabSource.Playnite, "NagiCoreTextPlaynitesPresets")),
                    presetLabels,
                    SettingRow.Choice("NagiCoreTextDefaultShelf", "NagiCoreTextDefaultShelfDescription", s => s.DefaultShelf, (s, v) => s.DefaultShelf = v,
                        new SettingOption("JumpBackIn", "NagiCoreTextRecent"), new SettingOption("Installed", "NagiCoreTextLibraryFilterInstalled"),
                        new SettingOption("NeverPlayed", "NagiCoreTextUnplayed")),
                    squareTiles,
                    ManageCollections()),
                new SettingsGroup("NagiCoreTextLibrary",
                    SettingRow.Choice("NagiCoreTextCoverSize", "NagiCoreTextCoverSizeDescription", s => s.CoverSize, (s, v) => s.CoverSize = v,
                        Options<CoverSize>("NagiCoreTextSmall", "NagiCoreTextMedium", "NagiCoreTextLarge")),
                    librarySquareTiles,
                    SettingRow.Switch("NagiCoreTextHideLibraryGameHeader", "NagiCoreTextHideLibraryGameHeaderDescription",
                        s => s.HideLibraryGameHeader, (s, v) => s.HideLibraryGameHeader = v),
                    SettingRow.Switch("NagiCoreTextShowLibraryCaptures", "NagiCoreTextShowLibraryCapturesDescription",
                        s => s.ShowLibraryCaptures, (s, v) => s.ShowLibraryCaptures = v),
                    SettingRow.Choice(DefaultSortRow, "NagiCoreTextDefaultSortDescription", s => s.DefaultSort, (s, v) => s.DefaultSort = v,
                        Options<LibrarySort>("NagiCoreTextLastPlayed", "NagiCoreTextNameAZ", "NagiCoreTextNameZA", "NagiCoreTextRecentlyAdded", "NagiCoreTextMostPlayed", "NagiCoreTextHowLongToBeat")),
                    SettingRow.Page("NagiCoreTextStorageTitle", "NagiCoreTextStorageDescription")),
                new SettingsGroup("NagiCoreTextGames",
                    new SettingsSection("NagiCoreTextDetails",
                        SettingRow.Choice(HowLongToBeatTimesRow, "NagiCoreTextHowLongToBeatTimesDescription", s => s.HltbTimes, (s, v) => s.HltbTimes = v,
                            Options<HltbTimes>("NagiCoreTextMainStoryLabel", "NagiCoreTextMainExtras", "NagiCoreTextMainExtras100", "NagiCoreTextCompletionist", "NagiCoreTextOff")),
                        SettingRow.Switch("NagiCoreTextPlayersOnline", "NagiCoreTextPlayersOnlineDescription", s => s.PlayersOnline, (s, v) => s.PlayersOnline = v),
                        SettingRow.Switch("NagiCoreTextShowAgeRating", "NagiCoreTextShowAgeRatingDescription",
                            s => s.ShowAgeRating, (s, v) => s.ShowAgeRating = v)),
                    new SettingsSection("NagiCoreTextTabs",
                        SettingRow.Switch("NagiCoreTextTimeline", "NagiCoreTextTimelineDescription", s => s.Timeline,
                            (s, v) => s.Timeline = v),
                        SettingRow.Switch("NagiCoreTextSteamNews", "NagiCoreTextSteamNewsDescription", s => s.SteamNews,
                            (s, v) => s.SteamNews = v),
                        SettingRow.Switch("NagiCoreTextSteamDlc", "NagiCoreTextSteamDlcDescription", s => s.SteamDlc,
                            (s, v) => s.SteamDlc = v),
                        SettingRow.Choice("NagiCoreTextAchievementsOrder", "NagiCoreTextAchievementsOrderDescription",
                            s => s.AchievementsOrder, (s, v) => s.AchievementsOrder = v, Options<TrophyListOrder>(TrophyListing.Orders)))),
                new SettingsGroup("NagiCoreTextInGame", new[]
                {
                    SettingRow.Switch("NagiCoreTextPauseGamesOnGuide", "NagiCoreTextPauseGamesOnGuideDescription",
                        s => s.PauseOnGuide, (s, v) => s.PauseOnGuide = v),
                    guideSupported ? SettingRow.Switch("NagiCoreTextInGameGuide", "NagiCoreTextInGameGuideDescription",
                        s => s.InGameGuide, (s, v) => s.InGameGuide = v) : null,
                    SettingRow.Page("NagiCoreTextGuideCustomize", "NagiCoreTextGuideDescription"),
                    SettingRow.Switch("NagiCoreTextSessionSummary", "NagiCoreTextSessionSummaryDescription",
                        s => s.SessionSummary, (s, v) => s.SessionSummary = v)
                }.Where(row => row != null).ToArray()),
                new SettingsGroup("NagiCoreTextTrailers",
                    SettingRow.Choice("NagiCoreTextAutoplayTrailerPreviews", "NagiCoreTextAutoplayTrailerPreviewsDescription",
                        s => s.TrailerPreviewLocation, (s, v) => s.TrailerPreviewLocation = v, Options<TrailerAutoplay>(
                            "NagiCoreTextTrailerNever", "NagiCoreTextTrailerHome", "NagiCoreTextTrailerGameInfo", "NagiCoreTextTrailerBoth")),
                    previewVideo,
                    SettingRow.Switch("NagiCoreTextStartWithSound", "NagiCoreTextStartWithSoundDescription",
                        s => s.TrailerPreviewSound, (s, v) => s.TrailerPreviewSound = v,
                        enabledWhen: s => s.TrailerPreviewLocation != TrailerAutoplay.Never).AsChild(),
                    fadeInterface),
                new SettingsGroup("NagiCoreTextFriends",
                    new SettingsSection("NagiCoreTextProfile",
                        SettingRow.Switch("NagiCoreTextUseSteamAvatarAndName", "NagiCoreTextUseSteamAvatarAndNameDescription",
                            s => s.UseSteamProfile, (s, v) => s.UseSteamProfile = v),
                        SettingRow.Switch("NagiCoreTextShowSteamStatusRing", "NagiCoreTextShowSteamStatusRingDescription",
                            s => s.ShowSteamStatusRing, (s, v) => s.ShowSteamStatusRing = v)),
                    new SettingsSection("NagiCoreTextPopUps",
                        SettingRow.Switch("NagiCoreTextFriendComesOnline", "NagiCoreTextFriendComesOnlineDescription", s => s.FriendOnlinePopUps,
                            (s, v) => s.FriendOnlinePopUps = v),
                        SettingRow.Switch("NagiCoreTextFriendStartsAGame", "NagiCoreTextFriendStartsAGameDescription", s => s.FriendGamePopUps,
                            (s, v) => s.FriendGamePopUps = v),
                        SettingRow.Switch("NagiCoreTextFriendSendsAMessage", "NagiCoreTextFriendSendsAMessageDescription",
                            s => s.FriendMessagePopUps, (s, v) => s.FriendMessagePopUps = v)),
                    new SettingsSection("NagiCoreTextDiscordSettingLabel",
                        SettingRow.Switch("NagiCoreTextDiscordSetting", "NagiCoreTextDiscordDescription",
                            s => s.ShowDiscord, (s, v) => s.ShowDiscord = v),
                        discordMessages)),
                new SettingsGroup("NagiCoreTextStore",
                    SettingRow.Choice("NagiCoreTextCurrency", "NagiCoreTextCurrencyDescription",
                        s => StoreCurrencies.For(s.StoreCountry, StoreCurrencies.WindowsRegion()).Country, (s, v) => s.StoreCountry = (string)v == RegionCountry() ? "" : (string)v, CurrencyOptions),
                    SettingRow.Switch("NagiCoreTextKeyshopPrices", "NagiCoreTextKeyshopPricesDescription", s => s.KeyshopPrices,
                        (s, v) => s.KeyshopPrices = v)),
                new SettingsGroup("NagiCoreTextAccounts",
                    SettingRow.Entry("NagiCoreTextSteamAccount", "NagiCoreTextSteamAccountDescription",
                        s => steamAccount?.Invoke() ?? "NagiCoreTextNotSignedIn", s => false, s => { }),
                    SettingRow.Entry("NagiCoreTextSteamGridDBKey", "NagiCoreTextSteamGridDBKeyDescription",
                        s => KeyStatus(keySource(s)), s => SquareKeys.OwnKey(s) != null, s => s.SteamGridDbKey = ""),
                    SettingRow.Entry("NagiCoreTextGGDealsKey", "NagiCoreTextGGDealsKeyDescription",
                        s => StoreKeyStatus(s.GgDealsKey, SecretPurpose.GgDeals, "GG.deals", keyRefused), s => s.GgDealsKey.Length > 0, s => s.GgDealsKey = ""),
                    SettingRow.Entry("NagiCoreTextIsThereAnyDealKey", "NagiCoreTextIsThereAnyDealKeyDescription",
                        s => StoreKeyStatus(s.IsThereAnyDealKey, SecretPurpose.IsThereAnyDeal, "IsThereAnyDeal", keyRefused), s => s.IsThereAnyDealKey.Length > 0,
                        s => s.IsThereAnyDealKey = "")),
                new SettingsGroup("NagiCoreTextControls",
                    SettingRow.Switch("NagiCoreTextShowButtonHint", "NagiCoreTextShowButtonHintDescription",
                        s => s.ShowButtonHints, (s, v) => s.ShowButtonHints = v),
                    SettingRow.Choice("NagiCoreTextButtonStyle", "NagiCoreTextButtonStyleDescription", s => s.ButtonStyle, (s, v) => s.ButtonStyle = v,
                        new SettingOption(ButtonStyle.Automatic, "NagiCoreTextAutomatic"),
                        new SettingOption(ButtonStyle.Xbox, "NagiCoreTextXbox"),
                        new SettingOption(ButtonStyle.PlayStation, "NagiCoreTextPlayStation"),
                        new SettingOption(ButtonStyle.Nintendo, "NagiCoreTextNintendo"))),
                new SettingsGroup("NagiCoreTextSound",
                    new SettingsSection("NagiCoreTextInterface",
                        SettingRow.Switch("NagiCoreTextStartUpSound", "NagiCoreTextStartUpSoundDescription", s => s.StartupSound, (s, v) => s.StartupSound = v),
                        SettingRow.Switch("NagiCoreTextInterfaceSounds", "NagiCoreTextInterfaceSoundsDescription", s => s.InterfaceSounds, (s, v) => s.InterfaceSounds = v),
                        SoundPackChoice(),
                        BrowseSoundPacks()),
                    new SettingsSection("NagiCoreTextMusic",
                        SettingRow.Switch("NagiCoreTextGameMusic", "NagiCoreTextGameMusicDescription", s => s.GameMusic, (s, v) => s.GameMusic = v),
                        SettingRow.Switch("NagiCoreTextGameMusicOnHome", "NagiCoreTextGameMusicOnHomeDescription",
                            s => s.GameMusicOnHome, (s, v) => s.GameMusicOnHome = v, enabledWhen: s => s.GameMusic).AsChild(),
                        SettingRow.Switch("NagiCoreTextGameMusicInLibrary", "NagiCoreTextGameMusicInLibraryDescription",
                            s => s.GameMusicInLibrary, (s, v) => s.GameMusicInLibrary = v, enabledWhen: s => s.GameMusic).AsChild(),
                        SettingRow.Switch("NagiCoreTextGameMusicInGameInformation", "NagiCoreTextGameMusicInGameInformationDescription",
                            s => s.GameMusicInGameInformation, (s, v) => s.GameMusicInGameInformation = v, enabledWhen: s => s.GameMusic).AsChild(),
                        GameMusicVolume())),
                new SettingsGroup("NagiCoreTextAbout",
                    new SettingsSection(null,
                        SettingRow.Link("NagiCoreTextRepository", "NagiCoreTextRepositoryDescription", RepositoryUrl),
                        SettingRow.Switch("NagiCoreTextCheckForUpdatesAutomatically", "NagiCoreTextCheckForUpdatesAutomaticallyDescription",
                            s => s.CheckForUpdates, (s, v) => s.CheckForUpdates = v),
                        SettingRow.Command("NagiCoreTextCheckForUpdates", "NagiCoreTextCheckForUpdatesDescription", updateStatus ?? (() => "")),
                        SettingRow.Page(CompanionAddonsRow, "NagiCoreTextCompanionAddonsDescription", companionStatus)),
                    new SettingsSection("NagiCoreTextSupport",
                        SettingRow.Link("NagiCoreTextSupportMe", "NagiCoreTextSupportMeDescription", SupportUrl).WithIcon("NagiIconCoffee")))
                {
                    About = new AboutInfo(Words.Say("NagiCoreTextVersion0", version))
                }
            };
        }

        // One Look choice over two saved fields: Hidden always turns full-screen art off.
        internal static GameArtStyle GameArtOf(NagiSettings s) =>
            s.HideGameArt ? GameArtStyle.Hidden : s.FullScreenGameArt ? GameArtStyle.FullScreen : GameArtStyle.Framed;

        internal static void SetGameArt(NagiSettings s, GameArtStyle style)
        {
            s.HideGameArt = style == GameArtStyle.Hidden;
            s.FullScreenGameArt = style == GameArtStyle.FullScreen;
        }

        // Fading the interface only means something where Home plays trailers full screen: behind full-screen art, or
        // over the wallpaper while game art is Hidden.
        internal static bool TrailerFadeApplies(NagiSettings settings) => (settings.FullScreenGameArt || settings.HideGameArt) &&
            (settings.TrailerPreviewLocation == TrailerAutoplay.Home || settings.TrailerPreviewLocation == TrailerAutoplay.Both);

        public static string KeyStatus(KeySource source)
        {
            switch (source)
            {
                case KeySource.Own: return "NagiCoreTextKeyAdded";
                case KeySource.Addon: return "NagiCoreTextUsingTheSteamGridDBAddOnsKey";
                default: return "NagiCoreTextNoKey";
            }
        }

        public static string StoreKeyStatus(string sealedKey, SecretPurpose purpose, string service, Func<SecretPurpose, bool> refused)
        {
            var key = Secret.Unprotect(sealedKey, purpose);
            if (string.IsNullOrEmpty(key)) return "NagiCoreTextNoKey";
            if (refused != null && refused(purpose)) return Words.Say("NagiCoreText0DidntAcceptTheKey", service);
            return Words.Say("NagiCoreTextKeyAdded0", Secret.LastFour(key));
        }

        // The region's own country is saved empty, so the Store keeps following Windows' region if it changes.
        private static string RegionCountry() => StoreCurrencies.For("", StoreCurrencies.WindowsRegion()).Country;

        private static SettingRow ManageCollections()
        {
            var row = SettingRow.Page("NagiCoreTextManageCollections", "NagiCoreTextManageCollectionsDescription");
            row.AvailableWhen = () => row.Open != null;
            return row;
        }

        private static SettingRow BrowseSoundPacks()
        {
            var row = SettingRow.Page("NagiCoreTextBrowseSoundPacks", "NagiCoreTextBrowseSoundPacksDescription");
            row.EnabledWhen = s => s.InterfaceSounds;
            return row.AsChild();
        }

        private static SettingRow GameMusicVolume()
        {
            var row = SettingRow.Slider("NagiCoreTextGameMusicVolume", "NagiCoreTextGameMusicVolumeDescription", s => s.GameMusicVolume, (s, v) => s.GameMusicVolume = v,
                0, 100, 5, v => Words.Say("NagiCoreTextPercent", v));
            row.EnabledWhen = s => s.GameMusic;
            return row.AsChild();
        }

        internal static SettingRow SoundPackChoice()
        {
            var row = SettingRow.Choice("NagiCoreTextSoundPack", "NagiCoreTextSoundPackDescription",
                s => s.SoundPack, (s, v) => s.SoundPack = v, SoundPackOption(null));
            row.EnabledWhen = s => s.InterfaceSounds;
            row.UnlistedLabel = _ => Words.Say("NagiCoreTextSoundPackUnavailable");
            return row.AsChild();
        }

        internal static SettingOption SoundPackOption(SoundPacks.Pack pack)
        {
            if (pack == null || pack.Id == SoundPacks.DefaultId) return new SettingOption(SoundPacks.DefaultId, "NagiCoreTextSoundPackNagi");
            if (pack.Bundled)
            {
                var key = "NagiCoreTextSoundPack" + pack.Name;
                if (Words.English(key) != key) return new SettingOption(pack.Id, key);
            }
            return new SettingOption(pack.Id, pack.Name, () => pack.Name);
        }

        public static readonly SettingOption[] CurrencyOptions = StoreCurrencies.All.Select(c => new SettingOption(c.Country, c.CountryName, () => c.Label)).ToArray();

        // The first values of T, one per label: a row can leave out values added later for another row.
        private static SettingOption[] Options<T>(params string[] labels) where T : struct =>
            ((T[])Enum.GetValues(typeof(T))).Take(labels.Length).Select((v, i) => new SettingOption(v, labels[i])).ToArray();
    }
}
