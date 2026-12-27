using Playnite.SDK;
using Playnite.SDK.Models;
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
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace Nagi.Core
{
    internal sealed partial class CollectionManager
    {
        private readonly IPlayniteAPI api;
        private readonly ProfileKeeper profiles;
        private readonly InputRouter input;
        private readonly HintBar hints;
        private readonly Action changed;
        private const double CoverSize = 256;
        private readonly Grid header = new Grid();
        private readonly Grid left = new Grid();
        private readonly Grid right = new Grid();
        private readonly Grid footer = new Grid();
        private readonly PictureCache<BitmapSource> artCache = new PictureCache<BitmapSource>(32);
        private readonly SemaphoreSlim artWorkers = new SemaphoreSlim(3);
        private Grid host;
        private ProfileRecord owner;
        private Guid listId;
        private IDisposable listener;
        private Action closed;
        private string returnLabelKey;
        private bool picking;
        private bool dialog;
        private int panelVersion;
        private PersonalGames Data => owner.Personal;
        private GameCollection CurrentList => Data.Lists.Find(item => item.Id == listId);
        private string ListName => CurrentList?.Name ?? Words.Say("NagiCoreTextFavorites");
        internal bool IsOpen => listener != null;

        internal CollectionManager(IPlayniteAPI api, ProfileKeeper profiles, InputRouter input, HintBar hints, Action changed)
        {
            this.api = api;
            this.profiles = profiles;
            this.input = input;
            this.hints = hints;
            this.changed = changed;
        }

        internal void Attach(Grid host)
        {
            this.host = host;
            if (host == null) return;
            var wallpaper = new Control { Focusable = false };
            wallpaper.SetResourceReference(Control.TemplateProperty, "NagiBackdropTemplate");
            host.Children.Add(new Grid { Name = "NagiCardBackdrop", IsHitTestVisible = false, Children = { wallpaper } });

            var canvas = new Grid { Width = 1920, Height = 1080 };
            canvas.SetResourceReference(TextBlock.FontFamilyProperty, "NagiFont");
            canvas.SetResourceReference(TextBlock.ForegroundProperty, "NagiInkBrush");
            canvas.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Rows(canvas, 0, 96);
            header.Margin = new Thickness(96, 28, 96, 0);
            Put(canvas, 0, header);
            var panels = new Grid { Margin = new Thickness(96, 0, 96, 0) };
            panels.ColumnDefinitions.Add(new ColumnDefinition { Width = TwoColumn(host, "NagiTwoColumnListWidth", 552) });
            panels.ColumnDefinitions.Add(new ColumnDefinition { Width = TwoColumn(host, "NagiTwoColumnGutter", 36) });
            panels.ColumnDefinitions.Add(new ColumnDefinition());
            panels.Children.Add(GlassPanel(left));
            var content = GlassPanel(right);
            Grid.SetColumn(content, 2);
            panels.Children.Add(content);
            Put(canvas, 1, panels);
            // The hints sit on the same line as on every other page: 32 above the bottom edge.
            footer.Margin = new Thickness(96, 0, 96, 32);
            footer.VerticalAlignment = VerticalAlignment.Bottom;
            footer.SetResourceReference(UIElement.VisibilityProperty, "NagiFooterHintsVisibility");
            Put(canvas, 2, footer);
            Grid.SetRowSpan(overlay, 3);
            Panel.SetZIndex(footer, 1);
            canvas.Children.Add(overlay);
            host.Children.Add(new Viewbox { Child = canvas });
        }

        internal static GridLength TwoColumn(FrameworkElement owner, string key, double fallback) =>
            owner.TryFindResource(key) is GridLength length ? length : new GridLength(fallback);

        private static Border GlassPanel(Grid content)
        {
            var panel = new Border { Child = content, Padding = new Thickness(12) };
            panel.SetResourceReference(FrameworkElement.StyleProperty, "NagiCardGlassStyle");
            panel.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
            return panel;
        }

        internal void PageHeader(string backKey, string title, Action back)
        {
            var bar = new StackPanel();
            var button = new Button { Content = Words.Say(backKey), HorizontalAlignment = HorizontalAlignment.Left };
            button.SetResourceReference(FrameworkElement.StyleProperty, "NagiSectionBackButtonStyle");
            button.Click += (s, e) => { e.Handled = true; back(); };
            bar.Children.Add(button);
            var heading = Label(title, "NagiTitleText");
            heading.Margin = new Thickness(0, 12, 0, 24);
            bar.Children.Add(heading);
            header.Children.Add(bar);
        }

        internal void Open(Guid list, string returnLabelKey, Action closed)
        {
            if (host == null || IsOpen || profiles.SignedIn == null) return;
            this.closed = closed;
            this.returnLabelKey = returnLabelKey;
            owner = profiles.SignedIn;
            listId = Data.Members(list) == null ? Guid.Empty : list;
            profiles.SignedInChanged += Close;
            hints.StyleChanged += RefreshHints;
            listener = input.Listen(Handle, button => IsOpen && !dialog);
            host.Visibility = Visibility.Visible;
            ShowLists(0, false);
        }

        private void Close()
        {
            if (!IsOpen) return;
            profiles.SignedInChanged -= Close;
            hints.StyleChanged -= RefreshHints;
            listener.Dispose();
            listener = null;
            if (picking) LeavePicker();
            picking = false;
            EndSmart();
            draft = null;
            host.Visibility = Visibility.Collapsed;
            ClearPanels();
            problem = null;
            artCache.Clear();
            owner = null;
            var callback = closed;
            closed = null;
            callback?.Invoke();
        }

        private void ClearPanels()
        {
            ResetPanels();
            details = null;
            tiles = null;
            games.Clear();
            listButtons.Clear();
            gameButtons.Clear();
            gameActions.Clear();
            listActions.Clear();
            editButtons.Clear();
        }

        private void ResetPanels()
        {
            panelVersion++;
            foreach (var grid in new[] { header, left, right, footer })
            {
                grid.Children.Clear();
                grid.RowDefinitions.Clear();
                grid.ColumnDefinitions.Clear();
            }
        }

        private bool Save(Action<PersonalGames> edit)
        {
            if (!IsOpen || owner != profiles.SignedIn || Data.Members(listId) == null) return false;
            if (PersonalGames.Edit(profiles.Store, owner, edit))
            {
                Library?.Request(false);
                changed();
                return true;
            }
            dialog = true;
            try { api.Dialogs.ShowMessage(Words.Say("NagiCoreTextCollectionSaveError"), Words.Say("NagiCoreTextManageCollections")); }
            finally { input.Forget(); dialog = false; }
            return false;
        }

        // Favorites follow Playnite's flag. The profile's order is saved first, so ProfileKeeper has nothing to follow
        // when Playnite reports these updates.
        private void MarkFavorite(IEnumerable<Guid> ids, bool favorite)
        {
            var games = ids.Select(id => api.Database.Games.Get(id)).Where(g => g != null && g.Favorite != favorite).ToList();
            if (games.Count == 0) return;
            using (api.Database.BufferedUpdate())
            {
                foreach (var game in games)
                {
                    game.Favorite = favorite;
                    api.Database.Games.Update(game);
                }
            }
        }

        private string ReadText(string caption, string start)
        {
            dialog = true;
            try
            {
                var read = api.Dialogs.SelectString(caption, caption, start);
                return IsOpen && read?.Result == true ? read.SelectedString : null;
            }
            finally { input.Forget(); dialog = false; }
        }

        private bool Handle(NagiInput value)
        {
            if (dialog || !IsOpen) return false;
            if (profiles.SignedIn != owner) { Close(); return true; }
            if (value.Kind == InputKind.Release) return true;
            if (picking) return HandlePicker(value);
            if (smartInput != null) smartInput(value.Button);
            else if (draft != null) HandleEditor(value.Button);
            else HandleManager(value.Button);
            return true;
        }

        private void StartPicker()
        {
            if (IsSmart) return;
            draft = null;
            ClearPanels();
            picking = true;
            OpenPicker();
        }

        private void FinishPicker()
        {
            if (!IsOpen || !picking) return;
            LeavePicker();
            picking = false;
            ShowLists(0, true);
        }

        private double CornerSize => host.TryFindResource("NagiCornerSize") is double size ? size : 18;

        private Grid CoverTile(double side)
        {
            var radius = CornerSize;
            return new Grid { Width = side, Height = side,
                Clip = new RectangleGeometry(new Rect(0, 0, side, side), radius, radius) };
        }

        private static Border Card(UIElement content)
        {
            var card = new Border { Child = content, BorderThickness = new Thickness(1) };
            card.SetResourceReference(Border.CornerRadiusProperty, "NagiCornerRadius");
            card.SetResourceReference(Border.BackgroundProperty, "NagiQuickSurfaceBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "NagiQuickEdgeBrush");
            return card;
        }

        private static TextBlock Label(string text, string style = "NagiBodyText")
        {
            var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
            label.SetResourceReference(FrameworkElement.StyleProperty, style);
            return label;
        }

        private static TextBlock Caption(string text)
        {
            var label = Label(text, "NagiLabelText");
            label.SetResourceReference(TextBlock.ForegroundProperty, "NagiMutedInkBrush");
            return label;
        }

        private static Button ActionButton(string text, Action run)
        {
            var button = CollectionButton(text, run, "NagiDialogButtonStyle");
            button.Height = 52;
            button.Margin = new Thickness(8);
            button.Content = Label(text, "NagiDialogActionText");
            return button;
        }

        private static Button CollectionButton(string text, Action run, string style = "NagiCollectionButton")
        {
            var button = new Button { Margin = new Thickness(6) };
            button.SetResourceReference(FrameworkElement.StyleProperty, style);
            AutomationProperties.SetName(button, text);
            button.Click += (sender, args) => run();
            return button;
        }

        private static Path Icon(int index, double size)
        {
            var icon = new Path { Data = CollectionIcons.At(index), Width = size, Height = size, Stretch = Stretch.Uniform,
                StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round, VerticalAlignment = VerticalAlignment.Center };
            icon.SetBinding(Shape.StrokeProperty, new Binding { Source = icon, Path = new PropertyPath(TextBlock.ForegroundProperty) });
            return icon;
        }

        private static void Focus(Button button)
        {
            if (button == null) return;
            void Activate()
            {
                if (!button.IsVisible) return;
                button.Focus();
                button.BringIntoView();
            }
            if (button.IsLoaded) Activate();
            else button.Dispatcher.BeginInvoke(new Action(Activate), DispatcherPriority.Loaded);
        }

        private static void Rows(Grid grid, params double[] sizes)
        {
            foreach (var height in sizes)
                grid.RowDefinitions.Add(new RowDefinition { Height = height > 0 ? new GridLength(height) : new GridLength(1, GridUnitType.Star) });
        }

        private static void Put(Grid grid, int row, UIElement item)
        {
            Grid.SetRow(item, row);
            grid.Children.Add(item);
        }

        private Hint Key(PadButton button, string labelKey) => new Hint(ButtonLabels.For(button, hints.Style), labelKey);

        private void RefreshHints()
        {
            if (smartInput != null) SmartHints();
            else if (picking) PickerHints();
            else if (draft != null) EditorHints();
            else ManagerHints();
        }

        private void ShowHints(params Hint[] items)
        {
            footer.Children.Clear();
            var bar = new ItemsControl { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                ItemsSource = items, Focusable = false };
            bar.SetResourceReference(ItemsControl.ItemsPanelProperty, "NagiHintsPanel");
            bar.SetResourceReference(ItemsControl.ItemTemplateProperty, "NagiHintTemplate");
            footer.Children.Add(bar);
        }

        private async void LoadArt(Image image, Game game, int width = 360)
        {
            image.Source = null;
            var token = image.Tag = new object();
            if (string.IsNullOrEmpty(game?.CoverImage)) return;
            var version = panelVersion;
            string path;
            try { path = api.Database.GetFullFilePath(game.CoverImage); }
            catch (Exception e) when (e is IOException || e is ArgumentException || e is NotSupportedException)
            {
                return;
            }
            var key = ArtLoader.CoverKey(path, width);
            if (key == null) return;
            var cached = artCache.Get(key);
            if (cached != null) { image.Source = cached; return; }
            await artWorkers.WaitAsync();
            try
            {
                if (version != panelVersion || image.Tag != token) return;
                var bitmap = await Task.Run(() => ArtLoader.Decode(path, width));
                if (version != panelVersion || image.Tag != token) return;
                artCache.Add(key, bitmap);
                image.Source = bitmap;
            }
            finally { artWorkers.Release(); }
        }
    }
}
