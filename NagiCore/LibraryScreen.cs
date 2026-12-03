using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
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
    // What a Library cover shows beyond Playnite's own entry: Nagi Core puts one on each cover's Tag.
    public sealed class CoverBadges : Observable
    {
        private string pill;
        private double? progress;

        public CoverBadges(Guid gameId) => GameId = gameId;

        public Guid GameId { get; }

        public BeatTimes Beat { get; set; }

        public string Pill
        {
            get => pill;
            private set => Set(ref pill, value);
        }

        public double? Progress
        {
            get => progress;
            private set => Set(ref progress, value);
        }

        public void ShowTimes(HltbTimes mode, ulong playedSeconds)
        {
            Pill = HltbText.Pill(Beat, mode);
            Progress = mode == HltbTimes.Off ? null : HltbText.Progress(Beat, playedSeconds);
        }
    }

    public sealed class LibraryModel : Observable
    {
        private HomeGame info;
        private string emptyMessage;
        private string sortLabel;
        private bool sortOpen;

        public ObservableCollection<FilterChip> Chips { get; } = new ObservableCollection<FilterChip>();

        public ObservableCollection<SortOption> SortOptions { get; } = new ObservableCollection<SortOption>();

        public ObservableCollection<RailLetter> Letters { get; } = new ObservableCollection<RailLetter>();

        public string SortLabel
        {
            get => sortLabel;
            set => Set(ref sortLabel, value);
        }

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

        public HomeGame Info
        {
            get => info;
            set => Set(ref info, value);
        }
    }

    public sealed class GridShape
    {
        public GridShape(int rows, int ratioWidth, int ratioHeight, Thickness coverMargin, double coverWidth)
        {
            CoverWidth = coverWidth;
            Rows = rows;
            RatioWidth = ratioWidth;
            RatioHeight = ratioHeight;
            CoverMargin = coverMargin;
        }

        public int Rows { get; }
        public int RatioWidth { get; }
        public int RatioHeight { get; }
        public Thickness CoverMargin { get; }
        public double CoverWidth { get; }
    }

    public static class LibraryGrid
    {
        public const double Gap = 20;

        public static int Columns(CoverSize size) => size == CoverSize.Small ? 9 : size == CoverSize.Large ? 5 : 7;

        // Playnite's tile panel makes each slot viewport height / (Rows + 0.5) tall, as wide as its aspect ratio says, and fits
        // as many columns as it can. Rows is picked so a 2:3 cover nearly fills its slot, the ratio so exactly the wanted
        // columns fit (a hair under, as the panel floors), and the cover margin centres a true 2:3 cover in the slot.
        public static GridShape Shape(double width, double height, int columns)
        {
            var slotWidth = width / columns;
            var widest = slotWidth - Gap;
            var rows = Math.Max(1, (int)Math.Round(height / (widest * 1.5 + Gap) - 0.5));
            var slotHeight = height / (rows + 0.5);
            var coverWidth = Math.Max(1, Math.Min(widest, (slotHeight - Gap) / 1.5));
            var margin = new Thickness((slotWidth - coverWidth) / 2, (slotHeight - coverWidth * 1.5) / 2, (slotWidth - coverWidth) / 2, (slotHeight - coverWidth * 1.5) / 2);
            return new GridShape(rows, (int)Math.Floor(slotWidth * 1000) - 2, (int)Math.Round(slotHeight * 1000), margin, coverWidth);
        }
    }

    // Library is Playnite's own game list, shaped by Nagi Core: 2:3 covers in as many columns as Cover size asks, Nagi's
    // badges on each cover, and Home's info block for the focused game in the panel at the left (NagiLibraryHost).
    public sealed partial class LibraryScreen
    {
        public const string HostName = "NagiLibraryHost";
        public const string InfoName = "NagiLibraryInfo";
        public const string ChipsName = "NagiLibraryChips";
        private const string TilePanelType = "FullscreenTilePanel";
        private const int LogoDecodeWidth = 600;
        private static readonly Thickness ListMargin = new Thickness(680, 20, 120, 0);
        private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(150);
        private static readonly TimeSpan RecountDelay = TimeSpan.FromSeconds(1);
        private const double ListFadeStart = 50;
        private const double ListFadeEnd = 74;

        private readonly IPlayniteAPI api;
        private readonly ResourceDictionary resources;
        private readonly MotionPublisher motion;
        private readonly Func<NagiSettings> settings;
        private readonly LibraryModel model = new LibraryModel();
        private readonly HashSet<ListBoxItem> dressed = new HashSet<ListBoxItem>();
        private ListBox list;
        private ContentControl host;
        private AddonData addons;
        private DispatcherTimer settle;
        private DispatcherTimer recount;
        private int chipIndex;
        private bool chipsLast;
        private Guid shownId;
        private Guid wantedId;
        private int textVersion;
        private Panel shapedPanel;
        private string shapeKey;

        public LibraryScreen(IPlayniteAPI api, ResourceDictionary resources, MotionPublisher motion, Func<NagiSettings> settings)
        {
            this.api = api;
            this.resources = resources;
            this.motion = motion;
            this.settings = settings;
        }

        public bool Attach(Window window, PlayniteMain playniteMain, AddonData addonData)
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

            host.Content = model;
            resources["NagiLibraryListMargin"] = ListMargin;
            resources["NagiPlayniteFiltersVisibility"] = Visibility.Collapsed;
            resources["NagiLibraryListMask"] = ListMask();
            settle = new DispatcherTimer(DispatcherPriority.Normal, list.Dispatcher) { Interval = SettleDelay };
            settle.Tick += (s, e) => ShowWanted();
            recount = new DispatcherTimer(DispatcherPriority.Background, list.Dispatcher) { Interval = RecountDelay };
            recount.Tick += (s, e) => Recount();
            list.AddHandler(UIElement.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocused), true);
            host.AddHandler(UIElement.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) => chipsLast |= OnChips), true);
            EventManager.RegisterClassHandler(typeof(ListBoxItem), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnCoverLoaded));
            api.Database.Games.ItemCollectionChanged += (s, e) => QueueRecount();
            api.Database.Games.ItemUpdated += (s, e) => QueueRecount();
            BuildChips();
            BuildSorts();
            list.Dispatcher.BeginInvoke(new Action(() =>
            {
                ShapeGrid();
                foreach (var container in VisualTree.Descendants(list).OfType<ListBoxItem>()) DressCover(container);
                Pick(model.Chips[chipIndex]);
                Sort(settings().DefaultSort);
            }), DispatcherPriority.Loaded);
            return true;
        }

        // Playnite's panel keeps a quarter row above the first, where the row before shows when scrolled; the list starts under
        // the chips, so that strip fades out.
        private static Brush ListMask()
        {
            var mask = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, ListFadeEnd)
            };
            mask.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
            mask.GradientStops.Add(new GradientStop(Colors.Transparent, ListFadeStart / ListFadeEnd));
            mask.GradientStops.Add(new GradientStop(Colors.Black, 1));
            mask.Freeze();
            return mask;
        }

        public bool OnChips => list != null && Keyboard.FocusedElement is DependencyObject focused
            && VisualTree.Named<FrameworkElement>(host, ChipsName) is FrameworkElement chips && VisualTree.IsInside(chips, focused);

        private bool InGrid => list != null && Keyboard.FocusedElement is DependencyObject focused && VisualTree.IsInside(list, focused);

        // Library's top is the chips row; Up from there goes on to the top bar.
        public bool AtTop => OnChips;

        public HintPlace HintPlace =>
            model.SortOpen ? HintPlace.LibrarySort
            : InRail ? HintPlace.LibraryRail
            : !OnChips ? HintPlace.Library
            : list.Items.Count > 0 ? HintPlace.LibraryChips : HintPlace.LibraryEmpty;

        // Library comes back to the chips when they were last focused or nothing is listed, else Playnite's list.
        public bool FocusChipsIfLast()
        {
            if (list == null || !chipsLast && list.Items.Count > 0) return false;
            list.Dispatcher.BeginInvoke(new Action(FocusChip), DispatcherPriority.Loaded);
            return true;
        }

        // On the chips, the sort list and the letter rail Nagi takes every button; in the grid only Start, R3, X (Playnite's X
        // plays, the grammar's opens the game menu) and Up from the first row.
        public bool Handle(NagiInput input)
        {
            if (list == null) return false;
            var acts = input.Kind == InputKind.Press || input.Kind == InputKind.Repeat;
            if (model.SortOpen) return HandleSort(input, acts);
            if (InRail) return HandleRail(input, acts);
            if (input.Action == NagiAction.LetterJump && input.Kind == InputKind.Press && (OnChips || InGrid))
            {
                EnterRail();
                return true;
            }

            if (input.Action == NagiAction.SortFilter && input.Kind == InputKind.Press && (OnChips || InGrid))
            {
                OpenSort();
                return true;
            }

            if (OnChips)
            {
                if (!acts) return true;
                switch (input.Action)
                {
                    case NagiAction.MoveLeft:
                    case NagiAction.MoveRight:
                        var next = LibraryFilters.Step(chipIndex, model.Chips.Count, input.Action == NagiAction.MoveRight ? 1 : -1);
                        if (next == chipIndex) return true;
                        Pick(model.Chips[next]);
                        FocusChip();
                        return true;
                    case NagiAction.Confirm:
                    case NagiAction.MoveDown:
                    case NagiAction.Back:
                        if (list.Items.Count > 0) FocusGrid();
                        return true;
                }

                return true;
            }

            if (input.Action == NagiAction.GameMenu && InGrid)
            {
                if (input.Kind == InputKind.Press) list.Dispatcher.BeginInvoke(new Action(OpenGameMenu));
                return true;
            }

            if (input.Action != NagiAction.MoveUp || !acts || !InFirstRow()) return false;
            FocusChip();
            return true;
        }

        // Playnite's game menu is a modal window; when it closes Playnite's list focuses another cover, so the game's own
        // cover takes focus back.
        private void OpenGameMenu()
        {
            var item = list.SelectedItem;
            if (!(LibraryFocus.IdOf(item) is Guid id) || playnite == null) return;
            NagiLog.Info("Library: game menu of " + NameOf(item));
            if (!playnite.OpenGameMenu(id)) return;
            if (list.Items.Contains(item)) list.Dispatcher.BeginInvoke(new Action(() => LibraryFocus.Bring(list, item)), DispatcherPriority.ContextIdle);
        }

        public void Apply(NagiSettings current)
        {
            if (list == null) return;
            ShapeGrid();
            foreach (var cover in dressed) ShowTimes(cover);
            model.Info?.ShowTimes(current.HltbTimes);
        }

        private void BuildChips()
        {
            foreach (var chip in LibraryFilters.BuiltIn(Pick)) model.Chips.Add(chip);
            foreach (var preset in LibraryFilters.FullscreenPresets(api))
                model.Chips.Add(new FilterChip(preset.Id.ToString(), preset.Name, "Nothing matches this filter", preset, Pick));
            var active = api.MainView.GetActiveFilterPreset();
            chipIndex = Math.Max(0, model.Chips.ToList().FindIndex(c => active != Guid.Empty && c.Preset.Id == active));
            Recount();
            NagiLog.Info($"Library: chips {string.Join(", ", model.Chips.Select(c => c.Text))}; opening on {model.Chips[chipIndex].Label}");
        }

        private void Pick(FilterChip chip)
        {
            chipIndex = model.Chips.IndexOf(chip);
            foreach (var each in model.Chips) each.IsCurrent = each == chip;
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

            DressAll();
            var count = list.Items.Count;
            model.EmptyMessage = count == 0 ? chip.EmptyMessage : null;
            if (count == 0)
            {
                settle.Stop();
                wantedId = shownId = Guid.Empty;
                ShowText(null);
            }
            else Want(LibraryFocus.Pick(list.Items.Cast<object>(), shownId), true);
            NagiLog.Info($"Library: filter {chip.Label}, {count} games");
        }

        private void QueueRecount() => list.Dispatcher.BeginInvoke(new Action(() =>
        {
            recount.Stop();
            recount.Start();
        }));

        private void Recount()
        {
            recount?.Stop();
            foreach (var chip in model.Chips)
            {
                try
                {
                    chip.Count = api.Database.GetFilteredGames(chip.Preset.Settings ?? new FilterPresetSettings()).Count();
                }
                catch (Exception e)
                {
                    chip.Count = null;
                    NagiLog.Error($"Library: {chip.Label} could not be counted", e);
                }
            }

            if (list != null) ShowRail();
        }

        private void FocusChip()
        {
            chipsLast = true;
            var chip = model.Chips.ElementAtOrDefault(chipIndex);
            var button = VisualTree.Descendants(host).OfType<ButtonBase>().FirstOrDefault(b => b.DataContext == chip);
            if (button == null) return;
            button.Focus();
            button.BringIntoView();
        }

        private void FocusGrid()
        {
            chipsLast = false;
            LibraryFocus.Bring(list, LibraryFocus.Pick(list.Items.Cast<object>(), shownId));
        }

        private bool InFirstRow()
        {
            if (!(Keyboard.FocusedElement is DependencyObject focused) || !VisualTree.IsInside(list, focused)) return false;
            if (!(ItemsControl.ContainerFromElement(list, focused) is FrameworkElement item)) return true;
            var index = list.ItemContainerGenerator.IndexFromContainer(item);
            var top = item.TranslatePoint(new Point(), list).Y;
            var first = list.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement;
            return index >= 0 && (index == 0 || first != null && Math.Abs(first.TranslatePoint(new Point(), list).Y - top) < 1);
        }

        private void OnFocused(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (!(e.NewFocus is DependencyObject focused) || !(ItemsControl.ContainerFromElement(list, focused) is ListBoxItem container)) return;
            chipsLast = false;
            var entry = list.ItemContainerGenerator.ItemFromContainer(container);
            MarkLetter(entry);
            Want(entry, false);
        }

        // While a direction is held the panel waits for the selection to rest, as Home does.
        private void Want(object entry, bool now)
        {
            if (!(LibraryFocus.IdOf(entry) is Guid id) || id == wantedId && id == shownId) return;
            wantedId = id;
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
            info.RefreshAction();
            info.LogoTried = true;
            info.Logo = ArtLoader.Decode(info.LogoPath, LogoDecodeWidth);
            ReadAddons(info);
            ShowText(info);
        }

        private void ReadAddons(HomeGame info)
        {
            var achievements = addons?.Achievements;
            var hltb = addons?.Hltb;
            if (achievements == null && hltb == null) return;
            Task.Run(() =>
            {
                var trophies = achievements?.Read(info.Game.Id);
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
                info?.BeginAnimation(UIElement.OpacityProperty, null);
                model.Info = game;
                return;
            }

            var profile = motion.Profile;
            var fadeOut = motion.Paced(new DoubleAnimation(0, new Duration(profile.TextDelay)) { EasingFunction = motion.MoveEase });
            fadeOut.Completed += (s, e) =>
            {
                if (version != textVersion) return;
                model.Info = game;
                var fadeIn = motion.Paced(new DoubleAnimation(1, profile.Focus) { EasingFunction = motion.MoveEase });
                fadeIn.Freeze();
                info.BeginAnimation(UIElement.OpacityProperty, fadeIn);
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
                panel.IsVisibleChanged += (s, e) => DressAll();
            }

            var type = panel.GetType();
            var columns = LibraryGrid.Columns(settings().CoverSize);
            var shape = LibraryGrid.Shape(panel.ActualWidth, panel.ActualHeight, columns);
            var key = $"{shape.Rows}:{shape.RatioWidth}:{shape.RatioHeight}";
            if (key == shapeKey) return;
            shapeKey = key;
            resources["NagiLibraryCoverMargin"] = shape.CoverMargin;
            resources["NagiLibraryCoverRect"] = new Rect(0, 0, shape.CoverWidth, shape.CoverWidth * 1.5);
            Set(panel, Property(type, "UseHorizontalLayoutProperty"), false);
            Set(panel, Property(type, "RowsProperty"), shape.Rows);
            var ratio = type.GetProperty("ItemAspectRatio")?.PropertyType.GetConstructor(new[] { typeof(int), typeof(int) })
                ?.Invoke(new object[] { shape.RatioWidth, shape.RatioHeight });
            if (ratio != null) panel.SetValue(Property(type, "ItemAspectRatioProperty"), ratio);
            NagiLog.Info($"Library: {columns} columns in {panel.ActualWidth:0}x{panel.ActualHeight:0}, {shape.Rows} rows, cover margin {shape.CoverMargin}");
        }

        private static DependencyProperty Property(Type type, string name) =>
            type.GetField(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null) as DependencyProperty;

        private static void Set(DependencyObject target, DependencyProperty property, object value)
        {
            if (property != null && !Equals(target.GetValue(property), value)) target.SetValue(property, value);
        }

        private void OnCoverLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is ListBoxItem container && ItemsControl.ItemsControlFromItemContainer(container) == list) DressCover(container);
        }

        // Playnite makes covers again when its list is filtered or sorted, some while Library is hidden.
        private void DressAll() => list.Dispatcher.BeginInvoke(new Action(() =>
        {
            foreach (var container in VisualTree.Descendants(list).OfType<ListBoxItem>()) DressCover(container);
        }), DispatcherPriority.Loaded);

        // Playnite recycles cover containers as the grid scrolls, so each one is dressed again when its entry changes.
        private void DressCover(ListBoxItem container)
        {
            if (!dressed.Add(container)) return;
            container.DataContextChanged += (s, e) => Dress(container);
            Dress(container);
        }

        private void Dress(ListBoxItem container)
        {
            if (!(LibraryFocus.IdOf(container.DataContext) is Guid id))
            {
                container.Tag = null;
                return;
            }

            if (container.Tag is CoverBadges current && current.GameId == id) return;
            var badges = new CoverBadges(id);
            container.Tag = badges;
            var hltb = addons?.Hltb;
            if (hltb == null) return;
            Task.Run(() => hltb.Read(id)).ContinueWith(t =>
            {
                if (t.IsFaulted || t.Result == null) return;
                badges.Beat = t.Result;
                ShowTimes(container);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void ShowTimes(ListBoxItem container)
        {
            if (!(container.Tag is CoverBadges badges)) return;
            var played = api.Database.Games.Get(badges.GameId)?.Playtime ?? 0;
            badges.ShowTimes(settings().HltbTimes, played);
        }
    }
}
