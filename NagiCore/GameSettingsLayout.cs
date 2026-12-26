using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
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
    public sealed class GameMenuEntry : Observable
    {
        private string value;
        private string label;
        private bool isOn;

        internal GameMenuEntry(GameMenuRole role, string label, Geometry icon, ICommand command, object parameter = null,
            string templateKey = null, GameMenuMotion overlay = null)
        {
            Role = role;
            Label = label;
            Icon = icon;
            RowCommand = command;
            CommandParameter = parameter;
            Command = overlay != null && !GameMenuRoles.StaysInPanel(role) ? overlay.SelectAfterExit(this) : command;
            TemplateKey = templateKey;
        }

        public GameMenuRole Role { get; }
        public string Label
        {
            get => label;
            internal set
            {
                Set(ref label, value);
                Notify(nameof(Speech));
            }
        }
        public Geometry Icon { get; }
        internal ICommand RowCommand { get; }
        public ICommand Command { get; }
        public object CommandParameter { get; }
        internal string TemplateKey { get; }

        public string Value
        {
            get => value;
            internal set
            {
                Set(ref this.value, value);
                Notify(nameof(Speech));
            }
        }

        public bool IsOn
        {
            get => isOn;
            internal set
            {
                Set(ref isOn, value);
                Notify(nameof(Speech));
            }
        }

        public string Speech => Value == null ? Label : Label + ", " + Value;
    }

    public sealed class GameMenuModel : Observable
    {
        private ImageSource cover;
        private ImageSource gameIcon;

        public string Name { get; internal set; }
        public string Details { get; internal set; }
        public Visibility ArtVisibility { get; internal set; }
        public ImageSource Cover { get => cover; internal set => Set(ref cover, value); }
        public ImageSource GameIcon { get => gameIcon; internal set => Set(ref gameIcon, value); }
        public GameMenuEntry Primary { get; internal set; }
        public Visibility PrimaryVisibility => Primary == null ? Visibility.Collapsed : Visibility.Visible;
        public IReadOnlyList<GameMenuEntry> Tiles { get; internal set; }
        public IReadOnlyList<GameMenuEntry> Toggles { get; internal set; }
        public IReadOnlyList<GameMenuEntry> List { get; internal set; }
        public Visibility ListVisibility => List.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        public IReadOnlyList<GameMenuEntry> Danger { get; internal set; }
    }

    // What Game settings needs from the rest of Nagi Core, so the layout itself stays free of the plugin's wiring.
    internal sealed class GameMenuServices
    {
        public IPlayniteAPI Api;
        public InputRouter Input;
        public MotionPublisher Motion;
        public GlassSurfaces Glass;
        public Action<bool> MenuHints;
        public Func<Guid, TrophyCount> Trophies;
        public Func<Guid, string> ScreenshotSource;
        public SettingsStore Settings;
        public Func<Guid, bool?> IsPinned;
        public Action<Guid> TogglePin;
        public Action<Action> ManageCollections;
        public Action RequestCollections;

        internal IEnumerable<GameMenuEntry> PersonalEntries(Guid id, Action dismiss)
        {
            if (id == Guid.Empty || !(IsPinned?.Invoke(id) is bool pinned)) yield break;
            string PinLabel(bool on) => Words.Say(on ? "NagiCoreTextUnpinGame" : "NagiCoreTextPinGame");
            if (TogglePin != null)
            {
                GameMenuEntry pin = null;
                pin = new GameMenuEntry(GameMenuRole.Pin, PinLabel(pinned), CollectionIcons.At(-1), new ActionCommand(() =>
                {
                    TogglePin(id);
                    if (IsPinned(id) is bool saved) pin.Label = PinLabel(saved);
                }));
                yield return pin;
            }

            var request = RequestCollections;
            if (request != null)
                yield return new GameMenuEntry(GameMenuRole.ManageCollections, Words.Say("NagiCoreTextManageCollections"),
                    CollectionIcons.At(14), new ActionCommand(() =>
                    {
                        request();
                        dismiss();
                    }));
        }
    }

    // The grouped panel is shared by the main window overlay and the native game menu window.
    internal sealed class GameSettingsLayout
    {
        internal const string CompletionTemplateKey = "NagiGameMenuCompletionTemplate";
        private const double EdgeFade = 32;
        // Room above and below the panel for the top bar and the footer hints, at 1080p.
        private const double ReservedHeight = 224;

        private static readonly ConditionalWeakTable<Window, GameSettingsLayout> Layouts = new ConditionalWeakTable<Window, GameSettingsLayout>();

        private readonly Window menu;
        private readonly Border panel;
        private readonly GameMenuServices services;
        private readonly Guid gameId;
        private readonly GameMenuModel model;
        private readonly IReadOnlyList<IReadOnlyList<GameMenuEntry>> lines;
        private readonly ContentControl root;
        private readonly Dictionary<GameMenuEntry, ButtonBase> buttons = new Dictionary<GameMenuEntry, ButtonBase>();
        private ScrollViewer scroll;
        private GameMenuRow start;

        // The theme's named parts, by entrance band: header and pill, tiles and toggles, the card, the last group.
        private static readonly string[][] BandNames =
        {
            new[] { "NagiGameMenuHeader", "NagiGameMenuPrimary" },
            new[] { "NagiGameMenuTiles", "NagiGameMenuToggles" },
            new[] { "NagiGameMenuList" },
            new[] { "NagiGameMenuDanger" },
        };

        private static bool prewarmed;

        internal static GameSettingsLayout For(Window menu) => menu != null && Layouts.TryGetValue(menu, out var layout) ? layout : null;

        internal static void Detach(Window menu) => Layouts.Remove(menu);

        // The first Game settings after Playnite starts took about 100 ms to lay out, against under 20 after: the template,
        // its styles and fonts load, and the code compiles. One layout of every kind of row, built off screen while
        // Playnite is idle, pays for that before the player opens the menu.
        internal static void QueuePrewarm(Dispatcher dispatcher)
        {
            if (prewarmed) return;
            dispatcher.BeginInvoke(new Action(Prewarm), DispatcherPriority.ApplicationIdle);
        }

        private static void Prewarm()
        {
            var app = Application.Current;
            if (prewarmed || !(app?.TryFindResource("NagiGameMenuTemplate") is DataTemplate template)) return;
            prewarmed = true;
            var clock = Stopwatch.StartNew();
            var none = new ActionCommand(() => { });
            GameMenuEntry Sample(GameMenuRole role, string icon) =>
                new GameMenuEntry(role, role.ToString(), app.TryFindResource(icon) as Geometry, none) { Value = role.ToString() };
            var model = new GameMenuModel
            {
                Name = nameof(GameSettingsLayout),
                Details = nameof(GameSettingsLayout),
                ArtVisibility = Visibility.Visible,
                Primary = Sample(GameMenuRole.Play, "NagiIconPlay"),
                Tiles = new[] { Sample(GameMenuRole.Achievements, "NagiIconTrophy"), Sample(GameMenuRole.Completion, "NagiIconCircleCheck") },
                Toggles = new[]
                {
                    Sample(GameMenuRole.Favorite, "NagiIconHeart"), Sample(GameMenuRole.Hidden, "NagiIconEyeOff"), Sample(GameMenuRole.Hdr, "NagiIconSun")
                },
                List = new[] { Sample(GameMenuRole.EditFields, "NagiIconPencil"), Sample(GameMenuRole.EditImages, "NagiIconImage") },
                Danger = new[] { Sample(GameMenuRole.Remove, "NagiIconTrash2"), Sample(GameMenuRole.Uninstall, "NagiIconPackageX") },
            };
            var size = new Size(app.TryFindResource("NagiGameMenuLayoutWidth") is double width ? width : 552, 1000);
            var root = new ContentControl { Content = model, ContentTemplate = template, Focusable = false };
            root.Measure(size);
            root.Arrange(new Rect(size));
            GameMenuPlan.Arrange(model.Tiles.Concat(model.Toggles).Concat(model.List).Concat(model.Danger).ToList(), entry => entry.Role);
            Compile(typeof(GameSettingsLayout), typeof(GameMenuRoles), typeof(GameMenuText), typeof(GameMenuAddons));
            NagiLog.Info($"Game menu: layout prewarmed in {clock.ElapsedMilliseconds} ms");
        }

        // Building the layout from Playnite's rows has no stand-in to run, so its code is compiled ahead instead.
        private static void Compile(params Type[] types)
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (var type in types)
            {
                foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
                {
                    if (method.IsAbstract || method.ContainsGenericParameters) continue;
                    try
                    {
                        RuntimeHelpers.PrepareMethod(method.MethodHandle);
                    }
                    catch (Exception error) when (error is ArgumentException || error is NotSupportedException || error is TypeLoadException)
                    {
                        // A method the runtime cannot compile ahead simply compiles when first used.
                    }
                }
                Compile(type.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public).Where(nested => !nested.ContainsGenericParameters).ToArray());
            }
        }

        // focus is the row to start on, as when the player comes back from one of its follow-ups; null starts at the top.
        internal static GameSettingsLayout Show(Window menu, ItemsControl items, Guid gameId, GameMenuServices services,
            GameMenuRow focus = null, Border overlay = null, IList rows = null)
        {
            try
            {
                rows = rows ?? items?.ItemsSource as IList;
                if (For(menu) != null || rows == null || rows.Count == 0) return null;
                var style = menu.TryFindResource("GameMenuBorder") as Style;
                var template = menu.TryFindResource("NagiGameMenuTemplate") as DataTemplate;
                var panel = overlay ?? VisualTree.Descendants(menu).OfType<Border>().FirstOrDefault(border => ReferenceEquals(border.Style, style));
                var game = services.Api.Database.Games.Get(gameId);
                if ((overlay == null && panel?.Child == null) || template == null || game == null) return null;

                var clock = Stopwatch.StartNew();
                var layout = new GameSettingsLayout(menu, panel, items, rows, game, services, template) { start = focus };
                Layouts.Add(menu, layout);
                // Lay the groups out now: before the first frame, this is what the entrance shows.
                panel.UpdateLayout();
                layout.FocusFirst();
                NagiLog.Info($"Game menu: grouped layout built in {clock.ElapsedMilliseconds} ms");
                return layout;
            }
            catch (Exception error) when (error is MissingMemberException || error is InvalidCastException ||
                error is ArgumentException || error is InvalidOperationException)
            {
                NagiLog.Info("Game menu: kept the native list (" + error.GetType().Name + ")");
                return null;
            }
        }

        private GameSettingsLayout(Window menu, Border panel, ItemsControl items, IList rows, Game game,
            GameMenuServices services, DataTemplate template)
        {
            this.menu = menu;
            this.panel = panel;
            this.services = services;
            gameId = game.Id;

            var keys = new Dictionary<object, string>();
            foreach (var key in GameMenuRoles.TemplateKeys)
                if (menu.TryFindResource(key) is DataTemplate known && !keys.ContainsKey(known)) keys.Add(known, key);
            var entries = rows.Cast<object>().Select(row => Entry(row, items, keys)).Where(entry => entry != null).ToList();
            entries.Add(new GameMenuEntry(GameMenuRole.Completion, Words.Say("NagiCoreTextCompletion"), Icon("NagiIconCircleCheck"),
                new ActionCommand(OpenCompletion), templateKey: CompletionTemplateKey));
            if (items == null && !entries.Any(entry => entry.Label == GameMenuAddons.MusicInfoCardTitle))
            {
                var showCard = UniPlaySong.MusicInfoCard(UniPlaySong.FindPlugin(services.Api), game);
                if (showCard != null)
                    entries.Add(new GameMenuEntry(GameMenuRole.MusicInfoCard, Words.Say("NagiCoreTextMusicInfoCard"),
                        Icon(GameMenuAddons.IconFor("UniPlaySong")), new ActionCommand(showCard), overlay: GameMenuMotion.For(menu)));
            }
            entries.AddRange(services.PersonalEntries(game.Id, () =>
            {
                var dismiss = GameMenuMotion.For(menu)?.Dismiss;
                if (dismiss != null) dismiss.Execute(null);
                else if (items != null) menu.Close();
            }));
            if (services.Settings?.Current.PauseOnGuide == true)
                entries.Add(Toggle(GameMenuRole.NeverPause, "NagiCoreTextNeverPause", "NagiIconPause", null));
            var plan = GameMenuPlan.Arrange(entries, entry => entry.Role);
            lines = plan.Lines;

            var cover = Picture(game.CoverImage);
            var icon = cover == null ? Picture(game.Icon) : null;
            model = new GameMenuModel
            {
                Name = game.Name,
                Details = GameMenuText.Details(game.Source?.Name, game.Playtime, game.IsInstalled),
                ArtVisibility = cover != null || icon != null ? Visibility.Visible : Visibility.Collapsed,
                Primary = plan.HasPrimary ? plan.Primary : null,
                Tiles = plan.Tiles,
                Toggles = plan.Toggles,
                List = plan.List,
                Danger = plan.Danger,
            };
            Refresh(game);
            LoadInBackground(cover, icon);

            root = new ContentControl { Content = model, ContentTemplate = template, Focusable = false };
            root.Loaded += (sender, args) => Attached();
            if (menu.TryFindResource("NagiGameMenuLayoutWidth") is double width) panel.Width = width;
            // Playnite keeps the panel in the middle three fifths of its window. The groups get the whole height
            // between the top bar and the hints instead, and scroll past that.
            if (panel.Parent is Grid grid && grid.RowDefinitions.Count > 1)
            {
                Grid.SetRow(panel, 0);
                Grid.SetRowSpan(panel, grid.RowDefinitions.Count);
            }
            // Playnite scales its 1080-high layout to the screen, so the window's own height is not the measure.
            var host = panel.Parent as FrameworkElement;
            var frame = items == null ? host?.Parent as FrameworkElement : host;
            var height = frame != null && frame.ActualHeight > 0 ? frame.ActualHeight : menu.ActualHeight;
            panel.MaxHeight = Math.Max(400, height - ReservedHeight);
            panel.Child = root;
        }

        internal Border Panel => panel;

        internal bool IsShown => menu.IsVisible && ReferenceEquals(panel.Child, root);

        internal IEnumerable<ButtonBase> Buttons => lines.SelectMany(line => line).Select(ButtonFor).Where(button => button != null);

        private GameMenuEntry Entry(object row, ItemsControl items, Dictionary<object, string> keys)
        {
            var type = row.GetType();
            var label = type.GetProperty("Title")?.GetValue(row) as string;
            var rowTemplate = type.GetProperty("Template")?.GetValue(row);
            var key = rowTemplate != null && keys.TryGetValue(rowTemplate, out var found) ? found : null;
            var role = GameMenuRoles.Of(key);
            var parameter = type.GetProperty("CommandParameter")?.GetValue(row);
            var own = type.GetProperty("Command")?.GetValue(row) as ICommand;
            // The row's own button already carries Nagi Core's exit-motion wrapper; Screenshot source and Manage
            // trailer keep the menu open, so theirs is deliberately left unwrapped.
            var command = items?.ItemContainerGenerator.ContainerFromItem(row) is DependencyObject container
                ? VisualTree.Descendants(container).OfType<ButtonBase>().FirstOrDefault(button => button.Command != null)?.Command
                : null;
            command = command ?? own;
            if (command == null) return null;

            switch (role)
            {
                case GameMenuRole.Favorite: return Toggle(role, "NagiCoreTextFavorite", "NagiIconHeart", key);
                case GameMenuRole.Hidden: return Toggle(role, "NagiCoreTextHidden", "NagiIconEyeOff", key);
                case GameMenuRole.Hdr: return Toggle(role, "NagiCoreTextHdr", "NagiIconSun", key);
            }
            var icon = IconKey(role);
            if (role == GameMenuRole.Other)
            {
                var owner = OwnerOf(own);
                icon = GameMenuAddons.IconFor(owner);
                role = GameMenuAddons.RoleFor(owner, label);
            }
            return new GameMenuEntry(role, label ?? "", Icon(icon), command, parameter, key,
                items == null ? GameMenuMotion.For(menu) : null);
        }

        // The add-on behind a row: its own command type, or the delegate a Playnite or SDK command type wraps.
        private static string OwnerOf(ICommand command)
        {
            if (command == null) return null;
            var name = command.GetType().Assembly.GetName().Name;
            if (!GameMenuAddons.IsHost(name)) return name;
            for (var type = command.GetType(); type != null && type != typeof(object); type = type.BaseType)
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (typeof(Delegate).IsAssignableFrom(field.FieldType) && field.GetValue(command) is Delegate action &&
                        action.Method.DeclaringType != null)
                        return action.Method.DeclaringType.Assembly.GetName().Name;
            return name;
        }

        private GameMenuEntry Toggle(GameMenuRole role, string label, string icon, string key)
        {
            GameMenuEntry entry = null;
            entry = new GameMenuEntry(role, Words.Say(label), Icon(icon), new ActionCommand(() => Switch(entry)), templateKey: key);
            return entry;
        }

        private static string IconKey(GameMenuRole role)
        {
            switch (role)
            {
                case GameMenuRole.Play: return "NagiIconPlay";
                case GameMenuRole.Install: return "NagiIconDownload";
                case GameMenuRole.Achievements: return "NagiIconTrophy";
                case GameMenuRole.EditFields: return "NagiIconPencil";
                case GameMenuRole.EditImages: return "NagiIconImage";
                case GameMenuRole.ScreenshotSource: return "NagiIconSearch";
                case GameMenuRole.ManageTrailer: return "NagiIconFilm";
                case GameMenuRole.Extensions: return "NagiIconPuzzle";
                case GameMenuRole.Remove: return "NagiIconTrash2";
                case GameMenuRole.Uninstall: return "NagiIconPackageX";
                default: return null;
            }
        }

        private Geometry Icon(string key) => key == null ? null : menu.TryFindResource(key) as Geometry;

        private string Picture(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var full = services.Api.Database.GetFullFilePath(path);
            return ArtLoader.IsLocalFile(full) ? full : null;
        }

        private void LoadInBackground(string cover, string icon)
        {
            var dispatcher = menu.Dispatcher;
            var trophies = services.Trophies;
            var id = gameId;
            Task.Run(() =>
            {
                var picture = ArtLoader.Decode(cover ?? icon, cover != null ? 120 : 80);
                if (picture != null)
                    dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (cover != null) model.Cover = picture;
                        else model.GameIcon = picture;
                    }));
                var count = trophies?.Invoke(id);
                if (count == null) return;
                dispatcher.BeginInvoke(new Action(() =>
                {
                    var tile = Find(GameMenuRole.Achievements);
                    if (tile != null) tile.Value = GameMenuText.Trophies(count.Unlocked, count.Total);
                }));
            });
        }

        private GameMenuEntry Find(GameMenuRole role) => lines.SelectMany(line => line).FirstOrDefault(entry => entry.Role == role);

        private void Refresh(Game game)
        {
            void SetToggle(GameMenuRole role, bool on)
            {
                var toggle = Find(role);
                if (toggle == null) return;
                toggle.IsOn = on;
                toggle.Value = Words.Say(on ? "NagiCoreTextOn" : "NagiCoreTextOff");
            }

            SetToggle(GameMenuRole.Favorite, game.Favorite);
            SetToggle(GameMenuRole.Hidden, game.Hidden);
            SetToggle(GameMenuRole.Hdr, game.EnableSystemHdr);
            SetToggle(GameMenuRole.NeverPause, services.Settings?.NeverPause(game.Id) == true);
            var completion = Find(GameMenuRole.Completion);
            if (completion != null)
            {
                var status = game.CompletionStatusId == Guid.Empty ? null : services.Api.Database.CompletionStatuses.Get(game.CompletionStatusId);
                completion.Value = GameMenuText.Completion(status?.Name);
            }
            var screenshots = Find(GameMenuRole.ScreenshotSource);
            if (screenshots != null) screenshots.Value = services.ScreenshotSource?.Invoke(game.Id);
        }

        // Back from a Nagi Core page the panel holds this layout again: its values may have changed.
        private void Attached()
        {
            var game = services.Api.Database.Games.Get(gameId);
            if (game != null) Refresh(game);
            scroll = VisualTree.Named<ScrollViewer>(root, "NagiGameMenuScroll");
            if (scroll == null) return;
            scroll.ScrollChanged -= Faded;
            scroll.ScrollChanged += Faded;
        }

        private void Faded(object sender, ScrollChangedEventArgs args)
        {
            var viewport = scroll.ViewportHeight;
            if (scroll.ExtentHeight <= viewport + 0.5 || viewport <= EdgeFade * 2)
            {
                scroll.OpacityMask = null;
                return;
            }
            var share = EdgeFade / viewport;
            var top = scroll.VerticalOffset > 0.5 ? 0d : 1d;
            var bottom = scroll.VerticalOffset < scroll.ScrollableHeight - 0.5 ? 0d : 1d;
            var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            mask.GradientStops.Add(new GradientStop(Color.FromScRgb((float)top, 0, 0, 0), 0));
            mask.GradientStops.Add(new GradientStop(Colors.Black, share));
            mask.GradientStops.Add(new GradientStop(Colors.Black, 1 - share));
            mask.GradientStops.Add(new GradientStop(Color.FromScRgb((float)bottom, 0, 0, 0), 1));
            mask.Freeze();
            scroll.OpacityMask = mask;
        }

        private void Switch(GameMenuEntry entry)
        {
            var game = services.Api.Database.Games.Get(gameId);
            if (game == null) return;
            if (entry.Role == GameMenuRole.NeverPause)
            {
                services.Settings.TogglePauseException(gameId);
                Refresh(game);
                return;
            }
            var was = entry.Role == GameMenuRole.Favorite ? game.Favorite
                : entry.Role == GameMenuRole.Hidden ? game.Hidden : game.EnableSystemHdr;
            Assign(game, entry.Role, !was);
            try
            {
                services.Api.Database.Games.Update(game);
            }
            catch (Exception error)
            {
                Assign(game, entry.Role, was);
                NagiLog.Error("Game menu: could not save " + entry.Role, error);
            }
            Refresh(game);
            panel.InvalidateVisual();
        }

        private static void Assign(Game game, GameMenuRole role, bool on)
        {
            if (role == GameMenuRole.Favorite) game.Favorite = on;
            else if (role == GameMenuRole.Hidden) game.Hidden = on;
            else game.EnableSystemHdr = on;
        }

        private void OpenCompletion()
        {
            var game = services.Api.Database.Games.Get(gameId);
            if (game == null) return;
            var submenu = GameSettingsSubmenu.Create(menu, services.Input, Words.Say("NagiCoreTextCompletionStatus"), CompletionTemplateKey);
            if (submenu == null) return;

            void Choose(Guid status)
            {
                var current = services.Api.Database.Games.Get(gameId);
                if (current != null && current.CompletionStatusId != status)
                {
                    var previous = current.CompletionStatusId;
                    current.CompletionStatusId = status;
                    try
                    {
                        services.Api.Database.Games.Update(current);
                    }
                    catch (Exception error)
                    {
                        current.CompletionStatusId = previous;
                        NagiLog.Error("Game menu: could not save the completion status", error);
                    }
                }
                submenu.Return();
            }

            var initial = submenu.AddRow(Words.Say("NagiCoreTextNotSet"), () => Choose(Guid.Empty));
            foreach (var status in services.Api.Database.CompletionStatuses.ToList())
            {
                var id = status.Id;
                var row = submenu.AddRow(status.Name, () => Choose(id));
                if (id == game.CompletionStatusId) initial = row;
            }
            submenu.Show(services.Motion, initial);
        }

        internal void FocusFirst()
        {
            var entries = lines.SelectMany(line => line).ToList();
            var wanted = start == null ? null : ButtonFor(entries.FirstOrDefault(entry => start.Matches(entry.Role, entry.Label)));
            Focus(wanted ?? entries.Select(ButtonFor).FirstOrDefault(button => button != null));
        }

        // The row a focused button stands for, for coming back to it.
        internal static GameMenuRow RowOf(ButtonBase button) =>
            button?.DataContext is GameMenuEntry entry ? new GameMenuRow(entry.Role, entry.Label) : null;

        // Up, Down, Left and Right over the lines. Returns false for anything else.
        internal bool Move(PadButton button)
        {
            if (button != PadButton.Up && button != PadButton.Down && button != PadButton.Left && button != PadButton.Right) return false;
            var focused = Keyboard.FocusedElement as FrameworkElement;
            var from = Spot(focused?.DataContext as GameMenuEntry);
            if (from == null)
            {
                FocusFirst();
                return true;
            }
            var to = GameMenuNavigation.Move(lines.Select(line => line.Count).ToList(), from.Value, button);
            Focus(ButtonFor(lines[to.Line][to.Index]));
            return true;
        }

        private GameMenuSpot? Spot(GameMenuEntry entry)
        {
            if (entry == null) return null;
            for (var line = 0; line < lines.Count; line++)
                for (var index = 0; index < lines[line].Count; index++)
                    if (ReferenceEquals(lines[line][index], entry)) return new GameMenuSpot(line, index);
            return null;
        }

        // Found once rather than on every press. A swap back from a submenu can rebuild the buttons, so a cached one
        // that is no longer shown sends the lookup back to the tree.
        private ButtonBase ButtonFor(GameMenuEntry entry)
        {
            if (entry == null) return null;
            if (buttons.TryGetValue(entry, out var cached) && cached.IsVisible && VisualTree.IsInside(root, cached)) return cached;
            buttons.Clear();
            foreach (var button in VisualTree.Descendants(root).OfType<ButtonBase>())
                if (button.IsVisible && button.DataContext is GameMenuEntry owner && !buttons.ContainsKey(owner)) buttons.Add(owner, button);
            return buttons.TryGetValue(entry, out var found) ? found : null;
        }

        // The groups follow the panel in, a band at a time from the header down, each fading in while it drifts up.
        // With Motion Reduced the drift is zero and they only fade.
        internal void Enter(MotionPublisher motion)
        {
            var profile = motion.Profile;
            var duration = profile.GameMenu;
            var gap = TimeSpan.FromTicks(profile.Stagger.Ticks / 2);
            for (var band = 0; band < BandNames.Length; band++)
                foreach (var name in BandNames[band])
                {
                    var part = VisualTree.Named<FrameworkElement>(root, name);
                    if (part == null || part.Visibility != Visibility.Visible) continue;
                    var delay = TimeSpan.FromTicks(gap.Ticks * band);
                    // Reuse each moving group during the cascade, then let text render at the display's native scale.
                    if (part.CacheMode == null && RenderCapability.Tier >> 16 >= 2)
                    {
                        var cache = new ObjectAnimationUsingKeyFrames
                        {
                            Duration = new Duration(duration.TimeSpan + delay),
                            FillBehavior = FillBehavior.Stop
                        };
                        cache.KeyFrames.Add(new DiscreteObjectKeyFrame(new BitmapCache(), KeyTime.FromTimeSpan(TimeSpan.Zero)));
                        MotionPublisher.Start(part, UIElement.CacheModeProperty, cache);
                    }
                    // The part rests at its start through its delay, then the animation holds the end.
                    part.BeginAnimation(UIElement.OpacityProperty, null);
                    part.Opacity = 0;
                    part.BeginAnimation(UIElement.OpacityProperty, Held(motion.Tween(0, 1, duration), delay));
                    if (profile.Drift <= 0 || !(MotionPublisher.TranslationOf(part) is TranslateTransform shift)) continue;
                    shift.BeginAnimation(TranslateTransform.YProperty, null);
                    shift.Y = profile.Drift;
                    shift.BeginAnimation(TranslateTransform.YProperty, Held(motion.Tween(profile.Drift, 0, duration), delay));
                }
        }

        private static DoubleAnimation Held(DoubleAnimation animation, TimeSpan delay)
        {
            animation.BeginTime = delay;
            animation.FillBehavior = FillBehavior.HoldEnd;
            animation.Freeze();
            return animation;
        }

        // An overlay has its own logical focus so changing pages leaves the opener focused
        // underneath. In Playnite's native menu the scope is the menu window itself.
        internal static void FocusRow(IInputElement row)
        {
            if (!(row is DependencyObject target)) return;
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(target), row);
            Keyboard.Focus(row);
        }

        private void Focus(ButtonBase button)
        {
            if (button == null) return;
            FocusRow(button);
            // Keep the ring, which sits outside the button, clear of the edge fades.
            var room = EdgeFade + 8;
            button.BringIntoView(new Rect(-8, -room, button.ActualWidth + 16, button.ActualHeight + room * 2));
        }
    }
}
