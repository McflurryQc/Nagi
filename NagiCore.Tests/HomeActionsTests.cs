using System;
using System.Linq;
using System.Reflection;
using System.Windows.Input;
using Nagi.Core;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class HomeActionsTests
    {
        [Theory]
        [InlineData(false, true, "Play")]
        [InlineData(false, false, "Install")]
        [InlineData(true, true, "Resume")]
        [InlineData(true, false, "Resume")]
        public void TheMainActionFollowsTheGamesState(bool running, bool installed, string expected)
        {
            Assert.Equal(expected, HomeActions.MainLabel(running, installed));
        }

        [Fact]
        public void TheOptionalActionsKeepTheirOrderBeforeGameSettings()
        {
            Assert.Equal(new[] { HomeAction.Main, HomeAction.Details, HomeAction.Trailer, HomeAction.Achievements, HomeAction.GameMenu }, HomeActions.For(true, true));
            Assert.Equal(new[] { HomeAction.Main, HomeAction.Details, HomeAction.Achievements, HomeAction.GameMenu }, HomeActions.For(false, true));
            Assert.Equal(new[] { HomeAction.Main, HomeAction.Details, HomeAction.Trailer, HomeAction.GameMenu }, HomeActions.For(true, false));
            Assert.Equal(new[] { HomeAction.Main, HomeAction.Details, HomeAction.GameMenu }, HomeActions.For(false, false));
        }

        [Fact]
        public void EachActionHasTheNameTheThemeUses()
        {
            Assert.Equal(new[] { "NagiHomeMainAction", "NagiHomeDetails", "NagiHomeTrailer", "NagiHomeAchievements", "NagiHomeGameMenu" },
                HomeActions.For(true, true).Select(HomeActions.NameOf));
        }

        [Theory]
        [InlineData(PadButton.A, NagiAction.Confirm, InputKind.Press, HomeAction.Main)]
        [InlineData(PadButton.A, NagiAction.Confirm, InputKind.Repeat, null)]
        [InlineData(PadButton.A, NagiAction.Confirm, InputKind.Release, null)]
        [InlineData(PadButton.X, NagiAction.GameMenu, InputKind.Press, HomeAction.Details)]
        [InlineData(PadButton.X, NagiAction.GameMenu, InputKind.Repeat, null)]
        [InlineData(PadButton.X, NagiAction.GameMenu, InputKind.Release, null)]
        [InlineData(PadButton.Y, NagiAction.Search, InputKind.Press, HomeAction.GameMenu)]
        [InlineData(PadButton.Y, NagiAction.Search, InputKind.Repeat, null)]
        [InlineData(PadButton.Y, NagiAction.Search, InputKind.Release, null)]
        public void ShelfActionsOnlyRunOnPress(PadButton button, NagiAction action, InputKind kind, HomeAction? expected)
        {
            Assert.Equal(expected, HomeActions.ForShelfInput(new NagiInput(button, action, kind, InputSource.Controller)));
        }

        [Fact]
        public void ASecondPressIsNeededToActivateTheMainActionAgain()
        {
            var activations = 0;
            var tracker = new ButtonTracker(input =>
            {
                if (HomeActions.ForShelfInput(input) == HomeAction.Main) activations++;
                return true;
            });

            tracker.Down(PadButton.A, InputSource.Controller, 0);
            tracker.Tick(1000);
            tracker.Down(PadButton.A, InputSource.Controller, 1100);
            tracker.Up(PadButton.A, InputSource.Controller, 1200);
            Assert.Equal(1, activations);

            tracker.Down(PadButton.A, InputSource.Controller, 1300);
            Assert.Equal(2, activations);
        }

        [Fact]
        public void DetailsFromTheShelfKeepsTheSameCoverSelectedForReturn()
        {
            const BindingFlags privateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
            var home = new HomeScreen(null, null, null, null, null, null, null);
            var model = (HomeModel)typeof(HomeScreen).GetField("model", privateInstance).GetValue(home);
            var selected = new HomeGame(new Game { Id = Guid.NewGuid() }, _ => null);
            model.Games.Add(selected);
            model.Selected = selected;

            var viewModel = new DetailsViewModel(selected.Game);
            var constructor = typeof(PlayniteMain).GetConstructors(privateInstance).Single();
            var playnite = constructor.Invoke(new object[] { null, viewModel });
            typeof(HomeScreen).GetField("playnite", privateInstance).SetValue(home, playnite);

            Assert.True(home.Handle(new NagiInput(PadButton.X, NagiAction.GameMenu, InputKind.Press, InputSource.Controller)));

            Assert.True(viewModel.DetailsOpened);
            Assert.Same(selected.Game, viewModel.SelectedGame);
            Assert.Same(selected, model.Selected);
            Assert.False(home.OnActions);
        }

        private sealed class DetailsViewModel
        {
            public DetailsViewModel(Game game)
            {
                GamesView = new { Items = new[] { game } };
                ToggleGameDetailsCommand = new ActionCommand(() => DetailsOpened = true);
            }

            public object GamesView { get; }
            public Game SelectedGame { get; set; }
            public ICommand ToggleGameDetailsCommand { get; }
            public bool DetailsOpened { get; private set; }
        }

        [Fact]
        public void TheActionsOfferSelectAndBack()
        {
            Assert.Equal(new[] { "A Select", "B Back" }, HintSets.For(HintPlace.HomeActions, ButtonStyle.Xbox).Select(h => h.Key + " " + h.Label));
        }
    }
}
