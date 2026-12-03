using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
    public sealed class LibraryScreen
    {
        public const string HostName = "NagiLibraryHost";
        public const string InfoName = "NagiLibraryInfo";
        private const string TilePanelType = "FullscreenTilePanel";
        private const int LogoDecodeWidth = 600;
        private static readonly Thickness ListMargin = new Thickness(680, 70, 120, 0);
        private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(150);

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

        public bool Attach(Window window, AddonData addonData)
        {
            addons = addonData;
            list = VisualTree.Named<ListBox>(window, NagiShell.LibraryListName);
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (list == null || host == null)
            {
                NagiLog.Info($"Library: the theme has no {(list == null ? NagiShell.LibraryListName : HostName)}; Library stays Playnite's");
                return false;
            }

            host.Content = model;
            resources["NagiLibraryListMargin"] = ListMargin;
            resources["NagiPlayniteChipsVisibility"] = Visibility.Collapsed;
            settle = new DispatcherTimer(DispatcherPriority.Normal, list.Dispatcher) { Interval = SettleDelay };
            settle.Tick += (s, e) => ShowWanted();
            list.AddHandler(UIElement.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocused), true);
            EventManager.RegisterClassHandler(typeof(ListBoxItem), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnCoverLoaded));
            list.Dispatcher.BeginInvoke(new Action(() =>
            {
                ShapeGrid();
                foreach (var container in VisualTree.Descendants(list).OfType<ListBoxItem>()) DressCover(container);
                if (list.SelectedItem != null) Want(list.SelectedItem, true);
            }), DispatcherPriority.Loaded);
            return true;
        }

        public void Apply(NagiSettings current)
        {
            if (list == null) return;
            ShapeGrid();
            foreach (var cover in dressed) ShowTimes(cover);
            model.Info?.ShowTimes(current.HltbTimes);
        }

        private void OnFocused(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (!(e.NewFocus is DependencyObject focused) || !(ItemsControl.ContainerFromElement(list, focused) is ListBoxItem container)) return;
            Want(list.ItemContainerGenerator.ItemFromContainer(container), false);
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
