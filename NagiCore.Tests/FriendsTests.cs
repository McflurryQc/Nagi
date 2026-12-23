using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class FriendsTests : IDisposable
    {
        public void Dispose() => Words.Use("en");

        private static SteamFriend Friend(ulong id, string name, FriendState state, uint appId = 0, bool known = true) =>
            new SteamFriend { SteamId = id, Name = name, State = state, AppId = appId, StateKnown = known };

        [Fact]
        public void FriendsInAGameComeFirstThenOnlineThenAwayThenOfflineEachByName()
        {
            var sorted = FriendOrder.Sort(new[]
            {
                Friend(1, "zed", FriendState.Offline),
                Friend(2, "Bea", FriendState.Away),
                Friend(3, "amy", FriendState.Online),
                Friend(4, "Cal", FriendState.Online, 570),
                Friend(5, "Ann", FriendState.Busy),
                Friend(6, "Abe", FriendState.Online),
                Friend(7, "Ada", FriendState.Online, 0, known: false),
            });

            Assert.Equal(new[] { "Cal", "Abe", "amy", "Ann", "Bea", "Ada", "zed" }, sorted.Select(f => f.Name));
        }

        [Fact]
        public void ComingOnlineInAGameCountsAsStartingAGame()
        {
            var offline = Friend(1, "a", FriendState.Offline);
            var online = Friend(1, "a", FriendState.Online);
            var playing = Friend(1, "a", FriendState.Online, 440);

            Assert.Equal(FriendActivityKind.Online, FriendOrder.Activity(offline, online));
            Assert.Equal(FriendActivityKind.Game, FriendOrder.Activity(offline, playing));
            Assert.Equal(FriendActivityKind.Game, FriendOrder.Activity(online, playing));
            Assert.Null(FriendOrder.Activity(playing, online));
            Assert.Null(FriendOrder.Activity(online, online));
        }

        [Fact]
        public void AnUnknownStateIsNeverOnline()
        {
            var hidden = Friend(1, "a", FriendState.Online, 440, known: false);

            Assert.False(hidden.IsOnline);
            Assert.False(hidden.InGame);
            Assert.Null(FriendsText.StateLine(hidden, DateTime.Now));
        }

        [Fact]
        public void TheGameNameComesFromSteamThenEachSourceInTurn()
        {
            var asked = new List<string>();
            Func<uint, string> library = id => { asked.Add("library"); return id == 570 ? "Dota 2" : null; };
            Func<uint, string> recent = id => { asked.Add("recent"); return id == 2436940 ? "Sephiria" : null; };
            Func<uint, string> store = id => { asked.Add("store"); return id == 10 ? "Counter-Strike" : null; };

            Assert.Equal("Steam says", FriendsText.GameName(new SteamFriend { AppId = 570, GameName = "Steam says" }, library, recent, store));
            Assert.Empty(asked);
            Assert.Equal("Dota 2", FriendsText.GameName(new SteamFriend { AppId = 570 }, library, recent, store));
            Assert.Equal(new[] { "library" }, asked);
            Assert.Equal("Sephiria", FriendsText.GameName(new SteamFriend { AppId = 2436940 }, library, recent, store));
            Assert.Equal("Counter-Strike", FriendsText.GameName(new SteamFriend { AppId = 10 }, library, recent, store));
            Assert.Null(FriendsText.GameName(new SteamFriend { AppId = 20 }, library, recent, store));
            Assert.Null(FriendsText.GameName(new SteamFriend(), library, recent, store));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheLibraryIndexFindsSteamAndLinkedGamesAndFavorsTheSteamCopy(bool steamFirst)
        {
            var gogPlugin = Guid.NewGuid();
            var steam = new Game("Steam copy")
            {
                Id = Guid.NewGuid(), PluginId = SteamAppIds.SteamLibrary, GameId = "570", BackgroundImage = "steam.jpg"
            };
            var gogCopy = LinkedGame("GOG copy", gogPlugin, 570);
            var gogOnly = LinkedGame("GOG game", gogPlugin, 440);
            var unrelated = new Game("Unrelated") { PluginId = gogPlugin, GameId = "10" };
            var games = new[] { gogCopy, gogOnly, steam, unrelated };
            if (steamFirst) Array.Reverse(games);

            var index = new SteamLibraryIndex(() => games, path => Path.Combine(@"C:\Library", path));

            Assert.Equal(steam.Id, index.Find(570).GameId);
            Assert.Equal("Steam copy", index.Find(570).Name);
            Assert.Equal(@"C:\Library\steam.jpg", index.Find(570).BackgroundPath);
            Assert.Equal(gogOnly.Id, index.Find(440).GameId);
            Assert.Equal("GOG game", index.Find(440).Name);
            Assert.Null(index.Find(440).BackgroundPath);
            Assert.Null(index.Find(10));
            Assert.Equal("Steam copy", FriendsText.GameName(new SteamFriend { AppId = 570 }, index.NameOf));
            Assert.Equal("Reported name", FriendsText.GameName(new SteamFriend { AppId = 570, GameName = "Reported name" }, index.NameOf));
            Assert.Equal("Recent name", FriendsText.GameName(new SteamFriend { AppId = 10 }, index.NameOf, _ => "Recent name"));
        }

        private static Game LinkedGame(string name, Guid plugin, int appId) => new Game(name)
        {
            Id = Guid.NewGuid(),
            PluginId = plugin,
            Links = new ObservableCollection<Link> { new Link("Steam", "https://store.steampowered.com/app/" + appId + "/") }
        };

        [Fact]
        public void TheLibraryIndexRebuildsAtMostOnceEveryFiveMinutes()
        {
            var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
            var game = new Game("Before") { PluginId = SteamAppIds.SteamLibrary, GameId = "570" };
            var reads = 0;
            var index = new SteamLibraryIndex(() => { reads++; return new[] { game }; }, path => path, () => now);

            Assert.Equal("Before", index.NameOf(570));
            game.Name = "After";
            now = now.AddMinutes(5).AddTicks(-1);
            Assert.Equal("Before", index.NameOf(570));
            Assert.Null(index.Find(440));
            Assert.Equal(1, reads);

            now = now.AddTicks(1);
            Assert.Equal("After", index.NameOf(570));
            Assert.Equal(2, reads);
        }

        [Theory]
        [InlineData("en", "3 h ago", "3 h ago", "Last online 3 h ago", "2.5 h")]
        [InlineData("fr", "il y a 3 h", "Il y a 3 h", "Vu en ligne il y a 3 h", "2,5 h")]
        public void OfflineTilesUseTimeAloneAndRecentGamesUseHoursAlone(string language, string offline, string tileLine, string state, string hours)
        {
            Words.Use(language);
            var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Local);
            var friend = Friend(1, "Sam", FriendState.Offline);
            friend.LastOnline = now.AddHours(-3).ToUniversalTime();
            var tile = new FriendTile(friend, new FriendFace(friend, null), now);

            Assert.Equal(offline, FriendsText.OfflineLine(friend, now));
            Assert.Equal(tileLine, tile.OfflineLine);
            Assert.Equal(state, new FriendProfileView(tile).Line);
            Assert.Equal(hours, new RecentGameRow(new RecentGame { TwoWeeksMinutes = 150 }).Line);
            friend.LastOnline = null;
            Assert.Null(FriendsText.OfflineLine(friend, now));
        }

        [Theory]
        [InlineData("en", "yesterday", "Yesterday")]
        [InlineData("fr", "hier", "Hier")]
        [InlineData("en", "", "")]
        [InlineData("en", null, null)]
        public void ALineThatStandsAloneStartsWithACapital(string language, string text, string line)
        {
            Words.Use(language);
            Assert.Equal(line, Words.Capitalized(text));
        }

        [Fact]
        public void AnyFriendsRecentGamesCanNameAnApp()
        {
            var recent = new Dictionary<ulong, FriendRecent>
            {
                [1] = new FriendRecent { Games = { new RecentGame { AppId = 440, Name = "TF2" } } },
                [2] = new FriendRecent { Games = { new RecentGame { AppId = 2436940, Name = " " }, new RecentGame { AppId = 2436940, Name = "Sephiria" } } },
            };

            Assert.Equal("Sephiria", SteamWeb.NameIn(recent, 2436940));
            Assert.Null(SteamWeb.NameIn(recent, 570));
            Assert.Null(SteamWeb.NameIn(recent, 0));
            Assert.Null(SteamWeb.NameIn(null, 440));
        }

        [Fact]
        public void TheStoresAnswerGivesTheNameAndAHeaderOnSteamsCdn()
        {
            const string Header = "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/2436940/cb7dc6f4ed2f0012eb557365966be9b69815f7ae/header.jpg?t=1795155791";
            var detail = SteamAppDetails.ParseStore("{\"2436940\":{\"success\":true,\"data\":{\"type\":\"game\",\"name\":\"Sephiria\",\"header_image\":\"" + Header + "\"}}}", 2436940);
            Assert.Equal("Sephiria", detail.Name);
            Assert.Equal(Header, detail.Header);
            Assert.Null(SteamAppDetails.ParseStore("{\"2436940\":{\"success\":true,\"data\":{\"name\":\"Sephiria\",\"header_image\":\"https://example.com/header.jpg\"}}}", 2436940).Header);
            Assert.Null(SteamAppDetails.ParseStore("{\"2436940\":{\"success\":false}}", 2436940));
            Assert.Null(SteamAppDetails.ParseStore("not json", 2436940));
        }

        [Fact]
        public void OnlySteamsHeaderAddressesAreFetchedAndTheyAreKeptByAppId()
        {
            Assert.Equal("2436940.jpg", SteamPictures.HeaderFileName("https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/2436940/cb7dc6f4ed2f0012eb557365966be9b69815f7ae/header.jpg?t=1795155791"));
            Assert.Equal("3164500.jpg", SteamPictures.HeaderFileName("https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/3164500/header.jpg?t=1785744977"));
            Assert.Equal("440.jpg", SteamPictures.HeaderFileName("https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/440/header.jpg"));
            Assert.Null(SteamPictures.HeaderFileName("http://shared.akamai.steamstatic.com/store_item_assets/steam/apps/440/header.jpg"));
            Assert.Null(SteamPictures.HeaderFileName("https://example.com/store_item_assets/steam/apps/440/header.jpg"));
            Assert.Null(SteamPictures.HeaderFileName("https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/../header.jpg"));
            Assert.Null(SteamPictures.HeaderFileName(null));
            Assert.Equal("0123456789abcdef0123456789abcdef01234567.jpg", SteamPictures.AvatarFileName("https://avatars.steamstatic.com/0123456789abcdef0123456789abcdef01234567_full.jpg"));
        }

        [Fact]
        public void StoreDetailsAreAskedOnceKeptOnDiskAndAMissIsAskedAgainAfterAnHour()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nagi-app-details-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var file = Path.Combine(folder, SteamAppDetails.FileName);
                var at = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
                var asks = new List<uint>();
                var store = new Dictionary<uint, string> { [2436940] = "Sephiria" };
                var names = new SteamAppDetails(file, id => { asks.Add(id); return Task.FromResult(store.TryGetValue(id, out var n) ? new SteamAppDetail { Name = n } : null); }, () => at);
                var changes = 0;
                names.Changed += () => changes++;

                Assert.Equal("Sephiria", names.Name(2436940));
                Assert.Equal("Sephiria", names.Name(2436940));
                Assert.Null(names.Name(5));
                Assert.Null(names.Name(5));
                Assert.Null(names.Name(0));
                Assert.Equal(new uint[] { 2436940, 5 }, asks);
                Assert.Equal(1, changes);

                at = at.AddHours(1);
                store[5] = "Found later";
                Assert.Equal("Found later", names.Name(5));

                var reloaded = new SteamAppDetails(file, id => throw new InvalidOperationException("asked again"), () => at);
                Assert.Equal("Sephiria", reloaded.Name(2436940));
                Assert.Equal("Found later", reloaded.Name(5));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public async Task StoreAnswersArrivingTogetherAreAllSaved()
        {
            var folder = Path.Combine(Path.GetTempPath(), "nagi-app-details-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var file = Path.Combine(folder, SteamAppDetails.FileName);
                var go = new TaskCompletionSource<bool>();
                var details = new SteamAppDetails(file, async id =>
                {
                    await go.Task.ConfigureAwait(false);
                    return new SteamAppDetail { Name = "Game " + id };
                });
                var ids = Enumerable.Range(1, 30).Select(i => (uint)i).ToList();
                var asked = ids.Select(details.DetailAsync).ToList();
                go.SetResult(true);
                await Task.WhenAll(asked);

                var reloaded = new SteamAppDetails(file, id => throw new InvalidOperationException("asked again"));
                Assert.All(ids, id => Assert.Equal("Game " + id, reloaded.Name(id)));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void RecentGamesAreDueWhenMissingOrStaleAndRetryWithAGrowingWait()
        {
            var at = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);

            Assert.True(FriendGames.Due(null, at));
            Assert.False(FriendGames.Due(new FriendRecent { At = at.AddHours(-5) }, at));
            Assert.True(FriendGames.Due(new FriendRecent { At = at.AddHours(-6) }, at));
            Assert.False(FriendGames.Due(new FriendRecent { At = at, Failures = 1, RetryAt = at.AddSeconds(1) }, at));
            Assert.True(FriendGames.Due(new FriendRecent { At = at.AddDays(-1), Failures = 1, RetryAt = at }, at));

            Assert.Equal(TimeSpan.FromSeconds(15), FriendGames.WaitAfter(1));
            Assert.Equal(TimeSpan.FromSeconds(30), FriendGames.WaitAfter(2));
            Assert.Equal(TimeSpan.FromSeconds(60), FriendGames.WaitAfter(3));
            Assert.Equal(FriendGames.MaxWait, FriendGames.WaitAfter(20));
        }

        [Fact]
        public void RecentGamesAreReadFromSteamsAnswer()
        {
            var answer = SteamWeb.Parse("{\"response\":{\"total_count\":2,\"games\":[" +
                "{\"appid\":570,\"name\":\"Dota 2\",\"playtime_2weeks\":95,\"playtime_forever\":12000}," +
                "{\"appid\":440,\"name\":\"TF2\",\"playtime_forever\":30}]}}");

            var games = SteamWeb.RecentGames(answer);

            Assert.Equal(2, games.Count);
            Assert.Equal(570, games[0].AppId);
            Assert.Equal("Dota 2", games[0].Name);
            Assert.Equal(95, games[0].TwoWeeksMinutes);
            Assert.Equal(12000, games[0].TotalMinutes);
            Assert.Equal(0, games[1].TwoWeeksMinutes);
        }

        [Fact]
        public void FriendsOfAGameArePlayersNowThenRecentPlayersEachByName()
        {
            var friends = new[]
            {
                Friend(1, "Zoe", FriendState.Online, 570),
                Friend(2, "Bob", FriendState.Offline),
                Friend(3, "Amy", FriendState.Online, 570),
                Friend(4, "Cid", FriendState.Online),
                Friend(5, "Dan", FriendState.Online, 440),
                Friend(6, "Eve", FriendState.Offline),
            };
            var recent = new Dictionary<ulong, FriendRecent>
            {
                [2] = new FriendRecent { Games = { new RecentGame { AppId = 570, TwoWeeksMinutes = 60, TotalMinutes = 600 } } },
                [3] = new FriendRecent { Games = { new RecentGame { AppId = 570, TwoWeeksMinutes = 10, TotalMinutes = 1200 } } },
                [4] = new FriendRecent { Games = { new RecentGame { AppId = 570, TwoWeeksMinutes = 0, TotalMinutes = 50 } } },
                [6] = new FriendRecent { Games = { new RecentGame { AppId = 440, TwoWeeksMinutes = 30, TotalMinutes = 30 } } },
            };

            var of = GameFriends.For(570, friends, recent);

            Assert.Equal(new[] { "Amy", "Zoe", "Bob" }, of.Select(f => f.Friend.Name));
            Assert.Equal(new[] { true, true, false }, of.Select(f => f.PlayingNow));
            Assert.Equal(new[] { 1200, 0, 600 }, of.Select(f => f.TotalMinutes));
            Assert.Empty(GameFriends.For(0, friends, recent));
        }

        [Fact]
        public void TheGlanceShowsThreeFriendsAndCountsTheRest()
        {
            var amy = Friend(1, "Amy", FriendState.Online, 570);
            var bob = Friend(2, "Bob", FriendState.Online, 570);
            var cid = Friend(3, "Cid", FriendState.Online, 440);
            var dee = Friend(4, "Dee", FriendState.Offline);
            var friends = new[]
            {
                new FriendOfGame { Friend = amy, PlayingNow = true },
                new FriendOfGame { Friend = bob, PlayingNow = true },
                new FriendOfGame { Friend = cid },
                new FriendOfGame { Friend = dee }
            };

            Assert.Null(FriendsGlance.For(Array.Empty<FriendOfGame>(), null));
            var glance = FriendsGlance.For(friends, null);
            Assert.Equal(new[] { "Amy", "Bob", "Cid" }, glance.Faces.Select(face => face.Name));
            Assert.Equal(new[] { FriendRing.Game, FriendRing.Game, FriendRing.None }, glance.Faces.Select(face => face.Ring));
            Assert.Equal("+1", glance.More);
            Assert.Same(glance, FriendsGlance.For(friends, null, glance));

            amy.AvatarUrl = "https://example.test/amy.png";
            var withAvatar = FriendsGlance.For(friends, null, glance);
            Assert.NotSame(glance, withAvatar);
            amy.Name = "New name";
            var renamed = FriendsGlance.For(friends, null, withAvatar);
            Assert.Equal("N", renamed.Faces[0].Letter);

            friends[1].PlayingNow = false;
            var updated = FriendsGlance.For(friends.Take(3).ToArray(), null, glance);
            Assert.Equal(FriendRing.None, updated.Faces[1].Ring);
            Assert.Null(updated.More);
        }

        [Fact]
        public void APlayingRowFitsThreeCardsAndKeepsItsOwnRows()
        {
            var layout = new FriendsLayout(4, 5, 0);

            Assert.Equal(2, layout.Step(1, NagiAction.MoveRight));
            Assert.Equal(2, layout.Step(2, NagiAction.MoveRight));
            Assert.Equal(3, layout.Step(0, NagiAction.MoveDown));
            Assert.Equal(0, layout.Step(3, NagiAction.MoveUp));
            Assert.Equal(3, layout.Step(3, NagiAction.MoveRight));
            Assert.Equal(4, layout.Step(3, NagiAction.MoveDown));
        }

        [Theory]
        [InlineData(1088)]
        [InlineData(1728)]
        [InlineData(1852.5)]
        [InlineData(2232)]
        public void FriendsTilesFillTheAvailableWidthWithoutWrappingEarly(double width)
        {
            var playing = 3 * (FriendsLayout.PlayingWidth(width) + 24) - 24;
            var online = 5 * (FriendsLayout.OnlineWidth(width) + 24) - 24;
            var offline = 6 * (FriendsLayout.OfflineWidth(width) + 24) - 24;

            Assert.InRange(width - playing, 0, 3);
            Assert.InRange(width - online, 0, 5);
            Assert.InRange(width - offline, 0, 6);
        }

        [Fact]
        public void VerticalFocusCrossesEachSectionByColumnPosition()
        {
            var layout = new FriendsLayout(3, 7, 6);

            Assert.Equal(7, layout.Step(2, NagiAction.MoveDown));
            Assert.Equal(2, layout.Step(7, NagiAction.MoveUp));
            Assert.Equal(11, layout.Step(9, NagiAction.MoveDown));
            Assert.Equal(9, layout.Step(11, NagiAction.MoveUp));
        }

        [Fact]
        public void TheOfflineGroupStartsAtTheFirstRowWhenNobodyIsOnline()
        {
            var layout = new FriendsLayout(0, 0, 7);

            Assert.Equal(-1, layout.Step(0, NagiAction.MoveUp));
            Assert.Equal(6, layout.Step(4, NagiAction.MoveDown));
            Assert.Equal(0, layout.Step(6, NagiAction.MoveUp));
        }

        [Fact]
        public void NavigationSkipsAnEmptyOnlineSection()
        {
            var layout = new FriendsLayout(3, 0, 7);

            Assert.Equal(6, layout.Step(1, NagiAction.MoveDown));
            Assert.Equal(1, layout.Step(6, NagiAction.MoveUp));
            Assert.Equal(8, layout.Step(8, NagiAction.MoveRight));
        }

        [Fact]
        public void AShortOfflineRowHasTheCardAboveAndNothingBelow()
        {
            var layout = new FriendsLayout(0, 0, 3);

            Assert.Equal(-1, layout.Step(2, NagiAction.MoveUp));
            Assert.Equal(2, layout.Step(2, NagiAction.MoveDown));
            Assert.Equal(1, layout.Step(2, NagiAction.MoveLeft));
        }

        [Theory]
        [InlineData("en", "In game · 1", "Online · 3", "Offline · 1")]
        [InlineData("fr", "En jeu · 1", "En ligne · 3", "Hors ligne · 1")]
        public void TheFriendsModelKeepsTheFriendListOrderWithinEachGroup(string language, string playing, string online, string offline)
        {
            Words.Use(language);
            var model = new FriendsModel();
            Assert.False(model.HasPlaying);
            Assert.False(model.HasOnline);
            Assert.False(model.HasOffline);

            SetTiles(model, Friend(1, "Riley", FriendState.Offline), Friend(2, "Sam", FriendState.Online),
                Friend(3, "Alex", FriendState.Online, 570), Friend(4, "Jordan", FriendState.Away), Friend(5, "Casey", FriendState.Busy));

            Assert.True(model.HasPlaying);
            Assert.True(model.HasOnline);
            Assert.True(model.HasOffline);
            Assert.Equal(playing, model.PlayingHeading);
            Assert.Equal(online, model.OnlineHeading);
            Assert.Equal(offline, model.OfflineHeading);
            Assert.Equal("Alex", Assert.Single(model.Playing).Name);
            Assert.Equal(new[] { "Sam", "Casey", "Jordan" }, model.Online.Select(tile => tile.Name));
            Assert.Equal("Riley", Assert.Single(model.Offline).Name);
            Assert.Equal(model.Playing.Concat(model.Online).Concat(model.Offline), model.Tiles);
        }

        [Fact]
        public void TheRememberedFriendKeepsFocusWhenARefreshMovesThemOffline()
        {
            var model = new FriendsModel();
            var sam = Friend(1, "Sam", FriendState.Online);
            var alex = Friend(2, "Alex", FriendState.Online, 570);
            var riley = Friend(3, "Riley", FriendState.Offline);
            SetTiles(model, sam, alex, riley);
            const int focusedIndex = 1;
            var remembered = model.Tiles[focusedIndex].Friend.SteamId;
            Assert.Equal(sam.SteamId, remembered);

            SetTiles(model, Friend(1, "Sam", FriendState.Offline), alex, riley);

            var restored = model.RestoreFocus(remembered, focusedIndex);
            Assert.Equal(2, restored);
            Assert.Equal(remembered, model.Tiles[restored].Friend.SteamId);
            Assert.Contains(model.Tiles[restored], model.Offline);
        }

        private static void SetTiles(FriendsModel model, params SteamFriend[] friends) =>
            model.SetTiles(FriendOrder.Sort(friends).Select(friend => new FriendTile(friend, new FriendFace(friend, null), DateTime.Now)));

        [Fact]
        public void ProfileFocusMovesBetweenStoreAndLibraryGamesAndSkipsRowsWithoutADestination()
        {
            var profile = new FriendProfileView(null)
            {
                Recent = new[] { ProfileRow(), ProfileRow(appId: 101), ProfileRow(), ProfileRow(Guid.NewGuid(), 102), ProfileRow() }
            };

            Assert.Equal(1, profile.FocusIndex);
            Assert.True(profile.HasGameFocused);
            Assert.True(profile.Recent[1].IsFocused);
            Assert.Equal(HintPlace.FriendProfileStoreGame, profile.HintPlace);

            profile.MoveFocus(true);
            profile.MoveFocus(true);
            Assert.Equal(3, profile.FocusIndex);
            Assert.Equal(HintPlace.FriendProfileGame, profile.HintPlace);
            Assert.Same(profile.Recent[3], Assert.Single(profile.Recent, row => row.IsFocused));

            profile.MoveFocus(false);
            profile.MoveFocus(false);
            Assert.Equal(1, profile.FocusIndex);
            Assert.Same(profile.Recent[1], Assert.Single(profile.Recent, row => row.IsFocused));
        }

        [Fact]
        public void AProfileWithoutActionableGamesHasOnlyMessageAndBackHints()
        {
            var profile = new FriendProfileView(null) { Recent = new[] { ProfileRow() } };

            profile.MoveFocus(true);
            profile.MoveFocus(false);

            Assert.Equal(-1, profile.FocusIndex);
            Assert.False(profile.HasGameFocused);
            Assert.False(profile.Recent[0].IsFocused);
            var hints = HintSets.For(profile.HintPlace, ButtonStyle.Xbox);
            Assert.Equal(new[] { "X", "B" }, hints.Select(hint => hint.Key));
            Assert.Equal(new[] { "Message", "Back" }, hints.Select(hint => hint.English));
        }

        [Fact]
        public void ConfirmRequestsTheFocusedLibraryGame()
        {
            var steam = new SteamAccount(null, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()));
            var library = new SteamLibraryIndex(() => Array.Empty<Game>(), path => path);
            var screen = new FriendsScreen(new LiveState(), steam, new FriendsOnGames(steam, library), library);
            var gameId = Guid.NewGuid();
            var profile = new FriendProfileView(null)
            {
                Recent = new[] { ProfileRow(Guid.NewGuid()), ProfileRow(), ProfileRow(gameId, 102) }
            };
            var requested = new List<Guid>();
            screen.GameRequested += requested.Add;
            screen.StoreGameRequested += _ => Assert.Fail("The Library match should take priority");

            screen.HandleProfile(profile, NagiAction.MoveDown, true);
            screen.HandleProfile(profile, NagiAction.Confirm, false);
            screen.HandleProfile(profile, NagiAction.Confirm, true);

            Assert.Equal(gameId, Assert.Single(requested));
            Assert.Equal(2, profile.FocusIndex);
            var hints = HintSets.For(profile.HintPlace, ButtonStyle.Xbox);
            Assert.Equal(new[] { "A", "X", "B" }, hints.Select(hint => hint.Key));
            Assert.Equal(new[] { "Open game page", "Message", "Back" }, hints.Select(hint => hint.English));
        }

        [Fact]
        public void ConfirmRequestsTheFocusedStoreGame()
        {
            var steam = new SteamAccount(null, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()));
            var library = new SteamLibraryIndex(() => Array.Empty<Game>(), path => path);
            var screen = new FriendsScreen(new LiveState(), steam, new FriendsOnGames(steam, library), library);
            var row = ProfileRow(appId: 102);
            var profile = new FriendProfileView(null) { Recent = new[] { ProfileRow(appId: 101), row } };
            var requested = new List<RecentGameRow>();
            screen.StoreGameRequested += requested.Add;
            screen.GameRequested += _ => Assert.Fail("The game has no Library match");

            screen.HandleProfile(profile, NagiAction.MoveDown, true);
            screen.HandleProfile(profile, NagiAction.Confirm, false);
            screen.HandleProfile(profile, NagiAction.Confirm, true);

            Assert.Same(row, Assert.Single(requested));
            Assert.Same(row, profile.FocusedGame);
            var hints = HintSets.For(profile.HintPlace, ButtonStyle.Xbox);
            Assert.Equal(new[] { "A", "X", "B" }, hints.Select(hint => hint.Key));
            Assert.Equal(new[] { "Open Store page", "Message", "Back" }, hints.Select(hint => hint.English));
        }

        [Fact]
        public void SteamAccountClickTogglesTheSameStatusPickerAsTheController()
        {
            var steam = new SteamAccount(null, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()));
            var library = new SteamLibraryIndex(() => Array.Empty<Game>(), path => path);
            var screen = new FriendsScreen(new LiveState(), steam, new FriendsOnGames(steam, library), library);
            var model = screen.Model;
            screen.Show(true);
            model.PickAccount.Execute(null);
            Assert.False(model.StatusOpen);
            model.SignedIn = true;
            model.PickAccount.Execute(null);
            Assert.True(model.StatusOpen);
            Assert.True(model.Statuses.Single(s => s.IsCurrent).IsFocused);
            Assert.All(model.Statuses, s => Assert.NotNull(s.Pick));
            screen.Handle(new NagiInput(PadButton.Down, NagiAction.MoveDown, InputKind.Press, InputSource.Controller));
            Assert.True(model.Statuses[1].IsFocused);
            model.PickAccount.Execute(null);
            Assert.False(model.StatusOpen);
            Assert.True(model.MeFocused);
            screen.Handle(new NagiInput(PadButton.A, NagiAction.Confirm, InputKind.Press, InputSource.Controller));
            Assert.True(model.StatusOpen);
            Assert.True(model.Statuses[0].IsFocused);
            screen.Show(false);
            model.PickAccount.Execute(null);
            Assert.False(model.StatusOpen);
        }

        [Fact]
        public void ComingBackToAnUnchangedFriendsKeepsItsTiles()
        {
            var steam = new SteamAccount(null, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()));
            var library = new SteamLibraryIndex(() => Array.Empty<Game>(), path => path);
            var screen = new FriendsScreen(new LiveState(), steam, new FriendsOnGames(steam, library), library);
            var rebuilds = 0;
            screen.Model.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(FriendsModel.Tiles)) rebuilds++; };

            screen.Show(true);
            screen.RefreshAfterSwitch();
            screen.Show(false);
            screen.Show(true);
            screen.RefreshAfterSwitch();

            Assert.Equal(1, rebuilds);
        }

        [Fact]
        public void AProfileRefillKeepsTheSameGameFocusedAtItsNewIndex()
        {
            var first = Guid.NewGuid();
            var oldRow = ProfileRow(appId: 102);
            var profile = new FriendProfileView(null) { Recent = new[] { ProfileRow(first), oldRow } };
            profile.MoveFocus(true);

            profile.Recent = new[] { ProfileRow(first), ProfileRow(appId: 101), ProfileRow(appId: 102) };

            Assert.Equal(2, profile.FocusIndex);
            Assert.False(oldRow.IsFocused);
            Assert.Same(profile.Recent[2], Assert.Single(profile.Recent, row => row.IsFocused));

            profile.Recent = new[] { ProfileRow(first) };
            Assert.Equal(0, profile.FocusIndex);
            Assert.True(profile.Recent[0].IsFocused);
            profile.Recent = Array.Empty<RecentGameRow>();
            Assert.Equal(-1, profile.FocusIndex);
        }

        private static RecentGameRow ProfileRow(Guid? gameId = null, int appId = 0) =>
            new RecentGameRow(new RecentGame { AppId = appId }, gameId);

        [Fact]
        public void APopUpWaitingWithTheSameKeyGivesWayToTheNewerOne()
        {
            var queue = new PopUpQueue();
            queue.Add(new PopUp("1:Online", null, "Amy", "first"));
            queue.Add(new PopUp("2:Game", null, "Bob", "second"));
            queue.Add(new PopUp("1:Online", null, "Amy", "newer"));

            Assert.Equal(2, queue.Count);
            Assert.Equal("newer", queue.Next().Line);
            Assert.Equal("second", queue.Next().Line);
            Assert.Null(queue.Next());
        }

        [Fact]
        public void OnlyTheGamePopUpIsOnByDefault()
        {
            var settings = new NagiSettings();

            Assert.False(FriendActivity.Wanted(FriendActivityKind.Online, settings));
            Assert.True(FriendActivity.Wanted(FriendActivityKind.Game, settings));
        }

        [Fact]
        public void YourRingFollowsTheStatusYouChose()
        {
            Assert.Equal(FriendRing.Online, FriendFace.RingOfStatus(SteamRules.Online));
            Assert.Equal(FriendRing.Away, FriendFace.RingOfStatus(SteamRules.Away));
            Assert.Equal(FriendRing.Away, FriendFace.RingOfStatus(SteamRules.Busy));
            Assert.Equal(FriendRing.Hidden, FriendFace.RingOfStatus(SteamRules.Invisible));
            Assert.Equal(FriendRing.None, FriendFace.RingOfStatus(SteamRules.Offline));
        }

        [Fact]
        public void BusyIsNotOfferedAndASavedBusyComesBackOnline()
        {
            Assert.DoesNotContain(SteamRules.Busy, FriendsScreen.StatusOrder);
            Assert.Equal(SteamRules.Online, SteamRules.SavedStatus(SteamRules.SaveStatus(SteamRules.Busy, DateTime.UtcNow), out _));
            Assert.Equal(SteamRules.Away, SteamRules.SavedStatus(SteamRules.SaveStatus(SteamRules.Away, DateTime.UtcNow), out _));
        }
    }
}
