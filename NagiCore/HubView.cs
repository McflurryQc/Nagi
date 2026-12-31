using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Nagi.Core
{
    internal sealed partial class HubScreen
    {
        private Viewbox surface;
        private bool showSelection;
        private Widget? previewSelection;
        private Canvas canvas, dashboard;
        private readonly Dictionary<Widget, HubCard> drawn = new Dictionary<Widget, HubCard>();
        private readonly Dictionary<string, Task<ImageSource>> artwork = new Dictionary<string, Task<ImageSource>>();
        private readonly Dictionary<Widget, Border> tiles = new Dictionary<Widget, Border>();
        private static readonly string[] Names = { "NagiCoreTextHubContinue", "NagiCoreTextHubFriends", "NagiCoreTextHubWeek", "NagiCoreTextHubLatest", "NagiCoreTextHubSuggestion", "NagiCoreTextHubDeals", "NagiCoreTextHubCaptures", "NagiCoreTextHubNews", "NagiCoreTextHubShort", "NagiCoreTextHubTogether", "NagiCoreTextHubAlmost", "NagiCoreTextHubUpcoming", "NagiCoreTextHubMessages", "NagiCoreTextHubVoice", "NagiCoreTextHubMusic", "NagiCoreTextHubStorage", "NagiCoreTextControllerBattery", "NagiCoreTextReplay" };
        private static readonly string[] Descriptions = { "NagiCoreTextHubContinueInfo", "NagiCoreTextHubFriendsInfo", "NagiCoreTextHubWeekInfo", "NagiCoreTextHubLatestInfo", "NagiCoreTextHubSuggestionInfo", "NagiCoreTextHubDealsInfo", "NagiCoreTextHubCapturesInfo", "NagiCoreTextHubNewsInfo", "NagiCoreTextHubShortInfo", "NagiCoreTextHubTogetherInfo", "NagiCoreTextHubAlmostInfo", "NagiCoreTextHubUpcomingInfo", "NagiCoreTextHubMessagesInfo", "NagiCoreTextHubVoiceInfo", "NagiCoreTextHubMusicInfo", "NagiCoreTextHubStorageInfo", "NagiCoreTextHubBatteryInfo", "NagiCoreTextHubReplayInfo" };
        private static readonly string[] Icons = { "Play", "Users", "ChartColumns", "Trophy", "Gamepad2", "Store", "Film", "Bell",
            "Library", "Users", "Trophy", "Store", "MessageCircle", "Headphones", "Music", "Monitor", "Gamepad2", "RotateCcw" };
        private static readonly PadButton[] Directions = { PadButton.Left, PadButton.Up, PadButton.Right, PadButton.Down };
        private static string Name(Widget id) => Words.Say(Names[(int)id]);
        private static string SizeName(CoverSize size) => Words.Say(size == CoverSize.Large ? "NagiCoreTextLarge" :
            size == CoverSize.Small ? "NagiCoreTextSmall" : "NagiCoreTextMedium");

        private string Unavailable(Widget id)
        {
            switch (id)
            {
                case Widget.Week: case Widget.Replay: return addons.Sessions == null || !visible(NagiScreen.Activity) ? Words.Say("NagiCoreTextHubNeedActivity") : null;
                case Widget.Latest: case Widget.Almost:
                    return addons.Achievements == null ? Words.Say("NagiCoreTextHubNeedTrophies") : null;
                case Widget.Short: return addons.Hltb == null || Options.HltbTimes == HltbTimes.Off ? Words.Say("NagiCoreTextHubNeedHltb") : null;
                case Widget.News: return !Options.SteamNews ? Words.Say("NagiCoreTextHubNeedNews") : null;
                case Widget.Voice:
                    if (!visible(NagiScreen.Friends)) return Words.Say("NagiCoreTextHubNeedFriends");
                    return !Options.ShowDiscord || !discord.Enabled ? Words.Say("NagiCoreTextHubNeedDiscord") : null;
                case Widget.Battery:
                    return !Options.ControllerBattery ? Words.Say("NagiCoreTextHubNeedBattery") : null;
                case Widget.Messages:
                    if (!visible(NagiScreen.Friends)) return Words.Say("NagiCoreTextHubNeedFriends");
                    return steam.SignedIn || Options.ShowDiscord && discord.Enabled ? null : Words.Say("NagiCoreTextHubNeedChat");
                case Widget.Friends: case Widget.Together:
                    if (!visible(NagiScreen.Friends)) return Words.Say("NagiCoreTextHubNeedFriends");
                    return !steam.SignedIn ? Words.Say("NagiCoreTextHubNeedSteam") : null;
                case Widget.Deals: case Widget.Upcoming:
                    if (!visible(NagiScreen.Store)) return Words.Say("NagiCoreTextHubNeedStore");
                    return !steam.SignedIn ? Words.Say("NagiCoreTextHubNeedSteam") : null;
                default: return null;
            }
        }

        // Unavailable because a companion add-on is missing or off, rather than a setting or a sign-in.
        private bool NeedsAddon(Widget id)
        {
            if (Unavailable(id) == null) return false;
            switch (id)
            {
                case Widget.Week: case Widget.Replay: return addons.Sessions == null;
                case Widget.Latest: case Widget.Almost: return addons.Achievements == null;
                case Widget.Short: return addons.Hltb == null;
                case Widget.Voice: case Widget.Messages: return Options.ShowDiscord && !discord.Enabled;
                default: return false;
            }
        }

        // What a widget needs before it can show anything, as Customize Hub and the empty Hub say it.
        private string Reason(Widget id) => Unavailable(id) ?? Words.Say(id == Widget.Continue ? "NagiCoreTextHubNeedPlay" :
            id == Widget.Suggestion ? "NagiCoreTextHubNeedPlays" : "NagiCoreTextHubNoData");

        public void Play(Guid id)
        {
            var game = api.Database.Games.Get(id);
            if (game != null && !game.Hidden && game.IsInstalled && !game.IsRunning && !game.IsLaunching)
                api.StartGame(game.Id);
        }

        public bool Handle(NagiInput input)
        {
            if (viewer.IsOpen) return viewer.Handle(input);
            if (input.Kind == InputKind.Press || input.Kind == InputKind.Repeat && Directions.Contains(input.Button))
                Press(input.Button);
            return true;
        }

        private void Press(PadButton key)
        {
            if (!active) return;
            if (summary != null)
            {
                if (key == PadButton.B || key == PadButton.A) { summary = null; Render(); }
                return;
            }
            if (editor != null)
            {
                var moving = editor.Mode == EditMode.Move && Directions.Contains(key);
                var old = moving && !Options.PerformanceMode ? tiles.ToDictionary(p => p.Key,
                    p => new Point(Canvas.GetLeft(p.Value), Canvas.GetTop(p.Value))) : null;
                editor.Press(key);
                if (editor.Closed)
                {
                    editor = null;
                    SelectDrive(Options.HubDrive);
                    navigated = false;
                    LoadPreview();
                    UpdateLayout();
                    Focus();
                    return;
                }
                if (editor.Mode == EditMode.Widgets || editor.Mode == EditMode.Layouts || editor.Mode == EditMode.Picker)
                    LoadPreview();
                Render();
                if (old != null) AnimateMove(old);
                return;
            }
            // The empty card and Hidden widgets share their buttons: Customize Hub, then Companion add-ons.
            var reasons = Current == null || hiddenOpen;
            if (reasons && (key == PadButton.Left || key == PadButton.Right))
            {
                var next = key == PadButton.Right && status.NeedsAddon ? 1 : 0;
                if (next == cardFocus) return;
                cardFocus = next;
                Render();
                return;
            }
            if (reasons && key == PadButton.A)
            {
                if (CompanionFocused) OpenCompanionAddons?.Invoke();
                else OpenEditor(status.Hidden.Count > 0 ? status.Hidden[0] : remembered);
                return;
            }
            if (hiddenOpen)
            {
                if (key == PadButton.B) CloseHidden();
                return;
            }
            if (key == PadButton.Y)
            {
                OpenEditor(Current?.Id ?? (status.Hidden.Count > 0 ? status.Hidden[0] : remembered));
                return;
            }
            if (infoFocused)
            {
                if (key == PadButton.A) OpenHidden();
                else if (key == PadButton.Down || key == PadButton.B) FocusInfo(false);
                return;
            }
            if (key == PadButton.Up && UnderInfo)
            {
                FocusInfo(true);
                return;
            }
            if (Current == null || !Directions.Contains(key) && key != PadButton.L3 && key != PadButton.A && key != PadButton.X) return;
            remembered = Current.Id;
            navigated = true;
            if (focusChanged)
            {
                focusChanged = false;
                if (key == PadButton.A || key == PadButton.X) return;
            }
            if (Directions.Contains(key) || key == PadButton.L3)
            {
                var next = key == PadButton.L3 ? 0 : HubGrid.Neighbor(HubGrid.Pack(layout), at, key);
                if (next != at) SelectTile(next);
                return;
            }
            if (key == PadButton.X && Current.Id == Widget.Messages && inbox.Count > 1)
            {
                Add(inbox[(inbox.IndexOf(Current) + 1) % inbox.Count]);
                Render();
                return;
            }
            if (key == PadButton.X && Current.Id == Widget.Storage && drives.Count > 1)
            {
                SelectDrive(drives[(drives.IndexOf(Current.Drive) + 1) % drives.Count].Id);
                Render();
                return;
            }
            if (key == PadButton.X && Current.Id == Widget.Suggestion && suggestions.Count > 1)
            {
                suggestions.RemoveAt(0);
                Add(suggestions[0]);
                Render();
                return;
            }
            if (key != PadButton.A && !(key == PadButton.X && Current.Id == Widget.Continue)) return;
            var item = Current;
            bool steamMessage = item.Id == Widget.Messages && item.DiscordId == null;
            bool needsSteam = steamMessage || item.Id == Widget.Friends || item.Id == Widget.Together || item.Offer != null;
            if (Unavailable(item.Id) != null || !Valid(visit.Token) || needsSteam && !steam.Connection.IsOnline ||
                item.GameId != Guid.Empty && api.Database.Games.Get(item.GameId)?.Hidden != false ||
                item.Offer != null && (store.Wishlist.Has(item.Offer.AppId) != true || item.Id == Widget.Deals && !HubData.Deal(item.Offer, DateTime.Now)) ||
                item.Id == Widget.Voice && !discord.LocalVoice || steamMessage && steam.Chat.Unread(item.Friend) == 0)
            {
                Renew();
                return;
            }
            var target = HubData.Target(item.Id, key == PadButton.X);
            if (target == HubTarget.Chat && item.DiscordId != null)
            {
                discord.OpenUnread(item);
                if (active) PresenceChanged();
                return;
            }
            if (target == HubTarget.Battery) { summary = item; Render(); return; }
            if (target == HubTarget.Viewer)
            {
                var entries = item.Captures.Where(c => System.IO.File.Exists(c.Path)).Select(c => new CaptureItem(c, DateTime.Today)).ToList();
                if (entries.Count == 0) { Renew(); return; }
                viewer.Open(entries, 0, Name(Widget.Captures), _ => { if (active) { Render(); Focus(); } });
                Render();
                return;
            }
            open(item, target);
        }

        private void LoadPreview()
        {
            if (visit == null) return;
            var token = visit.Token;
            if (!Valid(token)) return;
            var wanted = new HashSet<Widget>(HubLayout.Catalog.Where(id => !requested.Contains(id) && Wants(id)));
            if (wanted.Count == 0) return;
            requested.UnionWith(wanted);
            if (wanted.Contains(Widget.Together)) Social(library);
            if (wanted.Contains(Widget.Deals) || wanted.Contains(Widget.Upcoming))
            {
                requested.Add(Widget.Deals);
                requested.Add(Widget.Upcoming);
                pending.Add(Widget.Deals);
                pending.Add(Widget.Upcoming);
                ReadStore(token);
            }
            if (wanted.Remove(Widget.Storage))
            {
                pending.Add(Widget.Storage);
                ReadDrives(token);
            }
            if (wanted.Contains(Widget.Music)) ReadMusic(token);
            wanted.ExceptWith(new[] { Widget.Continue, Widget.Friends, Widget.Together, Widget.Voice, Widget.Messages,
                Widget.Deals, Widget.Upcoming, Widget.Music, Widget.Battery });
            if (wanted.Contains(Widget.Almost) || wanted.Contains(Widget.Latest))
            {
                requested.Add(Widget.Almost);
                requested.Add(Widget.Latest);
                wanted.Add(Widget.Almost);
                wanted.Add(Widget.Latest);
            }
            if (wanted.Count == 0) return;
            pending.UnionWith(wanted);
            // A library change cancels these reads alone, so offers and music carry on.
            if (libraryReads == null) libraryReads = CancellationTokenSource.CreateLinkedTokenSource(token);
            ReadLocal(library, resume, wanted, libraryReads.Token);
        }

        private void AnimateMove(Dictionary<Widget, Point> old)
        {
            var duration = motion.Profile.Move;
            foreach (var pair in tiles)
            {
                var tile = pair.Value;
                if (!old.TryGetValue(pair.Key, out var start)) continue;
                double dx = start.X - Canvas.GetLeft(tile), dy = start.Y - Canvas.GetTop(tile);
                if (dx == 0 && dy == 0) continue;
                if (!motion.Profile.Slide)
                {
                    motion.Reveal(tile, opacity: .8);
                    continue;
                }
                var slide = new TranslateTransform();
                var transform = new TransformGroup();
                transform.Children.Add(tile.RenderTransform);
                transform.Children.Add(slide);
                tile.RenderTransform = transform;
                slide.BeginAnimation(TranslateTransform.XProperty, motion.Tween(dx, 0, duration));
                slide.BeginAnimation(TranslateTransform.YProperty, motion.Tween(dy, 0, duration));
            }
        }

        private static T Put<T>(Canvas parent, T element, double x, double y, double w, double h) where T : FrameworkElement
        {
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
            element.Width = w;
            element.Height = h;
            parent.Children.Add(element);
            return element;
        }

        private static TextBlock Label(Canvas parent, string text, double x, double y, double width, double font = 24,
            bool bold = false, string brush = "NagiInkBrush", int lines = 1)
        {
            var label = new TextBlock { Text = text ?? "", FontSize = font, FontWeight = bold ? FontWeights.Bold : FontWeights.Medium,
                TextWrapping = lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
            label.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return Put(parent, label, x, y, width, font * 1.45 * lines);
        }

        // A widget's name over its content: the eyebrow role, as on Activity and Game info.
        private static TextBlock Eyebrow(Canvas parent, string text, double x, double y, double width, bool overArt)
        {
            var label = Label(parent, text, x, y, width, 16, false, overArt ? "NagiHubArtInk" : "NagiMutedInkBrush");
            label.FontWeight = FontWeights.SemiBold;
            label.SetResourceReference(TextBlock.FontSizeProperty, "NagiTextLabel");
            return label;
        }

        private static Border PanelAt(Canvas parent, double x, double y, double width, double height)
        {
            var border = Put(parent, new Border { Child = new Canvas() }, x, y, width, height);
            border.SetResourceReference(FrameworkElement.StyleProperty, "NagiCardGlassStyle");
            border.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
            border.BorderThickness = new Thickness(1);
            border.SetResourceReference(Border.BorderBrushProperty, "NagiGlassBorderBrush");
            return border;
        }

        // Keep the ring outside the layout so focus never shifts the contents of a glass card.
        private void Highlight(Border card, bool focus, bool animate, bool accent = false)
        {
            var content = (Canvas)card.Child;
            var ring = content.Tag as Border;
            if (ring == null)
            {
                const int inset = -6;
                // The canvas places the gap fill, so the style's margin for templates is cleared.
                var gap = Put(content, new Border(), -4 - 1, -4 - 1, card.Width + 8, card.Height + 8);
                gap.SetResourceReference(FrameworkElement.StyleProperty, "NagiFocusGapStyle");
                gap.Margin = new Thickness();
                Panel.SetZIndex(gap, 3);
                ring = Put(content, new Border { IsHitTestVisible = false, Opacity = 0 },
                    inset - 1, inset - 1, card.Width - 2 * inset, card.Height - 2 * inset);
                gap.SetBinding(UIElement.OpacityProperty, new System.Windows.Data.Binding(nameof(UIElement.Opacity)) { Source = ring });
                ring.SetResourceReference(Border.BorderThicknessProperty, "NagiFocusRingBorder");
                ring.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
                ring.SetResourceReference(Border.BorderBrushProperty, accent ? "NagiAccentBrush" : "NagiFocusBrush");
                Panel.SetZIndex(ring, 3);
                content.Tag = ring;
                card.RenderTransformOrigin = new Point(.5, .5);
                card.RenderTransform = new ScaleTransform();
            }

            var scale = (ScaleTransform)card.RenderTransform;
            var lift = card.TryFindResource("NagiFocusScale") is double factor ? factor : 1.05;
            var target = focus && motion.Profile.Lift ? Math.Min(lift, 1 + 18 / card.Width) : 1;
            var start = scale.ScaleX;
            var opacity = ring.Opacity;
            Panel.SetZIndex(card, focus ? 1 : 0);
            ring.Opacity = focus ? 1 : 0;
            scale.ScaleX = scale.ScaleY = target;
            if (!animate) return;
            MotionPublisher.Start(ring, UIElement.OpacityProperty, motion.Tween(opacity, focus ? 1 : 0, motion.Profile.Move));
            MotionPublisher.Start(scale, ScaleTransform.ScaleXProperty, motion.Tween(start, target, motion.Profile.Move));
            MotionPublisher.Start(scale, ScaleTransform.ScaleYProperty, motion.Tween(start, target, motion.Profile.Move));
        }

        private static void Click(FrameworkElement element, string name, Action press)
        {
            AutomationProperties.SetName(element, name);
            element.Cursor = Cursors.Hand;
            element.MouseLeftButtonUp += (s, e) => { e.Handled = true; press(); };
        }

        private Button ButtonAt(Canvas parent, string text, double x, double y, double width, double height,
            bool selected, Action click, double font = 20, bool tab = false)
        {
            var button = Put(parent, new Button
            {
                Content = text, Focusable = false, IsTabStop = false, Padding = new Thickness(8, 0, 8, 0),
                Tag = selected ? (tab ? "HubTab" : "HubSelected") : null, FontSize = font
            }, x, y, width, height);
            button.SetResourceReference(FrameworkElement.StyleProperty, "NagiCompactGlassButtonStyle");
            if (click == null) button.Opacity = tab && selected ? 1 : .48;
            else
            {
                button.Cursor = Cursors.Hand;
                button.Click += (s, e) => { e.Handled = true; click(); };
            }
            return button;
        }

        internal static Button PlayButton(Canvas parent, string title, double height, Action click)
        {
            var play = Put(parent, new Button
            {
                Content = title, Focusable = false, IsTabStop = false, Cursor = Cursors.Hand
            }, 25, height - 92, double.NaN, 64);
            play.SetResourceReference(FrameworkElement.StyleProperty, "NagiMainActionStyle");
            play.Click += (s, e) => { e.Handled = true; click(); };
            return play;
        }

        private async void Paint(Border layer, string source, Func<Task<ImageSource>> load, Stretch stretch = Stretch.UniformToFill)
        {
            if (string.IsNullOrWhiteSpace(source) || visit == null) return;
            try
            {
                if (!artwork.TryGetValue(source, out var task)) artwork[source] = task = load();
                bool waiting = !task.IsCompleted;
                var picture = await task;
                if (picture == null || !artwork.TryGetValue(source, out var current) || current != task) return;
                layer.Background = new ImageBrush(picture) { Stretch = stretch };
                if (waiting && layer.IsVisible) motion.Reveal(layer, opacity: 0);
            }
            catch (Exception error) { NagiLog.Error("Hub image", error); }
        }

        private async void ShowLogo(Canvas content, TextBlock heading, string path)
        {
            if (string.IsNullOrWhiteSpace(path) || visit == null) return;
            try
            {
                if (!artwork.TryGetValue(path, out var task))
                    artwork[path] = task = Task.Run<ImageSource>(() => ArtLoader.DecodeLogo(path));
                bool waiting = !task.IsCompleted;
                var logo = await task;
                if (logo == null || !artwork.TryGetValue(path, out var current) || current != task) return;
                heading.Visibility = Visibility.Hidden;
                var picture = Put(content, new Border { Background = new ImageBrush(logo)
                    { Stretch = Stretch.Uniform, AlignmentX = AlignmentX.Left } }, 25, 60, 480, 92);
                picture.SetResourceReference(UIElement.EffectProperty, "NagiGameLogoShadow");
                if (waiting && content.IsVisible) motion.Reveal(picture, opacity: 0);
            }
            catch (Exception error) { NagiLog.Error("Hub logo", error); }
        }

        private void Card(Canvas parent, HubSlot slot, Rect rect, bool selected, bool moving, Action click)
        {
            double x = rect.X, y = rect.Y, w = rect.Width, h = rect.Height;
            var tile = PanelAt(parent, x, y, w, h);
            var content = (Canvas)tile.Child;
            var id = slot.Id;
            var name = Name(id);
            tiles[id] = tile;
            if (editor != null && previewSelection.HasValue && (selected || previewSelection == id) && selected != (previewSelection == id))
            {
                Highlight(tile, !selected, false, true);
                Highlight(tile, selected, true, true);
            }
            else Highlight(tile, selected, false, editor != null);
            if (click != null) Click(tile, name, click);
            cards.TryGetValue(id, out var data);
            var title = data?.Title ?? Reason(id);
            var hero = id == Widget.Continue && w > 750 && h >= 285;
            var trophy = id == Widget.Latest && !string.IsNullOrWhiteSpace(data?.Art);
            var hasArt = !trophy && (!string.IsNullOrWhiteSpace(data?.Art) || data?.Offer?.Picture != null);
            if (hasArt)
            {
                var picture = Put(content, new Border(), 0, 0, w - 2, h - 2);
                picture.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
                if (data.Offer != null) Paint(picture, data.Offer.Picture, async () => await pictures.Decode(data.Offer.Picture, 600));
                else
                {
                    var path = System.IO.Path.IsPathRooted(data.Art) ? data.Art : api.Database.GetFullFilePath(data.Art);
                    Paint(picture, path, async () => await Task.Run(() => ArtLoader.Decode(path, hero ? 1200 : 620)));
                }
                var shade = Put(content, new Border { Background = new LinearGradientBrush(Color.FromArgb(232, 8, 12, 22),
                    Color.FromArgb(78, 8, 12, 22), 0) }, 0, 0, w - 2, h - 2);
                shade.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
            }
            var ink = hasArt ? "NagiHubArtInk" : "NagiInkBrush";
            if (id == Widget.Battery)
            {
                var pad = Put(content, new System.Windows.Shapes.Path { Stretch = Stretch.Uniform, StrokeThickness = 2.5 },
                    25, 16, 36, 32);
                pad.SetResourceReference(System.Windows.Shapes.Path.DataProperty, "NagiIconGamepad2");
                pad.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "NagiInkBrush");
                Eyebrow(content, name, 73, 21, w - 103, hasArt);
            }
            else Eyebrow(content, name, 25, 21, w - 55, hasArt);
            if (data?.Track != null || data?.Voice != null)
                DrawMedia(content, data, w, h);
            else if (data?.Drive != null)
                DrawDrives(content, slot.Size, data.Drive, w, h);
            else if (data?.Captures != null)
            {
                int i = 0;
                foreach (var shot in data.Captures)
                {
                    var image = Put(content, new Border { CornerRadius = new CornerRadius(12) }, 24 + i++ * (w - 42) / 3, 65,
                        (w - 68) / 3, h - 94);
                    Paint(image, shot.Path, () => shots.Tile(shot));
                }
            }
            else if (data?.Playing != null)
            {
                for (int i = 0; i < data.Playing.Length; i++)
                {
                    double top = 61 + i * (h - 70) / 3;
                    var avatar = Put(content, new Border { CornerRadius = new CornerRadius(30), BorderThickness = new Thickness(3) }, 25, top, 36, 36);
                    avatar.SetResourceReference(Border.BorderBrushProperty, "NagiSuccessBrush");
                    var friend = data.Playing[i];
                    var nick = string.IsNullOrWhiteSpace(friend.Name) ? Words.Say("NagiCoreTextSteamFriend") : friend.Name;
                    if (string.IsNullOrEmpty(friend.AvatarUrl))
                        avatar.Child = new TextBlock { Text = nick.Substring(0, 1), FontSize = 19, TextAlignment = TextAlignment.Center };
                    else Paint(avatar, friend.AvatarUrl, async () => await pictures.Decode(friend.AvatarUrl, 80));
                    var playing = names.GameNameOf(friend);
                    Label(content, nick + (string.IsNullOrEmpty(playing) ? "" : "  ·  " + playing), 76, top, w - 105, 22);
                }
            }
            else
            {
                var textX = 25.0;
                if (trophy)
                {
                    var side = Math.Min(108, h - 110);
                    var icon = Put(content, new Border(), 25, 64, side, side);
                    Paint(icon, data.Art, async () => await Task.Run(() => ArtLoader.Decode(data.Art, 160)), Stretch.Uniform);
                    textX += side + 20;
                }
                var heading = Label(content, title, textX, hero ? 70 : 59, w - textX - 32, hero ? 43 : data == null ? 22 : 30, true, ink);
                if (hero && data != null && hasArt)
                {
                    var game = api.Database.Games.Get(data.GameId);
                    if (game != null) ShowLogo(content, heading, HomeGame.LogoPathFor(api, game));
                }
                if (data?.Bars != null)
                {
                    var max = Math.Max(1, data.Bars.Max());
                    for (int i = 0; i < 7; i++)
                    {
                        var left = 28 + i * (w - 45) / 7;
                        var height = Math.Max(3, (h - 155) * data.Bars[i] / max);
                        var bar = Put(content, new Border { CornerRadius = new CornerRadius(6) }, left, h - 53 - height, (w - 46) / 12, height);
                        bar.SetResourceReference(Border.BackgroundProperty, "NagiAccentBrush");
                        Label(content, Words.Culture.DateTimeFormat.ShortestDayNames[(i + 1) % 7], left + 9, h - 46, 48, 19);
                    }
                }
                else if (data != null)
                {
                    Label(content, data.Detail, textX, hero ? 162 : 103, w - textX - 32, 22, false, ink, hero || h < 210 ? 1 : 2);
                    if (data.Progress > 0)
                    {
                        var track = Put(content, new Border { CornerRadius = new CornerRadius(7) }, 25, h - 37, w - 58, 12);
                        track.SetResourceReference(Border.BackgroundProperty, "NagiGlassBorderBrush");
                        var fill = Put(content, new Border { CornerRadius = new CornerRadius(7) }, 25, h - 37, (w - 58) * data.Progress, 12);
                        fill.SetResourceReference(Border.BackgroundProperty, "NagiAccentBrush");
                    }
                    if (hero && editor == null && click != null)
                    {
                        var action = Words.Say(api.Database.Games.Get(data.GameId)?.IsRunning == true ? "NagiCoreTextHubReturn" : "NagiCoreTextPlay");
                        PlayButton(content, action, h, click);
                    }
                }
            }
            if (!moving) return;
            Panel.SetZIndex(tile, 2);
            for (int i = 0; i < 4; i++)
            {
                var key = Directions[i];
                if (HubGrid.Swap(editor.Slots, editor.Index, key, true) == editor.Index) continue;
                var arrow = ButtonAt(content, new[] { "◀", "▲", "▶", "▼" }[i], (i == 0 ? 0 : i == 2 ? w : w / 2) - 25,
                    (i == 1 ? 0 : i == 3 ? h : h / 2) - 25, 48, 48, true, () => Press(key), 18);
                Panel.SetZIndex(arrow, 4);
            }
        }

        private void DrawMedia(Canvas content, HubCard card, double width, double height)
        {
            var track = card.Track;
            var image = track?.Artwork ?? card.Voice?.Picture;
            double x = 25;
            if (image != null)
            {
                var size = Math.Min(height - 86, 190);
                var art = Put(content, new Border { Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill } },
                    x, 60, size, size);
                art.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
                x += size + 22;
            }
            var remaining = width - x - 25;
            var top = 60 + Math.Max(0, (height - 196) / 2);
            Label(content, card.Title, x, top, remaining, 27, true);
            Label(content, card.Detail, x, top + 40, remaining, 20);
            if (track == null)
            {
                Label(content, card.VoiceState, x, top + 75, remaining, 18, false, "NagiAccentBrush");
            }
            else
            {
                if (track.Icon != null)
                    Put(content, new Image { Source = track.Icon }, width - 56, 16, 30, 30);
                var state = Words.Say(track.Playing ? "NagiCoreTextPlaying" : "NagiCoreTextPaused");
                Label(content, string.IsNullOrWhiteSpace(track.Album) ? state : state + " · " + track.Album,
                    x, top + 75, remaining, 18, false, "NagiAccentBrush");
            }
        }

        private void DrawDrives(Canvas content, CoverSize size, StorageVolume selected, double w, double h)
        {
            if (editor != null) selected = HubData.SelectedDrive(drives, editor.Drive, resume?.InstallDirectory);
            int count = Math.Min(drives.Count, size == CoverSize.Small ? 1 : size == CoverSize.Medium ? 2 : 3);
            var step = (h - 80) / count;
            var first = drives.IndexOf(selected) / count * count;
            first = Math.Min(first, drives.Count - count);
            for (var i = 0; i < count; i++)
            {
                var drive = drives[first + i];
                var top = 60 + step * i;
                var ink = selected == drive ? "NagiAccentBrush" : "NagiInkBrush";
                var detail = StorageScreen.Space(drive);
                Label(content, StorageScreen.Title(drive), 25, top, count == 1 ? w - 52 : w * .42, 22, true, ink);
                var space = Label(content, detail, count == 1 ? 25 : w * .47, count == 1 ? top + 35 : top,
                    count == 1 ? w - 52 : w * .53 - 25, 20);
                if (count > 1) space.TextAlignment = TextAlignment.Right;
                if (editor == null && count > 1)
                {
                    var hit = Put(content, new Border { Background = Brushes.Transparent }, 1, top - 5, w - 4, step);
                    Panel.SetZIndex(hit, 2);
                    Click(hit, StorageScreen.Title(drive), () =>
                    {
                        SelectTile(layout.FindIndex(s => s.Id == Widget.Storage));
                        SelectDrive(drive.Id);
                        Press(PadButton.A);
                    });
                }
                var track = Put(content, new Border { CornerRadius = new CornerRadius(5) }, 25, top + step - 21, w - 52, 10);
                track.SetResourceReference(Border.BackgroundProperty, "NagiGlassBorderBrush");
                var used = 1 - (double)drive.Available / drive.Total;
                var fill = Put(content, new Border { CornerRadius = new CornerRadius(5) }, 25, top + step - 21, (w - 52) * used, 10);
                fill.SetResourceReference(Border.BackgroundProperty, ink);
            }
        }

        private void SelectTile(int index)
        {
            if (Current != null && tiles.TryGetValue(Current.Id, out var previous)) Highlight(previous, false, true);
            if (infoFocused)
            {
                infoFocused = false;
                PaintNote();
            }
            at = index;
            showSelection = true;
            focusChanged = false;
            remembered = Current.Id;
            navigated = true;
            var next = tiles[remembered];
            Highlight(next, true, true);
            next.BringIntoView(new Rect(-15, -12, next.Width + 30, next.Height + 24));
            changed();
        }

        private void Render()
        {
            if (!active) return;
            if (!Editing && dashboard != null && layout.Count > 0)
            {
                UpdateDashboard();
                UpdateNote();
                changed();
                return;
            }
            host.Tag = Editing ? "Editing" : null;
            dashboard = null;
            drawn.Clear();
            tiles.Clear();
            canvas = new Canvas { Width = 1920, Height = 1080 };
            surface.Child = canvas;
            var veil = Put(canvas, new Border { IsHitTestVisible = false, Opacity = Editing ? .84 : .46 }, 0, 0, 1920, 1080);
            veil.SetResourceReference(Border.BackgroundProperty, "NagiScrimSoftBrush");
            if (viewer.IsOpen)
            {
                Put(canvas, new ContentPresenter { Content = viewer.Model,
                    ContentTemplate = host.TryFindResource("NagiCaptureViewerTemplate") as DataTemplate }, 0, 0, 1920, 1080);
            }
            else if (summary != null)
            {
                Card(canvas, new HubSlot(summary.Id), new Rect(528, 350, 864, 240), true, false, null);
                ButtonAt(canvas, Words.Say("NagiCoreTextBack"), 860, 630, 200, 56, true, () => Press(PadButton.B));
            }
            else if (editor != null) DrawEditor();
            else
            {
                previewSelection = null;
                greeting = Greeting();
                // The greeting's letters start at the same height as the other sections' titles.
                Label(canvas, greeting, 96, 135, 1430, 42, true);
                note = null;
                status = ReadStatus();
                if (layout.Count == 0) DrawReasons(false);
                else
                {
                    Board(layout, 80, 197, 1760, 811, at);
                    DrawNote();
                    if (hiddenOpen) DrawReasons(true);
                }
            }
            changed();
        }

        private HubStatus ReadStatus()
        {
            var next = HubData.Status(Saved.Select(s => s.Id), cards.Keys, pending, playniteUpdating, id => Unavailable(id) != null, NeedsAddon);
            statusKey = next.Key;
            return next;
        }

        private bool CompanionFocused => cardFocus == 1 && status.NeedsAddon;
        private bool InfoShown => status.State == HubState.Board && !status.Updating && status.Hidden.Count > 0;

        // The widget whose top edge meets the greeting row under ⓘ, at the board's right edge.
        private bool UnderInfo
        {
            get
            {
                if (!InfoShown || layout.Count == 0) return false;
                var cells = HubGrid.Pack(layout);
                return cells[at].Y == 0 && cells[at].Right >= cells.Where(c => c.Y == 0).Max(c => c.Right) - 1;
            }
        }

        // Reads, library changes and Playnite's update can change what Hub says without changing a card.
        private void RefreshStatus()
        {
            if (!active || Editing || host == null) return;
            var next = HubData.Status(Saved.Select(s => s.Id), cards.Keys, pending, playniteUpdating, id => Unavailable(id) != null, NeedsAddon);
            if (next.Key != statusKey) Render();
        }

        private void OpenEditor(Widget focus)
        {
            if (hiddenOpen) dashboard = null;
            hiddenOpen = false;
            editor = new HubEditor(Options, focus, (p, widgets) => settings.SaveHub(p, widgets, editor.Drive), Unavailable) { Drives = drives };
            Render();
        }

        private void OpenHidden()
        {
            if (!InfoShown) return;
            hiddenOpen = true;
            cardFocus = 0;
            Render();
        }

        private void CloseHidden()
        {
            hiddenOpen = false;
            dashboard = null;
            infoFocused = InfoShown;
            Render();
        }

        // ⓘ takes the selection from the widget under it, as a widget would, and gives it back on Down or B.
        private void FocusInfo(bool focus)
        {
            infoFocused = focus;
            showSelection = true;
            if (Current != null && tiles.TryGetValue(Current.Id, out var tile)) Highlight(tile, !focus, true);
            PaintNote();
            changed();
        }

        // ⓘ on the greeting row, or the updating note in its place. It never moves the widgets.
        private void DrawNote()
        {
            // The shared icon style draws the glyph at its own size with round ends, which the dot of the i needs.
            noteIcon = new System.Windows.Shapes.Path { VerticalAlignment = VerticalAlignment.Center };
            noteIcon.SetResourceReference(FrameworkElement.StyleProperty, "NagiIconStyle");
            noteIcon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, "NagiIconInfo");
            noteText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(10, 0, 0, 0) };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(noteIcon);
            content.Children.Add(noteText);
            note = new Button { Content = content, Focusable = false, IsTabStop = false, FontSize = 20, Height = 48, MinWidth = 48,
                HorizontalAlignment = HorizontalAlignment.Right, Cursor = Cursors.Hand };
            note.SetResourceReference(FrameworkElement.StyleProperty, "NagiCompactGlassButtonStyle");
            note.Click += (s, e) =>
            {
                e.Handled = true;
                // The updating note has nothing to open.
                if (Editing || !InfoShown) return;
                if (!infoFocused) FocusInfo(true);
                OpenHidden();
            };
            var row = Put(canvas, new Grid(), 1144, 141, 680, 48);
            row.Children.Add(note);
            UpdateNote();
        }

        private void UpdateNote()
        {
            if (note == null) return;
            status = ReadStatus();
            if (infoFocused && !InfoShown)
            {
                infoFocused = false;
                if (Current != null && tiles.TryGetValue(Current.Id, out var tile)) Highlight(tile, showSelection, false);
            }
            noteText.Text = status.Updating ? Words.Say("NagiCoreTextHubUpdatingLibrary") : "";
            noteText.Visibility = status.Updating ? Visibility.Visible : Visibility.Collapsed;
            note.Padding = status.Updating ? new Thickness(16, 0, 20, 0) : new Thickness(0);
            note.Visibility = status.Updating || InfoShown ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(note, status.Updating ? noteText.Text : Words.Say("NagiCoreTextHubHiddenWidgets"));
            PaintNote();
        }

        // The button's own ink stays on its label; the icon and text are drawn here, so they follow the focus fill.
        private void PaintNote()
        {
            if (note == null) return;
            var focused = infoFocused && showSelection && !Editing;
            note.Tag = focused ? "HubSelected" : null;
            var ink = focused ? "NagiOnFocusBrush" : "NagiInkBrush";
            noteIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, ink);
            noteText.SetResourceReference(TextBlock.ForegroundProperty, ink);
        }

        // The empty Hub's card and Hidden widgets: what Hub is waiting for and what each widget needs.
        private void DrawReasons(bool dialog)
        {
            const double width = 1040, pad = 44, pitch = 52;
            var state = status.State;
            var rows = status.Rows;
            var buttons = status.NeedsAddon ? 2 : 1;
            if (!status.NeedsAddon) cardFocus = 0;
            var listHeight = rows.Count == 0 ? 0 : 24 + rows.Count * pitch + (status.More > 0 ? 34 : 0);
            var height = pad + 52 + 64 + listHeight + 32 + 64 + pad;
            var left = (1920 - width) / 2;
            var top = dialog ? (1080 - height) / 2 : Math.Max(230, 590 - height / 2);
            if (dialog)
            {
                var shade = Put(canvas, new Border(), 0, 0, 1920, 1080);
                shade.SetResourceReference(Border.BackgroundProperty, "NagiScrimSoftBrush");
                Click(shade, Words.Say("NagiCoreTextBack"), () => Press(PadButton.B));
            }
            var panel = PanelAt(canvas, left, top, width, height);
            if (dialog) panel.SetResourceReference(FrameworkElement.StyleProperty, "NagiDialogGlassStyle");
            var content = (Canvas)panel.Child;

            var title = dialog ? "NagiCoreTextHubHiddenWidgets" : state == HubState.GettingReady ? "NagiCoreTextHubGettingReady" :
                state == HubState.NeedsSetup ? "NagiCoreTextHubNeedsSetup" : "NagiCoreTextHubNothingYet";
            var info = dialog ? "NagiCoreTextHubHiddenWidgetsInfo" : state == HubState.GettingReady ? "NagiCoreTextHubGettingReadyInfo" :
                state == HubState.NeedsSetup ? "NagiCoreTextHubNeedsSetupInfo" : "NagiCoreTextHubNothingYetInfo";
            Label(content, Words.Say(title), pad, pad, width - 2 * pad, 34, true);
            Label(content, Words.Say(info), pad, pad + 52, width - 2 * pad, 21, false, "NagiMutedInkBrush", 2);

            var y = pad + 52 + 64 + 24;
            foreach (var id in rows)
            {
                var icon = Put(content, new System.Windows.Shapes.Path { Stretch = Stretch.Uniform, StrokeThickness = 2 }, pad, y + 2, 26, 26);
                icon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, "NagiIcon" + Icons[(int)id]);
                icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "NagiInkBrush");
                Label(content, Name(id), pad + 44, y, 330, 22, true);
                Label(content, Reason(id), pad + 390, y + 1, width - pad * 2 - 390, 20, false, "NagiMutedInkBrush");
                y += pitch;
            }
            if (status.More > 0) Label(content, Words.Say("NagiCoreTextHubMoreWidgets", status.More), pad + 44, y, 400, 20, false, "NagiMutedInkBrush");

            const double buttonWidth = 340, gap = 24;
            var buttonsLeft = (width - (buttons * buttonWidth + (buttons - 1) * gap)) / 2;
            var buttonsTop = height - pad - 64;
            ButtonAt(content, Words.Say("NagiCoreTextHubEdit"), buttonsLeft, buttonsTop, buttonWidth, 64, cardFocus == 0, () =>
            {
                cardFocus = 0;
                Press(PadButton.A);
            }, 22);
            if (status.NeedsAddon)
                ButtonAt(content, Words.Say("NagiCoreTextCompanionAddons"), buttonsLeft + buttonWidth + gap, buttonsTop, buttonWidth, 64, cardFocus == 1, () =>
                {
                    cardFocus = 1;
                    Render();
                    OpenCompanionAddons?.Invoke();
                }, 22);
        }

        private string Greeting()
        {
            if (!Options.HubGreeting) return Words.Say("NagiCoreTextHub");
            var hour = DateTime.Now.Hour;
            return Words.Say(hour < 12 ? "NagiCoreTextHubMorning" : hour < 18 ? "NagiCoreTextHubAfternoon" : "NagiCoreTextHubEvening", profile());
        }

        private void UpdateDashboard()
        {
            var cells = HubGrid.Pack(layout);
            dashboard.Height = cells.Last().Bottom + 34;
            foreach (var id in drawn.Keys.Where(id => !layout.Any(slot => slot.Id == id)).ToList())
            {
                dashboard.Children.Remove(tiles[id]);
                tiles.Remove(id);
                drawn.Remove(id);
            }

            for (int index = 0; index < layout.Count; index++)
            {
                var slot = layout[index];
                var id = slot.Id;
                var rect = cells[index];
                rect.Offset(16, 16);
                bool selected = index == at && showSelection && !infoFocused;
                var data = cards[id];
                if (tiles.TryGetValue(id, out var existing))
                {
                    if (existing.Width == rect.Width && existing.Height == rect.Height && data.SameDisplay(drawn[id]))
                    {
                        Canvas.SetLeft(existing, rect.Left);
                        Canvas.SetTop(existing, rect.Top);
                        Highlight(existing, selected, false);
                        continue;
                    }
                    dashboard.Children.Remove(existing);
                }

                Card(dashboard, slot, rect, selected, false, () =>
                {
                    var pos = layout.FindIndex(item => item.Id == id);
                    if (pos < 0 || Editing) return;
                    SelectTile(pos);
                    Press(PadButton.A);
                });
                drawn[id] = data;
            }
            if (showSelection && !infoFocused)
                tiles[layout[at].Id].BringIntoView(new Rect(-16, -16, cells[at].Width + 32, cells[at].Height + 32));
        }

        private void Board(List<HubSlot> slots, double x, double y, double w, double h, int focus)
        {
            var cells = HubGrid.Pack(slots);
            var area = new Canvas { Width = 1760, Height = cells.Last().Bottom + 34, VerticalAlignment = VerticalAlignment.Top };
            double zoom = w / area.Width;
            area.LayoutTransform = new ScaleTransform(zoom, zoom);
            var scroll = Put(canvas, new ScrollViewer { Content = area, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }, x, y, w, h);
            if (editor == null)
            {
                dashboard = area;
                UpdateDashboard();
                return;
            }
            for (int i = 0; i < slots.Count; i++)
            {
                var pos = i;
                var rect = cells[i];
                rect.Offset(16, 16);
                Card(area, slots[i], rect, i == focus && (editor != null || showSelection), i == focus && editor?.Mode == EditMode.Move, () =>
                {
                    if (editor?.Mode == EditMode.Widgets) { editor.Select(pos); Press(PadButton.A); }
                });
            }
            if (editor != null) previewSelection = focus >= 0 ? slots[focus].Id : (Widget?)null;
            if (focus >= 0 && focus < cells.Length)
                scroll.ScrollToVerticalOffset(Math.Max(0, (cells[focus].Bottom + 34) * zoom - h));
        }
    }
}
