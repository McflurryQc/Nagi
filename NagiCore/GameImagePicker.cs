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
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    internal sealed class GameImagePicker
    {
        private readonly Window owner;
        private readonly Grid host;
        private readonly GameImageKind[] steps;
        private readonly InputRouter input;
        private readonly Game game;
        private readonly GameImageSave save;
        private readonly GameImageSource source;
        private readonly Action restoreScreenFocus;
        private readonly TextBlock heading = Text(34, "NagiInkBrush");
        private readonly TextBlock message = Text(20, "NagiMutedInkBrush");
        private readonly TextBlock progress = Text(18, "NagiMutedInkBrush");
        private readonly ContentControl body = new ContentControl { Focusable = false };
        private readonly StackPanel footer = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly StackPanel paging = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly Border surface = new Border { Tag = GlassSurfaces.ModalTag };
        private readonly Dictionary<GameImageKind, GameImageChoice> selected = new Dictionary<GameImageKind, GameImageChoice>();
        private readonly Dictionary<Tuple<GameImageKind, int>, GameImagePage> pages =
            new Dictionary<Tuple<GameImageKind, int>, GameImagePage>();
        private readonly int[] pageNumbers;
        private readonly Dictionary<GameImageKind, GameImageChoice> originals = new Dictionary<GameImageKind, GameImageChoice>();
        private CancellationTokenSource request;
        private IDisposable inputSubscription;
        private FrameworkElement previousFocus;
        private FrameworkElement overlay;
        private int gameId;
        private int step;
        private bool saving;
        private bool closed;
        private bool editingFromReview;

        internal GameImagePicker(Window owner, Grid host, InputRouter input, Game game, GameImageSave save, SteamGridDb web,
            string key, bool squareTiles, Action restoreScreenFocus)
        {
            this.owner = owner;
            this.host = host;
            this.input = input;
            this.game = game;
            this.save = save;
            this.restoreScreenFocus = restoreScreenFocus;
            var imageKinds = new List<GameImageKind> { GameImageKind.Cover, GameImageKind.Background, GameImageKind.Icon, GameImageKind.Logo };
            if (squareTiles) imageKinds.Insert(1, GameImageKind.Square);
            steps = imageKinds.ToArray();
            pageNumbers = new int[steps.Length];
            source = key == null ? null : new GameImageSource(web, key);
        }

        internal void ShowPicker()
        {
            if (host.Visibility == Visibility.Visible || !host.IsLoaded) return;
            previousFocus = Keyboard.FocusedElement as FrameworkElement;
            overlay = Layout();
            input.Forget();
            inputSubscription = input.Listen(Handle, _ => IsActive);
            owner.PreviewGotKeyboardFocus += KeepFocusInPicker;
            host.Unloaded += HostUnloaded;
            host.Children.Add(overlay);
            host.Visibility = Visibility.Visible;
            if (source == null)
                ShowNotice(Words.Say("NagiCoreTextAddASteamGridDBKeyInNagiSettingsUnderGames"), null);
            else
                _ = FindGame();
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
            if (saving || closed) return;
            Dismiss();
            owner.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!owner.IsActive || host.Visibility != Visibility.Collapsed) return;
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
            CancelRequest();
        }

        private FrameworkElement Layout()
        {
            var panel = new DockPanel { Margin = new Thickness(28, 22, 28, 16) };
            var header = new StackPanel { Margin = new Thickness(2, 0, 2, 14) };
            var title = Text(20, "NagiMutedInkBrush", game.Name);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            heading.FontWeight = FontWeights.SemiBold;
            message.TextWrapping = TextWrapping.Wrap;
            progress.VerticalAlignment = VerticalAlignment.Center;
            progress.Margin = new Thickness(16, 0, 0, 0);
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
            panel.Children.Add(body);
            KeyboardNavigation.SetDirectionalNavigation(panel, KeyboardNavigationMode.Contained);
            KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
            surface.Child = panel;
            surface.SetResourceReference(FrameworkElement.StyleProperty, "NagiGlassStyle");
            surface.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
            var scrim = new Grid();
            scrim.SetResourceReference(Panel.BackgroundProperty, "NagiScrimSoftBrush");
            var stage = new Grid { Width = 1920, Height = 1080 };
            surface.HorizontalAlignment = HorizontalAlignment.Center;
            surface.VerticalAlignment = VerticalAlignment.Center;
            stage.Children.Add(surface);
            scrim.Children.Add(new Viewbox { Child = stage, Stretch = Stretch.Uniform });
            return scrim;
        }

        private async Task FindGame()
        {
            var cancel = BeginRequest();
            ShowNotice(Words.Say("NagiCoreTextLookingForTheGameOnSteamGridDB"), null);
            try
            {
                var matches = await source.Find(game, cancel);
                if (cancel.IsCancellationRequested) return;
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
                AddAction(Words.Say("NagiCoreTextCancel"), Close);
                FocusButton(first);
            }
            catch (Exception e)
            {
                if (!cancel.IsCancellationRequested) ShowNotice(RequestError(e), () => _ = FindGame());
            }
        }

        private void SelectGame(int id)
        {
            gameId = id;
            _ = ShowStep();
        }

        private async Task ShowStep()
        {
            var cancel = BeginRequest();
            if (step == steps.Length)
            {
                ShowReview();
                return;
            }

            var kind = steps[step];
            var page = pageNumbers[step];
            var title = KindName(kind);
            var pageKey = Tuple.Create(kind, page);
            if (pages.TryGetValue(pageKey, out var cached))
            {
                RenderChoices(title, kind, page, cached, cancel);
                return;
            }

            RenderChoices(title, kind, page, new GameImagePage(Array.Empty<GameImageChoice>(), false), cancel, Words.Say("NagiCoreTextLoadingImages"));
            try
            {
                var result = await source.FindImages(gameId, kind, page, cancel);
                if (cancel.IsCancellationRequested) return;
                pages[pageKey] = result;
                RenderChoices(title, kind, page, result, cancel);
            }
            catch (Exception e)
            {
                if (cancel.IsCancellationRequested) return;
                RenderChoices(title, kind, page, new GameImagePage(Array.Empty<GameImageChoice>(), false), cancel, RequestError(e), failed: true);
            }
        }

        private void RenderChoices(string title, GameImageKind kind, int page, GameImagePage result, CancellationToken cancel,
            string status = null, bool failed = false)
        {
            ResetStep(title, status ?? (result.Choices.Length == 0 ? Words.Say("NagiCoreTextNoImagesOnThisPage") : ""));
            var landscape = kind == GameImageKind.Background;
            var grid = new UniformGrid
            {
                Columns = landscape ? 2 : 4,
                Rows = landscape ? 3 : 2,
                Width = kind == GameImageKind.Cover ? 620 : kind == GameImageKind.Square ? 840 : 1060,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            body.Content = grid;
            AddStepActions(page, result.More);
            if (failed) AddAction(Words.Say("NagiCoreTextRetry"), () => _ = ShowStep());
            selected.TryGetValue(kind, out var previous);
            var original = Original(kind);
            var currentLabel = Words.Say("NagiCoreTextCurrent");
            var current = ArtworkButton(kind, original, currentLabel, () => Choose(kind, null), out var currentPreview);
            currentPreview.Content = GalleryPreview(kind, original.Preview, Words.Say("NagiCoreTextNoCurrentImage"));
            AutomationProperties.SetName(current, currentLabel + " " + original.Size);
            grid.Children.Add(current);
            Button chosen = null;
            foreach (var choice in result.Choices)
            {
                var isSelected = previous?.Url == choice.Url;
                var button = ArtworkButton(kind, choice, isSelected ? Words.Say("NagiCoreTextSelected") : null,
                    () => Choose(kind, choice), out var preview);
                AutomationProperties.SetName(button, Words.Say("NagiCoreTextImage0", grid.Children.Count) + " " + choice.Size);
                grid.Children.Add(button);
                if (isSelected) chosen = button;
                if (choice.Preview == null) _ = LoadPreview(kind, choice, preview, cancel);
            }

            FocusButton(chosen ?? current);
        }

        private static Button ArtworkButton(GameImageKind kind, GameImageChoice choice, string badge,
            Action action, out ContentControl preview)
        {
            preview = new ContentControl
            {
                Focusable = false,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Content = GalleryPreview(kind, choice.Preview, Words.Say("NagiCoreTextLoading"))
            };
            var art = new Grid();
            art.Children.Add(preview);
            var ring = new Border();
            ring.SetResourceReference(Border.StyleProperty, "NagiImagePickerArtworkFocusStyle");
            art.Children.Add(ring);
            var card = new DockPanel();
            var caption = Text(15, "NagiMutedInkBrush", choice.Size);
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
            DockPanel.SetDock(caption, Dock.Bottom);
            card.Children.Add(caption);
            card.Children.Add(art);
            return ActionButton(card, action, "NagiImagePickerGalleryStyle");
        }

        private static FrameworkElement GalleryPreview(GameImageKind kind, ImageSource image, string fallback)
        {
            if (image == null) return PictureOrText(null, fallback);
            if (kind == GameImageKind.Background) return PictureOrText(image, fallback);
            if (kind == GameImageKind.Icon || kind == GameImageKind.Logo) return Mat(PictureOrText(image, fallback));
            var frame = new Border
            {
                Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill }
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
            }
            catch (Exception e)
            {
                if (cancel.IsCancellationRequested) return;
                NagiLog.Info("Edit images preview: " + e.GetType().Name);
                target.Content = PictureOrText(null, Words.Say("NagiCoreTextPreviewUnavailable"));
            }
        }

        private void AddStepActions(int page, bool more)
        {
            AddAction(step == 0 && !editingFromReview ? Words.Say("NagiCoreTextCancel") : Words.Say("NagiCoreTextBack"), Back);
            if (page > 0) paging.Children.Add(ActionButton(Words.Say("NagiCoreTextPreviousPage"), () => ChangePage(-1)));
            if (more) paging.Children.Add(ActionButton(Words.Say("NagiCoreTextNextPage"), () => ChangePage(1)));
        }

        private void ChangePage(int delta)
        {
            pageNumbers[step] += delta;
            _ = ShowStep();
        }

        private void Choose(GameImageKind kind, GameImageChoice choice)
        {
            if (choice == null) selected.Remove(kind);
            else selected[kind] = choice;
            step = editingFromReview ? steps.Length : step + 1;
            editingFromReview = false;
            _ = ShowStep();
        }

        private void ShowReview(string error = null)
        {
            Reset(Words.Say("NagiCoreTextReviewImages"), error ?? "", 1160, 520);
            var hasChanges = selected.Count > 0;
            if (!hasChanges)
            {
                var status = Text(20, "NagiMutedInkBrush", Words.Say("NagiCoreTextNoImageChanges"));
                status.VerticalAlignment = VerticalAlignment.Center;
                status.Margin = new Thickness(8, 0, 0, 0);
                paging.Children.Add(status);
            }
            var grid = new UniformGrid { Columns = steps.Length, Rows = 1 };
            body.Content = grid;
            for (var index = 0; index < steps.Length; index++)
            {
                var target = index;
                var kind = steps[index];
                selected.TryGetValue(kind, out var choice);
                var bitmap = (choice ?? Original(kind)).Preview;
                var card = new DockPanel();
                var title = Text(21, "NagiInkBrush", KindName(kind));
                title.Margin = new Thickness(8, 7, 8, 4);
                var subtitle = Text(17, "NagiMutedInkBrush", choice == null ? Words.Say("NagiCoreTextCurrent") : Words.Say("NagiCoreTextReplaceImage"));
                subtitle.Margin = new Thickness(8, 4, 8, 8);
                DockPanel.SetDock(title, Dock.Top);
                DockPanel.SetDock(subtitle, Dock.Bottom);
                card.Children.Add(title);
                card.Children.Add(subtitle);
                card.Children.Add(PictureOrText(bitmap, choice == null ? Words.Say("NagiCoreTextNoCurrentImage") : Words.Say("NagiCoreTextPreviewUnavailable")));
                grid.Children.Add(ActionButton(card, () =>
                {
                    step = target;
                    editingFromReview = true;
                    _ = ShowStep();
                }, "NagiImagePickerArtStyle"));
            }

            AddAction(Words.Say("NagiCoreTextBack"), Back);
            AddAction(Words.Say("NagiCoreTextCancel"), Close);
            var done = hasChanges ? AddAction(Words.Say("NagiCoreTextApply"), () => _ = Apply()) : AddAction(Words.Say("NagiCoreTextClose"), Close);
            FocusButton(done);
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
                ShowReview(Words.Say("NagiCoreTextTheImagesCouldNotBeAppliedTryAgain"));
            }
        }

        private void Back()
        {
            if (saving) return;
            if (editingFromReview)
            {
                editingFromReview = false;
                step = steps.Length;
                _ = ShowStep();
            }
            else if (step == 0) Close();
            else
            {
                step--;
                _ = ShowStep();
            }
        }

        private bool Handle(NagiInput press)
        {
            if (!IsActive) return false;
            if (press.Kind == InputKind.Release || saving) return true;
            if (press.Button == PadButton.A && press.Kind == InputKind.Press &&
                Keyboard.FocusedElement is Button button && VisualTree.IsInside(host, button) && button.Command?.CanExecute(null) == true)
                button.Command.Execute(null);
            else if (press.Button == PadButton.B && press.Kind == InputKind.Press) Back();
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
            var close = AddAction(Words.Say("NagiCoreTextClose"), Close);
            FocusButton(retry == null ? close : AddAction(Words.Say("NagiCoreTextRetry"), retry));
        }

        private void Reset(string title, string detail, double width = 760, double height = 275)
        {
            surface.Width = width;
            surface.Height = height;
            heading.Text = title;
            message.Text = detail;
            message.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
            progress.Text = "";
            body.Content = null;
            footer.Children.Clear();
            paging.Children.Clear();
        }

        private void ResetStep(string title, string detail)
        {
            Reset(title, detail, 1160, 655);
            progress.Text = Words.Say("NagiCoreTextStep0Of1", step + 1, steps.Length);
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
            if (!closed && button?.IsVisible == true) button.Focus();
        }), DispatcherPriority.Input);

        private Button AddAction(string label, Action action)
        {
            var button = ActionButton(label, action);
            footer.Children.Add(button);
            return button;
        }

        private static Button ActionButton(object content, Action action, string style = "NagiImagePickerButtonStyle")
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

        private GameImageChoice Original(GameImageKind kind)
        {
            if (!originals.TryGetValue(kind, out var picture))
            {
                var path = save.CurrentPath(game, kind);
                picture = new GameImageChoice { Preview = ArtLoader.Decode(path, kind == GameImageKind.Background ? 768 : 400), Size = "" };
                if (picture.Preview != null)
                {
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
                }
                originals.Add(kind, picture);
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
