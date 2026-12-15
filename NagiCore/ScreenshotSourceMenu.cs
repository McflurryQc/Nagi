using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    internal sealed class ScreenshotSourceMenu
    {
        private readonly Window menu;
        private readonly Border surface;
        private readonly UIElement original;
        private readonly IInputElement returnFocus;
        private readonly InputRouter input;
        private readonly IPlayniteAPI api;
        private readonly Game game;
        private readonly GameScreenshotSources sources;
        private readonly Func<string> country;
        private readonly Action<GameScreenshotSources.Request> changed;
        private readonly StackPanel body = new StackPanel();
        private readonly TextBlock selection;
        private readonly TextBlock status;
        private readonly ButtonBase refresh;
        private readonly IDisposable listener;
        private GameScreenshotSources.Request lookup;

        internal static void Open(Window menu, InputRouter input, IPlayniteAPI api, Game game,
            GameScreenshotSources sources, Func<string> country, Action<GameScreenshotSources.Request> changed, MotionPublisher motion)
        {
            var borderStyle = menu.TryFindResource("GameMenuBorder") as Style;
            var buttonStyle = menu.TryFindResource("GameMenuButton") as Style;
            if (borderStyle == null || buttonStyle == null || game == null) return;
            var panel = VisualTree.Descendants(menu).OfType<Border>().FirstOrDefault(border => border.Style == borderStyle);
            if (panel?.Child == null) return;
            new ScreenshotSourceMenu(menu, panel, buttonStyle, input, api, game, sources, country, changed, motion);
        }

        private ScreenshotSourceMenu(Window menu, Border surface, Style buttonStyle, InputRouter input, IPlayniteAPI api,
            Game game, GameScreenshotSources sources, Func<string> country, Action<GameScreenshotSources.Request> changed, MotionPublisher motion)
        {
            this.menu = menu;
            this.surface = surface;
            this.input = input;
            this.api = api;
            this.game = game;
            this.sources = sources;
            this.country = country;
            this.changed = changed;
            original = surface.Child;
            returnFocus = Keyboard.FocusedElement;

            var title = new TextBlock
            {
                Text = Words.Say("NagiCoreTextScreenshotSource"),
                Padding = new Thickness(24, 24, 24, 4)
            };
            title.SetResourceReference(FrameworkElement.StyleProperty, "GameMenuHeaderText");
            body.Children.Add(title);
            selection = AddText();
            status = AddText();
            SetStatus("");

            ButtonBase AddRow(string label, Action act)
            {
                var button = (ButtonBase)Activator.CreateInstance(buttonStyle.TargetType);
                button.Style = buttonStyle;
                button.Content = label;
                button.Command = new ActionCommand(act);
                body.Children.Add(button);
                return button;
            }

            var automatic = AddRow(Caption(ScreenshotSource.Automatic), () => Apply(ScreenshotChoice.Automatic));
            var steam = AddRow(Caption(ScreenshotSource.Steam), () => Enter(ScreenshotSource.Steam));
            var igdb = AddRow(Caption(ScreenshotSource.Igdb), () => Enter(ScreenshotSource.Igdb));
            var hidden = AddRow(Caption(ScreenshotSource.Hidden), () => Apply(ScreenshotChoice.Hidden));
            refresh = AddRow(Words.Say("NagiCoreTextRefreshScreenshots"), () => Apply(null));
            var current = sources.Choice(game.Id);
            UpdateChoice(current);
            surface.Child = body;
            motion.Reveal(body, y: 8, opacity: 0.45);
            menu.Closed += MenuClosed;
            listener = input.Listen(Handle, _ => menu.IsActive);
            Focus(new[] { automatic, steam, igdb, hidden }[(int)current.Source]);
            if (current.Id > 0) Watch(sources.RequestFor(game, country()));
        }

        private static string Caption(ScreenshotSource source)
        {
            switch (source)
            {
                case ScreenshotSource.Steam: return Words.Say("NagiCoreTextSteamAppID");
                case ScreenshotSource.Igdb: return Words.Say("NagiCoreTextIGDBGameID");
                case ScreenshotSource.Hidden: return Words.Say("NagiCoreTextHideScreenshots");
                default: return Words.Say("NagiCoreTextAutomatic");
            }
        }

        private TextBlock AddText()
        {
            var text = new TextBlock { Margin = new Thickness(24, 0, 24, 6), TextWrapping = TextWrapping.Wrap };
            text.SetResourceReference(FrameworkElement.StyleProperty, "NagiLabelText");
            text.SetResourceReference(TextBlock.ForegroundProperty, "NagiMutedInkBrush");
            body.Children.Add(text);
            return text;
        }

        private void UpdateChoice(ScreenshotChoice current)
        {
            var id = current.Id.ToString(CultureInfo.InvariantCulture);
            switch (current.Source)
            {
                case ScreenshotSource.Steam: selection.Text = Words.Say("NagiCoreTextSteam0", id); break;
                case ScreenshotSource.Igdb: selection.Text = Words.Say("NagiCoreTextIGDB0", id); break;
                case ScreenshotSource.Hidden: selection.Text = Words.Say("NagiCoreTextScreenshotsHidden"); break;
                default: selection.Text = Words.Say("NagiCoreTextAutomatic"); break;
            }
            refresh.IsEnabled = current.Source != ScreenshotSource.Hidden;
        }

        private void SetStatus(string message)
        {
            status.Text = message;
            status.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Enter(ScreenshotSource provider)
        {
            var activeRow = Keyboard.FocusedElement;
            var current = sources.Choice(game.Id);
            var prefill = current.Source == provider ? current.Id.ToString(CultureInfo.InvariantCulture) : "";
            var answer = api.Dialogs.SelectString(Words.Say("NagiCoreTextEnterTheNumericIDOfTheGameWhoseScreenshotsYouWantTo"), Caption(provider), prefill);
            if (!IsOpen) return;
            input.Forget();
            Focus(activeRow);
            if (answer?.Result != true) return;
            var choice = ScreenshotChoice.Pin(provider, answer.SelectedString);
            if (choice != null) Apply(choice);
            else
            {
                lookup = null;
                SetStatus(Words.Say("NagiCoreTextEnterAValidPositiveGameID"));
            }
        }

        private void Apply(ScreenshotChoice choice)
        {
            var request = sources.RequestFor(game, country(), refresh: true, choice: choice);
            if (request == null)
            {
                lookup = null;
                SetStatus(Words.Say("NagiCoreTextCouldNotSaveTheScreenshotSource"));
                return;
            }

            UpdateChoice(request.Choice);
            changed?.Invoke(request);
            Watch(request);
        }

        private async void Watch(GameScreenshotSources.Request request)
        {
            lookup = request;
            SetStatus(request.Choice.Source == ScreenshotSource.Hidden ? "" : Words.Say("NagiCoreTextLookingUpScreenshots"));
            if (request.Choice.Source == ScreenshotSource.Hidden) return;

            string[] images;
            try { images = await request.Images; }
            catch (Exception e)
            {
                NagiLog.Error("Could not look up screenshots", e);
                images = Array.Empty<string>();
            }
            if (IsOpen && lookup == request && sources.IsCurrent(request))
                SetStatus(images.Length == 0 ? Words.Say("NagiCoreTextNoScreenshotsAvailableForThisSource") : "");
        }

        private bool IsOpen => menu.IsVisible && surface.Child == body;

        private bool Handle(NagiInput press)
        {
            if (!menu.IsActive || !IsOpen) return false;
            if (press.Kind == InputKind.Release) return true;
            var rows = body.Children.OfType<ButtonBase>().Where(row => row.IsEnabled).ToList();
            var index = rows.FindIndex(row => row.IsKeyboardFocusWithin);
            switch (press.Button)
            {
                case PadButton.Up:
                    Keyboard.Focus(rows[Math.Max(0, index - 1)]);
                    break;
                case PadButton.Down:
                    Keyboard.Focus(rows[Math.Min(rows.Count - 1, index + 1)]);
                    break;
                case PadButton.A when press.Kind == InputKind.Press:
                    var row = rows[Math.Max(0, index)];
                    menu.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (IsOpen && menu.IsActive && row.IsEnabled) row.Command.Execute(null);
                    }), DispatcherPriority.Input);
                    break;
                case PadButton.B when press.Kind == InputKind.Press:
                    menu.Dispatcher.BeginInvoke(new Action(Close), DispatcherPriority.Input);
                    break;
            }
            return true;
        }

        private void Focus(IInputElement row) => menu.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!menu.IsActive || row == null) return;
            FocusManager.SetFocusedElement(menu, row);
            Keyboard.Focus(row);
        }), DispatcherPriority.ContextIdle);

        private void Close()
        {
            if (!IsOpen) return;
            MenuClosed(menu, EventArgs.Empty);
            surface.Child = original;
            Focus(returnFocus);
        }

        private void MenuClosed(object sender, EventArgs args)
        {
            menu.Closed -= MenuClosed;
            listener.Dispose();
            input.Forget();
        }
    }
}
