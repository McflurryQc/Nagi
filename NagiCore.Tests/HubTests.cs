using System;
using System.IO;
using System.Linq;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class HubTests
    {
        [Fact]
        public void CachedDashboardIsScopedToTheProfileAccountRegionAndDay()
        {
            var now = new DateTime(2026, 12, 26, 12, 0, 0);
            bool Reuse(DateTime loaded, string profile = "player", string region = "CA", ulong account = 1) =>
                HubData.CanResume(loaded, now, "player", profile, "CA", region, 1, account);
            Assert.True(Reuse(now.AddSeconds(-5)));
            Assert.False(Reuse(now, "guest"));
            Assert.False(Reuse(now, region: "US"));
            Assert.False(Reuse(now, account: 2));
            Assert.False(Reuse(now.AddMinutes(-1)));
            now = now.Date;
            Assert.False(Reuse(now.AddSeconds(-5)));
        }

        [Fact]
        public void ReturningToHubReusesOnlyUnchangedCardContent()
        {
            var battery = new HubCard(Widget.Battery, "Xbox", "Bluetooth") { Progress = .5 };
            Assert.True(new HubCard(Widget.Battery, "Xbox", "Bluetooth") { Progress = .5 }.SameDisplay(battery));
            Assert.False(new HubCard(Widget.Battery, "Xbox", "Bluetooth") { Progress = 1 }.SameDisplay(battery));
            var dm = new HubCard(Widget.Messages, "Sam") { DiscordId = "222", DiscordSession = 3 };
            Assert.False(new HubCard(Widget.Messages, "Sam") { DiscordId = "222", DiscordSession = 4 }.SameDisplay(dm));
            Assert.False(new HubCard(Widget.Messages, "Sam") { DiscordId = "333", DiscordSession = 3 }.SameDisplay(dm));
            var music = new HubCard(Widget.Music, "Title");
            Assert.True(music.SameDisplay(music));
            Assert.False(new HubCard(Widget.Music, "Title").SameDisplay(music));
        }

        [Fact]
        public void CardsReadAgainCompareEverythingTheirTileDraws()
        {
            HubCard Week(params double[] bars) => new HubCard(Widget.Week, "3 h") { Bars = bars };
            Assert.True(Week(1, 2).SameDisplay(Week(1, 2)));
            Assert.False(Week(1, 3).SameDisplay(Week(1, 2)));
            HubCard Shots(params string[] paths) => new HubCard(Widget.Captures, "Today")
                { Captures = paths.Select(p => new Capture(p, CaptureKind.Screenshot, DateTime.Today)).ToArray() };
            Assert.True(Shots("a.png", "b.png").SameDisplay(Shots("a.png", "b.png")));
            Assert.False(Shots("a.png", "c.png").SameDisplay(Shots("a.png", "b.png")));
            var game = new Game("Night") { Id = Guid.NewGuid(), BackgroundImage = "art.jpg" };
            Assert.True(new HubCard(Widget.Continue, game, "2 h").SameDisplay(new HubCard(Widget.Continue, game, "2 h")));
            Assert.False(new HubCard(Widget.Continue, game, "2 h") { Running = true }.SameDisplay(new HubCard(Widget.Continue, game, "2 h")));
            HubCard Drive(long free) => new HubCard(Widget.Storage, "C:") { Drive = new StorageVolume { Id = "c", Total = 10, Available = free } };
            Assert.True(Drive(4).SameDisplay(Drive(4)));
            Assert.False(Drive(3).SameDisplay(Drive(4)));
        }

        [Fact]
        public void AFinishedReadKeepsWhatItFindsAndDropsWhatItNoLongerFinds()
        {
            var week = new HubCard(Widget.Week, "3 h") { Bars = new double[] { 1 } };
            var news = new HubCard(Widget.News, "Patch");
            var cards = new System.Collections.Generic.Dictionary<Widget, HubCard> { [Widget.Week] = week, [Widget.News] = news };
            Assert.False(HubData.Settle(cards, new[] { Widget.Week }, new[] { new HubCard(Widget.Week, "3 h") { Bars = new double[] { 1 } } }));
            Assert.True(HubData.Settle(cards, new[] { Widget.Week, Widget.Short }, new HubCard[] { null }));
            Assert.False(cards.ContainsKey(Widget.Week));
            Assert.Same(news, cards[Widget.News]);
            Assert.True(HubData.Settle(cards, new[] { Widget.News }, new[] { new HubCard(Widget.News, "Update") }));
            Assert.Equal("Update", cards[Widget.News].Title);
            Assert.False(HubData.Settle(cards, new Widget[0], new HubCard[0]));
        }

        [Fact]
        public void ReadingSuggestionsAgainKeepsTheOneOnScreen()
        {
            HubCard Pick() => new HubCard(Widget.Suggestion, new Game("Game") { Id = Guid.NewGuid() });
            var picks = new System.Collections.Generic.List<HubCard> { Pick(), Pick(), Pick() };
            Assert.Same(picks[2], HubData.KeepShown(picks, picks[2])[0]);
            Assert.Equal(3, HubData.KeepShown(picks, picks[2]).Count);
            Assert.Same(picks, HubData.KeepShown(picks, Pick()));
            Assert.Same(picks, HubData.KeepShown(picks, null));
        }

        [Fact]
        public void SteamSettlesFromAGamesStartUntilAfterItEnds()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nagi-settle-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var connection = new SteamConnection(null, folder);
                connection.GameStarted();
                Assert.False(connection.Settling);
                connection.GameStopped();
                var login = new SteamLogin(Path.Combine(folder, "login.dat"));
                Assert.True(login.Save("player", SteamRules.SteamIdBase + 5, "eyA.B.C", null));
                connection.UseLogin(login, Path.Combine(folder, "status.txt"));
                Assert.True(connection.Settling);
                connection.GameStarted();
                Assert.True(connection.Settling);
                Assert.Equal(TimeSpan.Zero, connection.SettleLeft);
                connection.GameStopped();
                Assert.InRange(connection.SettleLeft, TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(30));
            }
            finally { Directory.Delete(folder, true); }
        }

        [Fact]
        public void TheBoardStaysForTheSameProfileAccountAndRegionWhateverItsAge()
        {
            Assert.True(HubData.SameOwner("player", "player", "CA", "CA", 1, 1));
            Assert.False(HubData.SameOwner("player", "guest", "CA", "CA", 1, 1));
            Assert.False(HubData.SameOwner("player", "player", "CA", "US", 1, 1));
            Assert.False(HubData.SameOwner("player", "player", "CA", "CA", 1, 2));
        }

        [Fact]
        public void FooterRemembersWidgetAndAction()
        {
            var editor = new HubEditor(new NagiSettings(), Widget.Week, (p, w) => true, id => null);
            int index = editor.Index;
            editor.Press(PadButton.A);
            editor.Press(PadButton.Right);
            editor.Press(PadButton.Down);
            Assert.Equal(editor.Slots.Count + 1, editor.Index);
            editor.Press(PadButton.Right);
            Assert.Equal(editor.Slots.Count + 2, editor.Index);
            editor.Press(PadButton.A);
            Assert.Equal(HubPrompt.Reset, editor.Prompt);
            editor.Press(PadButton.B);
            editor.Press(PadButton.Up);
            Assert.Equal(EditMode.Actions, editor.Mode);
            Assert.Equal(1, editor.ActionIndex);
            Assert.Equal(index, editor.Index);
            editor.Press(PadButton.Down);
            editor.Press(PadButton.A);
            Assert.True(editor.Closed);
        }

        [Fact]
        public void DriveChoiceUsesStableIdAndFallsBackToLongestMatchingMount()
        {
            var system = new StorageVolume { Id = "system", Roots = new[] { @"C:\" } };
            var games = new StorageVolume { Id = "games", Roots = new[] { @"C:\Games\" } };
            var drives = new[] { system, games };
            Assert.Same(system, HubData.SelectedDrive(drives, "system", @"C:\Games\My game"));
            Assert.Same(games, HubData.SelectedDrive(drives, "missing", @"c:\games\My game"));
            Assert.Same(system, HubData.SelectedDrive(drives, null, @"\\remote\games"));
            Assert.Same(system, HubData.SelectedDrive(drives, null, "D:\\bad\0path"));
            Assert.Null(HubData.SelectedDrive(Array.Empty<StorageVolume>(), "missing", null));
            var settings = new NagiSettings { HubWidgets = "Storage:Small" };
            var editor = new HubEditor(settings, Widget.Storage, (p, w) => true, id => null) { Drives = drives };
            editor.Press(PadButton.A);
            editor.Select(4);
            editor.Press(PadButton.A);
            Assert.Equal("system", editor.Drive);
            Assert.Empty(settings.HubDrive);
            editor.Press(PadButton.A);
            Assert.Equal("games", editor.Drive);
            editor.Press(PadButton.A);
            Assert.Empty(editor.Drive);
        }

        [Fact]
        public void ConversationsStaySeparateAndMissingControllerDoesNotInventCharge()
        {
            var message = new HubCard(Widget.Messages, "Sam") { DiscordId = "23", DiscordSession = 2 };
            Assert.False(message.SameConversation(new HubCard(Widget.Messages, "Sam") { Friend = 23 }));
            Assert.False(message.SameConversation(new HubCard(Widget.Messages, "Sam") { DiscordId = "23", DiscordSession = 3 }));
            Assert.True(message.SameConversation(new HubCard(Widget.Messages, "New name") { DiscordId = "23", DiscordSession = 2 }));
            var battery = new ControllerBatteryShown { Name = "Pad", Cells = 3, ChargeText = "75%" };
            Assert.Null(HubData.Battery(battery));
            battery.Visible = true;
            Assert.Equal(.75, HubData.Battery(battery).Progress);
            Assert.Equal("75%", HubData.Battery(battery).Detail);
        }

        [Fact]
        public void WhereToStartLeadsStartupAndHonorsHiddenTabs()
        {
            var row = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Look").Sections.Single(s => s.Name == "Startup and idle").Rows.First(x => x.Label == "Where to start");
            var settings = new NagiSettings { ShowStoreSection = true, StartupSection = HubStart.Store };
            Assert.True(HubLayout.CanStart(HubStart.Store, settings));
            Assert.Equal(NagiScreen.Store, HubLayout.Destination(settings, TopBar.VisibleOrder(settings), false, true));
            settings.ShowStoreSection = false;
            Assert.False(HubLayout.CanStart(HubStart.Store, settings));
            Assert.Equal(NagiScreen.Home, HubLayout.Destination(settings, TopBar.VisibleOrder(settings), false, true));
            Assert.Contains(row.Options, o => Equals(o.Value, HubStart.Last));
        }

        [Fact]
        public void OptionalHubAndStartupFollowProfile()
        {
            var s = new NagiSettings { ShowHubSection = false };
            NagiScreen Start(bool manual = false, bool ready = true) =>
                HubLayout.Destination(s, TopBar.VisibleOrder(s), manual, ready);
            Assert.Equal(NagiScreen.Home, Start());
            var row = SettingsCatalog.Build(new Palette[0]).SelectMany(g => g.Rows).Single(r => r.Label == "Show Hub");
            row.Refresh(s);
            row.Write(s, row.Activated());
            Assert.Equal(NagiScreen.Hub, Start());
            Assert.Equal("Hub", TopBar.Name(Start()));
            Assert.Equal(NagiScreen.Home, Start(true));
            Assert.Equal(NagiScreen.Library, Start(false, false));
            Assert.Equal(NagiScreen.Hub, TopBar.StepIn(TopBar.VisibleOrder(s), NagiScreen.Home, -1));
            Assert.Equal(NagiScreen.Home, TopBar.StepIn(TopBar.VisibleOrder(s), NagiScreen.Hub, 1));
            Assert.Equal(true, row.DefaultValue);
            row.Refresh(s);
            row.Write(s, row.Activated());
            Assert.False(s.ShowHubSection);
            Assert.Equal(NagiScreen.Home, Start());
            s.StartupSection = HubStart.Last;
            s.LastSection = "Library";
            Assert.Equal(NagiScreen.Library, Start());
            s.LastSection = "Hub";
            Assert.Equal(NagiScreen.Home, Start());
        }

        [Fact]
        public void GuideGoesWhereNagiStarts()
        {
            var s = new NagiSettings();
            NagiScreen Guide(bool ready = true) => HubLayout.GuideDestination(s, TopBar.VisibleOrder(s), ready);
            Assert.Equal(NagiScreen.Hub, Guide());
            s.ShowHubSection = false;
            Assert.Equal(NagiScreen.Home, Guide());
            s.StartupSection = HubStart.Library;
            Assert.Equal(NagiScreen.Library, Guide());
            s.StartupSection = HubStart.Last;
            s.LastSection = "Library";
            Assert.Equal(NagiScreen.Home, Guide());
            Assert.Equal(NagiScreen.Library, Guide(false));
        }

        [Theory]
        [InlineData(1728)]
        [InlineData(960)]
        public void RowsFitAndMovesDoNotWrap(double width)
        {
            foreach (HubPreset preset in Enum.GetValues(typeof(HubPreset)))
            {
                var slots = HubLayout.Preset(preset);
                var cells = HubGrid.Pack(slots, width);
                foreach (var row in cells.GroupBy(c => c.Top))
                {
                    Assert.Equal(0, row.First().Left);
                    Assert.Equal(width, row.Last().Right, 6);
                    Assert.True(row.All(c => cells.Count(o => c.IntersectsWith(o)) == 1));
                }
                Assert.Equal(0, HubGrid.Neighbor(cells, 0, PadButton.Left));
                Assert.Equal(0, HubGrid.Neighbor(cells, 0, PadButton.Up));
            }
            var balanced = HubLayout.Preset(HubPreset.Balanced);
            Assert.Equal(3, HubGrid.Swap(balanced, 2, PadButton.Right, false));
            Assert.Equal(Widget.Week, balanced[3].Id);
            Assert.Equal(Widget.Latest, balanced[2].Id);
        }

        [Fact]
        public void DiscoverySkipsHiddenAndDuplicateEditions()
        {
            var now = new DateTime(2026, 12, 24);
            var genre = Guid.NewGuid();
            var source = new Game("Playing") { IsInstalled = true, LastActivity = now, Playtime = 12000, GenreIds = new System.Collections.Generic.List<Guid> { genre } };
            var similar = new Game("Related") { IsInstalled = true, GenreIds = source.GenreIds };
            var hidden = new Game("Private") { Hidden = true, IsInstalled = true, LastActivity = now.AddDays(1), CommunityScore = 90 };
            var other = new Game("Other") { IsInstalled = true, CommunityScore = 80 };
            var games = new[] { source, similar, similar, hidden, other };
            Assert.Same(source, HubData.Resume(games));
            var picks = HubData.Suggestions(games, source, now).ToArray();
            Assert.Equal(new[] { "Related", "Other" }, picks.Select(p => p.Title));
            Assert.Contains(source.Name, picks[0].Detail);
            Assert.True(HubData.Short(other, 18000));
            Assert.False(HubData.Short(other, 18001));
            Assert.False(HubData.Short(other, 0));
            Assert.False(HubData.Short(source, 100));
        }

        [Fact]
        public void MidnightSplitsWeeklyTimeAndUnknownAchievementsStayUnknown()
        {
            var monday = new DateTime(2026, 12, 21);
            var week = HubData.Week(new[] { new PlaySession(monday.AddMinutes(-2), 180),
                new PlaySession(monday.AddHours(23), 7200) }, monday);
            Assert.Equal(new double[] { 3660, 3600, 0, 0, 0, 0, 0 }, week);
            var game = new Game("Example");
            var games = new[] { game }.ToDictionary(g => g.Id);
            var unlocked = new Trophy { Name = "Reached", Unlocked = true };
            var set = new TrophySet(game.Id, game.Name, new[] { unlocked, new Trophy() });
            Assert.Equal(Widget.Almost, Assert.Single(HubData.Progress(new[] { set }, games)).Id);
            unlocked.UnlockedAt = monday;
            set = new TrophySet(game.Id, game.Name, new[] { unlocked });
            Assert.Equal(Widget.Latest, Assert.Single(HubData.Progress(new[] { set }, games)).Id);
        }

        [Fact]
        public void ExpiredOffersAndUnknownDatesDoNotProduceDeals()
        {
            var now = DateTime.UtcNow;
            var offer = new StoreGame { Discount = 25, SaleEnds = now.AddMinutes(1) };
            Assert.False(HubData.Deal(offer, now));
            offer.Price = "$5";
            Assert.True(HubData.Deal(offer, now));
            Assert.False(HubData.Deal(offer, now.AddHours(1)));
            Assert.Null(HubData.Release("Coming soon"));
            Assert.Equal(new DateTime(2027, 2, 1), HubData.Release("Feb 1, 2027"));
        }

        [Fact]
        public void EmptyCaptureSourcesAreSafeAndHiddenGamesAreExcluded()
        {
            Assert.Empty(CaptureIndex.Recent(null, null, Array.Empty<CaptureGame>()));
            Assert.Empty(CaptureIndex.Recent(null, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()), Array.Empty<CaptureGame>()));
        }

        private static HubEditor Edit(Func<HubPreset, string, bool> save = null) =>
            new HubEditor(new NagiSettings { HubPreset = HubPreset.Balanced }, Widget.Week, save ?? ((p, s) => true), id => null);

        [Fact]
        public void DraftMoveCancelAndFailedSavePreserveState()
        {
            int saves = 0;
            var e = Edit((p, text) => ++saves == 2);
            e.Press(PadButton.Y);
            var resized = e.Slots.ToArray();
            e.Press(PadButton.X);
            e.Press(PadButton.Down);
            e.Press(PadButton.B);
            Assert.Equal(resized, e.Slots);
            Assert.Equal(2, e.Index);
            e.Select(e.Slots.Count + 1);
            e.Press(PadButton.A);
            Assert.Equal(EditMode.Confirm, e.Mode);
            Assert.False(e.Yes);
            e.Press(PadButton.Right);
            e.Press(PadButton.A);
            Assert.True(e.Failed);
            Assert.False(e.Closed);
            e.Press(PadButton.A);
            e.Press(PadButton.Right);
            e.Press(PadButton.A);
            Assert.True(e.Closed);
        }

        [Fact]
        public void SelectingLayoutsDoesNotCommitAndMoveSwapsOnlyOnPlace()
        {
            var e = Edit();
            e.Press(PadButton.RB);
            e.Press(PadButton.Down);
            e.Press(PadButton.Down);
            Assert.Equal(HubPreset.Social, e.Highlighted);
            Assert.Equal(5, e.Preview(e.Highlighted).Count);
            Assert.Equal(HubPreset.Balanced, e.Applied);
            e.Press(PadButton.B);
            Assert.Equal(8, e.Slots.Count);
            e.Press(PadButton.X);
            e.Press(PadButton.Right);
            Assert.Equal(3, e.Index);
            e.Press(PadButton.A);
            Assert.Equal(Widget.Week, e.Slots[3].Id);
            Assert.Equal(HubPreset.Custom, e.Preset);
            e.Press(PadButton.RB);
            e.Select((int)HubPreset.Minimal);
            e.Press(PadButton.A);
            Assert.Equal(3, e.Slots.Count);
            Assert.Equal(Widget.Week, e.Preview(HubPreset.Custom)[3].Id);
        }

        [Fact]
        public void PickerFiltersAndReplaceCanBeCanceled()
        {
            var e = Edit();
            e.Select(e.Slots.Count);
            e.Press(PadButton.A);
            Assert.Equal(10, e.Choices.Length);
            Assert.Contains(Widget.Battery, e.Choices);
            e.Press(PadButton.LB);
            Assert.All(e.Choices, id => Assert.Equal(5, HubEditor.Group(id)));
            e.Press(PadButton.RB);
            e.Select(Array.IndexOf(e.Choices, Widget.Almost));
            e.Press(PadButton.A);
            Assert.Equal(Widget.Almost, e.Slots.Last().Id);
            e.Press(PadButton.A);
            e.Select(2);
            e.Press(PadButton.A);
            e.Press(PadButton.B);
            Assert.Equal(EditMode.Actions, e.Mode);
            e.Select(3);
            e.Press(PadButton.A);
            e.Press(PadButton.Right);
            e.Press(PadButton.A);
            Assert.Equal(8, e.Slots.Count);
        }

        [Fact]
        public void EveryWidgetHasAnActionAndOnlyContinueCanLaunch()
        {
            var targets = new[] { HubTarget.Play, HubTarget.Friends, HubTarget.Activity, HubTarget.Achievements,
                HubTarget.Details, HubTarget.Store, HubTarget.Viewer, HubTarget.News, HubTarget.Details,
                HubTarget.Details, HubTarget.Achievements, HubTarget.Store, HubTarget.Chat, HubTarget.Voice,
                HubTarget.Music, HubTarget.Storage, HubTarget.Battery, HubTarget.Replay };
            Assert.Equal(targets, HubLayout.Catalog.Select(id => HubData.Target(id)));
            Assert.Equal(HubTarget.Details, HubData.Target(Widget.Continue, true));
        }

        [Fact]
        public void LateResultsRequireTheSameVisibleVisitAccountAndRegion()
        {
            using (var visit = new System.Threading.CancellationTokenSource())
            {
                bool Accept(bool shown = true, string profile = "A", string country = "CA", ulong user = 17) =>
                    HubData.Accept(shown, visit.Token, "A", profile, "CA", country, 17, user);
                Assert.True(Accept());
                Assert.False(Accept(false));
                Assert.False(Accept(profile: "B"));
                Assert.False(Accept(country: "US"));
                Assert.False(Accept(user: 0));
                Assert.False(Accept(user: 18));
                visit.Cancel();
                Assert.False(Accept());
            }
        }

        [Fact]
        public void PrivateOrUnavailableSourcesStayEmpty()
        {
            Assert.False(HubData.SocialAllowed(false, true, true));
            Assert.False(HubData.SocialAllowed(true, false, true));
            Assert.False(HubData.SocialAllowed(true, true, false));
            Assert.False(new SteamFriend { AppId = 22, StateKnown = false, State = FriendState.Online }.InGame);
            Assert.False(HubData.VoiceAllowed(true, true, false));
            Assert.False(HubData.VoiceAllowed(false, true, true));
            Assert.False(HubData.VoiceAllowed(true, false, true));
            Assert.Null(HubData.Music(null));
            Assert.Null(HubData.Music(new MediaTrack { Title = " " }));
            Assert.Equal("Artist · Player", HubData.Music(new MediaTrack { Title = "Track", Artist = "Artist", Player = "Player" }).Detail);
        }

        [Fact]
        public void BLeavesTheEditorFromTheLayoutsTab()
        {
            var s = new NagiSettings { HubWidgets = "Week:Small" };
            var editor = new HubEditor(s, Widget.Week, (p, w) => false, id => null);
            editor.Press(PadButton.RB);
            Assert.Equal(EditMode.Layouts, editor.Mode);
            editor.Press(PadButton.B);
            Assert.True(editor.Closed);
        }

        [Fact]
        public void KeyboardEditingKeepsFocusAndProtectsTheLastSlot()
        {
            var s = new NagiSettings { HubWidgets = "Week:Small" };
            var editor = new HubEditor(s, Widget.Week, (p, w) => false, id => null);
            void Key(System.Windows.Input.Key key) => editor.Press(ButtonGrammar.FromKey(key, System.Windows.Input.ModifierKeys.None));
            Key(System.Windows.Input.Key.E);
            Assert.Equal(EditMode.Layouts, editor.Mode);
            Key(System.Windows.Input.Key.Q);
            Key(System.Windows.Input.Key.M);
            Assert.Equal(EditMode.Move, editor.Mode);
            Key(System.Windows.Input.Key.E);
            Assert.Equal(EditMode.Move, editor.Mode);
            Key(System.Windows.Input.Key.Escape);
            Key(System.Windows.Input.Key.Enter);
            editor.Select(3);
            Key(System.Windows.Input.Key.Enter);
            Assert.Single(editor.Slots);
            Assert.Equal(EditMode.Actions, editor.Mode);
            Key(System.Windows.Input.Key.Escape);
            Key(System.Windows.Input.Key.F);
            Assert.NotEqual(CoverSize.Small, editor.Slots[0].Size);
            Key(System.Windows.Input.Key.Escape);
            Assert.False(editor.Yes);
            Key(System.Windows.Input.Key.Enter);
            Assert.False(editor.Closed);
            editor.Select(3);
            editor.Press(PadButton.A);
            Assert.Equal(HubPrompt.Reset, editor.Prompt);
            editor.Select(1);
            editor.Press(PadButton.A);
            Assert.Equal(5, editor.Slots.Count);
            Assert.Equal("Week:Small", s.HubWidgets);
        }

        [Fact]
        public void ReplacementKeepsSizeAndForkRequiresConfirmation()
        {
            var s = new NagiSettings { HubPreset = HubPreset.Minimal, HubWidgets = "Week:Small" };
            int writes = 0;
            var editor = new HubEditor(s, Widget.Continue, (p, w) => ++writes == 1, id => null);
            editor.Press(PadButton.A);
            editor.Select(2);
            editor.Press(PadButton.A);
            var pick = editor.Pick.Value;
            editor.Press(PadButton.A);
            Assert.Equal(pick, editor.Slots.First().Id);
            Assert.Equal(CoverSize.Large, editor.Slots.First().Size);
            editor.Select(editor.Slots.Count + 1);
            editor.Press(PadButton.A);
            Assert.Equal(HubPrompt.Overwrite, editor.Prompt);
            Assert.Equal(0, writes);
            editor.Select(1);
            editor.Press(PadButton.A);
            Assert.Equal(1, writes);
            Assert.True(editor.Closed);
        }

        [Fact]
        public void FocusFollowsTheWidgetAndFallsBackToTheNearestIndex()
        {
            var slots = HubLayout.Preset(HubPreset.Balanced);
            Assert.Equal(3, HubGrid.Restore(slots, Widget.Latest, 0));
            slots.RemoveAt(0);
            Assert.Equal(2, HubGrid.Restore(slots, Widget.Latest, 3));
            slots.RemoveAt(2);
            Assert.Equal(2, HubGrid.Restore(slots, Widget.Latest, 2));
            Assert.Equal(5, HubGrid.Restore(slots, Widget.Latest, 6));
            slots.Clear();
            Assert.Equal(0, HubGrid.Restore(slots, Widget.Latest, 6));
        }

        [Fact]
        public void SteamCapturesBelongToTheSignedInAccount()
        {
            var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            try
            {
                var folder = Directory.CreateDirectory(Path.Combine(root, "userdata", "42", "760", "remote", "12", "screenshots"));
                File.WriteAllText(Path.Combine(folder.FullName, "sample.jpg"), "");
                var games = new[] { new CaptureGame { Name = "A", SteamAppId = "12" } };
                Assert.Empty(CaptureIndex.Recent(root, null, games));
                Assert.Empty(CaptureIndex.Recent(root, null, games, SteamRules.SteamIdBase + 41));
                Assert.Single(CaptureIndex.Recent(root, null, games, SteamRules.SteamIdBase + 42));
                Assert.Empty(CaptureIndex.Recent(root, null, Array.Empty<CaptureGame>(), SteamRules.SteamIdBase + 42));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [Fact]
        public void ConfirmedReleaseDatesSurviveLocalizedStoreFormatting()
        {
            var game = Assert.Single(StoreItems.Parse(@"{""response"":{""store_items"":[{""appid"":123,""name"":""Example"",""release"":{""steam_release_date"":1893499200}}]}}"));
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1893499200).LocalDateTime.Date, HubData.ReleaseDay(game));
            Assert.Null(HubData.ReleaseDay(new StoreGame { Release = "TBA" }));
        }

        [Fact]
        public void CatalogCapacityBlocksDuplicates()
        {
            var s = new NagiSettings { HubWidgets = string.Join(",", HubLayout.Catalog.Select(id => new HubSlot(id))) };
            var editor = new HubEditor(s, Widget.Storage, (p, w) => false, id => null);
            Assert.Empty(editor.Choices);
            editor.Select(editor.Slots.Count);
            editor.Press(PadButton.A);
            Assert.Equal(EditMode.Widgets, editor.Mode);
            Assert.Equal(18, editor.Slots.Count);
        }

        [Fact]
        public void HubKeepsSectionNavigationAndContextualHints()
        {
            var order = TopBar.VisibleOrder(new NagiSettings { ShowHubSection = true });
            Assert.Equal(NagiScreen.Hub, TopBar.StepIn(order, NagiScreen.Hub, -1));
            Assert.Equal(NagiAction.SwitchScreen, ButtonGrammar.ActionFor(PadButton.View));
            Assert.Equal(NagiAction.Guide, ButtonGrammar.ActionFor(PadButton.Guide));
            Assert.Equal(NagiAction.MoveUp, ButtonGrammar.ActionFor(PadButton.Up));
            Assert.Equal(NagiAction.Back, ButtonGrammar.ActionFor(PadButton.B));
            Assert.Contains(HintSets.For(HintPlace.HubPlay, null), hint => hint.LabelKey == "NagiCoreTextDetails");
            Assert.Contains(HintSets.For(HintPlace.Hub, null), hint => hint.LabelKey == "NagiCoreTextCustomize");
            Assert.DoesNotContain(HintSets.For(HintPlace.HubEdit, null), hint => hint.LabelKey == "NagiCoreTextPlay");
            Assert.Single(HintSets.For(HintPlace.HubEmpty, null, action: "NagiCoreTextCustomize"), hint => hint.LabelKey == "NagiCoreTextCustomize");
            var companion = HintSets.For(HintPlace.HubEmpty, null, action: "NagiCoreTextOpen");
            Assert.Equal(new[] { "NagiCoreTextOpen", "NagiCoreTextCustomize" }, companion.Select(hint => hint.LabelKey));
            Assert.Equal(new[] { "NagiCoreTextCustomize", "NagiCoreTextBack" },
                HintSets.For(HintPlace.HubHidden, null, action: "NagiCoreTextCustomize").Select(hint => hint.LabelKey));
        }

        [Fact]
        public void StoredLayoutRecoversAndProfilesAreIndependent()
        {
            Assert.Equal(5, HubLayout.Preset(HubPreset.Custom, "missing").Count);
            var slots = HubLayout.Preset(HubPreset.Custom, "Week:99,Week:Large,Unknown:Small,Music:Small");
            Assert.Equal(new[] { CoverSize.Medium, CoverSize.Small }, slots.Select(x => x.Size));
            var a = Path.GetTempFileName();
            var b = Path.GetTempFileName();
            try
            {
                File.WriteAllText(a, "{}");
                var store = new SettingsStore(a);
                store.Load();
                Assert.True(store.Current.ShowHubSection);
                Assert.Equal(HubStart.Hub, store.Current.StartupSection);
                Assert.True(store.SaveHub(HubPreset.Social, string.Join(",", slots), "disk"));
                store.SwitchTo(b);
                Assert.Empty(store.Current.HubDrive);
                Assert.Equal(HubPreset.Custom, store.Current.HubPreset);
                store.SwitchTo(a);
                Assert.Equal(HubPreset.Social, store.Current.HubPreset);
                Assert.Equal("disk", store.Current.HubDrive);
                Assert.Equal("Week:Medium,Music:Small", store.Current.HubWidgets);
            }
            finally { File.Delete(a); File.Delete(b); }
        }

        [Fact]
        public void LibraryChangesAreReadOnceQuietAndDuringLongImports()
        {
            var start = new DateTime(2026, 12, 31, 12, 0, 0);
            Assert.Equal(start.AddSeconds(2), HubData.LibraryReadAt(start, start));
            Assert.Equal(start.AddSeconds(7), HubData.LibraryReadAt(start, start.AddSeconds(5)));
            // A steady import still reads every ten seconds.
            Assert.Equal(start.AddSeconds(10), HubData.LibraryReadAt(start, start.AddSeconds(9.5)));
            Assert.Equal(start.AddSeconds(10), HubData.LibraryReadAt(start, start.AddSeconds(30)));
        }

        [Fact]
        public void HubCountsOnlyFinishedEmptyWidgetsAsHidden()
        {
            var saved = new[] { Widget.Continue, Widget.Friends, Widget.Week, Widget.Latest, Widget.Suggestion };
            HubStatus Read(Widget[] shown, Widget[] pending, bool updating = false) =>
                HubData.Status(saved, shown, pending, updating, id => id == Widget.Friends || id == Widget.Week, id => id == Widget.Week);

            var board = Read(new[] { Widget.Continue }, new[] { Widget.Suggestion });
            Assert.Equal(HubState.Board, board.State);
            Assert.Equal(new[] { Widget.Friends, Widget.Week, Widget.Latest }, board.Hidden);
            // Hidden widgets lists the same rows over a board.
            Assert.Equal(board.Hidden, board.Rows);
            Assert.True(board.NeedsAddon);

            var importing = Read(new[] { Widget.Continue }, new Widget[0], updating: true);
            Assert.Equal(HubState.Board, importing.State);
            Assert.True(importing.Updating);

            Assert.Empty(Read(saved, new Widget[0]).Hidden);
        }

        [Fact]
        public void EmptyHubWaitsForLibraryReadsAndExplainsWhatEachWidgetNeeds()
        {
            var saved = new[] { Widget.Continue, Widget.Friends, Widget.Week, Widget.Latest, Widget.Suggestion };
            var none = new Widget[0];
            Assert.Equal(HubState.GettingReady, HubData.Status(saved, none, none, true, _ => true, _ => true).State);
            Assert.Equal(HubState.GettingReady, HubData.Status(saved, none, new[] { Widget.Suggestion }, false, _ => true, _ => true).State);
            // Only a slow online read left: the library widgets can already explain themselves.
            var online = HubData.Status(saved.Concat(new[] { Widget.Deals }), none, new[] { Widget.Deals }, false, id => id == Widget.Week, _ => false);
            Assert.Equal(HubState.NeedsSetup, online.State);
            Assert.DoesNotContain(Widget.Deals, online.Rows);

            var setup = HubData.Status(saved, none, none, false, id => id == Widget.Week, id => id == Widget.Week);
            Assert.Equal(HubState.NeedsSetup, setup.State);
            Assert.True(setup.NeedsAddon);
            Assert.Equal(saved, setup.Rows);
            Assert.Equal(0, setup.More);

            var nothing = HubData.Status(saved, none, none, false, _ => false, _ => false);
            Assert.Equal(HubState.NothingYet, nothing.State);
            Assert.False(nothing.NeedsAddon);

            var many = HubData.Status(HubLayout.Catalog, none, none, false, _ => false, _ => false);
            Assert.Equal(HubStatus.RowLimit, many.Rows.Count);
            Assert.Equal(HubLayout.Catalog.Length - HubStatus.RowLimit, many.More);
        }
    }
}
