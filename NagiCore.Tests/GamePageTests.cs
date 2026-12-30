using System;
using System.Collections.Generic;
using System.Linq;
using Nagi.Core;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class GamePageShotTests
    {
        [Fact]
        public void NoScreenshotsHidesTheRowAndLeavesFocusOnTheActions()
        {
            var shots = new GamePageShots { IsLoading = true };
            shots.Show(Array.Empty<StoreShot>());

            Assert.Empty(shots.Shots);
            Assert.False(shots.HasShots);
            Assert.False(shots.IsLoading);
            Assert.False(Press(shots, NagiAction.MoveDown));
            Assert.Equal(GamePageZone.Actions, shots.Zone);
        }

        [Fact]
        public void OverviewMovesBetweenActionsAndShotsAndBackFromTheViewer()
        {
            var shots = WithShots();
            Assert.True(Press(shots, NagiAction.MoveDown));
            Assert.Equal(GamePageZone.Shots, shots.Zone);
            Assert.True(shots.Shots[0].IsFocused);
            Press(shots, NagiAction.MoveRight);
            Assert.True(shots.Shots[1].IsFocused);
            Assert.True(Press(shots, NagiAction.Confirm));
            Assert.True(shots.ViewerOpen);
            Assert.Equal("2 / 3", shots.ViewedCount);
            Assert.True(Press(shots, NagiAction.Confirm));
            Assert.True(shots.ViewerOpen);
            Press(shots, NagiAction.MoveRight);
            Press(shots, NagiAction.MoveRight);
            Assert.Equal("3 / 3", shots.ViewedCount);
            Press(shots, NagiAction.MoveLeft);
            Assert.True(Press(shots, NagiAction.Back));
            Assert.Equal(GamePageZone.Shots, shots.Zone);
            Assert.False(shots.ViewerOpen);
            Assert.True(shots.Shots[1].IsFocused);
            Assert.False(Press(shots, NagiAction.Back));
            Press(shots, NagiAction.MoveUp);
            Assert.Equal(GamePageZone.Actions, shots.Zone);
            Assert.All(shots.Shots, shot => Assert.False(shot.IsFocused));
            Press(shots, NagiAction.MoveDown);
            Assert.True(shots.Shots[0].IsFocused);
        }

        [Fact]
        public void TrailerLeadsTheMediaRowAndTheViewerBrowsesOnlyScreenshots()
        {
            var shots = WithShots();
            shots.SetTrailer("VideoTrailer.mp4");
            var opened = 0;

            Assert.True(Press(shots, NagiAction.MoveDown));
            Assert.True(shots.TrailerFocused);
            Press(shots, NagiAction.Confirm, playTrailer: () => opened++);
            Assert.Equal(1, opened);
            Assert.True(shots.TrailerFocused);
            Assert.False(shots.ViewerOpen);

            Press(shots, NagiAction.MoveRight);
            Assert.True(shots.Shots[0].IsFocused);
            Press(shots, NagiAction.Confirm);
            Press(shots, NagiAction.MoveLeft);
            Assert.True(shots.ViewerOpen);
            Assert.Equal("1 / 3", shots.ViewedCount);
            Press(shots, NagiAction.Back);
            Press(shots, NagiAction.MoveLeft);
            Assert.True(shots.TrailerFocused);
        }

        [Fact]
        public void HidingScreenshotsKeepsTheTrailerAvailableAndFocused()
        {
            var shots = WithShots();
            shots.SetTrailer("VideoTrailer.mp4");
            Press(shots, NagiAction.MoveDown);

            Assert.False(shots.BeginLookup(false));
            Assert.True(shots.TrailerFocused);
            Assert.True(shots.HasMedia);
            Assert.False(shots.HasShots);
            Press(shots, NagiAction.MoveRight);
            Assert.True(shots.TrailerFocused);

            shots.SetTrailer(null);
            Assert.False(shots.HasMedia);
            Assert.Equal(GamePageZone.Actions, shots.Zone);
        }

        [Theory]
        [InlineData(false, NagiAction.NextTab, GamePageTab.About)]
        [InlineData(false, NagiAction.PreviousTab, GamePageTab.Overview)]
        [InlineData(true, NagiAction.NextTab, GamePageTab.About)]
        [InlineData(true, NagiAction.PreviousTab, GamePageTab.Overview)]
        public void ShouldersLeaveShotsAndTheViewerForTheActions(bool viewer, NagiAction shoulder, GamePageTab expected)
        {
            var shots = WithShots();
            var tab = GamePageTab.Overview;
            Press(shots, NagiAction.MoveDown);
            if (viewer) Press(shots, NagiAction.Confirm);

            Assert.True(Press(shots, shoulder, step => tab = PageTabs.Step(PageTabs.For(false), tab, step)));
            Assert.Equal(expected, tab);
            Assert.Equal(GamePageZone.Actions, shots.Zone);
            Assert.False(shots.ViewerOpen);
            Assert.All(shots.Shots, shot => Assert.False(shot.IsFocused));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ChangingSourceReturnsFromTheViewerAndClearsTheOldSelection(bool loading)
        {
            var shots = WithShots();
            Press(shots, NagiAction.MoveDown);
            Press(shots, NagiAction.MoveRight);
            Press(shots, NagiAction.Confirm);
            var old = shots.FocusedShot;

            Assert.True(shots.BeginLookup(loading));
            Assert.False(old.IsFocused);
            Assert.False(shots.HasShots);
            Assert.False(shots.ViewerOpen);
            Assert.Null(shots.Viewed);
            Assert.Equal(loading, shots.IsLoading);
            Assert.Equal(GamePageZone.Actions, shots.Zone);
            Assert.False(Press(shots, NagiAction.MoveDown));

            if (loading)
            {
                var replacement = new StoreShot("new");
                shots.Show(new[] { replacement });
                Assert.True(Press(shots, NagiAction.MoveDown));
                Assert.Same(replacement, shots.FocusedShot);
            }
        }

        [Fact]
        public void DownFromTheScreenshotsReachesTheDlcAndUpReturnsToTheSameScreenshot()
        {
            var shots = WithShots();
            shots.ShowDlc(Dlc(2));
            StoreTile opened = null;

            Press(shots, NagiAction.MoveDown);
            Press(shots, NagiAction.MoveRight);
            Press(shots, NagiAction.MoveRight);
            Assert.True(Press(shots, NagiAction.MoveDown));
            Assert.Equal(GamePageZone.Dlc, shots.Zone);
            Assert.True(shots.Dlc.Active);
            Assert.True(shots.Dlc.Tiles[0].IsFocused);
            Assert.All(shots.Shots, shot => Assert.False(shot.IsFocused));

            Press(shots, NagiAction.MoveRight);
            Press(shots, NagiAction.MoveRight);
            Assert.True(shots.Dlc.Tiles[1].IsFocused);
            Assert.False(shots.Dlc.Tiles[0].IsFocused);
            Assert.True(shots.Handle(new NagiInput(PadButton.A, NagiAction.Confirm, InputKind.Press, InputSource.Controller), null, null, tile => opened = tile));
            Assert.Same(shots.Dlc.Tiles[1], opened);
            Assert.False(Press(shots, NagiAction.MoveDown));

            Press(shots, NagiAction.MoveUp);
            Assert.Equal(GamePageZone.Shots, shots.Zone);
            Assert.True(shots.Shots[2].IsFocused);
            Assert.False(shots.Dlc.Active);
            Assert.All(shots.Dlc.Tiles, tile => Assert.False(tile.IsFocused));
        }

        [Fact]
        public void WithoutMediaDownGoesFromTheActionsToTheDlcAndBack()
        {
            var shots = new GamePageShots();
            shots.ShowDlc(Dlc(1));

            Assert.True(Press(shots, NagiAction.MoveDown));
            Assert.Equal(GamePageZone.Dlc, shots.Zone);
            Press(shots, NagiAction.MoveUp);
            Assert.Equal(GamePageZone.Actions, shots.Zone);
        }

        [Fact]
        public void ShouldersLeaveTheDlcForTheActions()
        {
            var shots = new GamePageShots();
            shots.ShowDlc(Dlc(2));
            var tab = GamePageTab.Overview;
            Press(shots, NagiAction.MoveDown);

            Assert.True(Press(shots, NagiAction.NextTab, step => tab = PageTabs.Step(PageTabs.For(false), tab, step)));
            Assert.Equal(GamePageTab.About, tab);
            Assert.Equal(GamePageZone.Actions, shots.Zone);
            Assert.All(shots.Dlc.Tiles, tile => Assert.False(tile.IsFocused));
        }

        [Fact]
        public void BackFromADlcPageFocusesTheSameTileAndUpLandsOnTheTrailer()
        {
            var shots = WithShots();
            shots.SetTrailer("VideoTrailer.mp4");
            shots.ShowDlc(Dlc(3));

            shots.FocusDlc(2);
            Assert.True(shots.Dlc.Tiles[2].IsFocused);
            Assert.Equal(2, shots.DlcIndex);
            Assert.False(shots.BeginLookup(true));
            Assert.Equal(GamePageZone.Dlc, shots.Zone);
            Press(shots, NagiAction.MoveUp);
            Assert.True(shots.TrailerFocused);
        }

        [Fact]
        public void VirtualDlcRowKeepsTheRingInViewEvenWhenRestoringADistantTile()
        {
            var right = 29 * StoreGrid.TileStride + StoreGrid.TileWidth + 10;
            Assert.Equal(right - 1800, GamePage.DlcOffset(29, 0, 1800));
            Assert.Equal(4 * StoreGrid.TileStride - 10, GamePage.DlcOffset(4, right - 1800, 1800));
            Assert.Equal(0d, GamePage.DlcOffset(0, 440, 1800));
            Assert.Equal(440d, GamePage.DlcOffset(5, 440, 1800));
        }

        [Fact]
        public void AFocusedDlcRowCanShrinkAndDisappear()
        {
            var shots = WithShots();
            shots.ShowDlc(Dlc(3));
            shots.FocusDlc(2);

            shots.ShowDlc(Dlc(1));
            Assert.Equal(GamePageZone.Dlc, shots.Zone);
            Assert.True(shots.Dlc.Tiles[0].IsFocused);

            shots.ShowDlc(DlcRead.None);
            Assert.Equal(GamePageZone.Actions, shots.Zone);
            Assert.False(shots.Dlc.Active);
        }

        [Fact]
        public void NoDlcLeavesDownOnTheScreenshots()
        {
            var shots = WithShots();
            shots.ShowDlc(DlcRead.None);
            Press(shots, NagiAction.MoveDown);

            Assert.False(Press(shots, NagiAction.MoveDown));
            Assert.Equal(GamePageZone.Shots, shots.Zone);
            Assert.False(shots.Dlc.HasDlc);
        }

        [Fact]
        public void TheDlcTitleGivesSteamsTotalOnlyWhenTheRowShowsFewer()
        {
            Assert.Equal("DLC", DlcText.Title(3, 3));
            Assert.Equal("DLC · 109", DlcText.Title(30, 109));
        }

        private static DlcRead Dlc(int count) =>
            new DlcRead(Enumerable.Range(1, count).Select(id => new StoreGame { AppId = id, Name = "DLC " + id, Price = "C$ 4.99" }).ToList(), count);

        [Fact]
        public void AShortClipPreviewAddsNoTrailerTile()
        {
            var empty = new GamePageShots();
            empty.PreviewPath = "VideoMicrotrailer.mp4";
            Assert.False(empty.HasTrailer);
            Assert.False(empty.HasMedia);

            var shots = WithShots();
            var title = shots.Title;
            var revision = shots.TrailerRevision;
            shots.PreviewPath = "VideoMicrotrailer.mp4";
            Assert.False(shots.HasTrailer);
            Assert.True(shots.HasMedia);
            Assert.Equal(title, shots.Title);
            Assert.Equal(revision, shots.TrailerRevision);
        }

        [Fact]
        public void ReplacingTheTrailerAtTheSamePathRefreshesTheMediaWithoutMovingItsFocus()
        {
            var shots = WithShots();
            Assert.True(shots.SetTrailer("trailer.mp4"));
            shots.FocusTrailer();
            var revision = shots.TrailerRevision;

            Assert.False(shots.SetTrailer("trailer.mp4"));
            Assert.Equal(revision, shots.TrailerRevision);
            Assert.True(shots.SetTrailer("trailer.mp4", replaced: true));
            Assert.True(shots.TrailerFocused);
            Assert.True(shots.TrailerRevision > revision);

            Assert.True(shots.SetTrailer(null));
            Assert.False(shots.HasTrailer);
            Assert.True(shots.HasShots);
            Assert.Equal(GamePageZone.Actions, shots.Zone);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void SimilarIsLastAndUpRemembersBothRows(bool media, bool dlc)
        {
            var shots = media ? WithShots() : new GamePageShots();
            if (dlc) shots.ShowDlc(Dlc(2));
            shots.ShowSimilar(new[] { new SimilarGame { Id = Guid.NewGuid() }, new SimilarGame { Id = Guid.NewGuid() } });
            foreach (var present in new[] { media, dlc, true }.Where(value => value))
            {
                Press(shots, NagiAction.MoveDown);
                Press(shots, NagiAction.MoveRight);
            }
            Assert.Equal(GamePageZone.Similar, shots.Zone);
            Press(shots, NagiAction.MoveRight);
            Assert.Equal(1, shots.SimilarIndex);
            Press(shots, NagiAction.MoveUp);
            if (dlc)
            {
                Assert.Equal(GamePageZone.Dlc, shots.Zone);
                Assert.Equal(1, shots.DlcIndex);
                Press(shots, NagiAction.MoveUp);
            }
            if (media)
            {
                Assert.Equal(GamePageZone.Shots, shots.Zone);
                Assert.Equal(1, shots.ShotIndex);
                Press(shots, NagiAction.MoveUp);
            }
            Assert.Equal(GamePageZone.Actions, shots.Zone);
        }

        [Fact]
        public void RefreshTracksIdentityThenNearestTileThenLateDlc()
        {
            var shots = new GamePageShots();
            var a = new SimilarGame { Id = Guid.NewGuid() };
            var b = new SimilarGame { Id = Guid.NewGuid() };
            shots.ShowSimilar(new[] { a, b });
            Press(shots, NagiAction.MoveDown);
            Press(shots, NagiAction.MoveLeft);
            shots.ShowDlc(Dlc(1));
            shots.ShowSimilar(new[] { b, a });
            Assert.Equal(1, shots.SimilarIndex);
            shots.ShowSimilar(new[] { b });
            Assert.Equal(0, shots.SimilarIndex);
            Assert.Equal(GamePageZone.Similar, shots.Zone);
            shots.ShowSimilar(Array.Empty<SimilarGame>());
            Assert.Equal(GamePageZone.Dlc, shots.Zone);
        }

        [Fact]
        public void OnlyPressInspectsAndOnlyMultipleTabsLeaveTheRow()
        {
            var shots = new GamePageShots();
            shots.ShowSimilar(new[] { new SimilarGame { Id = Guid.NewGuid() } });
            Press(shots, NagiAction.MoveDown);
            var opens = 0;
            foreach (var kind in new[] { InputKind.Press, InputKind.Repeat })
                Assert.True(shots.Handle(new NagiInput(PadButton.A, NagiAction.Confirm, kind, InputSource.Controller),
                    null, openSimilar: match => opens++));
            Assert.Equal(1, opens);
            var steps = 0;
            foreach (var action in new[] { NagiAction.NextTab, NagiAction.PreviousTab })
                shots.Handle(new NagiInput(PadButton.None, action, InputKind.Press, InputSource.Controller), n => steps++, oneTab: true);
            Assert.Equal(GamePageZone.Similar, shots.Zone);
            Press(shots, NagiAction.NextTab, n => steps++);
            Assert.Equal(1, steps);
            Assert.Equal(GamePageZone.Actions, shots.Zone);
        }

        private static GamePageShots WithShots()
        {
            var shots = new GamePageShots();
            shots.Show(new[] { new StoreShot("one"), new StoreShot("two"), new StoreShot("three") });
            return shots;
        }

        private static bool Press(GamePageShots shots, NagiAction action, Action<int> stepTab = null, Action playTrailer = null) =>
            shots.Handle(new NagiInput(PadButton.None, action, InputKind.Press, InputSource.Controller), stepTab, playTrailer);
    }

    public class GamePageTests
    {
        private const ulong Mb = 1024UL * 1024;
        private const ulong Gb = Mb * 1024;

        [Fact]
        public void InstallChipReadsLikeTheSpec()
        {
            Assert.Equal("Installed · 850 MB", InstallText.For(true, 850 * Mb));
            Assert.Equal("Installed · 4.3 GB", InstallText.For(true, (ulong)(4.25 * Gb)));
            Assert.Equal("Installed · 18 GB", InstallText.For(true, (ulong)(18.4 * Gb)));
            Assert.Equal("Installed", InstallText.For(true, null));
            Assert.Equal("Installed", InstallText.For(true, 0));
            Assert.Equal("Not installed", InstallText.For(false, 18 * Gb));
        }

        [Fact]
        public void CardFactsLeaveOutWhatIsMissing()
        {
            var source = new GameFactSource
            {
                Developers = new[] { "Supergiant Games" },
                Released = new ReleaseDate(2025, 9, 25),
                Genres = new[] { "Action", "Roguelike", "RPG", "Indie" }
            };

            var facts = GameFacts.Card(source);

            Assert.Equal(new[] { "Developer", "Released", "Genres" }, facts.Select(f => f.Label));
            Assert.Equal("September 25, 2025", facts[1].Value);
            Assert.Equal("Action · Roguelike · RPG", facts[2].Value);
        }

        [Fact]
        public void NoFactsMeansNoCard()
        {
            Assert.Empty(GameFacts.Card(new GameFactSource()));
        }

        [Fact]
        public void AboutListsEverything()
        {
            var source = new GameFactSource
            {
                Developers = new[] { "A", "B", "C" },
                Genres = new[] { "Action", "Roguelike", "RPG", "Indie" },
                Platforms = new[] { "PC (Windows)" },
                Library = "Steam"
            };

            var facts = GameFacts.About(source);

            Assert.Equal(new[] { "Developers", "Genres", "Platforms", "Library" }, facts.Select(f => f.Label));
            Assert.Equal("A, B, C", facts[0].Value);
            Assert.Equal("Action · Roguelike · RPG · Indie", facts[1].Value);
        }

        [Fact]
        public void PartialDatesShowWhatIsKnown()
        {
            Assert.Equal("May 2024", GameFacts.Date(new ReleaseDate(2024, 5)));
            Assert.Equal("2024", GameFacts.Date(new ReleaseDate(2024)));
            Assert.Null(GameFacts.Date(null));
        }
    }
}

namespace Nagi.Core.Tests
{
    public class BeatCardTests
    {
        private const long Hour = 3600;
        private static readonly BeatTimes Hades = new BeatTimes(30 * Hour, 45 * Hour, 70 * Hour);

        [Fact]
        public void BetweenMainAndExtrasReadsLikeTheSpec()
        {
            var card = BeatCard.For(Hades, HltbTimes.MainStory, 41 * Hour);

            Assert.Equal(new[] { "30 h", "45 h", "70 h" }, card.Times.Select(t => t.Value));
            Assert.Equal(new[] { "Main story", "+ Extras", "Completionist" }, card.Times.Select(t => t.Label));
            Assert.Equal(0.586, card.Fill, 3);
            Assert.Equal(new[] { 0.429, 0.643 }, card.Marks.Select(m => System.Math.Round(m, 3)));
            Assert.Equal("You: 41 h · past main", card.You);
            Assert.Equal("≈ 4 h to finish Extras", card.Next);
        }

        [Fact]
        public void BeforeTheFirstTimeOnlyTheHoursShow()
        {
            var card = BeatCard.For(Hades, HltbTimes.MainStory, 12 * Hour);

            Assert.Equal("You: 12 h", card.You);
            Assert.Equal("≈ 18 h to finish the main story", card.Next);
        }

        [Theory]
        [InlineData(2700, "You: 45 min")]
        [InlineData(38700, "You: 10 h 45 min")]
        public void PlayerTimeShowsTheActualDuration(ulong seconds, string expected)
        {
            var card = BeatCard.For(Hades, HltbTimes.MainStory, seconds);

            Assert.Equal(expected, card.You);
        }

        [Fact]
        public void PastEveryTime()
        {
            var card = BeatCard.For(Hades, HltbTimes.MainStory, 80 * Hour);

            Assert.Equal(1.0, card.Fill);
            Assert.Equal("You: 80 h · past completionist", card.You);
            Assert.Equal("Past every time", card.Next);
        }

        [Fact]
        public void NeverPlayedShowsTheTimesAlone()
        {
            var card = BeatCard.For(Hades, HltbTimes.MainStory, 0);

            Assert.Equal(3, card.Times.Count);
            Assert.Equal(0, card.Fill);
            Assert.Null(card.You);
            Assert.Null(card.Next);
        }

        [Fact]
        public void MissingTimesAreLeftOut()
        {
            var card = BeatCard.For(new BeatTimes(10 * Hour, 0, 25 * Hour), HltbTimes.MainStory, 0);

            Assert.Equal(new[] { "Main story", "Completionist" }, card.Times.Select(t => t.Label));
            Assert.Equal(new[] { 0.4 }, card.Marks);
        }

        [Fact]
        public void OffOrNoTimesMeansNoCard()
        {
            Assert.Null(BeatCard.For(Hades, HltbTimes.Off, 0));
            Assert.Null(BeatCard.For(null, HltbTimes.MainStory, 0));
            Assert.Null(BeatCard.For(new BeatTimes(0, 0, 0), HltbTimes.MainStory, 0));
        }
    }
}

namespace Nagi.Core.Tests
{
    public class GamePageTabTests
    {
        [Fact]
        public void TheTrophiesTabIsLabelledAchievements()
        {
            Assert.Equal("Achievements", new PageTabItem(GamePageTab.Trophies, _ => { }).Label);
        }

        [Fact]
        public void TheTrophiesSectionIsNamedAchievements()
        {
            Assert.Equal("Achievements", TopBar.Name(NagiScreen.Trophies));
            Assert.Equal("Store", TopBar.Name(NagiScreen.Store));
        }

        [Fact]
        public void TabsStepWithoutWrapping()
        {
            var tabs = PageTabs.For(false);
            Assert.Equal(new[] { GamePageTab.Overview, GamePageTab.About, GamePageTab.Trophies, GamePageTab.Captures }, tabs);
            Assert.Equal(GamePageTab.About, PageTabs.Step(tabs, GamePageTab.Overview, 1));
            Assert.Equal(GamePageTab.Trophies, PageTabs.Step(tabs, GamePageTab.About, 1));
            Assert.Equal(GamePageTab.Captures, PageTabs.Step(tabs, GamePageTab.Trophies, 1));
            Assert.Equal(GamePageTab.Captures, PageTabs.Step(tabs, GamePageTab.Captures, 1));
            Assert.Equal(GamePageTab.Overview, PageTabs.Step(tabs, GamePageTab.Overview, -1));
            Assert.Equal(GamePageTab.Overview, PageTabs.Step(tabs, GamePageTab.About, -1));
        }

        [Fact]
        public void TimelineComesAfterCapturesWhileItsSwitchIsOn()
        {
            var tabs = PageTabs.For(true);
            Assert.Equal(GamePageTab.Captures, PageTabs.Step(tabs, GamePageTab.Trophies, 1));
            Assert.Equal(GamePageTab.Timeline, PageTabs.Step(tabs, GamePageTab.Captures, 1));
            Assert.Equal(GamePageTab.Timeline, PageTabs.Step(tabs, GamePageTab.Timeline, 1));
            Assert.Equal(GamePageTab.Captures, PageTabs.Step(tabs, GamePageTab.Timeline, -1));
            Assert.True(new NagiSettings().Timeline);
        }

        [Fact]
        public void OnlyTabsWithContentAreShownInTheirOrder()
        {
            var all = PageTabs.For(true, true);
            Assert.Equal(all, PageTabs.Shown(all, _ => true, GamePageTab.Overview));
            Assert.Equal(new[] { GamePageTab.Overview, GamePageTab.About, GamePageTab.Timeline },
                PageTabs.Shown(all, t => t == GamePageTab.About || t == GamePageTab.Timeline, GamePageTab.Overview));
            Assert.Equal(new[] { GamePageTab.Overview }, PageTabs.Shown(all, _ => false, GamePageTab.Overview));
        }

        [Fact]
        public void TheCurrentTabStaysWhileEmpty()
        {
            Assert.Equal(new[] { GamePageTab.Overview, GamePageTab.Captures },
                PageTabs.Shown(PageTabs.For(true, true), _ => false, GamePageTab.Captures));
        }

        [Fact]
        public void SwitchedOffTabsStayHiddenWithContent()
        {
            Assert.Equal(new[] { GamePageTab.Overview, GamePageTab.About, GamePageTab.Trophies, GamePageTab.Captures },
                PageTabs.Shown(PageTabs.For(false), _ => true, GamePageTab.Overview));
        }

        [Fact]
        public void JoiningTabsKeepTheCurrentTabMarked()
        {
            var game = new HomeGame(new Game { Name = "Celeste" }, _ => null);
            var model = new GamePageModel(game, "Home", new List<GameFact>(), new List<GameFact>(), false, _ => { },
                tabs: new[] { GamePageTab.Overview, GamePageTab.Captures }) { Tab = GamePageTab.Captures };
            Assert.False(model.HasOneTab);

            model.ShowTabs(new[] { GamePageTab.Overview, GamePageTab.Trophies, GamePageTab.Captures, GamePageTab.News });

            Assert.Equal(new[] { GamePageTab.Captures }, model.Tabs.Where(t => t.IsCurrent).Select(t => t.Tab));
            Assert.Equal(GamePageTab.News, PageTabs.Step(model.TabOrder, model.Tab, 1));
            Assert.Equal(GamePageTab.Trophies, PageTabs.Step(model.TabOrder, model.Tab, -1));
        }

        [Fact]
        public void OverviewAloneHasOneTab()
        {
            var model = new GamePageModel(new HomeGame(new Game { Name = "Manual" }, _ => null), "Home", new List<GameFact>(), new List<GameFact>(), false, _ => { },
                tabs: new[] { GamePageTab.Overview });
            Assert.True(model.HasOneTab);
            Assert.True(model.Tabs.Single().IsCurrent);
        }

        [Fact]
        public void OverviewAloneLeavesOutTheTabsHint()
        {
            Assert.Equal(new[] { "A Play", "Y Game settings", "B Back" }, Read(HintPlace.GamePageOneTab, ButtonStyle.Xbox, "Play"));
            Assert.Equal(new[] { "A View", "Y Game settings", "B Back" }, Read(HintPlace.GamePageShotOneTab, ButtonStyle.Xbox, null));
            Assert.Equal(new[] { "A Open", "Y Game settings", "B Back" }, Read(HintPlace.GamePageDlcOneTab, ButtonStyle.Xbox, "Play"));
        }

        [Fact]
        public void TimelineHintsFollowTheFocusedDay()
        {
            Assert.Equal(new[] { "A Details", "←→ Achievements", "↑↓ Days", "LB RB Tabs", "B Back" }, Read(HintPlace.GamePageTimelineTrophies, ButtonStyle.Xbox, null));
            Assert.Equal(new[] { "A Details", "↑↓ Days", "LB RB Tabs", "B Back" }, Read(HintPlace.GamePageTimelineTrophy, ButtonStyle.Xbox, null));
            Assert.Equal(new[] { "↑↓ Days", "LB RB Tabs", "B Back" }, Read(HintPlace.GamePageTimeline, ButtonStyle.Xbox, null));
        }

        [Fact]
        public void SimilarHintsDescribeInspection()
        {
            Assert.Equal(new[] { "A Game details", "LB RB Tabs", "B Back" }, Read(HintPlace.GamePageSimilar, ButtonStyle.Xbox, null));
            Assert.Equal(new[] { "A Game details", "B Back" }, Read(HintPlace.GamePageSimilarOneTab, ButtonStyle.Xbox, null));
        }

        private static string[] Read(HintPlace place, ButtonStyle style, string action) =>
            HintSets.For(place, style, false, action).Select(h => (h.Key + " " + h.SecondKey).Trim() + " " + h.Label).ToArray();

        [Fact]
        public void PageHintsNameTheFocusedAction()
        {
            Assert.Equal(new[] { "A Resume", "Y Game settings", "LB RB Tabs", "B Back" }, Read(HintPlace.GamePage, ButtonStyle.Xbox, "Resume"));
        }

        [Fact]
        public void AboutAddsScrolling()
        {
            Assert.Equal(new[] { "✕ Play", "△ Game settings", "↑↓ Scroll", "L1 R1 Tabs", "◯ Back" }, Read(HintPlace.GamePageAbout, ButtonStyle.PlayStation, "Play"));
        }

        [Fact]
        public void ScreenshotHintsOfferViewAndGameSettings()
        {
            Assert.Equal(new[] { "A View", "Y Game settings", "LB RB Tabs", "B Back" }, Read(HintPlace.GamePageShot, ButtonStyle.Xbox, null));
            Assert.Equal(new[] { "A Trailer", "Y Game settings", "LB RB Tabs", "B Back" }, Read(HintPlace.GamePageShot, ButtonStyle.Xbox, "Trailer"));
            Assert.Equal(new[] { "A Open", "Y Game settings", "LB RB Tabs", "B Back" }, Read(HintPlace.GamePageDlc, ButtonStyle.Xbox, "Play"));
        }
    }
}

namespace Nagi.Core.Tests
{
    public class GamePageHintTests
    {
        [Fact]
        public void ViewRecapUsesTheActionHintAndKeepsGameSettings()
        {
            var hints = HintSets.For(HintPlace.GamePage, ButtonStyle.Xbox, action: "NagiCoreTextViewRecap");
            Assert.Equal(new[] { "View recap", "Game settings", "Tabs", "Back" }, hints.Select(h => h.Label));
        }

        [Fact]
        public void GameSettingsFocusedIsNotNamedTwice()
        {
            var hints = HintSets.For(HintPlace.GamePageAbout, ButtonStyle.Xbox, false, HintSets.GameSettings)
                .Select(h => (h.Key + " " + h.SecondKey).Trim() + " " + h.Label);

            Assert.Equal(new[] { "A Game settings", "↑↓ Scroll", "LB RB Tabs", "B Back" }, hints);
        }
    }
}
