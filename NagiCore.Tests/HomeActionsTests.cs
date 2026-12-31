using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Nagi.Core;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class HomeActionsTests
    {
        [Fact]
        public void EmptyCollectionRetainsManagementWithoutGameActions()
        {
            var hints = HintSets.For(HintPlace.HomeShelf, ButtonStyle.Xbox, action: "NagiCoreTextManageCollections");
            Assert.Equal(new[] { "Manage collections", "Shelves", "Library" }, hints.Select(h => h.English));
            var model = new HomeModel();
            Assert.Equal(Visibility.Collapsed, model.Selector.Visible);
            Assert.False(model.Selector.Personal);
        }

        [Theory]
        [InlineData(0, 0, 0, null)]
        [InlineData(0, 1, 1600, null)]
        [InlineData(0, 14, 1300, "1 / 14  ›")]
        [InlineData(5, 14, 1600, "‹  6 / 14  ›")]
        [InlineData(24, 25, 5000, "‹  25 / 25")]
        [InlineData(2, 4, 600, null)]
        public void OnlyOverflowingRowsShowPosition(int index, int count, int width, string label)
        {
            Assert.Equal(label, ShelfSelector.Overflow(index, count, width, 900));
        }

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
        public void GridDoesNotContinueAHeldDirectionAfterReturningFromAnotherGroup()
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var home = new HomeScreen(null, null, null, null, null, null, null);
            var model = (HomeModel)typeof(HomeScreen).GetField("model", flags).GetValue(home);
            model.Layout = new HomeShelfLayout(HomeLayout.VerticalGrid, false);
            for (var i = 0; i < 6; i++) model.Games.Add(new HomeGame(new Game("Game"), _ => null));
            model.Selected = model.Games[0];

            Assert.True(home.AtTop);
            Assert.True(home.Handle(new NagiInput(PadButton.Down, NagiAction.MoveDown, InputKind.Repeat, InputSource.Controller)));
            Assert.Same(model.Games[0], model.Selected);
            typeof(HomeScreen).GetField("index", flags).SetValue(home, 4);
            Assert.False(home.AtTop);
            model.Layout = new HomeShelfLayout(HomeLayout.TopShelf, false);
            Assert.True(home.AtTop);
            model.Layout = new HomeShelfLayout(HomeLayout.BottomShelf, false);
            Assert.False(home.AtTop);
        }

        [Theory]
        [InlineData(HomeLayout.BottomShelf)]
        [InlineData(HomeLayout.TopShelf)]
        [InlineData(HomeLayout.VerticalGrid)]
        [InlineData(HomeLayout.LeftShelf)]
        public void FocusingPlayDuringTheFadeKeepsTheNewGame(HomeLayout layout)
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var home = HomeAtActionBoundary(layout, out var model);
                var selected = model.Selected;
                model.Info = model.Games[0];
                model.Info.Trophies = new TrophyCount(1, 3);

                FocusPlay(home, model.Info);

                Assert.True(home.OnActions);
                Assert.Same(selected, model.Selected);
                Guid? opened = null;
                home.AchievementsRequested += id => opened = id;
                var trophies = new Button { Name = HomeActions.NameOf(HomeAction.Achievements) };
                var click = typeof(HomeScreen).GetMethod("OnClicked", PrivateInstance);
                trophies.Click += (RoutedEventHandler)Delegate.CreateDelegate(typeof(RoutedEventHandler), home, click);
                trophies.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, trophies));
                Assert.Null(opened);
                model.Info = selected;
                selected.Trophies = new TrophyCount(1, 4);
                trophies.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, trophies));
                Assert.Equal(selected.Game.Id, opened);
                return Task.CompletedTask;
            });
        }

        [Theory]
        [InlineData(HomeLayout.VerticalGrid)]
        [InlineData(HomeLayout.LeftShelf)]
        public void MovingToActionsBeforeReleasingDownStopsShelfTracking(HomeLayout layout)
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var home = HomeAtActionBoundary(layout, out var model);
                model.Info = model.Selected;
                var held = typeof(HomeScreen).GetField("heldFrom", PrivateInstance);
                var meter = (FrameMeter)typeof(HomeScreen).GetField("meter", PrivateInstance).GetValue(home);
                held.SetValue(home, 0);
                typeof(HomeScreen).GetField("heldButton", PrivateInstance).SetValue(home, PadButton.Down);
                meter.Start();
                try
                {
                    FocusPlay(home, model.Info);
                    Assert.Equal(-1, held.GetValue(home));
                    Assert.Equal(PadButton.None, typeof(HomeScreen).GetField("heldButton", PrivateInstance).GetValue(home));
                    home.Handle(new NagiInput(PadButton.Down, NagiAction.MoveDown, InputKind.Release, InputSource.Keyboard));
                    Assert.False((bool)typeof(FrameMeter).GetField("running", PrivateInstance).GetValue(meter));
                    Assert.True(home.OnActions);
                }
                finally { meter.Stop(60); }
                return Task.CompletedTask;
            });
        }

        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

        private static HomeScreen HomeAtActionBoundary(HomeLayout layout, out HomeModel model)
        {
            var resources = new ResourceDictionary();
            var home = new HomeScreen(null, resources, null, new MotionPublisher(resources), null, null, null);
            model = (HomeModel)typeof(HomeScreen).GetField("model", PrivateInstance).GetValue(home);
            model.Layout = new HomeShelfLayout(layout, false);
            var index = model.Layout.IsGrid ? model.Layout.Columns : 1;
            for (var i = 0; i <= index; i++)
                model.Games.Add(new HomeGame(new Game("Game " + i) { Id = Guid.NewGuid() }, _ => null));
            model.Selected = model.Games[index];
            typeof(HomeScreen).GetField("index", PrivateInstance).SetValue(home, index);
            typeof(HomeScreen).GetField("settle", PrivateInstance).SetValue(home, new DispatcherTimer());
            return home;
        }

        private static void FocusPlay(HomeScreen home, HomeGame displayed)
        {
            var play = new Button { Name = HomeActions.NameOf(HomeAction.Main), DataContext = displayed };
            var handler = typeof(HomeScreen).GetMethod("OnFocused", PrivateInstance);
            play.AddHandler(UIElement.GotFocusEvent, Delegate.CreateDelegate(typeof(RoutedEventHandler), home, handler));
            play.RaiseEvent(new RoutedEventArgs(UIElement.GotFocusEvent, play));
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
