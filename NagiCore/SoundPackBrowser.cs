using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Nagi.Core
{
    internal sealed class SoundPackBrowser : Observable
    {
        internal const string HostName = "NagiSoundPackBrowserHost";
        private readonly Window owner;
        private readonly ContentControl host;
        private readonly InputRouter input;
        private readonly SoundBoard sounds;
        private readonly SettingsStore store;
        private readonly HintBar hints;
        private readonly MotionPublisher motion;
        private readonly Action<TimeSpan> followGlass;
        private readonly Action refreshChoices;
        private readonly Action restoreFocus;
        private readonly Func<string, string, string, string> enterText;
        private readonly Func<string, bool> confirmRemove;
        private readonly DeckThemesAudio service = new DeckThemesAudio();
        private IDisposable subscription;
        private OverlayMotion transition;
        private ListBox list;
        private FrameworkElement priorFocus;
        private DeckThemesImport.PreparedPack prepared;
        private CancellationTokenSource catalogRequest;
        private CancellationTokenSource packRequest;
        private DeckThemesAudio.Page results;
        private int page = 1;
        private string query = "";
        private SoundPackOrder order;
        private Item selected;
        private bool installedOnly, catalogFailed, installing, playing, closing, closed, searching, confirming, replacingItems;
        // Feedback belongs to the selected pack and shows on its row; a notice is about the list and shows under the title.
        private string feedback, notice;

        internal SoundPackBrowser(Window owner, ContentControl host, InputRouter input, SoundBoard sounds, SettingsStore store,
            HintBar hints, MotionPublisher motion, Action<TimeSpan> followGlass, Action refreshChoices, Action restoreFocus,
            Func<string, string, string, string> enterText, Func<string, bool> confirmRemove)
        {
            this.owner = owner;
            this.host = host;
            this.input = input;
            this.sounds = sounds;
            this.store = store;
            this.hints = hints;
            this.motion = motion;
            this.followGlass = followGlass;
            this.refreshChoices = refreshChoices;
            this.restoreFocus = restoreFocus;
            this.enterText = enterText;
            this.confirmRemove = confirmRemove;
            Browse = new ActionCommand(() => ShowInstalled(false));
            Installed = new ActionCommand(() => ShowInstalled(true));
            Search = new ActionCommand(EditSearch);
            Clear = new ActionCommand(() => SetSearch(""));
            Sort = new ActionCommand(() => ChangeSort(1));
            RetryCatalog = new ActionCommand(() => _ = Load(page));
        }

        public ICommand Browse { get; }
        public ICommand Installed { get; }
        public ICommand Search { get; }
        public ICommand Clear { get; }
        public ICommand Sort { get; }
        public ICommand RetryCatalog { get; }
        public Item[] Items { get; private set; } = Array.Empty<Item>();
        public bool IsInstalled => installedOnly;
        public bool CanBrowse => !installedOnly && !installing;
        public bool CanShowInstalled => !installing;
        public Visibility ClearVisibility => Visible(!installedOnly && query.Length > 0);
        public Visibility CatalogVisibility => Visible(!installedOnly);
        public Visibility CatalogStatusVisibility => Visible(CatalogStatus.Length != 0);
        public Visibility RetryVisibility => Visible(!installedOnly && catalogFailed);
        private bool CanUse => selected != null && !installing && store.Current.SoundPack != selected.Id;
        private bool CanPreview => selected != null && !installing;
        private bool HasDownload => installedOnly && selected?.Local?.DownloadId != null;
        private bool CanRemove => HasDownload && !installing && !confirming;
        public string SearchText => query.Length == 0 ? Words.Say("NagiCoreTextSearch") : Words.Say("NagiCoreTextSoundPackSearch0", query);
        public string SortText => Words.Say("NagiCoreTextSort0", Words.Say(OrderKey));
        public string Subtitle
        {
            get
            {
                if (!string.IsNullOrEmpty(notice)) return Words.Say(notice);
                if (installedOnly) return Words.Count(Items.Length, "NagiCoreText0SoundPackInstalled", "NagiCoreText0SoundPacksInstalled");
                var parts = new List<string>();
                if (query.Length > 0) parts.Add(SearchText);
                parts.Add(Words.Say(OrderKey));
                parts.Add(Words.Say("NagiCoreTextSoundPackPage0", page));
                return string.Join(" · ", parts);
            }
        }
        public string CatalogStatus
        {
            get
            {
                if (!installedOnly && catalogRequest != null) return Words.Say("NagiCoreTextSoundPackLoading");
                if (!installedOnly && catalogFailed) return Words.Say("NagiCoreTextSoundPackCatalogFailed");
                return Items.Length == 0 ? Words.Say("NagiCoreTextSoundPackNoResults") : "";
            }
        }

        // Paging sits on the left of the footer, as in Edit images. Every key and label can be clicked as well as pressed.
        public Shortcut[] Paging
        {
            get
            {
                if (!CanBrowse) return Array.Empty<Shortcut>();
                if (page > 1 && results?.HasMore == true) return new[] { Key(PadButton.LT, "NagiCoreTextSoundPackPages", PadButton.RT) };
                if (page > 1) return new[] { Key(PadButton.LT, "NagiCoreTextPreviousPage") };
                if (results?.HasMore == true) return new[] { Key(PadButton.RT, "NagiCoreTextNextPage") };
                return Array.Empty<Shortcut>();
            }
        }

        public Shortcut[] Shortcuts => BuildShortcuts().ToArray();

        private IEnumerable<Shortcut> BuildShortcuts()
        {
            if (Keyboard.FocusedElement is Button button && button.IsEnabled && VisualTree.IsInside(host, button))
                yield return Key(PadButton.A, "NagiCoreTextSelect");
            else if (CanUse)
                yield return Key(PadButton.A, UseKey);
            // X searches, as in Library and the Store; Installed has no search, so X removes there.
            if (CanBrowse)
                yield return Key(PadButton.X, "NagiCoreTextSearch");
            else if (CanRemove)
                yield return Key(PadButton.X, "NagiCoreTextSoundPackRemove");
            if (CanPreview)
                yield return Key(PadButton.Y, packRequest != null ? "NagiCoreTextSoundPackStopPreview" : "NagiCoreTextSoundPackPreview");
            // The 820 px footer fits the Tabs hint only when no paging hint shares it; LB and RB switch tabs either way.
            if (CanShowInstalled && Paging.Length == 0)
                yield return Key(PadButton.LB, "NagiCoreTextTabs", PadButton.RB);
            yield return Key(PadButton.B, Working ? "NagiCoreTextCancel" : "NagiCoreTextClose");
        }

        private Shortcut Key(PadButton button, string label, PadButton second = PadButton.None) =>
            new Shortcut(ButtonLabels.For(button, hints.Style), Words.Say(label), Click(button),
                second == PadButton.None ? null : ButtonLabels.For(second, hints.Style), second == PadButton.None ? null : Click(second));

        private ICommand Click(PadButton button) => new ActionCommand(() =>
        {
            if (OwnsInput && !closing && !confirming) Act(button);
        });

        private string OrderKey => order == SoundPackOrder.Updated ? "NagiCoreTextSoundPackOrderUpdated" :
            order == SoundPackOrder.Name ? "NagiCoreTextSoundPackOrderName" : "NagiCoreTextSoundPackOrderDownloads";
        private string UseKey => feedback == "NagiCoreTextSoundPackInstallFailed" || feedback == "NagiCoreTextSoundPackSaveFailed" ? "NagiCoreTextRetry" :
            selected?.Local == null ? "NagiCoreTextSoundPackInstall" : "NagiCoreTextSoundPackUse";
        private bool OwnsInput => !closed && host.IsVisible && owner.IsActive;
        private bool Working => packRequest != null && !playing;

        internal void Show()
        {
            if (host.Visibility == Visibility.Visible || !host.IsLoaded) return;
            priorFocus = Keyboard.FocusedElement as FrameworkElement;
            host.Content = this;
            host.Visibility = Visibility.Visible;
            owner.Dispatcher.BeginInvoke(new Action(ShowContent), DispatcherPriority.Loaded);
        }

        private void ShowContent()
        {
            if (!host.IsLoaded || host.Content != this) return;
            host.ApplyTemplate();
            host.UpdateLayout();
            list = VisualTree.Named<ListBox>(host, "NagiSoundPackResults");
            var panel = VisualTree.Named<Border>(host, "NagiSoundPackDialog");
            var shade = VisualTree.Named<Border>(host, "NagiSoundPackShade");
            if (list == null || panel == null || shade == null)
            {
                NagiLog.Info("Sound packs: the theme has no sound pack dialog template");
                host.Content = null;
                host.Visibility = Visibility.Collapsed;
                restoreFocus();
                return;
            }

            list.SelectionChanged += SelectionChanged;
            owner.PreviewGotKeyboardFocus += KeepFocus;
            owner.Deactivated += StopOnDeactivate;
            host.GotKeyboardFocus += UpdateHints;
            host.Unloaded += HostUnloaded;
            hints.StyleChanged += UpdateHints;
            input.Forget();
            subscription = input.Listen(Handle, _ => OwnsInput);
            transition = new OverlayMotion(motion, host, Dismiss);
            var profile = motion.Profile;
            transition.Show(panel, y: 12, shade: shade, duration: profile.EditImages);
            if (profile.Slide) followGlass(profile.EditImages.TimeSpan);
            _ = Load(1);
        }

        private void KeepFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (OwnsInput && !searching && !confirming && !closing && e.NewFocus is DependencyObject focused && !VisualTree.IsInside(host, focused))
                e.Handled = true;
        }

        private void StopOnDeactivate(object sender, EventArgs e)
        {
            if (!installing) StopPackOperation();
        }

        private void UpdateHints(object sender, KeyboardFocusChangedEventArgs e) => UpdateHints();
        private void HostUnloaded(object sender, RoutedEventArgs e) => Dismiss();

        private void UpdateHints()
        {
            Notify(nameof(Shortcuts));
            Notify(nameof(Paging));
        }

        private void Back()
        {
            if (closing || closed) return;
            if (Working)
            {
                StopPackOperation();
                feedback = "NagiCoreTextSoundPackDownloadCancelled";
                Refresh();
                FocusSelected();
                return;
            }

            closing = true;
            StopCatalogRequest();
            StopPackOperation();
            var profile = motion.Profile;
            transition.Hide(profile.EditImagesExit);
            if (profile.Slide) followGlass(profile.EditImagesExit.TimeSpan);
        }

        private void Dismiss()
        {
            if (closed) return;
            closed = true;
            subscription?.Dispose();
            input.Forget();
            StopCatalogRequest();
            StopPackOperation();
            prepared?.Dispose();
            prepared = null;
            list.SelectionChanged -= SelectionChanged;
            owner.PreviewGotKeyboardFocus -= KeepFocus;
            owner.Deactivated -= StopOnDeactivate;
            host.GotKeyboardFocus -= UpdateHints;
            host.Unloaded -= HostUnloaded;
            hints.StyleChanged -= UpdateHints;
            host.Visibility = Visibility.Collapsed;
            host.Content = null;
            owner.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!owner.IsActive || !host.IsLoaded || host.Visibility != Visibility.Collapsed) return;
                if (priorFocus?.IsVisible == true) priorFocus.Focus();
                restoreFocus();
            }), DispatcherPriority.Input);
        }

        private bool Handle(NagiInput press)
        {
            if (!OwnsInput) return false;
            if (closing || confirming || press.Kind == InputKind.Release) return true;
            if (press.Kind == InputKind.Press && Act(press.Button)) return true;
            if (installing) return true;
            switch (press.Button)
            {
                case PadButton.Up: Move(FocusNavigationDirection.Up); break;
                case PadButton.Down: Move(FocusNavigationDirection.Down); break;
                case PadButton.Left: Move(FocusNavigationDirection.Left); break;
                case PadButton.Right: Move(FocusNavigationDirection.Right); break;
            }
            return true;
        }

        private bool Act(PadButton button)
        {
            switch (button)
            {
                case PadButton.A:
                    if (Keyboard.FocusedElement is Button focused && focused.IsEnabled && VisualTree.IsInside(host, focused))
                        focused.Command?.Execute(null);
                    else if (Keyboard.FocusedElement is ListBoxItem) _ = InstallOrUse();
                    return true;
                case PadButton.B: Back(); return true;
                case PadButton.X:
                    if (installedOnly) AskRemove();
                    else EditSearch();
                    return true;
                case PadButton.Y: _ = Audition(); return true;
                // LB and RB change tabs, so pages turn with LT and RT.
                case PadButton.LB: if (installedOnly) ShowInstalled(false); return true;
                case PadButton.RB: if (!installedOnly) ShowInstalled(true); return true;
                case PadButton.LT: StepPage(-1); return true;
                case PadButton.RT: StepPage(1); return true;
                default: return false;
            }
        }

        private void Move(FocusNavigationDirection direction)
        {
            if (!(Keyboard.FocusedElement is FrameworkElement focused) || !VisualTree.IsInside(host, focused)) return;
            if (focused is ListBoxItem)
            {
                if (direction == FocusNavigationDirection.Up || direction == FocusNavigationDirection.Down)
                {
                    var next = list.SelectedIndex + (direction == FocusNavigationDirection.Down ? 1 : -1);
                    if (next >= 0 && next < Items.Length)
                    {
                        list.SelectedIndex = next;
                        FocusSelected();
                        return;
                    }
                }
                // The list keeps directional focus inside itself, so its top edge leads back to the current tab here.
                if (direction == FocusNavigationDirection.Up)
                    VisualTree.Named<Button>(host, installedOnly ? "NagiSoundPackInstalled" : "NagiSoundPackCatalog")?.Focus();
                return;
            }

            if (focused.PredictFocus(direction) is DependencyObject target && VisualTree.IsInside(list, target)) FocusSelected();
            else focused.MoveFocus(new TraversalRequest(direction));
        }

        private void EditSearch()
        {
            if (!CanBrowse || searching || closing) return;
            searching = true;
            StopPackOperation();
            try
            {
                var answer = enterText(Words.Say("NagiCoreTextSoundPackSearchPrompt"), Words.Say("NagiCoreTextSearch"), query);
                if (answer != null) SetSearch(new string(answer.Trim().Take(120).ToArray()));
                else FocusSelected("NagiSoundPackSearch");
            }
            finally
            {
                searching = false;
                input.Forget();
            }
        }

        private void SetSearch(string value)
        {
            if (!CanBrowse) return;
            query = value;
            _ = Load(1);
        }

        private void ChangeSort(int direction)
        {
            if (!CanBrowse) return;
            order = (SoundPackOrder)(((int)order + direction + 3) % 3);
            _ = Load(1);
        }

        private void StepPage(int direction)
        {
            if (!CanBrowse || catalogRequest != null) return;
            if (direction < 0 && page > 1) _ = Load(page - 1);
            if (direction > 0 && results?.HasMore == true) _ = Load(page + 1);
        }

        private void ShowInstalled(bool installed)
        {
            if (installing) return;
            installedOnly = installed;
            if (!installed)
            {
                _ = Load(page);
                return;
            }

            StopCatalogRequest();
            StopPackOperation();
            feedback = notice = null;
            ReplaceItems(InstalledItems());
            FocusSelected("NagiSoundPackInstalled");
        }

        private IEnumerable<Item> InstalledItems() => sounds.Packs.Available.Select(pack => new Item(pack.Id, pack.Name, "", pack, null));

        private void AskRemove()
        {
            if (!CanRemove || closing || closed) return;
            var item = selected;
            var index = list.SelectedIndex;
            confirming = true;
            StopPackOperation();
            input.Forget();
            owner.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (closed) return;
                    var confirmed = confirmRemove(item.Name);
                    if (confirmed && !closed) RemoveDownload(item, index);
                }
                finally
                {
                    confirming = false;
                    input.Forget();
                    UpdateHints();
                    FocusSelected("NagiSoundPackInstalled");
                }
            }), DispatcherPriority.Input);
        }

        private void RemoveDownload(Item item, int index)
        {
            sounds.ClosePackFiles(item.Local);
            string outcome;
            try
            {
                DeckThemesImport.Uninstall(sounds.Packs.DownloadedFolder, item.Local.DownloadId.Value);
                outcome = Words.Say("NagiCoreTextSoundPackRemoved0", item.Name);
            }
            catch (Exception e) when (SoundPacks.IsFileError(e))
            {
                outcome = "NagiCoreTextSoundPackRemoveFailed";
                NagiLog.Error("Sound packs: could not remove " + item.Id, e);
            }
            refreshChoices();
            ReplaceItems(InstalledItems(), index);
            notice = outcome;
            Refresh();
        }

        private async Task Load(int number)
        {
            if (!CanBrowse || closing || closed) return;
            StopCatalogRequest();
            StopPackOperation();
            using (var request = new CancellationTokenSource())
            {
                catalogRequest = request;
                page = number;
                catalogFailed = false;
                results = null;
                feedback = notice = null;
                ReplaceItems(Array.Empty<Item>());
                FocusSelected("NagiSoundPackSearch");
                try
                {
                    var response = await service.Browse(query, order, page, request.Token);
                    if (catalogRequest != request) return;
                    results = response;
                }
                catch (Exception e) when (ServiceError(e))
                {
                    if (catalogRequest != request) return;
                    catalogFailed = true;
                    NagiLog.Error("Sound packs: could not load DeckThemes", e);
                }
                finally
                {
                    if (catalogRequest == request)
                    {
                        catalogRequest = null;
                        ReplaceItems(CatalogItems());
                        if (!searching && (!(Keyboard.FocusedElement is FrameworkElement focus) ||
                            ReferenceEquals(focus, VisualTree.Named<Button>(host, "NagiSoundPackSearch")) || !VisualTree.IsInside(host, focus)))
                            FocusSelected(catalogFailed ? "NagiSoundPackRetry" : "NagiSoundPackSearch");
                    }
                }
            }
        }

        private IEnumerable<Item> CatalogItems()
        {
            var online = results?.Packs ?? Array.Empty<DeckThemesPack>();
            if (!catalogFailed)
                online = DeckThemesAudio.Arrange(online, page, query.Length == 0 && order == SoundPackOrder.MostDownloaded);
            return online.Select(pack => new Item(pack.SoundPackId, pack.Name, pack.Author, sounds.Packs.Find(pack.SoundPackId), pack));
        }

        private void StopCatalogRequest()
        {
            var previous = catalogRequest;
            catalogRequest = null;
            previous?.Cancel();
        }

        private void ReplaceItems(IEnumerable<Item> items, int fallbackIndex = 0)
        {
            var previous = selected?.Id;
            replacingItems = true;
            Items = items.ToArray();
            selected = Items.FirstOrDefault(item => item.Id == previous) ??
                Items.ElementAtOrDefault(Math.Min(Math.Max(0, fallbackIndex), Items.Length - 1));
            Refresh();
            list.SelectedItem = selected;
            replacingItems = false;
        }

        private void SelectionChanged(object sender, SelectionChangedEventArgs args)
        {
            if (replacingItems || list.SelectedItem == selected || !(list.SelectedItem is Item next)) return;
            if (installing)
            {
                list.SelectedItem = selected;
                return;
            }
            StopPackOperation();
            selected = next;
            feedback = notice = null;
            Refresh();
        }

        private void FocusSelected(string otherwise = "NagiSoundPackSearch")
        {
            owner.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (closed || closing || searching || !owner.IsActive) return;
                if (selected != null)
                {
                    list.ScrollIntoView(selected);
                    list.UpdateLayout();
                    if (list.ItemContainerGenerator.ContainerFromItem(selected) is ListBoxItem item && item.Focus()) return;
                }
                VisualTree.Named<Button>(host, otherwise)?.Focus();
            }), DispatcherPriority.Input);
        }

        private async Task<DeckThemesImport.PreparedPack> Prepare(Item item, CancellationTokenSource request)
        {
            if (prepared?.Id == item.Id) return prepared;
            var zip = await service.Download(item.Online, request.Token);
            request.Token.ThrowIfCancellationRequested();
            feedback = installing ? "NagiCoreTextSoundPackPreparing" : "NagiCoreTextSoundPackPreparingPreview";
            Refresh();
            var next = await Task.Run(() => DeckThemesImport.Prepare(zip, sounds.Packs.DownloadedFolder, item.Online, request.Token), request.Token);
            if (packRequest != request)
            {
                next.Dispose();
                request.Token.ThrowIfCancellationRequested();
            }
            prepared?.Dispose();
            prepared = next;
            return next;
        }

        private async Task Audition()
        {
            if (!CanPreview || closing || closed) return;
            if (packRequest != null)
            {
                StopPackOperation();
                return;
            }
            var item = selected;
            using (var request = new CancellationTokenSource())
            {
                packRequest = request;
                feedback = "NagiCoreTextSoundPackPreparingPreview";
                Refresh();
                try
                {
                    var pack = item.Local ?? (await Prepare(item, request)).Read();
                    request.Token.ThrowIfCancellationRequested();
                    playing = true;
                    feedback = "NagiCoreTextSoundPackPlaying";
                    Refresh();
                    var heard = await sounds.Preview(pack, request.Token);
                    if (packRequest == request) feedback = heard ? null : "NagiCoreTextPreviewUnavailable";
                }
                catch (Exception e) when (ServiceError(e) || SoundPacks.IsFileError(e))
                {
                    if (packRequest != request) return;
                    feedback = "NagiCoreTextPreviewUnavailable";
                    NagiLog.Error("Sound packs: could not preview " + item.Id, e);
                }
                finally { FinishPackOperation(request); }
            }
        }

        private async Task InstallOrUse()
        {
            if (!CanUse || closing || closed) return;
            StopPackOperation();
            var item = selected;
            var profile = store.FilePath;
            using (var request = new CancellationTokenSource())
            {
                packRequest = request;
                installing = item.Local == null;
                feedback = installing ? "NagiCoreTextSoundPackInstalling" : null;
                if (installing) FocusSelected();
                Refresh();
                try
                {
                    if (installing)
                    {
                        var download = await Prepare(item, request);
                        request.Token.ThrowIfCancellationRequested();
                        download.Publish(request.Token);
                        download.Dispose();
                        prepared = null;
                        refreshChoices();
                        item.Local = sounds.Packs.Find(item.Id);
                        if (item.Local == null) throw new InvalidDataException("The installed pack is unreadable.");
                    }
                    if (store.FilePath == profile && store.Current.InterfaceSounds && !store.SaveSoundPack(item.Id))
                        feedback = "NagiCoreTextSoundPackSaveFailed";
                    else
                    {
                        feedback = null;
                        FocusSelected();
                    }
                }
                catch (Exception e) when (ServiceError(e) || SoundPacks.IsFileError(e))
                {
                    if (packRequest != request) return;
                    feedback = "NagiCoreTextSoundPackInstallFailed";
                    NagiLog.Error("Sound packs: could not install " + item.Id, e);
                }
                finally { FinishPackOperation(request); }
            }
        }

        private void StopPackOperation()
        {
            var previous = packRequest;
            if (previous == null) return;
            packRequest = null;
            previous.Cancel();
            sounds.StopPreview();
            installing = playing = false;
            feedback = null;
            if (!closed) Refresh();
        }

        private void FinishPackOperation(CancellationTokenSource request)
        {
            if (packRequest != request) return;
            packRequest = null;
            installing = playing = false;
            Refresh();
        }

        private void Refresh()
        {
            var activeId = sounds.Packs.Find(store.Current.SoundPack)?.Id ?? SoundPacks.DefaultId;
            var busy = installing || Working;
            foreach (var item in Items)
            {
                var mine = item == selected;
                item.Show(activeId, mine && feedback != null ? Words.Say(feedback) : null, mine && busy);
            }
            Notify("");
        }

        private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
        private static bool ServiceError(Exception e) => e is HttpRequestException || e is OperationCanceledException ||
            e is InvalidDataException || e is NotSupportedException;

        public sealed class Shortcut
        {
            internal Shortcut(string key, string label, ICommand command, string secondKey, ICommand secondCommand)
            {
                Key = key;
                Label = label;
                Command = command;
                SecondKey = secondKey;
                SecondCommand = secondCommand;
            }

            public string Key { get; }
            public string Label { get; }
            public ICommand Command { get; }
            public string SecondKey { get; }
            public ICommand SecondCommand { get; }
        }

        public sealed class Item : Observable
        {
            private string status, detail;
            private bool inUse, busy;

            internal Item(string id, string name, string author, SoundPacks.Pack local, DeckThemesPack online)
            {
                Id = id;
                Name = name;
                Author = author;
                Local = local;
                Online = online;
            }

            public string Id { get; }
            public string Name { get; }
            internal string Author { get; }
            internal SoundPacks.Pack Local { get; set; }
            internal DeckThemesPack Online { get; }
            public string Status => status;
            // The author, or what is happening to this pack while it downloads, plays or fails.
            public string Detail => detail;
            public bool IsInUse => inUse;
            public bool IsDownloaded => Local != null;
            public bool IsBusy => busy;

            internal void Show(string activeId, string note, bool working)
            {
                Set(ref inUse, Local != null && activeId == Id, nameof(IsInUse));
                Set(ref status, Words.Say(Local == null ? "NagiCoreTextSoundPackDownload" :
                    inUse ? "NagiCoreTextSoundPackInUse" : "NagiCoreTextSoundPackInstalled"), nameof(Status));
                Set(ref detail, note ?? Author ?? "", nameof(Detail));
                Set(ref busy, working, nameof(IsBusy));
                Notify(nameof(IsDownloaded));
            }
        }
    }
}
