using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace Nagi.Core
{
    internal sealed class ScreenshotSourceMenu
    {
        internal const string ParentRowTemplate = "NagiScreenshotSourceMenuTemplate";

        private readonly GameSettingsSubmenu submenu;
        private readonly InputRouter input;
        private readonly IPlayniteAPI api;
        private readonly Game game;
        private readonly GameScreenshotSources sources;
        private readonly Func<string> country;
        private readonly Action<GameScreenshotSources.Request> changed;
        private readonly TextBlock selection;
        private readonly TextBlock status;
        private readonly ButtonBase refresh;
        private GameScreenshotSources.Request lookup;

        internal static void Open(Window menu, InputRouter input, IPlayniteAPI api, Game game,
            GameScreenshotSources sources, Func<string> country, Action<GameScreenshotSources.Request> changed, MotionPublisher motion)
        {
            if (game == null) return;
            var submenu = GameSettingsSubmenu.Create(menu, input, Words.Say("NagiCoreTextScreenshotSource"), ParentRowTemplate);
            if (submenu != null) new ScreenshotSourceMenu(submenu, input, api, game, sources, country, changed, motion);
        }

        private ScreenshotSourceMenu(GameSettingsSubmenu submenu, InputRouter input, IPlayniteAPI api,
            Game game, GameScreenshotSources sources, Func<string> country, Action<GameScreenshotSources.Request> changed, MotionPublisher motion)
        {
            this.submenu = submenu;
            this.input = input;
            this.api = api;
            this.game = game;
            this.sources = sources;
            this.country = country;
            this.changed = changed;
            selection = submenu.AddText();
            status = submenu.AddText();
            SetStatus("");

            var automatic = submenu.AddRow(Caption(ScreenshotSource.Automatic), () => Apply(ScreenshotChoice.Automatic));
            var steam = submenu.AddRow(Caption(ScreenshotSource.Steam), () => Enter(ScreenshotSource.Steam));
            var igdb = submenu.AddRow(Caption(ScreenshotSource.Igdb), () => Enter(ScreenshotSource.Igdb));
            var hidden = submenu.AddRow(Caption(ScreenshotSource.Hidden), () => Apply(ScreenshotChoice.Hidden));
            refresh = submenu.AddRow(Words.Say("NagiCoreTextRefreshScreenshots"), () => Apply(null));
            var current = sources.Choice(game.Id);
            UpdateChoice(current);
            submenu.Show(motion, new[] { automatic, steam, igdb, hidden }[(int)current.Source]);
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

        internal static string Describe(ScreenshotChoice current)
        {
            var id = current.Id.ToString(CultureInfo.InvariantCulture);
            switch (current.Source)
            {
                case ScreenshotSource.Steam: return Words.Say("NagiCoreTextSteam0", id);
                case ScreenshotSource.Igdb: return Words.Say("NagiCoreTextIGDB0", id);
                case ScreenshotSource.Hidden: return Words.Say("NagiCoreTextScreenshotsHidden");
                default: return Words.Say("NagiCoreTextAutomatic");
            }
        }

        private void UpdateChoice(ScreenshotChoice current)
        {
            selection.Text = Describe(current);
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
            if (!submenu.IsOpen) return;
            input.Forget();
            submenu.Focus(activeRow);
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
            if (submenu.IsOpen && lookup == request && sources.IsCurrent(request))
                SetStatus(images.Length == 0 ? Words.Say("NagiCoreTextNoScreenshotsAvailableForThisSource") : "");
        }

    }
}
