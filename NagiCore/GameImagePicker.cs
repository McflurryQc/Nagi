using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    internal sealed class GameImagePicker
    {
        private const double GalleryFloor = 0.08;
        private const double GalleryTravel = 12;
        private readonly Window owner;
        private readonly Grid host;
        private readonly GameImageKind[] steps;
        private readonly InputRouter input;
        private readonly Game game;
        private readonly GameImageSave save;
        private readonly GameImageSource source;
        private readonly MotionPublisher motion;
        private readonly Action<TimeSpan> followGlass;
        private readonly Action restoreScreenFocus;
        // Run once the picker has closed, backed out of or applied: Game settings comes back over it.
        private readonly Action afterClose;
        private Action nextScreen;
        private readonly TextBlock heading = Text(34, "NagiInkBrush");
        private readonly TextBlock message = Text(20, "NagiMutedInkBrush");
        private readonly ItemsControl progress = new ItemsControl { Focusable = false, IsHitTestVisible = false };
        private readonly ContentControl body = new ContentControl { Focusable = false };
        private readonly TranslateTransform galleryShift = new TranslateTransform();
        private readonly StackPanel shortcuts = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false
        };
        private readonly StackPanel footer = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly StackPanel paging = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly Border surface = new Border();
        private readonly Border shade = new Border { IsHitTestVisible = false };
        private readonly TaskCompletionSource<bool> entrance = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Dictionary<GameImageKind, GameImageChoice> selected = new Dictionary<GameImageKind, GameImageChoice>();
        private readonly Dictionary<Tuple<GameImageKind, int>, GameImagePage> pages =
            new Dictionary<Tuple<GameImageKind, int>, GameImagePage>();
        private readonly int[] pageNumbers;
        private readonly Dictionary<GameImageKind, Task<GameImageChoice>> originals = new Dictionary<GameImageKind, Task<GameImageChoice>>();
        private TaskCompletionSource<bool> galleryExit;
        private CancellationTokenSource request;
        private IDisposable inputSubscription;
        private FrameworkElement previousFocus;
        private FrameworkElement overlay;
        private OverlayMotion transition;
        private int gameId;
        private int step;
        private bool saving;
        private bool closing;
        private bool closed;
        private bool editingFromReview;
        private bool changingGallery;
        private bool canGoToPreviousPage;
        private bool canGoToNextPage;

        internal GameImagePicker(Window owner, Grid host, InputRouter input, Game game, GameImageSave save, SteamGridDb web,
            string key, bool squareTiles, Action restoreScreenFocus, MotionPublisher motion, Action<TimeSpan> followGlass,
            Action afterClose = null)
        {
            this.afterClose = afterClose;
            this.owner = owner;
            this.host = host;
            this.input = input;
            this.game = game;
            this.save = save;
            this.restoreScreenFocus = restoreScreenFocus;
            this.motion = motion;
            this.followGlass = followGlass;
            var imageKinds = new List<GameImageKind> { GameImageKind.Cover, GameImageKind.Background, GameImageKind.Icon, GameImageKind.Logo };
            if (squareTiles) imageKinds.Insert(1, GameImageKind.Square);
            steps = imageKinds.ToArray();
            pageNumbers = new int[steps.Length];
            source = key == null ? null : new GameImageSource(web, key);
        }

        internal void ShowPicker(Action openSettings)
        {
            if (host.Visibility == Visibility.Visible || !host.IsLoaded) return;
            previousFocus = Keyboard.FocusedElement as FrameworkElement;
            overlay = Layout(openSettings);
            transition = new OverlayMotion(motion, overlay, FinishClose);
            input.Forget();
            inputSubscription = input.Listen(Handle, _ => IsActive);
            owner.PreviewGotKeyboardFocus += KeepFocusInPicker;
            host.Unloaded += HostUnloaded;
            host.Children.Add(overlay);
            if (source != null) _ = FindGame();
            var profile = motion.Profile;
            transition.Show(surface, y: 12, shade: shade, duration: profile.EditImages, shadeOpacity: 1,
                shown: () => entrance.TrySetResult(true));
            host.Visibility = Visibility.Visible;
            if (profile.Slide) followGlass(profile.EditImages.TimeSpan);
        }

        private bool IsActive => !closed && host.IsVisible && owner.IsActive;

        private void KeepFocusInPicker(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (IsActive && e.NewFocus is DependencyObject focused && !VisualTree.IsInside(host, focused))
                e.Handled = true;
        }

        private void HostUnloaded(object sender, RoutedEventArgs e) => Dismiss();

        private void Close()
        {
            if (saving || closing || closed) return;
            closing = true;
            CancelRequest();
            HoldGallery();
            entrance.TrySetResult(false);
            var profile = motion.Profile;
            // Game settings comes back over the page, so the shade stays for it.
            transition.Hide(profile.EditImagesExit, keepShade: afterClose != null);
            if (profile.Slide) followGlass(profile.EditImagesExit.TimeSpan);
        }

        private void FinishClose()
        {
            if (closed) return;
            if (nextScreen != null)
            {
                Dismiss();
                if (owner.IsActive) nextScreen();
                return;
            }
            // Before the shade goes, so the page stays dimmed until Game settings is back.
            if (owner.IsActive) afterClose?.Invoke();
            Dismiss();
            owner.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!owner.IsActive || host.Visibility != Visibility.Collapsed) return;
                // The screen keeps focus if Game settings cannot come back.
                if (previousFocus?.IsVisible != true || !previousFocus.Focus()) restoreScreenFocus();
            }), DispatcherPriority.Input);
        }

        private void Dismiss()
        {
            if (closed) return;
            closed = true;
            owner.PreviewGotKeyboardFocus -= KeepFocusInPicker;
            host.Unloaded -= HostUnloaded;
            host.Visibility = Visibility.Collapsed;
            host.Children.Remove(overlay);
            inputSubscription?.Dispose();
            input.Forget();
            CancelRequest();
            galleryExit?.TrySetResult(false);
            entrance.TrySetResult(false);
        }

        private FrameworkElement SetupPrompt(Action openSettings)
        {
            var title = Text(34, "NagiInkBrush", Words.Say("NagiCoreTextSetUpSteamGridDB"));
            title.FontWeight = FontWeights.ExtraBold;
            var detail = Text(20, "NagiMutedInkBrush", Words.Say("NagiCoreTextSteamGridDBSetupDescription"));
            detail.TextWrapping = TextWrapping.Wrap;
            detail.Margin = new Thickness(0, 12, 0, 24);
            footer.HorizontalAlignment = HorizontalAlignment.Right;
            footer.Margin = new Thickness(0, 0, -8, -6);
            AddAction(Words.Say("NagiCoreTextCancel"), Close, PadButton.B);
            FocusButton(AddAction(Words.Say("NagiCoreTextOpenSettings"), () =>
            {
                if (closing || closed) return;
                nextScreen = openSettings;
                Close();
            }));
            return new StackPanel
            {
                Width = 648, Margin = new Thickness(36, 32, 36, 32),
                Children = { title, detail, footer }
            };
        }

        private FrameworkElement PickerContent()
        {
            var panel = new DockPanel { Margin = new Thickness(28, 22, 28, 16) };
            var header = new StackPanel { Margin = new Thickness(2, 0, 2, 14) };
            var title = Text(20, "NagiMutedInkBrush", game.Name);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            heading.FontWeight = FontWeights.SemiBold;
            message.TextWrapping = TextWrapping.Wrap;
            progress.VerticalAlignment = VerticalAlignment.Center;
            progress.Margin = new Thickness(16, 0, 0, 0);
            progress.SetResourceReference(ItemsControl.ItemsPanelProperty, "NagiWizardStepsPanel");
            progress.SetResourceReference(ItemsControl.ItemTemplateProperty, "NagiWizardStepTemplate");
            var titleRow = new DockPanel();
            DockPanel.SetDock(progress, Dock.Right);
            titleRow.Children.Add(progress);
            titleRow.Children.Add(title);
            header.Children.Add(titleRow);
            header.Children.Add(heading);
            header.Children.Add(message);
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);
            var controls = new DockPanel { LastChildFill = false };
            DockPanel.SetDock(footer, Dock.Right);
            controls.Children.Add(footer);
            controls.Children.Add(paging);
            var bar = new Border { Child = controls, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 9, 0, 0), Margin = new Thickness(2, 14, 2, 0) };
            bar.SetResourceReference(Border.BorderBrushProperty, "NagiGlassBorderBrush");
            DockPanel.SetDock(bar, Dock.Bottom);
            panel.Children.Add(bar);
            body.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            body.VerticalContentAlignment = VerticalAlignment.Stretch;
            body.RenderTransform = galleryShift;
            panel.Children.Add(body);
            return panel;
        }

        private FrameworkElement Layout(Action openSettings)
        {
            var panel = source == null ? SetupPrompt(openSettings) : PickerContent();
            KeyboardNavigation.SetDirectionalNavigation(panel, KeyboardNavigationMode.Contained);
            KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
            surface.Child = panel;
            surface.SetResourceReference(FrameworkElement.StyleProperty, "NagiDialogGlassStyle");
            shade.SetResourceReference(Border.BackgroundProperty, DialogBackdrop.ShadeResource);
            var stage = new Grid { Width = 1920, Height = 1080 };
            surface.HorizontalAlignment = HorizontalAlignment.Center;
            surface.VerticalAlignment = VerticalAlignment.Center;
            stage.Children.Add(surface);
            shortcuts.SetResourceReference(FrameworkElement.MarginProperty, "NagiHintsMargin");
            shortcuts.SetResourceReference(UIElement.VisibilityProperty, "NagiFooterHintsVisibility");
            stage.Children.Add(shortcuts);
            return new Grid { Children = { shade, new Viewbox { Child = stage, Stretch = Stretch.Uniform } } };
        }

        private async Task FindGame()
        {
            var cancel = BeginRequest();
            ShowNotice(Words.Say("NagiCoreTextLookingForTheGameOnSteamGridDB"), null);
            try
            {
                var matches = await source.Find(game, cancel);
                // Keep the first panel steady while it enters. The lookup still runs during the animation.
                if (!await entrance.Task || cancel.IsCancellationRequested) return;
                if (matches.Length == 1)
                {
                    SelectGame(matches[0].Key);
                    return;
                }

                if (matches.Length == 0)
                {
                    ShowNotice(Words.Say("NagiCoreTextSteamGridDBHasNoMatchForThisGame"), null);
                    return;
                }

                Reset(Words.Say("NagiCoreTextChooseAGame"), Words.Say("NagiCoreTextSelectTheMatchingGameOnSteamGridDB"), 820, 520);
                var list = new StackPanel();
                Button first = null;
                foreach (var match in matches)
                {
                    var label = Text(21, null, match.Value);
                    label.TextTrimming = TextTrimming.CharacterEllipsis;
                    var button = ActionButton(label, () => SelectGame(match.Key), "NagiImagePickerMatchStyle");
                    AutomationProperties.SetName(button, match.Value);
                    button.HorizontalContentAlignment = HorizontalAlignment.Left;
                    list.Children.Add(button);
                    if (first == null) first = button;
                }
                body.Content = new ScrollViewer
                {
                    Content = list,
                    Focusable = false,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                };
                AddAction(Words.Say("NagiCoreTextCancel"), Close, PadButton.B);
                FocusButton(first);
            }
            catch (Exception e)
            {
                if (await entrance.Task && !cancel.IsCancellationRequested)
                    ShowNotice(RequestError(e), () => _ = FindGame());
            }
        }

        private void SelectGame(int id)
        {
            gameId = id;
            foreach (var kind in steps) Original(kind);
            _ = ShowStep(1);
        }

        private async Task ShowStep(int direction)
        {
            var cancel = BeginRequest();
            var leaving = LeaveGallery(direction);
            if (step == steps.Length)
            {
                if (!await leaving || cancel.IsCancellationRequested) return;
                ShowReview();
                EnterGallery(direction);
                return;
            }

            var kind = steps[step];
            var page = pageNumbers[step];
            var title = KindName(kind);
            var pageKey = Tuple.Create(kind, page);
            // Fetch while the old gallery is fading. A cached or quick result is present on the first incoming frame.
            string error = null;
            var lookup = pages.TryGetValue(pageKey, out var cached) ? Task.FromResult(cached)
                : LookupPage(kind, page, cancel, detail => error = detail);
            if (!await leaving || cancel.IsCancellationRequested) return;
            var incoming = BuildGallery(title, kind, cancel);
            var ready = lookup.IsCompleted;
            if (!ready) EnterGallery(direction);
            var result = await lookup;
            if (cancel.IsCancellationRequested) return;
            if (result != null && cached == null) pages[pageKey] = result;
            PublishChoices(incoming, kind, page, result, cancel, error, fadeNewTiles: !ready);
            if (ready) EnterGallery(direction);
        }

        private async Task<GameImagePage> LookupPage(GameImageKind kind, int page, CancellationToken cancel, Action<string> showError)
        {
            try
            {
                return await source.FindImages(gameId, kind, page, cancel);
            }
            catch (Exception e)
            {
                if (!cancel.IsCancellationRequested) showError(RequestError(e));
                return null;
            }
        }

        private UniformGrid BuildGallery(string title, GameImageKind kind, CancellationToken cancel)
        {
            ResetStep(title, Words.Say("NagiCoreTextLoadingImages"));
            var landscape = kind == GameImageKind.Background;
            var grid = new UniformGrid
            {
                Columns = landscape ? 2 : 4,
                Rows = landscape ? 3 : 2,
                Width = kind == GameImageKind.Cover ? 520 : kind == GameImageKind.Square ? 760 : 1060,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            body.Content = grid;
            AddAction(step == 0 && !editingFromReview ? Words.Say("NagiCoreTextCancel") : Words.Say("NagiCoreTextBack"), Back, PadButton.B);
            var currentLabel = Words.Say("NagiCoreTextCurrent");
            var current = ArtworkButton(kind, new GameImageChoice(), currentLabel, () => Choose(kind, null), out var currentPreview, out var caption);
            AutomationProperties.SetName(current, currentLabel);
            grid.Children.Add(current);
            _ = ShowOriginal(kind, current, currentPreview, caption, cancel);
            FocusButton(current);
            return grid;
        }

        private void PublishChoices(UniformGrid grid, GameImageKind kind, int page, GameImagePage result, CancellationToken cancel,
            string error, bool fadeNewTiles)
        {
            canGoToPreviousPage = page > 0;
            canGoToNextPage = result?.More == true;
            if (canGoToPreviousPage)
                paging.Children.Add(HintedActionButton(Words.Say("NagiCoreTextPreviousPage"), () => ChangePage(-1), PadButton.LB));
            if (canGoToNextPage)
                paging.Children.Add(HintedActionButton(Words.Say("NagiCoreTextNextPage"), () => ChangePage(1), PadButton.RB));

            if (result == null)
            {
                message.Text = error;
                AddAction(Words.Say("NagiCoreTextRetry"), () => _ = ShowStep(0));
                return;
            }

            message.Text = result.Choices.Length == 0 ? Words.Say("NagiCoreTextNoImagesOnThisPage") : "";
            selected.TryGetValue(kind, out var previous);
            Button chosen = null;
            foreach (var choice in result.Choices)
            {
                var isSelected = previous?.Url == choice.Url;
                var button = ArtworkButton(kind, choice, isSelected ? Words.Say("NagiCoreTextSelected") : null,
                    () => Choose(kind, choice), out var preview, out _);
                AutomationProperties.SetName(button, Words.Say("NagiCoreTextImage0", grid.Children.Count) + " " + choice.Size);
                grid.Children.Add(button);
                if (fadeNewTiles) FadePreview(button);
                if (isSelected) chosen = button;
                if (choice.Preview == null) _ = LoadPreview(kind, choice, preview, cancel);
            }

            if (chosen != null && (changingGallery || ((Button)grid.Children[0]).IsKeyboardFocused)) FocusButton(chosen);
        }

        private static Button ArtworkButton(GameImageKind kind, GameImageChoice choice, string badge,
            Action action, out ContentControl preview, out TextBlock caption)
        {
            preview = new ContentControl
            {
                Focusable = false,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Content = GalleryPreview(kind, choice.Preview, Words.Say("NagiCoreTextLoading"))
            };
            var art = new Grid();
            if (kind == GameImageKind.Cover || kind == GameImageKind.Square)
            {
                art.Height = 165;
                art.Width = kind == GameImageKind.Cover ? art.Height * 2 / 3 : art.Height;
            }
            art.Children.Add(preview);
            var card = new DockPanel();
            caption = Text(15, "NagiMutedInkBrush", choice.Size);
            caption.TextAlignment = TextAlignment.Center;
            caption.VerticalAlignment = VerticalAlignment.Center;
            caption.Margin = new Thickness(0, 4, 0, 0);
            caption.Height = 23;
            if (badge != null)
            {
                var label = Text(15, "NagiInkBrush", badge);
                label.FontWeight = FontWeights.SemiBold;
                var pill = new Border
                {
                    Child = label, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(7), IsHitTestVisible = false
                };
                pill.SetResourceReference(Border.StyleProperty, "NagiGlassStyle");
                pill.SetResourceReference(Border.CornerRadiusProperty, "NagiPillRadius");
                art.Children.Add(pill);
            }
            var frame = new Border { Child = art };
            if (kind == GameImageKind.Cover || kind == GameImageKind.Square)
            {
                frame.HorizontalAlignment = HorizontalAlignment.Center;
                frame.VerticalAlignment = VerticalAlignment.Center;
            }
            frame.SetResourceReference(Border.StyleProperty, "NagiImagePickerArtworkFocusStyle");
            DockPanel.SetDock(caption, Dock.Bottom);
            card.Children.Add(caption);
            card.Children.Add(frame);
            return ActionButton(card, action, "NagiImagePickerGalleryStyle");
        }

        private static FrameworkElement GalleryPreview(GameImageKind kind, ImageSource image, string fallback)
        {
            if (image == null) return PictureOrText(null, fallback);
            if (kind == GameImageKind.Background) return PictureOrText(image, fallback);
            if (kind == GameImageKind.Icon || kind == GameImageKind.Logo) return Mat(PictureOrText(image, fallback));
            var frame = new Border
            {
                Background = new ImageBrush(image) { Stretch = Stretch.Uniform }
            };
            frame.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadiusInner");
            return frame;
        }

        private async Task LoadPreview(GameImageKind kind, GameImageChoice choice, ContentControl target, CancellationToken cancel)
        {
            try
            {
                var preview = await source.Preview(choice, kind, cancel);
                if (cancel.IsCancellationRequested) return;
                choice.Preview = preview;
                target.Content = GalleryPreview(kind, preview, Words.Say("NagiCoreTextPreviewUnavailable"));
                FadePreview(target);
            }
            catch (Exception e)
            {
                if (cancel.IsCancellationRequested) return;
                NagiLog.Info("Edit images preview: " + e.GetType().Name);
                target.Content = PictureOrText(null, Words.Say("NagiCoreTextPreviewUnavailable"));
            }
        }

        private Task<bool> LeaveGallery(int direction)
        {
            changingGallery = true;
            body.IsHitTestVisible = footer.IsHitTestVisible = paging.IsHitTestVisible = false;
            if (galleryExit != null) return galleryExit.Task;
            if (body.Content == null) return Task.FromResult(true);

            var exit = galleryExit = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var profile = motion.Profile;
            var opacity = body.Opacity;
            var progress = Math.Max(0, (opacity - GalleryFloor) / (1 - GalleryFloor));
            var duration = new Duration(TimeSpan.FromTicks((long)(profile.EditImagesStepExit.TimeSpan.Ticks * progress)));
            var fade = motion.Tween(opacity, GalleryFloor, duration, leaving: true);
            fade.FillBehavior = FillBehavior.HoldEnd;
            fade.Completed += (sender, args) =>
            {
                if (galleryExit == exit) galleryExit = null;
                exit.TrySetResult(true);
            };
            MotionPublisher.Start(body, UIElement.OpacityProperty, fade);
            var slide = motion.Tween(galleryShift.X, profile.Slide ? -direction * GalleryTravel / 2 : 0, duration, leaving: true);
            slide.FillBehavior = FillBehavior.HoldEnd;
            MotionPublisher.Start(galleryShift, TranslateTransform.XProperty, slide);
            return exit.Task;
        }

        private void EnterGallery(int direction)
        {
            changingGallery = false;
            body.IsHitTestVisible = footer.IsHitTestVisible = paging.IsHitTestVisible = true;
            var profile = motion.Profile;
            var shift = profile.Slide ? direction * GalleryTravel : 0;
            MotionPublisher.Start(body, UIElement.OpacityProperty, motion.Tween(GalleryFloor, 1, profile.EditImagesStep));
            MotionPublisher.Start(galleryShift, TranslateTransform.XProperty, motion.Tween(shift, 0, profile.EditImagesStep));
        }

        private void HoldGallery()
        {
            MotionPublisher.Hold(body, UIElement.OpacityProperty, body.Opacity);
            MotionPublisher.Hold(galleryShift, TranslateTransform.XProperty, galleryShift.X);
            galleryExit?.TrySetResult(false);
            galleryExit = null;
        }

        private void FadePreview(FrameworkElement target) =>
            motion.Reveal(target, opacity: 0.40, duration: motion.Profile.EditImagesStep);

        private async Task ShowOriginal(GameImageKind kind, Button button, ContentControl target, TextBlock caption, CancellationToken cancel)
        {
            var image = await Original(kind);
            if (cancel.IsCancellationRequested) return;
            caption.Text = image.Size;
            AutomationProperties.SetName(button, Words.Say("NagiCoreTextCurrent") + " " + image.Size);
            var loading = target.IsVisible;
            target.Content = GalleryPreview(kind, image.Preview, Words.Say("NagiCoreTextNoCurrentImage"));
            if (loading) FadePreview(target);
        }

        private void ChangePage(int delta)
        {
            if (changingGallery || saving || closing || !(delta < 0 ? canGoToPreviousPage : canGoToNextPage)) return;
            pageNumbers[step] += delta;
            _ = ShowStep(delta);
        }

        private void Choose(GameImageKind kind, GameImageChoice choice)
        {
            if (changingGallery) return;
            if (choice == null) selected.Remove(kind);
            else selected[kind] = choice;
            step = editingFromReview ? steps.Length : step + 1;
            editingFromReview = false;
            _ = ShowStep(1);
        }

        private void ShowReview(string error = null)
        {
            Reset(Words.Say("NagiCoreTextReviewImages"), error ?? "", 1160, 655, reserveMessage: true);
            ShowProgress();
            var hasChanges = selected.Count > 0;
            if (!hasChanges)
            {
                var status = Text(20, "NagiMutedInkBrush", Words.Say("NagiCoreTextNoImageChanges"));
                status.VerticalAlignment = VerticalAlignment.Center;
                status.Margin = new Thickness(8, 0, 0, 0);
                paging.Children.Add(status);
            }
            var grid = new UniformGrid { Columns = steps.Length, Rows = 1, MaxHeight = 340 };
            var cancel = request?.Token ?? CancellationToken.None;
            body.Content = grid;
            for (var index = 0; index < steps.Length; index++)
            {
                var target = index;
                var kind = steps[index];
                selected.TryGetValue(kind, out var choice);
                var card = new DockPanel();
                var title = Text(21, "NagiInkBrush", KindName(kind));
                title.Margin = new Thickness(8, 7, 8, 4);
                var subtitle = Text(17, "NagiMutedInkBrush", choice == null ? Words.Say("NagiCoreTextCurrent") : Words.Say("NagiCoreTextReplaceImage"));
                subtitle.Margin = new Thickness(8, 4, 8, 8);
                DockPanel.SetDock(title, Dock.Top);
                DockPanel.SetDock(subtitle, Dock.Bottom);
                card.Children.Add(title);
                card.Children.Add(subtitle);
                var artwork = new ContentControl { Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    VerticalContentAlignment = VerticalAlignment.Stretch };
                card.Children.Add(artwork);
                if (choice == null) _ = ShowReviewOriginal(kind, artwork, cancel);
                else artwork.Content = PictureOrText(choice.Preview, Words.Say("NagiCoreTextPreviewUnavailable"));
                grid.Children.Add(ActionButton(card, () =>
                {
                    step = target;
                    editingFromReview = true;
                    _ = ShowStep(-1);
                }, "NagiImagePickerArtStyle"));
            }

            AddAction(Words.Say("NagiCoreTextBack"), Back, PadButton.B);
            AddAction(Words.Say("NagiCoreTextCancel"), Close);
            var done = hasChanges ? AddAction(Words.Say("NagiCoreTextApply"), () => _ = Apply()) : AddAction(Words.Say("NagiCoreTextClose"), Close);
            FocusButton(done);
        }

        private async Task ShowReviewOriginal(GameImageKind kind, ContentControl artwork, CancellationToken cancel)
        {
            artwork.Content = PictureOrText(null, Words.Say("NagiCoreTextLoading"));
            var image = await Original(kind);
            if (closing || closed || cancel.IsCancellationRequested) return;
            artwork.Content = PictureOrText(image.Preview, Words.Say("NagiCoreTextNoCurrentImage"));
            if (artwork.IsVisible) FadePreview(artwork);
        }

        private async Task Apply()
        {
            CancelRequest();
            saving = true;
            Reset(Words.Say("NagiCoreTextReviewImages"), Words.Say("NagiCoreTextApplyingImages"));
            try
            {
                await save.Apply(game.Id, selected, source);
                saving = false;
                Close();
            }
            catch (Exception e)
            {
                saving = false;
                NagiLog.Info("Edit images apply: " + e.GetType().Name);
                if (!closed) ShowReview(Words.Say("NagiCoreTextTheImagesCouldNotBeAppliedTryAgain"));
            }
        }

        private void Back()
        {
            if (saving) return;
            if (editingFromReview)
            {
                editingFromReview = false;
                step = steps.Length;
                _ = ShowStep(1);
            }
            else if (step == 0) Close();
            else
            {
                step--;
                _ = ShowStep(-1);
            }
        }

        private bool Handle(NagiInput press)
        {
            if (!IsActive) return false;
            if (press.Kind == InputKind.Release || saving || closing) return true;
            if (!changingGallery && press.Button == PadButton.A && press.Kind == InputKind.Press &&
                Keyboard.FocusedElement is Button button && VisualTree.IsInside(host, button) && button.Command?.CanExecute(null) == true)
                button.Command.Execute(null);
            else if (press.Button == PadButton.B && press.Kind == InputKind.Press) Back();
            else if (changingGallery) return true;
            else if (press.Button == PadButton.LB && press.Kind == InputKind.Press) ChangePage(-1);
            else if (press.Button == PadButton.RB && press.Kind == InputKind.Press) ChangePage(1);
            else if (press.Button == PadButton.Up) Move(FocusNavigationDirection.Up);
            else if (press.Button == PadButton.Down) Move(FocusNavigationDirection.Down);
            else if (press.Button == PadButton.Left) Move(FocusNavigationDirection.Left);
            else if (press.Button == PadButton.Right) Move(FocusNavigationDirection.Right);
            return true;
        }

        private void Move(FocusNavigationDirection direction)
        {
            if (Keyboard.FocusedElement is FrameworkElement focused && VisualTree.IsInside(host, focused))
                focused.MoveFocus(new TraversalRequest(direction));
        }

        private void ShowNotice(string text, Action retry)
        {
            Reset(Words.Say("NagiCoreTextEditImages"), text);
            var close = AddAction(Words.Say("NagiCoreTextClose"), Close, PadButton.B);
            FocusButton(retry == null ? close : AddAction(Words.Say("NagiCoreTextRetry"), retry));
        }

        private void Reset(string title, string detail, double width = 760, double height = 275, bool reserveMessage = false)
        {
            surface.Width = width;
            surface.Height = height;
            heading.Text = title;
            message.Text = detail;
            message.MinHeight = reserveMessage ? 26 : 0;
            message.Visibility = reserveMessage || !string.IsNullOrEmpty(detail) ? Visibility.Visible : Visibility.Collapsed;
            progress.Visibility = Visibility.Collapsed;
            canGoToPreviousPage = canGoToNextPage = false;
            body.Content = null;
            footer.Children.Clear();
            paging.Children.Clear();
            shortcuts.Children.Clear();
        }

        private void ResetStep(string title, string detail)
        {
            Reset(title, detail, 1160, 655, reserveMessage: true);
            ShowProgress();
        }

        private void ShowProgress()
        {
            var count = steps.Length + 1; // The last dot is Review.
            progress.ItemsSource = Enumerable.Range(0, count).Select(index => index == step).ToArray();
            AutomationProperties.SetName(progress, Words.Say("NagiCoreTextStep0Of1", step + 1, count));
            progress.Visibility = Visibility.Visible;
        }

        private CancellationToken BeginRequest()
        {
            CancelRequest();
            request = new CancellationTokenSource();
            return request.Token;
        }

        private void CancelRequest()
        {
            if (request == null) return;
            request.Cancel();
            request.Dispose();
            request = null;
        }

        private void FocusButton(Button button) => owner.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!closed && !closing && button?.IsVisible == true) button.Focus();
        }), DispatcherPriority.Input);

        private Button AddAction(string label, Action action, PadButton shortcut = PadButton.None)
        {
            var button = HintedActionButton(label, action, shortcut);
            footer.Children.Add(button);
            return button;
        }

        private Button HintedActionButton(string label, Action action, PadButton shortcut)
        {
            if (shortcuts.Children.Count == 0) AddShortcut(PadButton.A, Words.Say("NagiCoreTextSelect"));
            if (shortcut != PadButton.None) AddShortcut(shortcut, label);
            var button = ActionButton(label, action, "NagiDialogButtonStyle");
            button.Margin = new Thickness(8, 6, 8, 6);
            return button;
        }

        private void AddShortcut(PadButton key, string label)
        {
            var cap = new ContentControl { Margin = new Thickness(32, 0, 12, 0), Focusable = false };
            cap.SetResourceReference(FrameworkElement.StyleProperty, "NagiKeyCapStyle");
            cap.SetResourceReference(ContentControl.ContentProperty, "NagiKey" + key);
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            text.SetResourceReference(FrameworkElement.StyleProperty, "NagiLabelText");
            text.SetResourceReference(TextBlock.ForegroundProperty, "NagiMutedInkBrush");
            shortcuts.Children.Add(cap);
            shortcuts.Children.Add(text);
        }

        private static Button ActionButton(object content, Action action, string style)
        {
            var button = new Button
            {
                Content = content,
                Command = new ActionCommand(action)
            };
            button.SetResourceReference(FrameworkElement.StyleProperty, style);
            return button;
        }

        private static TextBlock Text(double size, string brush, string value = "")
        {
            var block = new TextBlock { FontSize = size, Text = value };
            block.SetResourceReference(TextBlock.FontFamilyProperty, "NagiFont");
            if (brush != null) block.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return block;
        }

        private static FrameworkElement PictureOrText(ImageSource image, string fallback) => image == null
            ? (FrameworkElement)new TextBlock { Text = fallback, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }
            : new Image { Source = image, Stretch = Stretch.Uniform, Focusable = false };

        private Task<GameImageChoice> Original(GameImageKind kind)
        {
            if (originals.TryGetValue(kind, out var picture)) return picture;
            var path = save.CurrentPath(game, kind);
            picture = Task.Run(() => DecodeOriginal(path, kind));
            originals.Add(kind, picture);
            return picture;
        }

        private static GameImageChoice DecodeOriginal(string path, GameImageKind kind)
        {
            var picture = new GameImageChoice { Preview = ArtLoader.Decode(path, kind == GameImageKind.Background ? 768 : 400), Size = "" };
            if (picture.Preview == null) return picture;
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var frame = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                    picture.Size = GameImageSource.Resolution(frame.PixelWidth, frame.PixelHeight);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException ||
                e is NotSupportedException || e is InvalidOperationException || e is ArgumentException)
            {
                NagiLog.Info("Edit images: could not read the current image size (" + e.GetType().Name + ")");
            }
            return picture;
        }

        private static Grid Mat(FrameworkElement artwork)
        {
            var mat = new Grid();
            mat.SetResourceReference(Panel.BackgroundProperty, "NagiBackgroundBrush");
            var tint = new Border { Opacity = 0.38 };
            tint.SetResourceReference(Border.BackgroundProperty, "NagiInkBrush");
            mat.Children.Add(tint);
            mat.Children.Add(artwork);
            return mat;
        }

        private static string KindName(GameImageKind kind)
        {
            switch (kind)
            {
                case GameImageKind.Cover: return Words.Say("NagiCoreTextCover");
                case GameImageKind.Square: return Words.Say("NagiCoreTextSquareCover");
                case GameImageKind.Background: return Words.Say("NagiCoreTextBackground");
                case GameImageKind.Icon: return Words.Say("NagiCoreTextIcon");
                default: return Words.Say("NagiCoreTextLogo");
            }
        }

        private static string RequestError(Exception e)
        {
            NagiLog.Info("Edit images request: " + e.GetType().Name);
            if (e is ArtworkRequestFailed failure && (failure.Status == 401 || failure.Status == 403))
                return Words.Say("NagiCoreTextKeyNotAccepted");
            return Words.Say("NagiCoreTextSteamGridDBCouldNotBeReached");
        }
    }
}
