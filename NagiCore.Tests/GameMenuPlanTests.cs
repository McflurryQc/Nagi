using System;
using System.Collections.Generic;
using System.Linq;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class GameMenuPlanTests
    {
        private sealed class Row
        {
            public Row(string name, GameMenuRole role)
            {
                Name = name;
                Role = role;
            }

            public string Name { get; }
            public GameMenuRole Role { get; }
        }

        private static Row R(GameMenuRole role) => new Row(role.ToString(), role);
        private static Row Other(string name) => new Row(name, GameMenuRole.Other);

        private static GameMenuPlan<Row> Arrange(params Row[] rows) => GameMenuPlan.Arrange(rows, row => row.Role);

        private static string[] Names(IEnumerable<Row> rows) => rows.Select(row => row.Name).ToArray();

        [Theory]
        [InlineData(GameMenuRole.Pin, true)]
        [InlineData(GameMenuRole.ManageCollections, false)]
        [InlineData(GameMenuRole.Completion, true)]
        [InlineData(GameMenuRole.ManageTrailer, true)]
        [InlineData(GameMenuRole.ScreenshotSource, true)]
        [InlineData(GameMenuRole.Favorite, true)]
        [InlineData(GameMenuRole.Hidden, true)]
        [InlineData(GameMenuRole.Hdr, true)]
        [InlineData(GameMenuRole.EditFields, false)]
        [InlineData(GameMenuRole.EditImages, false)]
        [InlineData(GameMenuRole.Extensions, false)]
        [InlineData(GameMenuRole.MusicInfoCard, false)]
        [InlineData(GameMenuRole.Other, false)]
        [InlineData(GameMenuRole.Achievements, false)]
        [InlineData(GameMenuRole.Play, false)]
        public void OnlyInPlaceActionsKeepTheOverlayOpen(GameMenuRole role, bool stays)
            => Assert.Equal(stays, GameMenuRoles.StaysInPanel(role));

        [Fact]
        public void PersonalActionsStayTogetherBeforeTheEditingRows()
        {
            var plan = Arrange(R(GameMenuRole.Play), R(GameMenuRole.Favorite), Other("Benchmark"), R(GameMenuRole.EditFields),
                R(GameMenuRole.EditImages), R(GameMenuRole.ManageCollections), R(GameMenuRole.Pin));
            Assert.Equal(new[] { "Benchmark", "Pin", "ManageCollections", "EditFields", "EditImages" }, Names(plan.List));
            Assert.Equal(new[] { "Favorite" }, Names(plan.Toggles));
            Assert.True(new GameMenuRow(GameMenuRole.ManageCollections, null).Matches(GameMenuRole.ManageCollections, "Manage collections"));
        }

        [Fact]
        public void MissingProfileOrGameHidesPersonalActions()
        {
            var services = new GameMenuServices { TogglePin = _ => { }, RequestCollections = () => { } };
            Assert.Empty(services.PersonalEntries(Guid.NewGuid(), () => { }));
            services.IsPinned = _ => false;
            Assert.Empty(services.PersonalEntries(Guid.Empty, () => { }));
        }

        [Fact]
        public void PinReflectsSavedStateAndManagementRequestsDismissal()
        {
            var id = Guid.NewGuid();
            var pins = new PersonalGames();
            var calls = new List<string>();
            var services = new GameMenuServices
            {
                IsPinned = game => pins.Pins.Contains(game),
                TogglePin = pins.Toggle,
                RequestCollections = () => calls.Add("request")
            };
            var rows = services.PersonalEntries(id, () => calls.Add("dismiss")).ToList();
            Assert.Equal(2, rows.Count);
            var pin = rows[0];
            Assert.Equal(Words.Say("NagiCoreTextPinGame"), pin.Label);
            pin.Command.Execute(null);
            Assert.Equal(id, Assert.Single(pins.Pins));
            Assert.Equal(Words.Say("NagiCoreTextUnpinGame"), pin.Speech);
            services.TogglePin = _ => { };
            pin.Command.Execute(null);
            Assert.Equal(Words.Say("NagiCoreTextUnpinGame"), pin.Speech);
            Assert.Empty(calls);
            rows[1].Command.Execute(null);
            Assert.Equal(new[] { "request", "dismiss" }, calls);
        }

        [Fact]
        public void AnInstalledGameFallsIntoTheGroupsInOrder()
        {
            // Playnite's order, with Nagi Core's rows and the Completion tile added.
            var plan = Arrange(R(GameMenuRole.Play), R(GameMenuRole.Achievements), R(GameMenuRole.Favorite),
                R(GameMenuRole.Hidden), R(GameMenuRole.Hdr), R(GameMenuRole.EditFields), R(GameMenuRole.EditImages),
                R(GameMenuRole.ScreenshotSource), R(GameMenuRole.ManageTrailer), R(GameMenuRole.Extensions),
                R(GameMenuRole.Remove), R(GameMenuRole.Uninstall), R(GameMenuRole.Completion));

            Assert.Equal("Play", plan.Primary.Name);
            Assert.Equal(new[] { "Achievements", "Completion" }, Names(plan.Tiles));
            Assert.Equal(new[] { "Favorite", "Hidden", "Hdr" }, Names(plan.Toggles));
            Assert.Equal(new[] { "EditFields", "EditImages", "ScreenshotSource", "ManageTrailer", "Extensions" }, Names(plan.List));
            Assert.Equal(new[] { "Remove", "Uninstall" }, Names(plan.Danger));
            Assert.Equal(new[] { 1, 2, 3, 1, 1, 1, 1, 1, 2 }, plan.Lines.Select(line => line.Count).ToArray());
        }

        [Fact]
        public void AnUninstalledGameWithoutAchievementsLeadsWithInstall()
        {
            var plan = Arrange(R(GameMenuRole.Install), R(GameMenuRole.Favorite), R(GameMenuRole.Hidden),
                R(GameMenuRole.EditFields), R(GameMenuRole.Extensions), R(GameMenuRole.Remove), R(GameMenuRole.Completion));

            Assert.Equal("Install", plan.Primary.Name);
            Assert.Empty(plan.Tiles);
            Assert.Equal(new[] { "Completion", "EditFields", "Extensions" }, Names(plan.List));
            Assert.Equal(new[] { "Favorite", "Hidden" }, Names(plan.Toggles));
            Assert.Equal(new[] { "Remove" }, Names(plan.Danger));
        }

        [Fact]
        public void CompletionWithoutAchievementsPrecedesCustomActionsAndKeepsTheFocusOrder()
        {
            var plan = Arrange(R(GameMenuRole.Play), Other("Benchmark"), R(GameMenuRole.Favorite),
                R(GameMenuRole.Hidden), R(GameMenuRole.Hdr), R(GameMenuRole.EditImages), R(GameMenuRole.Completion));

            Assert.Empty(plan.Tiles);
            Assert.Equal(new[] { "Completion", "Benchmark", "EditImages" }, Names(plan.List));
            var sizes = plan.Lines.Select(line => line.Count).ToArray();
            Assert.Equal(new[] { 1, 3, 1, 1, 1 }, sizes);
            Assert.Equal(new GameMenuSpot(2, 0), GameMenuNavigation.Move(sizes, new GameMenuSpot(1, 2), PadButton.Down));
            Assert.Equal(new GameMenuSpot(1, 1), GameMenuNavigation.Move(sizes, new GameMenuSpot(2, 0), PadButton.Up));
        }

        [Fact]
        public void CustomActionsOpenTheListAndUnknownItemsCloseIt()
        {
            var plan = Arrange(R(GameMenuRole.Play), Other("Benchmark"), Other("Editor"), R(GameMenuRole.Favorite),
                R(GameMenuRole.Extensions), R(GameMenuRole.EditFields), Other("Something new"), R(GameMenuRole.Remove));

            Assert.Equal(new[] { "Benchmark", "Editor", "EditFields", "Extensions", "Something new" }, Names(plan.List));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void MusicInfoCardFollowsEditImagesWithoutMovingCustomActions(bool nativeMenu)
        {
            var rows = new List<Row> { R(GameMenuRole.Play), Other("Benchmark"), R(GameMenuRole.EditFields),
                R(GameMenuRole.EditImages), R(GameMenuRole.ScreenshotSource), Other("Another add-on") };
            if (nativeMenu) rows.Insert(1, R(GameMenuAddons.RoleFor("UniPlaySong", "Music Info Card")));
            else rows.Add(R(GameMenuRole.MusicInfoCard));

            var plan = Arrange(rows.ToArray());

            Assert.Equal(new[] { "Benchmark", "EditFields", "EditImages", "MusicInfoCard", "ScreenshotSource", "Another add-on" },
                Names(plan.List));
        }

        [Fact]
        public void OtherCommandsKeepTheirPlaceEvenIfTheOwnerOrTitleMatches()
        {
            Assert.Equal(GameMenuRole.Other, GameMenuAddons.RoleFor("UniPlaySong", "Play Next in Radio Queue"));
            Assert.Equal(GameMenuRole.Other, GameMenuAddons.RoleFor("AnotherAddon", "Music Info Card"));
        }

        [Fact]
        public void WithoutPlayOrInstallTheMenuStartsWithTheNextGroup()
        {
            var plan = Arrange(R(GameMenuRole.Favorite), R(GameMenuRole.EditFields), R(GameMenuRole.Completion));

            Assert.False(plan.HasPrimary);
            Assert.Equal(new[] { "Favorite" }, Names(plan.Lines[0]));
            Assert.Equal(new[] { "Completion" }, Names(plan.Lines[1]));
        }

        [Fact]
        public void OnlyUnknownItemsStayInPlayniteOrder()
        {
            var plan = Arrange(Other("One"), Other("Two"));

            Assert.Equal(new[] { "One", "Two" }, Names(plan.List));
            Assert.Empty(plan.Tiles);
            Assert.Empty(plan.Danger);
        }

        [Theory]
        [InlineData("GameMenuPlayButtonTemplate", GameMenuRole.Play)]
        [InlineData("GameMenuFavoriesButtonTemplate", GameMenuRole.Favorite)]
        [InlineData("NagiScreenshotSourceMenuTemplate", GameMenuRole.ScreenshotSource)]
        [InlineData("GameMenuCustomActionButtonTemplate", GameMenuRole.Other)]
        [InlineData(null, GameMenuRole.Other)]
        public void RolesComeFromTemplateKeys(string key, GameMenuRole role) => Assert.Equal(role, GameMenuRoles.Of(key));

        [Fact]
        public void MovingThroughTheGroupsFollowsTheNearestItem()
        {
            // Play; Achievements, Completion; Favorite, Hidden, HDR; Edit fields; ...
            var lines = new[] { 1, 2, 3, 1, 1, 2 };
            var spot = new GameMenuSpot(0, 0);
            spot = GameMenuNavigation.Move(lines, spot, PadButton.Down);
            Assert.Equal(new GameMenuSpot(1, 0), spot);
            spot = GameMenuNavigation.Move(lines, spot, PadButton.Down);
            Assert.Equal(new GameMenuSpot(2, 0), spot);
            spot = GameMenuNavigation.Move(lines, spot, PadButton.Right);
            Assert.Equal(new GameMenuSpot(2, 1), spot);
            spot = GameMenuNavigation.Move(lines, spot, PadButton.Down);
            Assert.Equal(new GameMenuSpot(3, 0), spot);
        }

        [Fact]
        public void EdgesStopAndTheRightItemLeadsBackToTheRight()
        {
            var lines = new[] { 1, 2, 3, 2 };
            Assert.Equal(new GameMenuSpot(0, 0), GameMenuNavigation.Move(lines, new GameMenuSpot(0, 0), PadButton.Up));
            Assert.Equal(new GameMenuSpot(2, 2), GameMenuNavigation.Move(lines, new GameMenuSpot(2, 2), PadButton.Right));
            Assert.Equal(new GameMenuSpot(1, 0), GameMenuNavigation.Move(lines, new GameMenuSpot(1, 0), PadButton.Left));
            Assert.Equal(new GameMenuSpot(2, 2), GameMenuNavigation.Move(lines, new GameMenuSpot(1, 1), PadButton.Down));
            Assert.Equal(new GameMenuSpot(3, 1), GameMenuNavigation.Move(lines, new GameMenuSpot(2, 2), PadButton.Down));
            Assert.Equal(new GameMenuSpot(3, 1), GameMenuNavigation.Move(lines, new GameMenuSpot(3, 1), PadButton.Down));
        }

        [Fact]
        public void SingleTileAndSingleToggleRowsTakeTheFocus()
        {
            var lines = new[] { 1, 1, 1, 1 };
            Assert.Equal(new GameMenuSpot(1, 0), GameMenuNavigation.Move(lines, new GameMenuSpot(0, 0), PadButton.Down));
            Assert.Equal(new GameMenuSpot(1, 0), GameMenuNavigation.Move(lines, new GameMenuSpot(1, 0), PadButton.Right));
            Assert.Equal(new GameMenuSpot(2, 0), GameMenuNavigation.Move(lines, new GameMenuSpot(1, 0), PadButton.Down));
        }

        [Fact]
        public void TheDetailsLineLeavesOutWhatIsMissing()
        {
            Assert.Equal("Steam · 10 h 22 min · Installed", GameMenuText.Details("Steam", 622 * 60, true));
            Assert.Equal("Not installed", GameMenuText.Details(null, 0, false));
            Assert.Equal("45 min · Installed", GameMenuText.Details("  ", 45 * 60, true));
        }

        [Fact]
        public void TileValuesReadAsCountsAndStatuses()
        {
            Assert.Equal("43 / 66", GameMenuText.Trophies(43, 66));
            Assert.Null(GameMenuText.Trophies(0, 0));
            Assert.Equal("Completed", GameMenuText.Completion("Completed"));
            Assert.Equal("Not set", GameMenuText.Completion(null));
        }

        [Theory]
        [InlineData("UniPlaySong", "NagiIconMusic")]
        [InlineData("uniplaysong", "NagiIconMusic")]
        [InlineData("SomeOtherAddon", GameMenuAddons.FallbackIcon)]
        [InlineData("Playnite.FullscreenApp", null)]
        [InlineData("Playnite.SDK", null)]
        [InlineData("NagiCore", null)]
        [InlineData("System.Core", null)]
        [InlineData(null, null)]
        public void AddOnRowsGetTheirAddOnsIconAndPlayniteRowsNone(string owner, string icon)
        {
            Assert.Equal(icon, GameMenuAddons.IconFor(owner));
        }

        [Theory]
        [InlineData(GameMenuRole.EditFields, true)]
        [InlineData(GameMenuRole.EditImages, true)]
        [InlineData(GameMenuRole.Extensions, true)]
        [InlineData(GameMenuRole.Remove, true)]
        [InlineData(GameMenuRole.Play, false)]
        [InlineData(GameMenuRole.Install, false)]
        [InlineData(GameMenuRole.Achievements, false)]
        [InlineData(GameMenuRole.Uninstall, false)]
        // Play actions and other add-ons' rows, whose own windows Game settings must not cover.
        [InlineData(GameMenuRole.MusicInfoCard, false)]
        [InlineData(GameMenuRole.Other, false)]
        // These open inside the menu and come back on their own.
        [InlineData(GameMenuRole.Completion, false)]
        [InlineData(GameMenuRole.ScreenshotSource, false)]
        [InlineData(GameMenuRole.ManageTrailer, false)]
        [InlineData(GameMenuRole.Favorite, false)]
        public void SubmenusComeBackToGameSettingsButActionsDoNot(GameMenuRole role, bool reopens)
        {
            Assert.Equal(reopens, GameMenuReturns.Reopens(role));
        }

        [Fact]
        public void ComingBackFindsTheSameRowAndTellsUnknownRowsApartByLabel()
        {
            var music = new GameMenuRow(GameMenuRole.Other, "Music Info Card");
            Assert.True(music.Matches(GameMenuRole.Other, "Music Info Card"));
            Assert.False(music.Matches(GameMenuRole.Other, "Open in browser"));
            Assert.False(music.Matches(GameMenuRole.Extensions, "Music Info Card"));

            var images = new GameMenuRow(GameMenuRole.EditImages, "Edit images");
            Assert.True(images.Matches(GameMenuRole.EditImages, "Modifier les images"));
        }
    }
}
