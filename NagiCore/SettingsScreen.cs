using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nagi.Core
{
    public static class GridMoves
    {
        // Left and Right move along the row and Up and Down by a whole row; all stop at the edges of the list.
        public static int Step(int at, int count, int columns, int dx, int dy)
        {
            if (count == 0) return 0;
            var column = at % columns;
            if (dx != 0 && (column + dx < 0 || column + dx >= columns)) return at;
            var next = at + dx + dy * columns;
            return next < 0 || next >= count ? at : next;
        }
    }

    internal interface ISettingsSource
    {
        object Values { get; }
        void Update(SettingRow row, object value);
    }

    public sealed class SettingsModel : Observable
    {
        private SettingsGroup group;
        private ImageSource gameArt;

        public ImageSource GameArt
        {
            get => gameArt;
            internal set => Set(ref gameArt, value);
        }

        public SettingsModel(IReadOnlyList<SettingsGroup> groups, string title = "NagiCoreTextNagiSettings")
        {
            Groups = groups;
            Title = Words.Say(title);
        }

        public string Title { get; }

        private string backLabel;

        // Where B returns, named on the page header's pill.
        public string BackLabel
        {
            get => backLabel;
            internal set => Set(ref backLabel, value);
        }

        public ICommand GoBack { get; internal set; }

        public IReadOnlyList<SettingsGroup> Groups { get; }

        public SettingsGroup Group
        {
            get => group;
            set => Set(ref group, value);
        }

    }

    public sealed class SettingsScreen
    {
        public const string HostName = "NagiSettingsHost";
        internal const string BackdropName = "NagiSettingsBackdrop";
        internal const string PanelName = "NagiSettingsContent";
        internal const string CategoryTitleName = "NagiSettingsCategoryTitle";
        internal const string CategoryRowsName = "NagiSettingsCategoryRows";
        internal const string SectionHeaderName = "NagiSettingsSectionHeader";
        private const double Travel = 12;
        private const double CategoryTravel = 7;

        private readonly LiveState live;
        private readonly SettingsStore store;
        private readonly MotionPublisher motion;
        private readonly Action<TimeSpan> follow;
        private readonly SettingsModel nagi;
        private SettingsModel model;
        private ISettingsSource source;
        private PlayniteSettingsSource playnite;
        private IReadOnlyList<SettingsGroup> groups => model.Groups;
        internal bool RestartPending => model.Groups.SelectMany(g => g.Rows).Any(r => r.ShowRestartNote);
        private const double RingRoom = 12;
        private readonly StreamingSettings streaming;
        private SettingsGroup devicePage;
        private int deviceReturnRow;
        private ContentControl host;
        private OverlayMotion transition;
        private DispatcherOperation categoryEntrance;
        private FrameworkElement categoryTitle;
        private ScrollViewer categoryRows;
        private TranslateTransform categoryShift;
        private int shownGroupIndex;
        private int groupIndex;
        private int rowIndex;
        private bool inRows;
        private SettingRow linkedRow;
        private Action returnOnBack;
        private SoundBoard sounds;
        private readonly SettingRow gameBlur;
        private readonly SettingRow greeting;
        private readonly SettingRow startup;
        private readonly SettingOption[] startupChoices;
        private NagiScreen[] missingSections = Array.Empty<NagiScreen>();
        private readonly System.Collections.ObjectModel.ObservableCollection<SettingRow> homeRows;
        private bool previewing;
        private int previewRequest;
        internal Func<Task<ImageSource>> LoadGameArt { get; set; }
        // The screen under the Quick menu, which B returns to.
        internal Func<string> PlaceName { get; set; }

        public SettingsScreen(LiveState live, SettingsStore store, MotionPublisher motion, IEnumerable<Palette> palettes, string version,
            Func<NagiSettings, KeySource> keys = null, Func<string> steamAccount = null, Func<SecretPurpose, bool> keyRefused = null,
            StreamDevices streams = null, Action<TimeSpan> follow = null, Func<string> updateStatus = null, Func<string> companionStatus = null)
        {
            this.live = live;
            this.store = store;
            this.motion = motion;
            this.follow = follow;
            source = store;
            var groups = SettingsCatalog.Build(palettes, version, keys, steamAccount, keyRefused, updateStatus, companionStatus,
                guideSupported: true);
            if (streams != null)
            {
                streaming = new StreamingSettings(streams, OpenDevice);
                groups.Insert(groups.Count - 1, streaming.Group);
                streams.Changed += RefreshStreaming;
            }
            var at = groups.FindIndex(g => g.LabelKey == "NagiCoreTextHome");
            homeRows = new System.Collections.ObjectModel.ObservableCollection<SettingRow>(groups[at].Rows);
            groups[at] = new SettingsGroup("NagiCoreTextHome", homeRows);
            model = nagi = new SettingsModel(groups);
            greeting = Row("NagiCoreTextHubGreeting");
            startup = Row("NagiCoreTextHubStartup");
            startupChoices = startup.Options.ToArray();
            startup.UnlistedLabel = _ => Words.Say("NagiCoreTextHome");
            gameBlur = Row("NagiCoreTextGameArtBlur");
            gameBlur.Explain = _ => previewing && nagi.GameArt == null ? "NagiCoreTextGameArtBlurUnavailable" : null;
            BindRows();
            store.Changed += (s, e) => { if (model == nagi) Refresh(); };
            RefreshStreaming();
            Refresh();
            ShowFocus();
            live.SettingsVisibility = Visibility.Collapsed;
        }

        private void BindRows()
        {
            for (var g = 0; g < groups.Count; g++)
            {
                var groupAt = g;
                groups[g].Pick = new ActionCommand(() => PickGroup(groupAt));
                var group = groups[g];
                foreach (var row in group.Rows)
                    BindRow(row, step => PickRow(groupAt, group.Rows.ToList().IndexOf(row), step));
            }
        }

        internal static void BindRow(SettingRow row, Action<int> pick)
        {
            row.Pick = new ActionCommand(() => pick(0));
            if (!row.IsChoice) return;
            row.PreviousValue = new ActionCommand(() => pick(-1));
            row.NextValue = new ActionCommand(() => pick(1));
        }

        public event Action Closed;

        public event Action FocusMoved;

        // A on Palette: the Themes screen opens over this one.
        public event Action ThemesRequested;

        private bool opened;
        internal StorageScreen Storage { get; private set; }
        public bool IsOpen => (opened || Storage?.IsOpen == true) && Storage?.InDetails != true;
        internal Action HubStorageClosed;

        internal void UseStorage(StorageScreen storage)
        {
            Storage = storage;
            Row("NagiCoreTextStorageTitle").Open = storage.Open;
            storage.Changed = () =>
            {
                if (storage.FromHub)
                {
                    if (!storage.IsOpen) HubStorageClosed?.Invoke();
                }
                else
                {
                    live.SettingsVisibility = storage.InDetails ? Visibility.Collapsed : Visibility.Visible;
                    if (!storage.IsOpen) RestoreFocus();
                }
                FocusMoved?.Invoke();
            };
        }

        public StreamingSettings Streaming => streaming;

        internal void FollowAddons(IReadOnlyCollection<CompanionAddonCheck> checks)
        {
            SettingsCatalog.FollowAddons(nagi.Groups, checks);
            missingSections = CompanionAddons.SectionsWithoutAddon(checks).ToArray();
            Refresh();
        }

        public SettingRow Row(string label) => nagi.Groups.SelectMany(g => g.Rows).FirstOrDefault(r => r.LabelKey == label);

        internal void UseCollections(Action open) => Row("NagiCoreTextManageCollections").Open = open;

        internal void UseSoundPacks(SoundBoard soundBoard, Action openBrowser)
        {
            sounds = soundBoard;
            Row("NagiCoreTextBrowseSoundPacks").Open = openBrowser;
        }

        internal void RestoreFocus()
        {
            if (IsOpen) ShowFocus(animateCategory: false);
        }

        internal void RefreshSoundPacks()
        {
            if (sounds == null) return;
            sounds.RefreshPacks();
            var row = Row("NagiCoreTextSoundPack");
            row.SetOptions(sounds.Packs.Available.Select(SettingsCatalog.SoundPackOption).ToArray());
            Refresh(row);
        }

        // After an entry row's outcome, so its hints and value show the new state.
        public void Refresh(SettingRow row)
        {
            row.Refresh(store.Current);
            if (IsOpen && model == nagi) FocusMoved?.Invoke();
        }

        public HintPlace HintPlace
        {
            get
            {
                if (!inRows) return HintPlace.SettingsGroups;
                if (CurrentRow.IsInfo || !CurrentRow.IsEnabled) return HintPlace.SettingsInfo;
                if (CurrentRow.IsAction) return HintPlace.SettingsOpen;
                if (CurrentRow.IsLink) return HintPlace.SettingsLink;
                if (CurrentRow.IsEntry) return HintPlace.SettingsEntry;
                return CurrentRow.IsSwitch ? HintPlace.SettingsSwitch : HintPlace.SettingsValue;
            }
        }

        public bool CanReset => inRows && CurrentRow.IsEnabled && CurrentRow.IsChanged;

        public string HintAction => inRows && (CurrentRow.IsEntry || CurrentRow.IsAction) ? CurrentRow.ActionLabel?.Invoke() : null;

        private SettingsGroup CurrentGroup => devicePage ?? groups.ElementAtOrDefault(groupIndex);

        private SettingRow CurrentRow => CurrentGroup.Rows[rowIndex];

        public bool Attach(Window window)
        {
            host = VisualTree.Named<ContentControl>(window, HostName);
            if (host == null)
            {
                NagiLog.Info($"Settings: the theme has no {HostName}; Nagi settings stay off");
                return false;
            }

            transition = new OverlayMotion(motion, host, () =>
            {
                live.SettingsVisibility = Visibility.Collapsed;
                ResetCategoryMotion();
            });
            host.Content = model;
            host.Dispatcher.BeginInvoke(new Action(Prewarm), DispatcherPriority.ApplicationIdle);
            return true;
        }

        private void Prewarm()
        {
            if (live.SettingsVisibility != Visibility.Collapsed || VisualTree.Named<FrameworkElement>(host, PanelName) != null) return;
            live.SettingsVisibility = Visibility.Hidden;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (live.SettingsVisibility == Visibility.Hidden) live.SettingsVisibility = Visibility.Collapsed;
            }), DispatcherPriority.Loaded);
        }

        public bool Owns(PadButton button) => IsOpen;

        // A or B only moved between the categories and a category's rows.
        internal event Action SteppedWithin;

        public bool Handle(NagiInput input)
        {
            if (host == null || !IsOpen) return false;
            if (Storage?.IsOpen == true) return Storage.Handle(input);

            var press = input.Kind == InputKind.Press;
            if (!press && input.Kind != InputKind.Repeat) return true;
            switch (input.Action)
            {
                case NagiAction.QuickMenu:
                    if (press) Close();
                    return true;
                case NagiAction.Back:
                    if (!press) return true;
                    if (devicePage != null)
                    {
                        devicePage = null;
                        rowIndex = deviceReturnRow;
                    }
                    else if (returnOnBack != null && (!inRows || CurrentRow == linkedRow))
                    {
                        var back = returnOnBack;
                        Close();
                        back();
                        return true;
                    }
                    else if (inRows)
                    {
                        inRows = false;
                        SteppedWithin?.Invoke();
                    }
                    else
                    {
                        Close();
                        return true;
                    }

                    break;
                case NagiAction.MoveUp:
                case NagiAction.MoveDown:
                    Move(input.Action == NagiAction.MoveDown ? 1 : -1);
                    break;
                case NagiAction.MoveLeft:
                case NagiAction.MoveRight:
                    var by = input.Action == NagiAction.MoveRight ? 1 : -1;
                    // A row with no value to step returns to the categories on Left, like B.
                    if (inRows && by < 0 && devicePage == null && press && !CurrentRow.IsSwitch && !CurrentRow.IsSlider
                        && (!CurrentRow.IsChoice || CurrentRow.OpensThemes))
                    {
                        inRows = false;
                        SteppedWithin?.Invoke();
                    }
                    else if (inRows) Change(CurrentRow.Stepped(by));
                    else if (by > 0) EnterRows();
                    break;
                case NagiAction.Confirm:
                    if (!press) return true;
                    if (!inRows)
                    {
                        EnterRows();
                        if (inRows) SteppedWithin?.Invoke();
                    }
                    else ActivateRow();
                    break;
                case NagiAction.GameMenu:
                    if (!press || !CanReset) break;
                    if (CurrentRow.IsEntry) ClearEntry(CurrentRow);
                    else Change(CurrentRow.DefaultValue);
                    break;
                case NagiAction.PreviousTab:
                case NagiAction.NextTab:
                    if (!press) return true;
                    SelectGroup(groupIndex + (input.Action == NagiAction.NextTab ? 1 : -1));
                    break;
                default:
                    return true;
            }

            ShowFocus();
            return true;
        }

        public void Open() => OpenAt(null, null);

        internal void OpenAt(SettingRow row, Action back)
        {
            if (host == null || opened || (row != null && !nagi.Groups.Any(group => group.Rows.Contains(row))))
            {
                back?.Invoke();
                return;
            }
            RefreshSoundPacks();
            linkedRow = row;
            returnOnBack = back;
            Open(nagi, store);
        }

        internal void OpenPlaynite()
        {
            if (host == null || opened) return;
            if (playnite == null) playnite = PlayniteSettingsSource.Find();
            var catalog = PlayniteSettingsCatalog.Installed(playnite);
            Open(catalog.Build(), playnite);
        }

        internal void Open(SettingsModel catalog, ISettingsSource settings)
        {
            if (host == null || opened) return;
            ResetCategoryMotion();
            model = catalog;
            source = settings;
            model.BackLabel = PlaceName?.Invoke();
            if (model.GoBack == null) model.GoBack = new ActionCommand(Leave);
            if (model != nagi) BindRows();
            host.Content = model;
            opened = true;
            devicePage = null;
            inRows = linkedRow != null;
            groupIndex = inRows ? groups.ToList().FindIndex(group => group.Rows.Contains(linkedRow)) : 0;
            rowIndex = inRows ? CurrentGroup.Rows.ToList().IndexOf(linkedRow) : 0;
            Refresh();
            ShowFocus(animateCategory: false);
            live.SettingsVisibility = Visibility.Visible;
            var panel = VisualTree.Named<FrameworkElement>(host, PanelName);
            if (panel == null)
            {
                host.UpdateLayout();
                panel = VisualTree.Named<FrameworkElement>(host, PanelName);
            }
            var backdrop = VisualTree.Named<FrameworkElement>(host, BackdropName);
            categoryTitle = VisualTree.Named<FrameworkElement>(host, CategoryTitleName);
            categoryRows = VisualTree.Named<ScrollViewer>(host, CategoryRowsName);
            categoryShift = null;
            if (inRows) ShowFocus(animateCategory: false);
            else categoryRows?.ScrollToTop();
            var profile = motion.Profile;
            transition.Show(panel, y: Travel, shade: backdrop, duration: profile.Settings, shadeOpacity: profile.Slide ? 0.66 : 0.32);
            if (panel != null && profile.Slide) follow?.Invoke(profile.Settings.TimeSpan);
            NagiLog.Info("Settings: opened");
        }

        // The header pill leaves at once, from the rows as from the categories.
        private void Leave()
        {
            if (!opened || Storage?.IsOpen == true) return;
            var back = returnOnBack;
            Close();
            back?.Invoke();
        }

        public void Close()
        {
            if (Storage?.FromHub == true) Storage.Close();
            if (!opened) return;
            Storage?.Close();
            opened = false;
            PreviewGame(false);
            linkedRow = null;
            returnOnBack = null;
            var profile = motion.Profile;
            transition.Hide(profile.SettingsExit);
            if (profile.Slide) follow?.Invoke(profile.SettingsExit.TimeSpan);
            Closed?.Invoke();
        }

        private void Move(int by)
        {
            if (!inRows)
            {
                SelectGroup(groupIndex + by);
                return;
            }

            var rows = CurrentGroup.Rows;
            for (var next = rowIndex + by; next >= 0 && next < rows.Count; next += by)
            {
                if (!rows[next].IsEnabled) continue;
                rowIndex = next;
                break;
            }
        }

        private void SelectGroup(int wanted)
        {
            var next = Math.Max(0, Math.Min(groups.Count - 1, wanted));
            if (next == groupIndex) return;
            devicePage = null;
            groupIndex = next;
            rowIndex = 0;
            if (CurrentGroup.Rows.Count == 0) inRows = false;
        }

        private void EnterRows()
        {
            if (CurrentGroup == null || CurrentGroup.Rows.Count == 0) return;
            inRows = true;
            rowIndex = 0;
        }

        internal Func<bool> ConfirmDiscord { get; set; }

        private void Change(object value)
        {
            var row = CurrentRow;
            if (Equals(value, row.Value)) return;
            if (row.LabelKey == "NagiCoreTextDiscordSetting" && true.Equals(value) && ConfirmDiscord?.Invoke() != true) return;
            if (row.SaveDeviceValue != null) row.SaveDeviceValue(value);
            else
            {
                try { source.Update(row, value); }
                catch (Exception e)
                {
                    NagiLog.Error("Settings: could not update " + row.Key, e);
                }
                if (model != nagi) Refresh();
            }
            NagiLog.Info($"Settings: {row.Label} is now {row.ValueText}");
        }

        private void PickGroup(int at)
        {
            if (!IsOpen) return;
            devicePage = null;
            groupIndex = at;
            rowIndex = 0;
            inRows = false;
            ShowFocus();
        }

        private void PickRow(int groupAt, int rowAt, int step = 0)
        {
            if (!IsOpen || rowAt < 0 || !groups[groupAt].Rows[rowAt].IsEnabled) return;
            devicePage = null;
            groupIndex = groupAt;
            rowIndex = rowAt;
            inRows = true;
            RunRow(step);
        }

        private void RunRow(int step)
        {
            if (step == 0) ActivateRow();
            else Change(CurrentRow.Stepped(step));
            ShowFocus();
        }

        private void ActivateRow()
        {
            if (!CurrentRow.IsEnabled) return;
            if (CurrentRow.OpensThemes) ThemesRequested?.Invoke();
            else if (CurrentRow.IsLink) OpenLink(CurrentRow);
            else if (CurrentRow.IsEntry || CurrentRow.IsAction) CurrentRow.Open?.Invoke();
            else Change(CurrentRow.Activated());
        }

        private void OpenDevice(SettingsGroup page)
        {
            deviceReturnRow = rowIndex;
            devicePage = page;
            rowIndex = 0;
            for (var i = 0; i < page.Rows.Count; i++)
            {
                var at = i;
                BindRow(page.Rows[i], step =>
                {
                    if (!IsOpen || devicePage != page) return;
                    rowIndex = at;
                    RunRow(step);
                });
                page.Rows[i].Refresh(store.Current);
            }
        }

        private void RefreshStreaming()
        {
            if (streaming == null) return;
            var at = nagi.Groups.ToList().IndexOf(streaming.Group);
            streaming.AddDevices((row, index) => BindRow(row, step => PickRow(at, index, step)));
            foreach (var row in streaming.Group.Rows) row.Refresh(store.Current);
            if (devicePage != null)
            {
                devicePage.RefreshName();
                foreach (var row in devicePage.Rows) row.Refresh(store.Current);
            }
            if (IsOpen && model == nagi && groupIndex == at) ShowFocus();
        }

        private void ClearEntry(SettingRow row)
        {
            source.Update(row, null);
            NagiLog.Info($"Settings: {row.Label} removed, now {row.ValueText}");
        }

        private static void OpenLink(SettingRow row)
        {
            try
            {
                Process.Start(new ProcessStartInfo(row.Url) { UseShellExecute = true });
                NagiLog.Info("Settings: opened " + row.Url);
            }
            catch (Exception e) when (e is Win32Exception || e is InvalidOperationException)
            {
                NagiLog.Error("Settings: could not open " + row.Url, e);
            }
        }

        private void Refresh()
        {
            if (model == nagi)
            {
                var enabled = store.Current.ShowHubSection;
                if (!enabled) homeRows.Remove(greeting);
                else if (!homeRows.Contains(greeting)) homeRows.Add(greeting);
                startup.SetOptions(startupChoices.Where(o => HubLayout.CanStart((HubStart)o.Value, store.Current, missingSections)).ToArray());
            }
            foreach (var row in groups.SelectMany(g => g.Rows)) row.Refresh(source.Values);
            if (IsOpen) FocusMoved?.Invoke();
        }

        private async void PreviewGame(bool show)
        {
            if (previewing == show) return;
            previewing = show;
            var request = ++previewRequest;
            ImageSource picture = null;
            if (show && LoadGameArt != null)
            {
                try { picture = await LoadGameArt(); }
                catch (Exception error) { NagiLog.Error("Game art preview unavailable", error); }
            }
            if (request != previewRequest) return;
            nagi.GameArt = picture;
            gameBlur.Refresh(store.Current);
        }

        private void ShowFocus(bool animateCategory = true)
        {
            for (var g = 0; g < groups.Count; g++)
            {
                groups[g].IsCurrent = g == groupIndex;
                groups[g].IsFocused = !inRows && g == groupIndex;
                for (var r = 0; r < groups[g].Rows.Count; r++)
                    groups[g].Rows[r].IsFocused = devicePage == null && inRows && g == groupIndex && r == rowIndex;
            }

            if (devicePage != null)
                for (var r = 0; r < devicePage.Rows.Count; r++) devicePage.Rows[r].IsFocused = r == rowIndex;

            ShowCategory(CurrentGroup, animateCategory);
            if (!IsOpen) return;
            FocusMoved?.Invoke();
            var group = groups[groupIndex];
            var row = inRows ? CurrentRow : null;
            PreviewGame(row == gameBlur);
            var section = row == null ? null : CurrentGroup.Sections.FirstOrDefault(s => s.ShowsHeader && s.Rows[0] == row);
            // Scroll in the same frame as the focus change. Deferring it let one frame show the ring past the list's edge,
            // and a game stream, which only sends frames that change, could keep showing that frame.
            host.UpdateLayout();
            if (RevealFocus(group, row, section)) return;
            host.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsOpen && groups[groupIndex] == group && (row == null || inRows && CurrentRow == row)) RevealFocus(group, row, section);
            }), DispatcherPriority.Loaded);
        }

        // False while the focused row has no button yet, as just after switching category.
        private bool RevealFocus(SettingsGroup group, SettingRow row, SettingsSection section)
        {
            var parts = VisualTree.Descendants(host).OfType<FrameworkElement>().ToList();
            Reveal(parts.OfType<Button>().FirstOrDefault(b => b.DataContext == group), RingRoom);
            if (row == null) return true;
            var button = parts.OfType<Button>().FirstOrDefault(b => b.DataContext == row && b.IsVisible);
            if (button == null) return false;
            var header = section == null ? null : parts.FirstOrDefault(p => p.Name == SectionHeaderName && p.DataContext == section);
            var above = header != null && header.IsVisible ? -header.TranslatePoint(new Point(), button).Y : 0;
            Reveal(button, Math.Max(RingRoom, above));
            return true;
        }

        private static void Reveal(FrameworkElement part, double above) =>
            part?.BringIntoView(new Rect(0, -above, part.ActualWidth, part.ActualHeight + above + RingRoom));

        private void ShowCategory(SettingsGroup group, bool animate)
        {
            var direction = Math.Sign(groupIndex - shownGroupIndex);
            shownGroupIndex = groupIndex;
            if (ReferenceEquals(model.Group, group)) return;
            animate = animate && IsOpen && host?.IsVisible == true && categoryTitle != null && categoryRows != null;
            if (animate)
            {
                var profile = motion.Profile;
                var rowsOpacity = (double)categoryRows.GetAnimationBaseValue(UIElement.OpacityProperty);
                var continuing = categoryEntrance != null || categoryRows.Opacity < rowsOpacity * 0.995;
                categoryEntrance?.Abort();
                var start = profile.Slide ? 0.64 : 0.72;
                foreach (var part in new FrameworkElement[] { categoryTitle, categoryRows })
                {
                    var opacity = (double)part.GetAnimationBaseValue(UIElement.OpacityProperty);
                    MotionPublisher.Hold(part, UIElement.OpacityProperty, continuing ? part.Opacity : opacity * start);
                }

                if (profile.Slide)
                {
                    categoryShift = MotionPublisher.TranslationOf(categoryRows);
                    if (categoryShift != null)
                    {
                        var rest = (double)categoryShift.GetAnimationBaseValue(TranslateTransform.YProperty);
                        if (direction == 0) direction = devicePage == null ? -1 : 1;
                        MotionPublisher.Hold(categoryShift, TranslateTransform.YProperty, continuing ? categoryShift.Y : rest + direction * CategoryTravel);
                    }
                }
                else categoryShift?.BeginAnimation(TranslateTransform.YProperty, null);

                // The selection commits immediately. Start the fade after its new rows have been arranged.
                categoryEntrance = host.Dispatcher.BeginInvoke(new Action(() =>
                {
                    categoryEntrance = null;
                    var duration = profile.SettingsCategory;
                    foreach (var part in new FrameworkElement[] { categoryTitle, categoryRows })
                        MotionPublisher.Start(part, UIElement.OpacityProperty,
                            motion.Tween(part.Opacity, (double)part.GetAnimationBaseValue(UIElement.OpacityProperty), duration));
                    if (categoryShift == null || !profile.Slide) return;
                    var rest = (double)categoryShift.GetAnimationBaseValue(TranslateTransform.YProperty);
                    MotionPublisher.Start(categoryShift, TranslateTransform.YProperty, motion.Tween(categoryShift.Y, rest, duration));
                    follow?.Invoke(duration.TimeSpan);
                }), DispatcherPriority.Loaded);
            }

            model.Group = group;
            categoryRows?.ScrollToTop();
        }

        private void ResetCategoryMotion()
        {
            categoryEntrance?.Abort();
            categoryEntrance = null;
            categoryTitle?.BeginAnimation(UIElement.OpacityProperty, null);
            categoryRows?.BeginAnimation(UIElement.OpacityProperty, null);
            categoryShift?.BeginAnimation(TranslateTransform.YProperty, null);
        }
    }
}
