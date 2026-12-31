using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    public sealed class LibraryModel : Observable
    {
        private HomeGame info;
        private string emptyMessage;
        private string sortOrder;
        private bool sortOpen;

        public LibraryModel(Action openSort) => OpenSort = new ActionCommand(openSort);

        public ICommand OpenSort { get; }
        public Button CapturesButton { get; internal set; }

        public ShelfSelector Selector { get; } = new ShelfSelector();
        public ObservableCollection<FilterChip> Chips { get; } = new ObservableCollection<FilterChip>();

        public ObservableCollection<SortOption> SortOptions { get; } = new ObservableCollection<SortOption>();

        public ResettableCollection<RailLetter> Letters { get; } = new ResettableCollection<RailLetter>();

        public string SortOrder
        {
            get => sortOrder;
            set
            {
                if (sortOrder == value) return;
                Set(ref sortOrder, value);
                Notify(nameof(SortLabel));
            }
        }

        public string SortLabel => SortOrder == null ? null : Words.Say("NagiCoreTextSort0", SortOrder);

        public bool SortOpen
        {
            get => sortOpen;
            set => Set(ref sortOpen, value);
        }

        public string EmptyMessage
        {
            get => emptyMessage;
            set => Set(ref emptyMessage, value);
        }

        internal void ShowResults(int count, FilterChip chip, bool filteredOut)
        {
            if (filteredOut) chip = null;
            Selector.EmptyCollection = count == 0 && chip?.IsCollection == true ? chip : null;
            EmptyMessage = count > 0 ? null : chip?.EmptyMessage ?? Words.Say("NagiCoreTextNothingMatchesThisFilter");
        }

        public HomeGame Info
        {
            get => info;
            set => Set(ref info, value);
        }
    }

    public sealed class GridShape
    {
        public GridShape(int columns, int rows, int ratioWidth, int ratioHeight, Thickness coverMargin, double coverWidth, double coverHeight,
            double outset, double sidePadding, double fadeEnd, double topInset, double bottomInset)
        {
            Columns = columns;
            CoverWidth = coverWidth;
            CoverHeight = coverHeight;
            Rows = rows;
            RatioWidth = ratioWidth;
            RatioHeight = ratioHeight;
            CoverMargin = coverMargin;
            Outset = outset;
            SidePadding = sidePadding;
            FadeEnd = fadeEnd;
            TopInset = topInset;
            BottomInset = bottomInset;
        }

        public int Columns { get; }
        public int Rows { get; }
        public int RatioWidth { get; }
        public int RatioHeight { get; }
        public Thickness CoverMargin { get; }
        public double CoverWidth { get; }
        public double CoverHeight { get; }

        // How far the tile panel reaches past the width it was shaped for on each side, so the outer covers still line up
        // with the band when the spare width goes between the covers.
        public double Outset { get; }

        // Room left and right of the tile panel for the focused cover of the first and last columns.
        public double SidePadding { get; }

        // Where the list's top fade must be fully opaque so the focused cover of the first row shows whole.
        public double FadeEnd { get; }
        public double TopInset { get; }
        public double BottomInset { get; }
    }

    public static class LibraryGrid
    {
        public const double Gap = 24;
        public const double LiftScale = 1.05;
        public const double RingGap = 6;
        public const double RingThickness = 4;
        private const double QuarterRow = 0.25;
        private const double FirstCoverGutter = 80;

        // The widest gap between columns before Library considers one more column of narrower covers.
        public const double MostGap = 32;

        // The tallest strip one more column may leave empty under the last row without being weighed against wider gaps.
        public const double MostBand = 70;

        public static int Rows(CoverSize size) => size == CoverSize.Small ? 3 : size == CoverSize.Large ? 1 : 2;

        internal static int RowTarget(int index, int columns, int count, bool down)
        {
            if (columns <= 0 || index < 0 || index >= count) return -1;
            if (!down) return index < columns ? index : index - columns;
            var nextRow = index - index % columns + columns;
            return nextRow >= count ? index : Math.Min(index + columns, count - 1);
        }

        // Cover size sets how many rows fit, and so how tall the covers are; as many columns as fit go across. When the
        // spare width would open the gaps past MostGap, one more column of narrower covers keeps them at Gap but leaves
        // an empty strip under the last row. Library takes whichever overshoots its limit by the smaller share.
        public static GridShape Fit(double width, double height, CoverSize size, bool square = false)
        {
            var heightOverWidth = square ? 1.0 : 1.5;
            var rows = Rows(size);
            var slotHeight = Math.Min((height - FirstCoverGutter + Gap / 2) / (rows + 0.5 - QuarterRow), height / (rows + 0.5));
            var coverWidth = Math.Max(1, (slotHeight - Gap) / heightOverWidth);
            var columns = Math.Max(1, (int)Math.Floor(width / (coverWidth + Gap)));
            var fewer = Shape(width, height, columns, rows, square);
            var spacing = columns > 1 ? fewer.Outset * 2 + Gap : Gap;
            if (spacing <= MostGap) return fewer;
            var more = Shape(width, height, columns + 1, rows, square);
            var band = more.BottomInset;
            return band <= MostBand || (band - MostBand) / MostBand < (spacing - MostGap) / MostGap ? more : fewer;
        }

        // Playnite's tile panel makes each slot viewport height / (Rows + 0.5) tall, as wide as its aspect ratio says, and fits
        // as many columns as it can, a quarter row above the first. Cap the viewport when width limits cover size so
        // the row gap stays the same. Offset the viewport to align the first row and stay clear of the footer.
        public static GridShape Shape(double width, double height, int columns, int rows, bool square = false)
        {
            var heightOverWidth = square ? 1.0 : 1.5;
            var widest = width / columns - Gap;
            var widestSlotHeight = widest * heightOverWidth + Gap;
            var areaBelowGutter = height - FirstCoverGutter + Gap / 2;
            var viewportRows = rows + 0.5;

            // Leave room for the gutter after accounting for Playnite's quarter-row offset and our half-gap.
            var alignedHeight = areaBelowGutter / (1 - QuarterRow / viewportRows);
            var minimumHeight = (Gap + heightOverWidth) * viewportRows;
            var viewportHeight = Math.Min(height, Math.Min(widestSlotHeight * viewportRows, Math.Max(minimumHeight, alignedHeight)));
            var slotHeight = viewportHeight / viewportRows;
            var coverWidth = Math.Max(1, Math.Min(widest, (slotHeight - Gap) / heightOverWidth));
            var coverHeight = coverWidth * heightOverWidth;
            var verticalMargin = (slotHeight - coverHeight) / 2;
            var spacing = columns > 1 ? (width - Gap - columns * coverWidth) / (columns - 1) : Gap;
            var slotWidth = coverWidth + spacing;
            var margin = new Thickness(spacing / 2, verticalMargin, spacing / 2, verticalMargin);
            var past = RingGap * LiftScale;
            var side = Math.Max(0, Math.Ceiling(coverWidth * (LiftScale - 1) / 2 + past - margin.Left) + 1);
            var liftedTop = slotHeight * QuarterRow + margin.Top - coverHeight * (LiftScale - 1) - past;
            var spareHeight = height - viewportHeight;
            var topInset = Math.Min(spareHeight, FirstCoverGutter - (slotHeight * QuarterRow + margin.Top));
            return new GridShape(columns, rows, (int)Math.Floor(slotWidth * 1000) - 2, (int)Math.Round(slotHeight * 1000), margin, coverWidth,
                coverHeight, Math.Max(0, (spacing - Gap) / 2), side, Math.Max(0, Math.Floor(liftedTop) - 2), topInset, spareHeight - topInset);
        }

        // The ring's path sits RingGap outside the cover on every side; its stroke is centred on the rectangle.
        public static Rect RingRect(double coverWidth, double coverHeight)
        {
            var inset = RingGap - RingThickness / 2;
            return new Rect(RingGap - inset, RingGap - inset, coverWidth + 2 * inset, coverHeight + 2 * inset);
        }

        // The fill for the open space between cover and ring: a stroke twice the gap wide, centred one gap out, so it
        // reaches the cover and tucks under the ring. Same coordinates as RingRect.
        public static Rect GapRect(double coverWidth, double coverHeight)
        {
            var gap = RingGap - RingThickness;
            return new Rect(RingGap - gap, RingGap - gap, coverWidth + 2 * gap, coverHeight + 2 * gap);
        }
    }

    public sealed partial class LibraryScreen
    {
        public const string HostName = "NagiLibraryHost";
        public const string InfoName = "NagiLibraryInfo";
        public const string ChipsName = "NagiLibraryChips";
        private const string EmptyName = "NagiLibraryEmpty";
        private const string TilePanelType = "FullscreenTilePanel";
        private const double Edge = 96;
        private const double FilterClearance = 44;
        private const double FadeLength = 24;
        private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(150);

        private readonly IPlayniteAPI api;
        private readonly SteamAccount steam;
        private readonly ResourceDictionary resources;
        private readonly MotionPublisher motion;
        private readonly TextEntrance entrance;
        private readonly Func<NagiSettings> settings;
        private readonly LibraryModel model;
        private ListBox list;
        private ContentControl host;
        private AddonData addons;
        private DispatcherTimer settle;
        private DispatcherTimer recount;
        private DispatcherOperation bringChip;
        private List<FilterChip> chips;
        private FilterChip currentChip;
        private FilterChip requestedChip;
        private GameResultsMotion categoryResults;
        internal Action<Game> ArtworkSelected { get; set; }
        private FilterChip quickPresetChip;
        private TabSource tabSource;
        private SectionLabels presetLabels;
        private Guid shownId;
        private Guid wantedId;
        private int textVersion;
        private Panel shapedPanel;
        private string shapeKey;
        private int shapedColumns;
        private bool shapedSquare;
        private double appliedOutset;
        private double appliedVerticalInset;
        private bool awaitingLayout;
        private FrameworkElement[] filterPanels;
        private bool filtersWereOpen;
        private bool nativeFiltersChanged;
        private bool quickPresetConfirmed;
        private bool firstResultQueued;

        public LibraryScreen(IPlayniteAPI api, ResourceDictionary resources, MotionPublisher motion, Func<NagiSettings> settings, SquareArt squares,
            SteamAccount steam = null)
        {
            this.api = api;
            this.steam = steam;
            this.resources = resources;
            this.motion = motion;
            model = new LibraryModel(OpenSort);
            entrance = new TextEntrance(motion);
            this.settings = settings;
            this.squares = squares;
        }

        internal GalleryScreen Gallery { get; private set; }
        public bool Attach(Window window, PlayniteMain playniteMain, AddonData addonData, TrailerPlayer player = null)
        {
            addons = addonData;
            playnite = playniteMain;
            list = VisualTree.Named<ListBox>(window, NagiShell.LibraryListName);
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (list == null || host == null)
            {
                NagiLog.Info($"Library: the theme has no {(list == null ? NagiShell.LibraryListName : HostName)}; Library stays Playnite's");
                return false;
            }

            ObserveSquareTiles();
            Gallery = new GalleryScreen(motion, token => Task.Run(CaptureIndex.GalleryReader(api, steam, token), token));
            model.CapturesButton = Gallery.Attach(window, player);
            Gallery.ShowShortcut(settings().ShowLibraryCaptures);
            host.Content = model;
            host.Loaded += (s, e) => ShowChip();
            host.SizeChanged += (s, e) => ShowChip();
            host.IsVisibleChanged += (s, e) => { if (host.IsVisible) ShowChip(); };
            categoryResults = new GameResultsMotion(motion);
            filterPanels = new[] { "PART_ElemFilters", "PART_ElemFiltersAdditional", "PART_ContentFilterItems" }
                .Select(name => VisualTree.Named<FrameworkElement>(window, name)).Where(panel => panel != null).ToArray();
            foreach (var panel in filterPanels) panel.IsVisibleChanged += (s, e) =>
                list.Dispatcher.BeginInvoke(new Action(FiltersVisibilityChanged), DispatcherPriority.Loaded);
            ((System.Collections.Specialized.INotifyCollectionChanged)list.Items).CollectionChanged += (s, e) =>
            {
                if (!FiltersOpen) return;
                nativeFiltersChanged = true;
                model.ShowResults(list.Items.Count, null, filteredOut: true);
            };
            ResourceWriter.Set(resources, "NagiLibraryListMargin", ListMargin(0, 0));
            ResourceWriter.Set(resources, "NagiPlayniteFiltersVisibility", Visibility.Collapsed);
            settle = new DispatcherTimer(DispatcherPriority.Normal, list.Dispatcher) { Interval = SettleDelay };
            settle.Tick += (s, e) => ShowWanted();
            recount = new DispatcherTimer(DispatcherPriority.Background, list.Dispatcher) { Interval = LibraryFilters.RecountDelay };
            recount.Tick += (s, e) => Recount();
            list.AddHandler(UIElement.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocused), true);
            api.Database.Games.ItemCollectionChanged += (s, e) => QueueRecount();
            api.Database.Games.ItemUpdated += (s, e) => QueueRecount(e.UpdatedItems?
                .Where(u => u.NewData != null && u.OldData?.CoverImage != u.NewData.CoverImage)
                .Select(u => u.NewData.Id).ToList());
            presetLabels = settings().ShownPresetLabels;
            BuildChips(settings().TabSource);
            var active = api.MainView.GetActiveFilterPreset();
            var savedPreset = active == Guid.Empty ? null : api.Database.FilterPresets.Get(active);
            SelectChip(ChipForPreset(savedPreset) ?? chips[0]);
            CountChips();
            NagiLog.Info($"Library: chips {string.Join(", ", model.Chips.Select(c => c.Text))}; opening on {currentChip.Label}");
            BuildSorts();
            list.Dispatcher.BeginInvoke(new Action(() =>
            {
                ShapeGrid();
                ApplyFilter(currentChip);
                Sort(LibrarySorts.Opening(settings().DefaultSort, addons?.Hltb != null));
            }), DispatcherPriority.Loaded);
            return true;
        }

        // The tile panel spans the screen between the edges, plus half a gap each side so a cover's own margin lines it up
        // with the band, and by the shape's outset; the list grows past that by the side padding, which its items presenter
        // gives back as room.
        private static Thickness ListMargin(double sidePadding, double outset, double topInset = 0, double bottomInset = 0)
        {
            var side = Edge - LibraryGrid.Gap / 2 - outset - sidePadding;
            return new Thickness(side, topInset, side, bottomInset);
        }

        // Rows scrolled up fade out under the chips, ending where the focused cover of the first row starts.
        private static Brush ListMask(double fadeEnd, double topInset)
        {
            var end = Math.Max(FadeLength, fadeEnd);
            var start = Math.Min(end - 1, Math.Max(end - FadeLength, FilterClearance - topInset));
            var mask = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, end)
            };
            mask.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
            mask.GradientStops.Add(new GradientStop(Colors.Transparent, start / end));
            mask.GradientStops.Add(new GradientStop(Colors.Black, 1));
            mask.Freeze();
            return mask;
        }

        private bool InGrid => Gallery?.Active != true && list != null &&
            Keyboard.FocusedElement is DependencyObject focused && VisualTree.IsInside(list, focused);

        internal bool CanHoldView => InGrid && !model.SortOpen && !FiltersOpen;
        internal bool CanOpenFilters => InGrid && !model.SortOpen && playnite?.CanOpenFilters == true;
        internal bool FiltersOpen => filterPanels?.Any(panel => panel.IsVisible) == true;

        internal Guid? CoverAt(DependencyObject element)
        {
            if (list?.IsVisible != true || FiltersOpen || model.SortOpen) return null;
            if (!(ItemsControl.ContainerFromElement(list, element) is ListBoxItem cover) || !cover.IsVisible) return null;
            return LibraryFocus.IdOf(list.ItemContainerGenerator.ItemFromContainer(cover)) is Guid id ? id : (Guid?)null;
        }
        internal event Action NativeFiltersChanged;

        internal bool InSortOrRail => model.SortOpen || InRail;

        public bool AtTop => !model.SortOpen && InGrid && (list.Items.Count == 0 || InFirstRow());

        public HintPlace HintPlace =>
            FiltersOpen ? (filterPanels[0].IsVisible ? HintPlace.LibraryFilters : HintPlace.LibraryFiltersList)
            : model.SortOpen ? HintPlace.LibrarySort
            : InRail ? HintPlace.LibraryRail
            : list.Items.Count > 0 ? HintPlace.Library : HintPlace.LibraryEmpty;

        internal string KeyboardHintAction
        {
            get
            {
                var focusedId = Keyboard.FocusedElement is DependencyObject focused ? CoverAt(focused) : null;
                var id = focusedId ?? LibraryFocus.IdOf(list?.SelectedItem) as Guid?;
                if (!id.HasValue) return null;
                var game = api.Database.Games.Get(id.Value);
                return game == null ? null : HomeActions.MainLabelKey(game.IsRunning || game.IsLaunching, game.IsInstalled);
            }
        }

        // Nagi owns input in the sort list and letter rail. In the grid, Playnite keeps the bindings Nagi leaves unhandled.
        public bool Handle(NagiInput input)
        {
            if (list == null) return false;
            var acts = input.Kind == InputKind.Press || input.Kind == InputKind.Repeat;
            if (model.SortOpen) return HandleSort(input, acts);
            if (InRail) return HandleRail(input, acts);
            if (!InGrid) return false;
            if (Selector.HandleEmptyCollection(input)) return true;
            switch (input.Action)
            {
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    return MoveRow(input.Action == NagiAction.MoveDown, acts);
                case NagiAction.LibraryFilters:
                case NagiAction.JumpToFirst:
                    if (!CanOpenFilters) return false;
                    if (input.Kind == InputKind.Press) playnite.ToggleFilters();
                    return true;
                case NagiAction.LibraryFilterPresets:
                    if (playnite?.CanOpenFilterPresets != true || !api.Database.FilterPresets.Any()) return true;
                    if (input.Kind == InputKind.Press)
                    {
                        var active = api.MainView.GetActiveFilterPreset();
                        quickPresetConfirmed = false;
                        playnite.OpenFilterPresets(() =>
                        {
                            var selected = api.MainView.GetActiveFilterPreset();
                            RestoreAfterNativeFilters(quickPresetConfirmed || selected != active);
                        });
                    }
                    return true;
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                    if (input.Kind == InputKind.Press) StepChip(input.Action == NagiAction.NextTab ? 1 : -1);
                    return true;
                case NagiAction.LetterJump:
                    if (input.Kind == InputKind.Press) EnterRail();
                    return true;
                case NagiAction.SortFilter:
                    if (input.Kind == InputKind.Press) OpenSort();
                    return true;
                case NagiAction.GameMenu:
                    if (input.Kind == InputKind.Press) playnite?.OpenSearch();
                    return true;
                case NagiAction.Search:
                    if (input.Kind == InputKind.Press) OpenGameMenu();
                    return true;
            }

            return false;
        }

        // Playnite throttles grid key presses for 100 ms. Base each step on selection because a newly
        // selected row may still be waiting for its covers when the next press arrives.
        private bool MoveRow(bool down, bool acts)
        {
            var index = list.SelectedIndex;
            var target = LibraryGrid.RowTarget(index, shapedColumns, list.Items.Count, down);
            if (target < 0) return false;
            if (!acts || target == index) return true;
            LibraryFocus.Bring(list, list.Items[target], canFocus: () => InGrid, rowPanel: shapedPanel);
            return true;
        }

        private void FiltersVisibilityChanged()
        {
            var open = FiltersOpen;
            if (open && filterPanels[0].IsVisible) TitleSortLabel();
            if (open == filtersWereOpen)
            {
                // Moving between the panel and one of its lists changes B from Close to Back.
                if (open) NativeFiltersChanged?.Invoke();
                return;
            }

            filtersWereOpen = open;
            if (open)
            {
                nativeFiltersChanged = false;
                NativeFiltersChanged?.Invoke();
            }
            else RestoreAfterNativeFilters(nativeFiltersChanged);
        }

        // Playnite titles its sort block "Sort By"; Nagi writes labels in sentence case.
        private void TitleSortLabel()
        {
            var style = list.TryFindResource("FilterPanelText");
            var playnite = list.TryFindResource("LOCMenuSortByTitle") as string;
            foreach (var label in VisualTree.Descendants(filterPanels[0]).OfType<TextBlock>())
                if (ReferenceEquals(label.Style, style) && label.Text == playnite) label.Text = Words.Say("NagiCoreTextSortBy");
        }

        internal void CloseNativeFilters()
        {
            if (FiltersOpen) playnite.ToggleFilters();
        }

        internal void ObserveFilterPresetDialog(Window dialog)
        {
            if (playnite?.FilterPresetsPending != true) return;
            // Applying the current preset can leave both its ID and the results unchanged.
            dialog.Closing += (s, e) => quickPresetConfirmed = dialog.DialogResult == true;
        }

        internal void BackFromNativeFilters()
        {
            var openPanel = filterPanels.FirstOrDefault(panel => panel.IsVisible);
            var dropDown = openPanel == null ? null
                : VisualTree.Descendants(openPanel).OfType<ComboBox>().FirstOrDefault(combo => combo.IsDropDownOpen);
            if (dropDown != null)
            {
                dropDown.IsDropDownOpen = false;
                dropDown.Focus();
            }
            else if (openPanel != null && openPanel.Name != "PART_ElemFilters"
                && VisualTree.Named<ButtonBase>(openPanel, "PART_ButtonBack") is ButtonBase back
                && back.Command?.CanExecute(back.CommandParameter) == true)
                back.Command.Execute(back.CommandParameter);
            else CloseNativeFilters();
        }

        private void RestoreAfterNativeFilters(bool changed)
        {
            if (changed && Selector.Personal)
            {
                FilterMembers();
                QueueFirstResult();
            }
            else if (changed)
            {
                var active = api.MainView.GetActiveFilterPreset();
                var matching = active == Guid.Empty ? null : ChipForPreset(api.Database.FilterPresets.Get(active));
                SelectChip(matching);
                hltbSorted = false;
                ShowSort();
                ShowChip();
                QueueFirstResult();
            }
            else if (list.IsVisible && Window.GetWindow(list)?.IsActive == true) FocusGrid();
            NativeFiltersChanged?.Invoke();
        }

        private void StepChip(int by)
        {
            var from = requestedChip ?? currentChip;
            var at = model.Chips.IndexOf(from);
            var next = quickPresetChip != null && from == quickPresetChip && by > 0
                ? 0 : LibraryFilters.Step(at, model.Chips.Count, by);
            if (next == at) return;
            Pick(model.Chips[next]);
        }

        // Playnite's game menu is a modal window; when it closes Playnite's list focuses another cover, so the game's own
        // cover takes focus back.
        private void OpenGameMenu()
        {
            var item = list.SelectedItem;
            if (!(LibraryFocus.IdOf(item) is Guid id) || playnite == null) return;
            NagiLog.Info("Library: game menu of " + NameOf(item));
            playnite.OpenGameMenu(id, () =>
            {
                if (list.Items.Contains(item)) list.Dispatcher.BeginInvoke(new Action(() => LibraryFocus.Bring(list, item)), DispatcherPriority.ContextIdle);
            });
        }

        public void Apply(NagiSettings current)
        {
            if (list == null || chips == null) return;
            if (Gallery?.ShowShortcut(current.ShowLibraryCaptures) == true) ShowChip();
            presetLabels = current.ShownPresetLabels;
            foreach (var chip in chips) chip.Labels = Selector.Personal ? SectionLabels.TextAndIcon : presetLabels;
            if (!Selector.Personal && current.TabSource != tabSource)
            {
                var key = currentChip?.Key;
                BuildChips(current.TabSource);
                var matching = chips.FirstOrDefault(c => c.Key == key);
                if (quickPresetChip != null)
                {
                    matching = LibraryFilters.FindPresetChip(chips, quickPresetChip.Preset, PlayniteWords.For(api));
                    if (matching == null)
                    {
                        matching = quickPresetChip;
                        chips.Add(matching);
                    }
                }
                SelectChip(matching ?? (key == null ? null : chips[0]));
                CountChips();
                if (key != null && matching == null) ApplyFilter(currentChip, first: true);
                else ShowChip();
            }

            ShapeGrid();
            model.Info?.ShowTimes(current.HltbTimes);
        }

        private void BuildChips(TabSource source)
        {
            tabSource = source;
            chips = LibraryFilters.BuildTabs(api, source, home: false).Select(t => LibraryFilters.Chip(t, chip => Pick(chip))).ToList();
            foreach (var chip in chips.Where(c => c.Preset.Id != Guid.Empty)) ShowPresetIcon(chip);
            model.Chips.Clear();
        }

        private void ShowPresetIcon(FilterChip chip)
        {
            chip.ShowIcon(LibraryFilters.IconKey(api, chip.Preset), key => host.TryFindResource(key) as Geometry);
            chip.Labels = presetLabels;
        }

        private FilterChip ChipForPreset(FilterPreset preset)
        {
            if (preset == null) return null;
            var matching = LibraryFilters.FindPresetChip(chips, preset, PlayniteWords.For(api));
            if (matching != null) return matching;

            RemoveQuickPresetChip();
            quickPresetChip = LibraryFilters.Chip(new GameTab(preset.Id.ToString(), preset.Name, preset), Pick);
            ShowPresetIcon(quickPresetChip);
            quickPresetChip.Count = Count(quickPresetChip);
            chips.Add(quickPresetChip);
            return quickPresetChip;
        }

        private void SelectChip(FilterChip chip)
        {
            if (currentChip == chip) return;
            if (currentChip != null) currentChip.IsCurrent = false;
            if (chip != quickPresetChip) RemoveQuickPresetChip();
            currentChip = chip;
            if (currentChip != null) currentChip.IsCurrent = true;
            UpdateVisibleChips();
            SlidingPill.In(host, SlidingPill.ChipPillName, motion)?.Follow();
        }

        private void RemoveQuickPresetChip()
        {
            if (quickPresetChip == null) return;
            chips.Remove(quickPresetChip);
            model.Chips.Remove(quickPresetChip);
            quickPresetChip = null;
        }

        private void Pick(FilterChip chip)
        {
            if (chip == (requestedChip ?? currentChip) || !model.Chips.Contains(chip)) return;
            requestedChip = chip;
            var direction = Math.Sign(model.Chips.IndexOf(chip) - model.Chips.IndexOf(currentChip));
            categoryResults.Switch(direction, () =>
            {
                if (requestedChip != chip) return;
                requestedChip = null;
                if (chip == currentChip || !model.Chips.Contains(chip)) return;
                RememberResult();
                SelectChip(chip);
                if (Selector.Personal) FilterMembers(false);
                else ApplyFilter(chip);
                RestoreResult(true);
            }, list, VisualTree.Named<FrameworkElement>(host, EmptyName));
        }

        private void ApplyFilter(FilterChip chip, bool first = false)
        {
            try
            {
                api.MainView.ApplyFilterPreset(chip.Preset);
            }
            catch (Exception e)
            {
                NagiLog.Error($"Library: filter {chip.Label} could not be applied", e);
            }

            if (chip.Preset.SortingOrder != null) hltbSorted = false;
            if (hltbSorted) ApplyHltbOrder();
            ShowSort();
            ShowChip();
            if (first) QueueFirstResult();
            else RefreshResults();
            NagiLog.Info($"Library: filter {chip.Label}, {list.Items.Count} games");
        }

        private void RefreshResults(bool first = false)
        {
            var count = list.Items.Count;
            var filteredOut = count == 0 && Selector.Personal &&
                Selector.Data.Resolve(CollectionId, id => api.Database.Games.Get(id)).Count > 0;
            model.ShowResults(count, currentChip, filteredOut);
            if (count == 0)
            {
                settle.Stop();
                if (wantedId != Guid.Empty || shownId != Guid.Empty || model.Info != null)
                {
                    wantedId = shownId = Guid.Empty;
                    ShowText(null);
                }
            }
            else Want(first ? list.Items[0] : LibraryFocus.Pick(list.Items, shownId, list.SelectedIndex), true);
        }

        private void QueueRecount(List<Guid> changedCovers = null) => list.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (squareTiles.Count != 0 && changedCovers?.Count > 0)
            {
                foreach (var layer in squareTiles.Where(pair => changedCovers.Contains(pair.Value.GameId)).Select(pair => pair.Key).ToList())
                    RemoveSquareTile(layer);
                QueueSquareTiles();
            }
            recount.Stop();
            recount.Start();
        }));

        private void Recount()
        {
            recount.Stop();
            CountChips();
            RefreshResults();
            ShowChip();
            ShowRail();
        }

        private void CountChips()
        {
            if (Selector.Personal)
            {
                FilterMembers();
                return;
            }
            foreach (var chip in chips)
                chip.Count = Count(chip);
            UpdateVisibleChips();
        }

        private int? Count(FilterChip chip) => LibraryFilters.CountGames(chip.Label,
            () => api.Database.GetFilteredGames(chip.Preset.Settings ?? new FilterPresetSettings()).Count());

        private void UpdateVisibleChips() => LibraryFilters.UpdateVisible(chips, model.Chips, currentChip,
            chip => Selector.Personal || chip == quickPresetChip ? null : chip.Count);

        // More chips than fit scroll sideways, so the selected one is brought into view.
        private void ShowChip()
        {
            bringChip?.Abort();
            bringChip = list.Dispatcher.BeginInvoke(new Action(() =>
            {
                var viewport = VisualTree.Named<ScrollViewer>(host, "NagiPresetViewport");
                var position = VisualTree.Named<Border>(host, "NagiPresetPosition");
                var label = VisualTree.Named<TextBlock>(host, "NagiPresetNumber");
                if (viewport != null && position != null && label != null)
                {
                    var width = viewport.ViewportWidth + (position.IsVisible ? position.ActualWidth + position.Margin.Left : 0);
                    label.Text = PresetPosition(model.Chips.IndexOf(currentChip), model.Chips.Count, viewport.ExtentWidth, width);
                    position.Visibility = string.IsNullOrEmpty(label.Text) ? Visibility.Collapsed : Visibility.Visible;
                    viewport.UpdateLayout();
                }
                if (currentChip == null) return;
                var strip = VisualTree.Named<ItemsControl>(host, ChipsName);
                if (strip == null || viewport == null) return;
                var selected = strip.ItemContainerGenerator.ContainerFromItem(currentChip) as FrameworkElement;
                if (selected == null || !selected.IsVisible) return;
                var middle = selected.TranslatePoint(new Point(selected.ActualWidth / 2, 0), strip).X;
                viewport.ScrollToHorizontalOffset(Math.Max(0, middle - viewport.ViewportWidth / 2));
            }), DispatcherPriority.Loaded);
        }

        internal static string PresetPosition(int at, int count, double extent, double width)
        {
            if (at < 0 || count <= 1 || width <= 0 || extent <= width + 1) return null;
            return (at > 0 ? "‹ " : "") + (at + 1) + " / " + count + (at < count - 1 ? " ›" : "");
        }

        // Playnite refreshes the collection and restores its own selection through the dispatcher.
        private void QueueFirstResult()
        {
            if (firstResultQueued) return;
            firstResultQueued = true;
            list.Dispatcher.BeginInvoke(new Action(() =>
            {
                firstResultQueued = false;
                RefreshResults(first: true);
                if (list.IsVisible && !FiltersOpen && !model.SortOpen && Window.GetWindow(list)?.IsActive == true)
                    FocusGrid(first: true);
            }), DispatcherPriority.ContextIdle);
        }

        private void FocusGrid(bool first = false)
        {
            if (Gallery?.Active == true) return;
            var item = first && list.Items.Count > 0 ? list.Items[0] : LibraryFocus.Pick(list.Items, shownId, list.SelectedIndex);
            if (item == null) list.Focus();
            else LibraryFocus.Bring(list, item, first, canFocus: () => Gallery?.Active != true);
        }

        private bool InFirstRow()
        {
            if (!(Keyboard.FocusedElement is DependencyObject focused) || !VisualTree.IsInside(list, focused)) return false;
            if (!(ItemsControl.ContainerFromElement(list, focused) is FrameworkElement item))
                return shapedColumns <= 0 || list.SelectedIndex < shapedColumns;
            var index = list.ItemContainerGenerator.IndexFromContainer(item);
            var top = item.TranslatePoint(new Point(), list).Y;
            var first = list.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement;
            return index >= 0 && (index == 0 || first != null && Math.Abs(first.TranslatePoint(new Point(), list).Y - top) < 1);
        }

        private void OnFocused(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (!(e.NewFocus is DependencyObject focused) || !(ItemsControl.ContainerFromElement(list, focused) is ListBoxItem container)) return;
            var entry = list.ItemContainerGenerator.ItemFromContainer(container);
            MarkLetter(entry);
            Want(entry, false);
        }

        // While a direction is held the band waits for the selection to rest, as Home does.
        private void Want(object entry, bool now)
        {
            if (!(LibraryFocus.IdOf(entry) is Guid id) || id == wantedId && id == shownId) return;
            wantedId = id;
            if (!now) Counts?.Defer(PlayerCounts.Library);
            settle.Stop();
            if (now) ShowWanted();
            else settle.Start();
        }

        private void ShowWanted()
        {
            settle.Stop();
            if (wantedId == shownId) return;
            var game = api.Database.Games.Get(wantedId);
            if (game == null) return;
            shownId = wantedId;
            var info = new HomeGame(game, key => host.TryFindResource(key) as Geometry) { LogoPath = HomeGame.LogoPathFor(api, game) };
            info.RefreshMeta(DateTime.Now);
            info.LoadLogo();
            ReadAddons(info);
            Friends?.Apply(info);
            ShowCount(info);
            ShowText(info);
            ArtworkSelected?.Invoke(game);
        }

        public PlayerCounts Counts { get; set; }

        public FriendsOnGames Friends { get; set; }

        public HomeGame ShownGame => model.Info;

        // The neighbours that may be fetched ahead are a few covers either way of the shown one.
        private void ShowCount(HomeGame info)
        {
            if (Counts == null) return;
            var at = LibraryFocus.FindIndex(list.Items, info.Game.Id, list.SelectedIndex);
            if (at < 0)
            {
                Counts.Show(PlayerCounts.Library, info);
                return;
            }

            var from = Math.Max(0, at - 10);
            var around = Enumerable.Range(from, Math.Min(21, list.Items.Count - from))
                .Select(i => LibraryFocus.IdOf(list.Items[i]) is Guid id ? api.Database.Games.Get(id) : null).ToList();
            Counts.Show(PlayerCounts.Library, info, around, at - from);
        }

        private void ReadAddons(HomeGame info)
        {
            var achievements = addons?.Achievements;
            var hltb = addons?.Hltb;
            if (achievements == null && hltb == null) return;
            Task.Run(() =>
            {
                var trophies = achievements?.For(info.Game.Id)?.Count;
                var times = hltb?.Read(info.Game.Id);
                host.Dispatcher.BeginInvoke(new Action(() =>
                {
                    info.Trophies = trophies;
                    info.Beat = times;
                    info.ShowTimes(settings().HltbTimes);
                }));
            }).ContinueWith(t => NagiLog.Error("Library: add-on data failed", t.Exception), TaskContinuationOptions.OnlyOnFaulted);
        }

        // The art is Playnite's own background, which changes with the selection; the text follows it a moment later.
        private void ShowText(HomeGame game)
        {
            var version = ++textVersion;
            var info = VisualTree.Named<FrameworkElement>(host, InfoName);
            if (info == null || model.Info == null)
            {
                if (info != null) entrance.Settle(info);
                model.Info = game;
                return;
            }

            var profile = motion.Profile;
            var fadeOut = motion.Paced(new DoubleAnimation(0, new Duration(profile.TextDelay)) { EasingFunction = motion.MoveEase });
            fadeOut.Completed += (s, e) =>
            {
                if (version != textVersion) return;
                model.Info = game;
                entrance.Play(info);
            };
            info.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        }

        // Playnite's tile panel takes its columns, cover shape and spacing from its own settings; Nagi sets them on the
        // panel only, so Playnite's settings stay as they are.
        private void ShapeGrid()
        {
            var panel = VisualTree.Descendants(list).OfType<Panel>().FirstOrDefault(p => p.GetType().Name == TilePanelType);
            if (panel == null || panel.ActualWidth <= 0 || panel.ActualHeight <= 0) return;
            if (shapedPanel != panel)
            {
                shapedPanel = panel;
                panel.SizeChanged += (s, e) => ShapeGrid();
                QueueSquareTiles();
            }

            var type = panel.GetType();
            var current = settings();
            var square = current.LibrarySquareTiles;
            // The panel already reaches out by the last outset; the shape is for the width between the band's edges. Until a
            // new margin is laid out, the panel's width still has the old outset in it.
            if (!LaidOut(panel))
            {
                AwaitLayout(panel);
                return;
            }

            var width = panel.ActualWidth - 2 * appliedOutset;
            var height = panel.ActualHeight + appliedVerticalInset;
            var shape = LibraryGrid.Fit(width, height, current.CoverSize, square);
            var columns = shape.Columns;
            var key = $"{columns}:{square}:{shape.Rows}:{shape.RatioWidth}:{shape.RatioHeight}:{shape.SidePadding}:{shape.Outset:F4}:{shape.TopInset:F4}:{shape.BottomInset:F4}";
            if (key == shapeKey) return;
            var shapeChanged = shapedColumns != columns || shapedSquare != square;
            var focused = shapedColumns != 0 && shapeChanged && InGrid ? list.SelectedItem : null;
            var focusedId = LibraryFocus.IdOf(focused);
            shapedColumns = columns;
            shapedSquare = square;
            shapeKey = key;
            appliedOutset = shape.Outset;
            appliedVerticalInset = shape.TopInset + shape.BottomInset;
            ResourceWriter.Set(resources, "NagiLibraryListMargin", ListMargin(shape.SidePadding, shape.Outset, shape.TopInset, shape.BottomInset));
            if (VisualTree.Descendants(list).OfType<ItemsPresenter>().FirstOrDefault() is ItemsPresenter presenter)
                presenter.Margin = new Thickness(shape.SidePadding, 0, shape.SidePadding, 0);
            ResourceWriter.Set(resources, "NagiLibraryListMask", ListMask(shape.FadeEnd, shape.TopInset));
            ResourceWriter.Set(resources, "NagiLibraryCoverMargin", shape.CoverMargin);
            ResourceWriter.Set(resources, "NagiLibraryCoverRect", new Rect(0, 0, shape.CoverWidth, shape.CoverHeight));
            ResourceWriter.Set(resources, "NagiLibraryCoverRingRect", LibraryGrid.RingRect(shape.CoverWidth, shape.CoverHeight));
            ResourceWriter.Set(resources, "NagiLibraryCoverGapRect", LibraryGrid.GapRect(shape.CoverWidth, shape.CoverHeight));
            ResourceWriter.Set(resources, "NagiLibraryCoverAlignment", square ? AlignmentY.Top : AlignmentY.Center);
            QueueSquareTiles();
            Set(panel, Property(type, "UseHorizontalLayoutProperty"), false);
            Set(panel, Property(type, "RowsProperty"), shape.Rows);
            var ratio = type.GetProperty("ItemAspectRatio")?.PropertyType.GetConstructor(new[] { typeof(int), typeof(int) })
                ?.Invoke(new object[] { shape.RatioWidth, shape.RatioHeight });
            if (ratio != null) panel.SetValue(Property(type, "ItemAspectRatioProperty"), ratio);
            if (focused != null)
                list.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (shapedColumns == columns && shapedSquare == square && InGrid && Equals(LibraryFocus.IdOf(list.SelectedItem), focusedId))
                        LibraryFocus.Bring(list, list.SelectedItem);
                }), DispatcherPriority.Loaded);
            NagiLog.Info($"Library: {columns} columns in {width:0}x{height:0}, {shape.Rows} rows, cover {shape.CoverWidth:0} px, margin {shape.CoverMargin}, viewport insets {shape.TopInset:0.#}/{shape.BottomInset:0.#}, fade to {shape.FadeEnd}");
        }

        private bool LaidOut(UIElement panel) =>
            panel.IsMeasureValid && !(VisualTreeHelper.GetParent(list) is UIElement holder && !holder.IsMeasureValid);

        // A hidden Library is never measured, so waiting by re-queuing would spin the dispatcher above input priority.
        private void AwaitLayout(UIElement panel)
        {
            if (awaitingLayout) return;
            awaitingLayout = true;
            EventHandler done = null;
            done = (s, e) =>
            {
                if (!LaidOut(panel)) return;
                panel.LayoutUpdated -= done;
                awaitingLayout = false;
                ShapeGrid();
            };
            panel.LayoutUpdated += done;
        }

        private static DependencyProperty Property(Type type, string name) =>
            type.GetField(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null) as DependencyProperty;

        private static void Set(DependencyObject target, DependencyProperty property, object value)
        {
            if (property != null && !Equals(target.GetValue(property), value)) target.SetValue(property, value);
        }
    }
}
