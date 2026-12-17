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
        private string feedback;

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
            Previous = new ActionCommand(() => StepPage(-1));
            Next = new ActionCommand(() => StepPage(1));
            CloseOrCancel = new ActionCommand(Back);
            RetryCatalog = new ActionCommand(() => _ = Load(page));
            Preview = new ActionCommand(() => _ = Audition());
            Use = new ActionCommand(() => _ = InstallOrUse());
            Remove = new ActionCommand(AskRemove);
        }

        public ICommand Browse { get; }
        public ICommand Installed { get; }
        public ICommand Search { get; }
        public ICommand Clear { get; }
        public ICommand Sort { get; }
        public ICommand Previous { get; }
        public ICommand Next { get; }
        public ICommand CloseOrCancel { get; }
        public ICommand RetryCatalog { get; }
        public ICommand Preview { get; }
        public ICommand Use { get; }
        public ICommand Remove { get; }
        public Item[] Items { get; private set; } = Array.Empty<Item>();
        public bool IsInstalled => installedOnly;
        public bool CanBrowse => !installedOnly && !installing;
        public bool CanShowInstalled => !installing;
        public Visibility ClearVisibility => Visible(!installedOnly && query.Length > 0);
        public Visibility CatalogVisibility => Visible(!installedOnly);
        public Visibility PagingVisibility => Visible(!installedOnly && results != null && (page > 1 || results.HasMore));
        public Visibility CatalogStatusVisibility => Visible(CatalogStatus.Length != 0);
        public Visibility RetryVisibility => Visible(!installedOnly && catalogFailed);
        public Visibility PreviousVisibility => Visible(!installedOnly && page > 1);
        public Visibility NextVisibility => Visible(!installedOnly && results?.HasMore == true);
        public Visibility DetailsVisibility => Visible(selected != null);
        public Visibility UseVisibility => Visible(selected != null && store.Current.SoundPack != selected.Id);
        public Visibility RemoveVisibility => Visible(HasDownload);
        public Visibility FeedbackVisibility => Visible(!string.IsNullOrEmpty(feedback));
        public Visibility ProgressVisibility => Visible(installing || (packRequest != null && !playing));
        public bool CanUse => selected != null && !installing && store.Current.SoundPack != selected.Id;
        public bool CanPreview => selected != null && !installing;
        private bool HasDownload => installedOnly && selected?.Local?.DownloadId != null;
        private bool CanRemove => HasDownload && !installing && !confirming;
        public string SearchText => query.Length == 0 ? Words.Say("NagiCoreTextSearch") : Words.Say("NagiCoreTextSoundPackSearch0", query);
        public string SortText => Words.Say("NagiCoreTextSort0", Words.Say(OrderKey));
        public string PageText => Words.Say("NagiCoreTextSoundPackPage0", page);
        public string CatalogStatus
        {
            get
            {
                if (!installedOnly && catalogRequest != null) return Words.Say("NagiCoreTextSoundPackLoading");
                if (!installedOnly && catalogFailed) return Words.Say("NagiCoreTextSoundPackCatalogFailed");
                return Items.Length == 0 ? Words.Say("NagiCoreTextSoundPackNoResults") : "";
            }
        }
        public string DetailName => selected?.Name;
        public string DetailAuthor => string.IsNullOrWhiteSpace(selected?.Author) ? "" : Words.Say("NagiCoreTextSoundPackBy", selected.Author);
        public string DetailStatus => selected?.Status;
        public string Feedback => Words.Say(feedback);
        public string UseText => Words.Say(UseKey);
        public string PreviewText => Words.Say(packRequest != null && !installing ? "NagiCoreTextSoundPackStopPreview" : "NagiCoreTextSoundPackPreview");
        public string CloseText => Words.Say(Working ? "NagiCoreTextCancel" : "NagiCoreTextClose");

        private IEnumerable<Hint> BuildPrompts()
        {
            if (Keyboard.FocusedElement is Button button && button.IsEnabled && VisualTree.IsInside(host, button))
                yield return new Hint(ButtonLabels.For(PadButton.A, hints.Style), "NagiCoreTextSelect");
            else if (CanUse)
                yield return new Hint(ButtonLabels.For(PadButton.A, hints.Style), UseKey);
            if (CanPreview)
                yield return new Hint(ButtonLabels.For(PadButton.X, hints.Style),
                    packRequest != null ? "NagiCoreTextSoundPackStopPreview" : "NagiCoreTextSoundPackPreview");
            if (CanBrowse)
            {
                yield return new Hint(ButtonLabels.For(PadButton.Y, hints.Style), "NagiCoreTextSearch");
                if (page > 1 && results?.HasMore == true)
                    yield return new Hint(ButtonLabels.For(PadButton.LB, hints.Style), "NagiCoreTextSoundPackPages", ButtonLabels.For(PadButton.RB, hints.Style));
                else if (page > 1)
                    yield return new Hint(ButtonLabels.For(PadButton.LB, hints.Style), "NagiCoreTextPreviousPage");
                else if (results?.HasMore == true)
                    yield return new Hint(ButtonLabels.For(PadButton.RB, hints.Style), "NagiCoreTextNextPage");
            }
            else if (CanRemove)
                yield return new Hint(ButtonLabels.For(PadButton.Y, hints.Style), "NagiCoreTextSoundPackRemove");
            yield return new Hint(ButtonLabels.For(PadButton.B, hints.Style), Working ? "NagiCoreTextCancel" : "NagiCoreTextBack");
        }

        public Hint[] Prompts => BuildPrompts().ToArray();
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
        private void UpdateHints() => Notify(nameof(Prompts));
        private void HostUnloaded(object sender, RoutedEventArgs e) => Dismiss();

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
            if (press.Kind == InputKind.Press)
            {
                switch (press.Button)
                {
                    case PadButton.A:
                        if (Keyboard.FocusedElement is Button button && button.IsEnabled && VisualTree.IsInside(host, button))
                            button.Command?.Execute(null);
                        else if (Keyboard.FocusedElement is ListBoxItem) _ = InstallOrUse();
                        return true;
                    case PadButton.B: Back(); return true;
                    case PadButton.X: _ = Audition(); return true;
                    case PadButton.Y:
                        if (installedOnly) AskRemove();
                        else EditSearch();
                        return true;
                    case PadButton.LB: StepPage(-1); return true;
                    case PadButton.RB: StepPage(1); return true;
                }
            }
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
                // The list keeps directional focus inside itself, so its edges lead to the neighbouring controls here.
                ListExit(direction)?.Focus();
                return;
            }

            if (focused.PredictFocus(direction) is DependencyObject target && VisualTree.IsInside(list, target)) FocusSelected();
            else focused.MoveFocus(new TraversalRequest(direction));
        }

        private Button ListExit(FocusNavigationDirection direction)
        {
            switch (direction)
            {
                case FocusNavigationDirection.Up: return Available(installedOnly ? "NagiSoundPackInstalled" : "NagiSoundPackCatalog");
                case FocusNavigationDirection.Right: return Available("NagiSoundPackUse", "NagiSoundPackPreview");
                case FocusNavigationDirection.Down: return Available("NagiSoundPackPrevious", "NagiSoundPackNext", "NagiSoundPackClose");
                default: return null;
            }
        }

        private Button Available(params string[] names) => names.Select(name => VisualTree.Named<Button>(host, name))
            .FirstOrDefault(button => button != null && button.IsVisible && button.IsEnabled);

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
            feedback = null;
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
            try
            {
                DeckThemesImport.Uninstall(sounds.Packs.DownloadedFolder, item.Local.DownloadId.Value);
                feedback = Words.Say("NagiCoreTextSoundPackRemoved0", item.Name);
            }
            catch (Exception e) when (SoundPacks.IsFileError(e))
            {
                feedback = "NagiCoreTextSoundPackRemoveFailed";
                NagiLog.Error("Sound packs: could not remove " + item.Id, e);
            }
            refreshChoices();
            ReplaceItems(InstalledItems(), index);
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
                feedback = null;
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
            feedback = null;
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
            foreach (var item in Items) item.SetStatus(activeId);
            Notify("");
        }

        private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
        private static bool ServiceError(Exception e) => e is HttpRequestException || e is OperationCanceledException ||
            e is InvalidDataException || e is NotSupportedException;

        public sealed class Item : Observable
        {
            private string status;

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

            internal void SetStatus(string activeId) => Set(ref status, Words.Say(Local == null ? "NagiCoreTextSoundPackDownload" :
                activeId == Id ? "NagiCoreTextSoundPackInUse" : "NagiCoreTextSoundPackInstalled"), nameof(Status));
        }
    }
}
