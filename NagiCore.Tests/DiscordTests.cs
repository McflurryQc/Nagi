using System;
using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class DiscordTests
    {
        internal sealed class FakeBridge : Observable
        {
            public FakeBridge Bridge => this;
            public ICommand Run { get; set; } = new ActionCommand(() => { });
            public string DataSource { get; set; } = "desktop";
            public bool UsingDesktop => DataSource == "desktop";
            public bool LoggedIn { get; set; }
            public string DesktopAccount { get; set; } = "player";
            public string WebAccount { get; set; }
            public bool AccountMismatch { get; set; }
            public bool WebBlocked { get; set; }
            public int UnreadDms { get; set; }
            public int UnreadServers { get; set; }
            public int TotalMentions { get; set; }
            public bool HasUnread { get; set; }
            public int NotificationSeq { get; set; }
            public object LastNotification { get; set; }
            public bool Busy { get; set; }
            public string Pending => "";
            public string LastCommand { get; set; }
            public string LastResult { get; set; }
            public ObservableCollection<object> Friends { get; } = new ObservableCollection<object>();
            public object[] Dms { get; set; } = new object[0];
            public object[] Servers { get; set; } = new object[0];
            public bool FriendsTopDone { get; set; } = true;
            public bool FriendsDone { get; set; } = true;
            public bool HistoryDone { get; set; } = true;
            public string OpenTitle { get; set; } = "Sam";
            public object[] Channels { get; set; } = new object[0];
            public object[] Messages { get; set; } = new object[0];
            public string OpenGuildId { get; set; }
            public string OpenConversation { get; set; } = "@me/123";
            public string ComposeText { get; set; } = "";
            public string ComposeMode { get; set; } = "None";
            public int ComposeLimit => 2000;
            public bool HasComposeAttachments { get; set; }
            public bool RecordingVoice { get; set; }
            public bool CanType => true;
            public bool CanSend { get; set; } = true;
            public bool InVoice { get; set; }
            public bool InVoiceElsewhere { get; set; }
            public bool Muted { get; set; }
            public bool Deafened { get; set; }
            public object Voice { get; set; }
            public object ConnectedChannel { get; set; }
            public bool CanSetStatus { get; set; }
            public string MyStatus { get; set; } = "idle";
            public Func<string, string, string, string> Keyboard;
            public ObservableCollection<object> VoiceUsers { get; } = new ObservableCollection<object>();
            public bool HasIncomingCall { get; set; }
            public bool Ringing { get; set; }
            public string IncomingCallName { get; set; } = "";
            public bool CallsHere => OpenConversation.StartsWith("@me/");
            public string IncomingCallId => "incoming";
            public readonly List<string> Commands = new List<string>();
            public Action<string> Effect;
            public bool Refuse;
            public bool Delay;
            public FakeBridge() { Run = new CommandsStub(this); }
            private sealed class CommandsStub : ICommand
            {
                private readonly FakeBridge owner;
                internal CommandsStub(FakeBridge value) => owner = value;
                public event EventHandler CanExecuteChanged { add { } remove { } }
                public bool CanExecute(object parameter) => true;
                public void Execute(object parameter)
                {
                    var command = (string)parameter;
                    owner.Commands.Add(command);
                    owner.Effect?.Invoke(command);
                    owner.LastCommand = command;
                    owner.LastResult = owner.Refuse ? "refused" : "ok";
                    if (!owner.Delay) owner.Signal("LastResult");
                }
            }
            public void Signal(string name) => Notify(name);
        }

        private static DiscordScreen Start(FakeBridge fake, bool consent = false)
        {
            var screen = new DiscordScreen(new DiscordAccess(true, false, fake), (p, c, text) => fake.Keyboard?.Invoke(p, c, text), (q, a) => consent);
            screen.Configure("first", true);
            screen.Enter();
            return screen;
        }

        private static void Press(DiscordScreen screen, PadButton button) => screen.Handle(ButtonGrammar.ActionFor(button), true);
        private static NagiInput Input(PadButton button) => new NagiInput(button, ButtonGrammar.ActionFor(button), InputKind.Press, InputSource.Controller);
        private static IEnumerable<DiscordItem> People(DiscordScreen screen) => screen.Entries.Where(i => !i.IsHeading);
        private static object Friend(string name, string status = null) => status != null
            ? (object)new { Name = name, Id = name, OpenCommand = "friend.open:" + name, Status = status } : new { Name = name, Id = name, OpenCommand = "friend.open:" + name };
        private static FakeBridge WithFriend()
        {
            var fake = new FakeBridge { OpenConversation = "" };
            fake.Friends.Add(Friend("Sam"));
            fake.Effect = cmd => { if (cmd == "friend.open:Sam") fake.OpenConversation = "@me/123"; };
            return fake;
        }

        [Fact]
        public void ConsentAndResetUseTheSameSwitchForControllerAndClick()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid() + ".json");
                var store = new SettingsStore(file);
                var host = new Window { Name = SettingsScreen.HostName };
                var settings = new SettingsScreen(new LiveState(), store, new MotionPublisher(new ResourceDictionary()), new Palette[0], "");
                Assert.True(settings.Attach(host));
                settings.Open();
                var row = settings.Row("NagiCoreTextDiscordSetting");
                var alerts = settings.Row("NagiCoreTextDiscordMessagePopUps");
                Assert.False(alerts.IsEnabled);
                Assert.Equal(Words.Say("NagiCoreTextDiscordMessagePopUpsNeeds"), alerts.Description);
                alerts.Pick.Execute(null);
                Assert.True(store.Current.DiscordMessagePopUps);
                settings.ConfirmDiscord = () => false;
                row.Pick.Execute(null);
                Assert.False(store.Current.ShowDiscord);
                settings.ConfirmDiscord = () => true;
                settings.Handle(Input(PadButton.A));
                Assert.True(store.Current.ShowDiscord);
                Assert.True(alerts.IsEnabled);
                alerts.Pick.Execute(null);
                Assert.False(store.Current.DiscordMessagePopUps);
                Assert.True(store.Current.FriendMessagePopUps);
                settings.Handle(Input(PadButton.X));
                Assert.True(store.Current.DiscordMessagePopUps);
                settings.Handle(Input(PadButton.A));
                Assert.False(store.Current.DiscordMessagePopUps);
                row.Pick.Execute(null);
                Assert.False(store.Current.ShowDiscord);
                Assert.False(alerts.IsEnabled);
                alerts.Pick.Execute(null);
                Assert.False(store.Current.DiscordMessagePopUps);
                row.Pick.Execute(null);
                Assert.True(alerts.IsEnabled);
                Assert.False(alerts.IsOn);
                settings.Handle(Input(PadButton.X));
                Assert.False(store.Current.ShowDiscord);
                host.Close();
                System.IO.File.Delete(file);
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void FirstFriendsVisitPlacesTheSteamPillWhenTheTabsBindAfterLayout()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var motion = new MotionPublisher(new ResourceDictionary());
                var library = new SteamLibraryIndex(() => Array.Empty<Playnite.SDK.Models.Game>(), path => path);
                var steam = new SteamAccount(null, System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString()));
                var friends = new FriendsScreen(new LiveState(), steam, new FriendsOnGames(steam, library), library);
                var discord = Start(WithFriend());
                discord.Close();
                friends.UseDiscord(discord, motion);
                var host = new ContentControl
                {
                    Name = FriendsScreen.HostName,
                    ContentTemplate = (DataTemplate)XamlReader.Parse(@"
                        <DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
                            <Grid>
                                <Grid Name='NagiFriendsServiceBody' />
                                <Canvas><Path Name='NagiServicePill'><Path.Data><RectangleGeometry /></Path.Data></Path></Canvas>
                                <StackPanel Orientation='Horizontal'>
                                    <Button Width='100' Height='48' DataContext='{Binding Discord.SteamTab}' />
                                    <Button Width='120' Height='48' DataContext='{Binding Discord.DiscordTab}' />
                                </StackPanel>
                            </Grid>
                        </DataTemplate>")
                };
                var window = new Window
                {
                    Content = host, Width = 320, Height = 160, ShowActivated = false, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                try
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    friends.Attach(window);
                    friends.Show(true);
                    Assert.True(friends.Model.StackServiceTabs);
                    host.Width = 1920;
                    window.UpdateLayout();
                    Assert.False(friends.Model.StackServiceTabs);
                    host.Width = double.NaN;
                    window.UpdateLayout();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var pill = VisualTree.Named<Path>(host, SlidingPill.ServicePillName);
                    var button = VisualTree.Descendants(host).OfType<Button>().Single(b => b.DataContext == discord.SteamTab);
                    var origin = button.TranslatePoint(new Point(), (Canvas)VisualTreeHelper.GetParent(pill));
                    Assert.Equal(new Rect(origin, button.RenderSize), Assert.IsType<RectangleGeometry>(pill.Data).Rect);

                    var body = VisualTree.Named<Grid>(host, "NagiFriendsServiceBody");
                    discord.DiscordTab.Pick.Execute(null);
                    Assert.Equal(14, body.RenderTransform.Value.OffsetX);
                    Assert.True(body.Opacity < 1);
                    Assert.Equal(0, button.RenderTransform.Value.OffsetX);
                    friends.Handle(Input(PadButton.LB));
                    Assert.Equal(-14, body.RenderTransform.Value.OffsetX);
                    motion.Apply(new NagiSettings { Motion = MotionStyle.Reduced });
                    discord.DiscordTab.Pick.Execute(null);
                    Assert.Equal(0, body.RenderTransform.Value.OffsetX);
                    Assert.True(body.Opacity < 1);
                    friends.Show(false);
                    Assert.Equal(0, body.RenderTransform.Value.OffsetX);
                    Assert.Equal(1, body.Opacity);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void SignedOutSteamStillOffersDiscordAndReturningStartsOnSteam()
        {
            var library = new SteamLibraryIndex(() => Array.Empty<Playnite.SDK.Models.Game>(), path => path);
            var steam = new SteamAccount(null, System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString()));
            var friends = new FriendsScreen(new LiveState(), steam, new FriendsOnGames(steam, library), library);
            var screen = Start(WithFriend());
            screen.Close();
            friends.UseDiscord(screen);
            friends.Show(true);
            friends.Handle(Input(PadButton.RB));
            Assert.True(screen.Open);
            Assert.True(screen.DiscordTab.IsCurrent);
            Assert.False(screen.SteamTab.IsCurrent);
            friends.Handle(Input(PadButton.LB));
            Assert.False(screen.Open);
            Assert.False(screen.DiscordTab.IsCurrent);
            Assert.True(screen.SteamTab.IsCurrent);
            friends.Model.StatusOpen = true;
            friends.Handle(Input(PadButton.RB));
            Assert.False(screen.Open);
            friends.Model.StatusOpen = false;
            friends.Handle(Input(PadButton.RB));
            friends.Show(false);
            Assert.False(screen.Open);
            screen.Configure("first", false);
            friends.Show(true);
            friends.Handle(Input(PadButton.RB));
            Assert.False(screen.Open);
        }

        [Fact]
        public void BackStopsOnEachDiscordDestinationUntilSteamIsChosen()
        {
            var screen = Start(WithFriend());
            Assert.Contains(HintSets.For(screen.Hints, ButtonStyle.Xbox), h => h.Key == "B");
            Press(screen, PadButton.B);
            foreach (var id in new[] { "Friends", "Dms", "Servers" })
            {
                Press(screen, PadButton.B);
                Assert.True(screen.DiscordTab.IsCurrent);
                Assert.Equal(id, screen.Destinations.Single(i => i.Focused).Id);
                Assert.DoesNotContain(HintSets.For(screen.Hints, ButtonStyle.Xbox), h => h.Key == "B");
                Press(screen, PadButton.Down);
            }
            Press(screen, PadButton.LB);
            Assert.True(screen.SteamTab.IsCurrent);
        }

        [Fact]
        public void TabSwitchShowsOnlyTheSameSessionsLastGoodFriendsUntilRefreshCompletes()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithFriend();
                var screen = Start(fake);
                screen.Close();
                fake.Delay = true;
                fake.Friends.Clear();
                screen.Enter();
                Assert.True(screen.RefreshingList);
                Assert.False(screen.LoadingList);
                Assert.Equal("Sam", Assert.Single(People(screen)).Label);
                Press(screen, PadButton.A);
                Press(screen, PadButton.LB);
                screen.Enter();
                Assert.Equal(new[] { "friends.list:all", "friends.list:all" }, fake.Commands);
                Press(screen, PadButton.B);
                Press(screen, PadButton.B);
                Assert.True(screen.DiscordTab.IsCurrent);
                fake.Friends.Add(Friend("Kim"));
                await FinishLoad(fake, screen);
                Assert.False(screen.RefreshingList);
                Assert.Equal("Kim", Assert.Single(People(screen)).Label);
                Assert.True(screen.Destinations[0].Focused);

                screen.Close();
                fake.Friends.Clear();
                fake.Delay = false;
                fake.Refuse = true;
                screen.Enter();
                Assert.Equal(new[] { "retry", "heading/offline", "friend.open:Kim" }, screen.Entries.Select(i => i.Id));
                Assert.Null(screen.Entries[2].Select);
                Assert.True(screen.Entries[0].Focused);
                fake.Refuse = false;
                fake.Friends.Add(Friend("Lee"));
                Press(screen, PadButton.A);
                Assert.Equal("Lee", Assert.Single(People(screen)).Label);
                screen.Close();
                fake.DesktopAccount = "another";
                fake.Delay = true;
                screen.Enter();
                Assert.Empty(screen.Entries);
                Assert.False(screen.RefreshingList);
                Press(screen, PadButton.B);
                Assert.True(screen.Open);
                await FinishLoad(fake, screen);
            });
        }

        [Fact]
        public void CachedPagePreservesPagingLayoutAndPreviewWithoutReusingCommands()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithFriend();
                fake.FriendsTopDone = false;
                var screen = Start(fake);
                screen.Close();
                fake.Delay = true;
                screen.Enter();
                Assert.Equal("above", screen.Entries[0].Id);
                Assert.Null(screen.Entries[0].Pick);
                Assert.True(screen.Entries[2].Focused);
                Assert.Equal("Sam", screen.PreviewItem.Label);
                Assert.Null(screen.PreviewItem.Pick);
                await FinishLoad(fake, screen);
                Assert.True(screen.Entries[2].Focused);
                Assert.NotNull(screen.PreviewItem.Pick);
                fake.Delay = false;
                screen.Entries[0].Pick.Execute(null);
                Assert.Equal("friends.above", fake.Commands.Last());
            });
        }

        private static async Task FinishLoad(FakeBridge fake, DiscordScreen screen)
        {
            fake.Signal("LastResult");
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (screen.Loading != null && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.Null(screen.Loading);
        }

        [Theory]
        [InlineData(1, "dms.list:home", "dm.open:11")]
        [InlineData(2, "refresh", "guild.open:22")]
        public void RevisitedListsStaySeparateAndReadOnlyUntilRefreshSucceeds(int destination, string load, string open)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithFriend();
                fake.Dms = new object[] { new { Name = "Chat", Id = "11", OpenCommand = "dm.open:11" } };
                fake.Servers = new object[] {
                    new { Name = "Games", IsFolder = true, Expanded = true, OpenCommand = "folder.toggle:7" },
                    new { Name = "Lobby", Id = "22", InFolder = true, OpenCommand = "guild.open:22" }
                };
                var screen = Start(fake);
                screen.Destinations[1].Pick.Execute(null);
                screen.Destinations[2].Pick.Execute(null);
                screen.Close();
                screen.Enter();

                fake.Delay = true;
                fake.Dms = fake.Servers = Array.Empty<object>();
                screen.Destinations[destination].Pick.Execute(null);
                Assert.Equal(load, fake.Commands.Last());
                Assert.True(screen.RefreshingList);
                Assert.False(screen.LoadingList);
                Assert.Equal(open, screen.PreviewItem.Id);
                Assert.Null(screen.PreviewItem.Pick);
                Assert.False(screen.PreviewItem.HasAction);
                if (destination == 2)
                {
                    Assert.True(screen.Entries[0].IsGroup);
                    Assert.Equal("NagiCoreTextDiscordCollapse", screen.Entries[0].ActionKey);
                    Assert.True(screen.PreviewItem.InFolder);
                }
                Press(screen, PadButton.A);
                Assert.DoesNotContain(open, fake.Commands);
                fake.LastResult = "refused";
                await FinishLoad(fake, screen);
                Assert.Equal("retry", screen.Entries[0].Id);
                Assert.Equal(open, screen.Entries.Last().Id);
                Assert.Null(screen.Entries.Last().Pick);

                Press(screen, PadButton.A);
                Assert.True(screen.RefreshingList);
                fake.Dms = fake.Servers = new object[] { new { Name = "Updated", OpenCommand = open } };
                await FinishLoad(fake, screen);
                Assert.False(screen.RefreshingList);
                Assert.Equal("Updated", Assert.Single(screen.Entries).Label);
                Assert.True(screen.PreviewItem.HasAction);
                Assert.NotNull(screen.PreviewItem.Pick);

                screen.Configure("other", true);
                fake.Delay = false;
                screen.Enter();
                fake.Delay = true;
                screen.Destinations[destination].Pick.Execute(null);
                Assert.Empty(screen.Entries);
                Assert.True(screen.LoadingList);
                await FinishLoad(fake, screen);
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void BackCancelsChatAndServersWaitForThePreviousRead(bool cached)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithServers();
                fake.Dms = new object[] { new { Name = "Sam", Id = "123", OpenCommand = "dm.open:123" } };
                fake.Messages = new object[] { new { Id = "5", Text = "Recent" } };
                var screen = Start(fake);
                screen.Destinations[1].Pick.Execute(null);
                if (cached)
                {
                    Press(screen, PadButton.A);
                    Press(screen, PadButton.B);
                }
                fake.Delay = true;
                Press(screen, PadButton.A);
                fake.Busy = true;
                Assert.Equal(cached, screen.Recent != null);
                Assert.Contains(HintSets.For(screen.Hints, ButtonStyle.Xbox), h => h.Key == "B");
                Press(screen, PadButton.B);
                Assert.Null(screen.Loading);
                Assert.True(Assert.Single(screen.Entries).Focused);
                Assert.False(screen.HasDetails);
                Press(screen, PadButton.B);
                Press(screen, PadButton.Down);
                Press(screen, PadButton.A);
                Assert.NotNull(screen.Loading);
                Assert.Null(screen.Notice);
                Assert.DoesNotContain("refresh", fake.Commands);
                fake.Busy = fake.Delay = false;
                await FinishLoad(fake, screen);
                Assert.Single(fake.Commands, c => c == "refresh");
                Assert.Equal("guild.open:11", screen.Entries.Single(i => i.Focused).Id);
                Assert.Empty(screen.Details);
            });
        }

        [Theory]
        [InlineData("back")]
        [InlineData("steam")]
        [InlineData("profile")]
        [InlineData("account")]
        [InlineData("replace")]
        public void SupersededReadsNeverDispatch(string reason)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithServers();
                var screen = Start(fake);
                fake.Busy = true;
                screen.Destinations[2].Pick.Execute(null);
                Assert.True(screen.LoadingList);
                switch (reason)
                {
                    case "back": Press(screen, PadButton.B); break;
                    case "steam": Press(screen, PadButton.LB); break;
                    case "profile": screen.Configure("second", true); break;
                    case "account": fake.DesktopAccount = "other"; fake.Signal("DesktopAccount"); break;
                    case "replace": screen.Destinations[1].Pick.Execute(null); break;
                }
                fake.Busy = false;
                await Task.Delay(120);
                Assert.Null(screen.Loading);
                Assert.DoesNotContain("refresh", fake.Commands);
                if (reason == "replace") Assert.Equal("dms.list:home", fake.Commands.Last());
                if (reason == "back") Assert.True(screen.Destinations[2].Focused);
            });
        }

        [Fact]
        public void BackFromFirstServerLoadRestoresTheSelectedServer()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithServers();
                var screen = Start(fake);
                screen.Destinations[2].Pick.Execute(null);
                fake.Delay = true;
                screen.Entries[1].Pick.Execute(null);
                Press(screen, PadButton.B);
                Assert.Null(screen.Loading);
                fake.Signal("LastResult");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Null(screen.ListTitle);
                Assert.Equal("guild.open:22", screen.Entries.Single(i => i.Focused).Id);
            });
        }

        [Theory]
        [InlineData("voice.mute", "voice.mute:on")]
        [InlineData("voice.deafen", "voice.deafen:on")]
        [InlineData("voice.leave", "voice.leave")]
        public void BusyCallControlsExplainTheRefusalAndRequireAnExplicitRetry(string action, string expected)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = new FakeBridge { InVoice = true, Delay = true };
                var screen = Start(fake, true);
                fake.Busy = true;
                screen.CallActions.Single(i => i.Id == action.Substring("voice.".Length)).Pick.Execute(null);
                Assert.NotNull(screen.Loading);
                var key = action == "voice.mute" ? "NagiCoreTextDiscordMicLive" : "NagiCoreTextDiscordVoiceBusy";
                Assert.Equal(Words.Say(key), screen.VoiceCard.Detail);
                Assert.Equal("NagiCoreTextDiscordMute", screen.MuteKey);
                fake.Busy = fake.Delay = false;
                await FinishLoad(fake, screen);
                Assert.DoesNotContain(expected, fake.Commands);
                screen.VoiceAction(action);
                Assert.Equal(expected, fake.Commands.Last());
                Assert.Null(screen.VoiceNotice);
                fake.Busy = true;
                screen.VoiceAction(action);
                fake.Voice = new { ChannelPath = "/channels/1/2" };
                fake.Signal("Voice");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Null(screen.VoiceNotice);
                fake.InVoice = false;
                screen.VoiceAction(action);
                Assert.Single(fake.Commands, c => c == expected);
            });
        }

        [Fact]
        public void DesktopFailureExplainsRecoveryAndRetryKeepsCachedFriendsReadOnly()
        {
            var fake = WithFriend();
            var screen = Start(fake);
            screen.Close();
            fake.Refuse = true;
            screen.Enter();
            Assert.Equal(Words.Say("NagiCoreTextDiscordDesktopFriends"), screen.Notice);
            Assert.Equal(Words.Say("NagiCoreTextDiscordReadOnly"), screen.Subtitle);
            Assert.Null(screen.Entries.Last().Pick);
            fake.Refuse = false;
            Press(screen, PadButton.A);
            Assert.Null(screen.Notice);
            Assert.NotNull(Assert.Single(People(screen)).Pick);
            Assert.All(fake.Commands, c => Assert.Equal("friends.list:all", c));
        }

        [Fact]
        public void DisconnectedRetryUsesTheCurrentSessionAndNeverShowsOldRows()
        {
            var fake = WithFriend();
            fake.DesktopAccount = "";
            var screen = Start(fake);
            Assert.Empty(screen.Account);
            Assert.Equal(Words.Say("NagiCoreTextDiscordLogin"), screen.Notice);
            var retry = Assert.Single(screen.Destinations);
            Assert.True(retry.Focused);
            Assert.Empty(screen.Entries);
            fake.DesktopAccount = "player";
            retry.Pick.Execute(null);
            Assert.Equal("player", screen.Account);
            Assert.Null(screen.Notice);
            Assert.Equal("Sam", Assert.Single(People(screen)).Label);
        }

        [Fact]
        public void ServiceClicksAndPendingListsReflectTheChosenDestinationImmediately()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithFriend();
                var screen = Start(fake);
                screen.SteamTab.Pick.Execute(null);
                Assert.True(screen.SteamTab.IsCurrent);
                screen.DiscordTab.Pick.Execute(null);
                Assert.True(screen.DiscordTab.IsCurrent);
                fake.Delay = true;
                screen.Destinations[1].Pick.Execute(null);
                Assert.True(screen.LoadingList);
                Assert.NotNull(screen.Loading);
                Assert.Equal("Dms", screen.Destinations.Single(i => i.Selected).Id);
                Assert.Empty(screen.Entries);
                await FinishLoad(fake, screen);
                Assert.False(screen.LoadingList);
                Assert.Null(screen.Loading);
            });
        }

        [Fact]
        public void DiscordBadgesFollowTheBridgeWhileSteamIsSelectedAndNeverOpenAConversation()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithFriend();
                fake.UnreadDms = 2;
                fake.TotalMentions = 8;
                fake.Servers = new object[] { new { Name = "Club", OpenCommand = "guild.open:44", Mentions = 3 } };
                var screen = Start(fake);
                Assert.True(screen.HasUnread);
                Assert.Equal(2, screen.Destinations[1].Unread);
                Assert.False(screen.Destinations[2].HasUnread);
                screen.Destinations[2].Pick.Execute(null);
                Assert.False(Assert.Single(screen.Entries).HasUnread);
                screen.Close();
                fake.UnreadDms = fake.TotalMentions = 0;
                fake.HasUnread = true;
                fake.Signal("UnreadDms");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(screen.HasUnread);
                fake.UnreadServers = 1;
                fake.Signal("UnreadServers");
                fake.Signal("HasUnread");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(screen.HasUnread);
                fake.TotalMentions = 1;
                fake.Signal("TotalMentions");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(screen.HasUnread);
                Assert.False(screen.Open);
                Assert.Equal(new[] { "friends.list:all", "refresh" }, fake.Commands);
                screen.Enter();
                Assert.False(screen.Destinations[2].HasUnread);
                Assert.True(screen.Destinations[1].HasUnread);
                Assert.Equal(0, screen.Destinations[1].Unread);
                fake.AccountMismatch = true;
                fake.Signal("AccountMismatch");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(screen.HasUnread);
            });
        }

        [Fact]
        public void FriendBadgesIgnoreDuplicateNamesAndGroupAvatars()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var fake = new FakeBridge();
                fake.Friends.Add(new { Id = "21", Name = "Sam", OpenCommand = "friend.open:21" });
                fake.Friends.Add(new { Id = "22", Name = "Sam", OpenCommand = "friend.open:22" });
                fake.Dms = new object[] {
                    new { Name = "Sam", Id = "90", Mentions = 4, IsGroup = false, AvatarUrl = "https://cdn.discordapp.com/avatars/22/a.png" },
                    new { Name = "Sam", Id = "91", Unread = true, IsGroup = true, AvatarUrl = "https://cdn.discordapp.com/avatars/21/b.png" },
                    new { Name = "Sam", Id = "92", Unread = true, IsGroup = false }
                };
                var screen = Start(fake);
                Assert.False(screen.Entries[1].HasUnread);
                Assert.Equal(4, screen.Entries[2].Unread);
                Assert.Equal(new[] { "friends.list:all" }, fake.Commands);
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void MessageBadgesKeepTheLastKnownCountDuringRefreshAndClearOnSuccess()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithFriend();
                fake.Dms = new object[] { new { Name = "Sam", OpenCommand = "dm.open:123", Mentions = 4 } };
                var screen = Start(fake);
                screen.Destinations[1].Pick.Execute(null);
                Assert.Equal(4, Assert.Single(screen.Entries).Unread);
                screen.Close();
                screen.Enter();
                fake.Delay = true;
                fake.Dms = new object[] { new { Name = "Sam", OpenCommand = "dm.open:123" } };
                screen.Destinations[1].Pick.Execute(null);
                Assert.Equal(4, Assert.Single(screen.Entries).Unread);
                await FinishLoad(fake, screen);
                Assert.False(Assert.Single(screen.Entries).HasUnread);
                Assert.True(screen.Entries[0].Focused);
            });
        }

        [Fact]
        public void ServerChannelsStayUnbadgedEvenWhenMentioned()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithServers();
                var screen = OpenChannelList(fake);
                foreach (var count in new[] { 0, 3, -1 })
                {
                    fake.Channels = new object[] { new { GuildId = "11", Name = "general", Kind = "text", Id = "1",
                        OpenCommand = "ch.open:11/1", Unread = count >= 0, Mentions = count } };
                    fake.Signal(null);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var entry = Assert.Single(screen.Entries);
                    Assert.False(entry.HasUnread);
                    Assert.Equal(0, entry.Unread);
                    Assert.True(entry.Focused);
                }
                Assert.DoesNotContain("ch.open:11/1", fake.Commands);
            });
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DiscordCardClickAndStickPressOpenOnlyTheNotifiedDm(bool click)
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var fake = WithFriend();
                fake.Dms = new object[] {
                    new { Id = "111", Name = "Sam", OpenCommand = "dm.open:111" },
                    new { Id = "222", Name = "Sam", OpenCommand = "dm.open:222" }
                };
                fake.Effect = command => { if (command == "dm.open:222") fake.OpenConversation = "@me/222"; };
                var screen = Start(fake);
                screen.Close();
                var visits = 0;
                screen.CanShowFriends = () => true;
                screen.ShowFriends = () => visits++;
                var host = new Button { Name = PopUps.HostName, Focusable = false };
                var window = new Window
                {
                    Content = host, ShowActivated = false, ShowInTaskbar = false, Width = 320, Height = 140,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                try
                {
                    window.Show();
                    var popUps = new PopUps(window.Dispatcher, new MotionPublisher(new ResourceDictionary()), () => true);
                    popUps.Attach(window);
                    screen.MessageAlert += card => popUps.Show(card);
                    fake.LastNotification = new { Kind = "message", Key = "@me/222", Who = "Sam", Summary = "Hello" };
                    fake.NotificationSeq++;
                    fake.Signal("NotificationSeq");
                    Assert.True(popUps.Owns(PadButton.L3));
                    Assert.Equal(Words.Say("NagiCoreTextReply"), Assert.IsType<PopUp>(host.Content).ActionLabel);
                    Assert.False(popUps.Owns(PadButton.A));
                    Assert.True(host.IsHitTestVisible);
                    Assert.False(screen.Open);
                    if (click) host.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else Assert.True(popUps.Handle(Input(PadButton.L3)));
                    Assert.False(popUps.Handle(Input(PadButton.L3)));
                    Assert.Equal(1, visits);
                    Assert.True(screen.Open);
                    Assert.True(screen.Writable);
                    Assert.True(screen.Destinations[1].Selected);
                    Assert.Equal(new[] { "friends.list:all", "dm.open:222" }, fake.Commands);
                    Press(screen, PadButton.B);
                    Assert.Equal("dm.open:222", screen.Entries.Single(i => i.Focused).Id);
                    Assert.False(screen.HasDetails);
                    popUps.Clear();
                }
                finally { window.Close(); }
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void DiscordMessageCardsPreferTheSenderPortraitAndFallBackByIdOnly()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var fake = new FakeBridge();
                fake.Friends.Add(new { Id = "11", Name = "Sam", AvatarUrl = "https://cdn.discordapp.com/avatars/11/wrong.png" });
                fake.Friends.Add(new { Id = "22", Name = "Sam", AvatarUrl = "https://cdn.discordapp.com/avatars/22/friend.webp", Status = "online" });
                fake.Dms = new object[] {
                    new { Id = "123", IsGroup = false, Name = "Sam", AvatarUrl = "https://cdn.discordapp.com/avatars/22/dm.png", Status = "idle" },
                    new { Id = "234", IsGroup = true, Name = "Lobby", AvatarUrl = "https://cdn.discordapp.com/channel-icons/234/group.png" }
                };
                var screen = Start(fake);
                PopUp alert = null;
                screen.MessageAlert += card => alert = card;
                FriendFace Notify(object note)
                {
                    fake.LastNotification = note;
                    fake.NotificationSeq++;
                    fake.Signal("NotificationSeq");
                    return alert.Face;
                }

                var sender = Notify(new { Kind = "message", Key = "@me/123", AuthorId = "22", Who = "Sam",
                    ImageUrl = "https://cdn.discordapp.com/avatars/22/new.webp?size=32" });
                Assert.Equal("https://cdn.discordapp.com/avatars/22/new.png?size=256", sender.AvatarUrl);
                Assert.Equal(FriendRing.Online, sender.Ring);
                Assert.Equal("S", sender.Letter);
                Assert.Equal(Visibility.Visible, sender.LetterVisibility);
                Assert.Equal(Visibility.Collapsed, sender.PictureVisibility);

                var friend = Notify(new { Kind = "message", Key = "@me/123", AuthorId = "22", ImageUrl = "https://example.org/other.png" });
                Assert.Equal("https://cdn.discordapp.com/avatars/22/friend.png?size=256", friend.AvatarUrl);
                Assert.Equal("Sam", alert.Title);
                var dm = Notify(new { Kind = "message", Key = "@me/123" });
                Assert.Equal("https://cdn.discordapp.com/avatars/22/dm.png?size=256", dm.AvatarUrl);
                Assert.Equal(FriendRing.Away, dm.Ring);

                var unknown = Notify(new { Kind = "message", Key = "@me/234", Who = "Sam" });
                Assert.Null(unknown.AvatarUrl);
                Assert.Equal("S", unknown.Letter);
                Assert.Equal(FriendRing.None, unknown.Ring);
                Assert.Equal(new[] { "friends.list:all" }, fake.Commands);
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void DiscordAlertRechecksTheSessionDraftAndDestination()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var fake = WithFriend();
                var screen = Start(fake);
                var visits = 0;
                screen.ShowFriends = () => visits++;
                screen.CanShowFriends = () => true;
                PopUp card = null;
                screen.MessageAlert += alert => card = alert;
                fake.LastNotification = new { Kind = "message", Key = "@me/name:Sam", Who = "Sam" };
                fake.NotificationSeq++;
                fake.Signal("NotificationSeq");
                Assert.False(card.HasAction);
                fake.LastNotification = new { Kind = "message", Key = "@me/222", Who = "Sam" };
                fake.NotificationSeq++;
                fake.Signal("NotificationSeq");
                Assert.True(card.HasAction);
                Press(screen, PadButton.A);
                fake.Keyboard = (p, c, text) => "unsent";
                Press(screen, PadButton.X);
                card.Act();
                Assert.Equal("unsent", screen.Draft);
                Assert.Equal(0, visits);
                screen.Configure("second", true);
                card.Act();
                Assert.Equal(0, visits);
                fake.NotificationSeq++;
                fake.Signal("NotificationSeq");
                screen.CanShowFriends = () => false;
                card.Act();
                Assert.Equal(0, visits);
                screen.CanShowFriends = () => true;
                card.Act();
                Assert.Equal(1, visits);
                Assert.False(screen.HasDetails);
                Assert.False(screen.Writable);
                Assert.Equal(Words.Say("NagiCoreTextDiscordChanged"), screen.Notice);
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void OnlyNewDiscordAlertsOutsideTheOpenChatReachTheSharedQueue()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithFriend();
                fake.NotificationSeq = 10;
                fake.LastNotification = new { Kind = "message", Key = "@me/123", Who = "Sam", Summary = "Hello" };
                var screen = Start(fake);
                var queue = new PopUpQueue();
                screen.MessageAlert += queue.Add;
                screen.SessionReset += queue.RemoveDiscord;
                fake.Signal("NotificationSeq");
                Assert.Equal(0, queue.Count);
                Press(screen, PadButton.A);
                fake.NotificationSeq++;
                fake.Signal("NotificationSeq");
                Assert.Equal(0, queue.Count);
                screen.Close();
                fake.NotificationSeq++;
                fake.Signal("NotificationSeq");
                var alert = queue.Next();
                Assert.True(alert.IsDiscord);
                Assert.Equal("Sam", alert.Title);
                Assert.Equal("Hello", alert.Line);
                Assert.False(alert.HasAction);
                fake.Signal("NotificationSeq");
                Assert.Equal(0, queue.Count);
                foreach (var note in new object[]
                {
                    new { Kind = "call", Key = "@me/123" },
                    new { Kind = "mention", Key = "22/333" },
                    new { Kind = "message", Key = "22/333" },
                    new { Kind = "unread", Key = "22" },
                    new { Kind = "message", Who = "Unknown source" }
                })
                {
                    fake.LastNotification = note;
                    fake.NotificationSeq++;
                    fake.Signal("NotificationSeq");
                    Assert.Equal(0, queue.Count);
                }
                fake.LastNotification = new { Kind = "mention", Key = "@me/444", Who = "Sam", Where = "Game night" };
                fake.NotificationSeq++;
                fake.Signal("NotificationSeq");
                var mention = queue.Next();
                Assert.Contains("Game night", mention.Title);
                Assert.Equal(Words.Say("NagiCoreTextDiscordMention"), mention.Line);
                queue.Add(mention);
                queue.Add(new PopUp("steam", null, "Steam", "Hello"));
                fake.DesktopAccount = "other";
                fake.Signal("DesktopAccount");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal("steam", queue.Next().Key);
                Assert.Equal(0, queue.Count);
                screen.Configure("first", false);
                fake.NotificationSeq++;
                fake.Signal("NotificationSeq");
                Assert.Equal(0, queue.Count);
                Assert.Equal(new[] { "friends.list:all", "friend.open:Sam" }, fake.Commands);
            });
        }

        [Fact]
        public void LateCompletionCannotReopenThePreviousProfile()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithFriend();
                fake.Delay = true;
                var screen = Start(fake);
                screen.Configure("second", true);
                fake.Signal("LastResult");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(screen.Open);
                Assert.Empty(screen.Entries);
                Assert.Empty(screen.Draft);
                fake.Delay = false;
                screen.Enter();
                Press(screen, PadButton.A);
                fake.Keyboard = (p, c, text) => "private";
                Press(screen, PadButton.X);
                fake.DesktopAccount = "someone else";
                fake.Signal("DesktopAccount");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Empty(screen.Draft);
                Assert.Empty(screen.Details);
                Assert.Empty(screen.Entries);
                Assert.False(screen.Editing);
            });
        }

        [Fact]
        public void StatusPickerStartsAtCurrentStatusAndOnlyDispatchesConfirmedChanges()
        {
            var fake = WithFriend();
            var screen = Start(fake);
            screen.PickAccount.Execute(null);
            Assert.False(screen.StatusOpen);
            fake.CanSetStatus = true;
            Press(screen, PadButton.Left);
            Press(screen, PadButton.Up);
            Assert.True(screen.AccountFocused);
            Press(screen, PadButton.A);
            Assert.True(screen.Statuses[1].IsFocused && screen.Statuses[1].IsCurrent);
            Press(screen, PadButton.Down);
            Press(screen, PadButton.B);
            Assert.True(screen.AccountFocused);
            Assert.Single(fake.Commands);
            screen.PickAccount.Execute(null);
            screen.Statuses[2].Pick.Execute(null);
            Assert.Equal("status.set:dnd", fake.Commands.Last());
            Assert.False(screen.StatusOpen);
            Press(screen, PadButton.Down);
            Assert.True(screen.Destinations[0].Focused);
            screen.PickAccount.Execute(null);
            fake.DesktopAccount = "another";
            screen.Statuses[0].Pick.Execute(null);
            Assert.Equal(2, fake.Commands.Count);
        }

        [Fact]
        public void CallHeaderUsesRoomServerAndArtAndSharesTheFriendsPill()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithFriend();
                fake.InVoice = true;
                fake.Servers = new object[] { new { Id = "22", Name = "Game night", IconUrl = "https://cdn.discordapp.com/icons/22/abc.webp" } };
                fake.Voice = new { ChannelText = "Lobby / Game night", ChannelPath = "/channels/22/33", Participants = new[] { "Sam", "Taylor" } };
                var screen = Start(fake);
                Assert.Equal("Lobby", screen.VoiceCard.Label);
                Assert.Contains("Game night", screen.VoiceCard.Detail);
                Assert.Contains("2", screen.VoiceCard.Detail);
                Assert.Contains("/icons/22/", screen.VoiceCard.Avatar);
                fake.VoiceUsers.Add(new { Name = "Sam" });
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Contains("1 in call", screen.VoiceCard.Detail);
                Assert.Equal(3, screen.NavigationItems.Count());
                Assert.Equal(new[] { "mute", "deafen", "leave" }, screen.CallActions.Select(i => i.Id));
                var live = new LiveState();
                var bar = new TopBar(new ResourceDictionary(), live, Dispatcher.CurrentDispatcher);
                bar.ShowDiscordCall(screen.LocalVoice);
                Assert.Equal(Visibility.Visible, live.FriendsPillVisibility);
                Assert.Equal(Visibility.Collapsed, live.SteamCountVisibility);
                bar.ShowFriends(5);
                Assert.Equal("5", live.FriendsOnlineText);
                Assert.Equal(Visibility.Visible, live.DiscordCallVisibility);
                bar.ShowDiscordCall(false);
                Assert.Equal(Visibility.Visible, live.FriendsPillVisibility);
                bar.ShowFriends(null);
                Assert.Equal(Visibility.Collapsed, live.FriendsPillVisibility);
                screen.Configure("first", false);
                Assert.Null(screen.VoiceCard);
                Assert.False(screen.ShowCallActions);
            });
        }

        [Fact]
        public void RecentChatOnlyPreviewsTheSameStableDestinationWhileWaiting()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithFriend();
                fake.Dms = new object[] { new { Name = "Sam", Id = "123", OpenCommand = "dm.open:123" } };
                fake.Messages = new object[] { new { Id = "5", Text = "Recent", Author = "Sam" } };
                fake.Effect = c => { if (c == "dm.open:123") fake.OpenConversation = "@me/123"; };
                var screen = Start(fake);
                screen.Destinations[1].Pick.Execute(null);
                Press(screen, PadButton.A);
                Press(screen, PadButton.B);
                fake.Delay = true;
                Press(screen, PadButton.A);
                Assert.Contains("Sam", screen.Loading);
                Assert.False(screen.LoadingList);
                Assert.Equal("Recent", Assert.Single(screen.Recent).Detail);
                Assert.Null(screen.Recent[0].Pick);
                Assert.False(screen.Writable);
                await FinishLoad(fake, screen);
                Assert.Null(screen.Recent);
                Assert.Null(screen.Loading);
                screen.Configure("another", true);
                fake.Delay = false;
                screen.Enter();
                screen.Destinations[1].Pick.Execute(null);
                fake.Delay = true;
                Press(screen, PadButton.A);
                Assert.Null(screen.Recent);
                fake.Signal("LastResult");
            });
        }

        [Fact]
        public void SharedKeyboardPreservesDraftOnCancelAndRejectsChangedDestination()
        {
            var fake = WithFriend();
            var screen = Start(fake);
            Press(screen, PadButton.A);
            fake.Keyboard = (prompt, caption, prefill) => "review";
            Press(screen, PadButton.X);
            string previous = null;
            fake.Keyboard = (prompt, caption, prefill) => { previous = prefill; return null; };
            Press(screen, PadButton.X);
            Assert.Equal("review", previous);
            Assert.Equal("review", screen.Draft);
            fake.Keyboard = (prompt, caption, prefill) => { fake.OpenConversation = "@me/other"; return "new"; };
            Press(screen, PadButton.X);
            Assert.Equal("review", screen.Draft);
            Assert.False(screen.Writable);
            Assert.DoesNotContain("msg.send", fake.Commands);
        }

        [Fact]
        public void FirstFocusSkipsPagingAndPreviewsThePersonWithAnAction()
        {
            var fake = WithFriend();
            fake.FriendsTopDone = false;
            var screen = Start(fake);
            Assert.True(screen.Entries[0].IsPaging);
            Assert.True(screen.Entries[2].Focused);
            Assert.Equal("Sam", screen.PreviewItem.Label);
            Assert.Equal("Message", screen.PreviewItem.ActionLabel);
            Assert.Equal("1 Discord friend", screen.Subtitle);
            Press(screen, PadButton.Up);
            Assert.True(screen.Entries[0].Focused);
            Assert.Null(screen.PreviewItem);
            Assert.Single(fake.Commands);
        }

        [Fact]
        public void DiscordPortraitUsesAClearPreviewAndRejectsForeignImages()
        {
            var fake = new FakeBridge();
            fake.Friends.Add(new { Name = "Sam", OpenCommand = "friend.open:1", AvatarUrl = "https://cdn.discordapp.com/avatars/1/abc.webp?size=16" });
            fake.Friends.Add(new { Name = "Alex", OpenCommand = "friend.open:2", AvatarUrl = "https://other.test/avatars/2/abc.webp" });
            var screen = Start(fake);
            Assert.Equal("https://cdn.discordapp.com/avatars/1/abc.png?size=256", screen.PreviewItem.Avatar);
            Press(screen, PadButton.Down);
            Assert.Null(screen.PreviewItem.Avatar);
            Assert.Equal("A", screen.PreviewItem.Letter);
            Assert.Equal("2 Discord friends", screen.Subtitle);
        }

        [Fact]
        public void OversizedPostScrollsBeforeFocusMovesToAnotherMessage()
        {
            var fake = WithFriend();
            fake.Messages = new object[] { new { Id = "1", Text = "First" }, new { Id = "2", Text = "Second" } };
            fake.CanSend = false;
            var screen = Start(fake);
            Press(screen, PadButton.A);
            Press(screen, PadButton.Up);
            Press(screen, PadButton.Up);
            Assert.True(screen.Details[1].Focused);
            screen.ScrollMessage = (item, down) => !down;
            Press(screen, PadButton.Up);
            Assert.True(screen.Details[1].Focused);
            screen.ScrollMessage = (item, down) => false;
            Press(screen, PadButton.Up);
            Assert.True(screen.Details[0].Focused);
        }

        [Fact]
        public void FriendFocusIsLocalAndBackRestoresTheRow()
        {
            var fake = WithFriend();
            fake.Friends.Add(Friend("Alex"));
            var screen = Start(fake);
            Press(screen, PadButton.Down);
            Press(screen, PadButton.Up);
            Assert.Single(fake.Commands);
            Press(screen, PadButton.A);
            Assert.Equal("Sam", screen.Title);
            Press(screen, PadButton.B);
            Assert.True(screen.Entries[1].Focused);
            Assert.Empty(screen.Details);
        }

        [Fact]
        public void FriendsGroupOnlineAboveOfflineAndFocusSkipsHeadings()
        {
            var fake = new FakeBridge { CanSetStatus = true };
            foreach (var friend in new[] { Friend("Ana", "online"), Friend("Bo", "offline"), Friend("Cy", "idle"), Friend("Di", "dnd"),
                Friend("Ed", "streaming"), Friend("Fi", "invisible"), Friend("Gu") }) fake.Friends.Add(friend);
            var screen = Start(fake);
            Assert.Equal(new[] { "heading/online", "friend.open:Ana", "friend.open:Cy", "friend.open:Di", "friend.open:Ed",
                "heading/offline", "friend.open:Bo", "friend.open:Fi", "friend.open:Gu" }, screen.Entries.Select(i => i.Id));
            Assert.Equal(Words.Say("NagiCoreTextOnline0", 4), screen.Entries[0].Label);
            Assert.Equal(Words.Say("NagiCoreTextOffline0", 3), screen.Entries[5].Label);
            Assert.All(screen.Entries.Where(i => i.IsHeading), i => Assert.Null(i.Pick));
            Assert.Equal("7 Discord friends", screen.Subtitle);
            Assert.True(screen.Entries[1].Focused);
            for (var i = 0; i < 4; i++) Press(screen, PadButton.Down);
            Assert.True(screen.Entries[6].Focused);
            Press(screen, PadButton.Up);
            Assert.True(screen.Entries[4].Focused);
            Press(screen, PadButton.L3);
            Assert.True(screen.Entries[1].Focused);
            Press(screen, PadButton.Up);
            Assert.True(screen.AccountFocused);
            Assert.Single(fake.Commands);
        }

        [Fact]
        public void FriendsWithoutAnyoneOnlineShowOnlyTheOfflineHeading()
        {
            var fake = new FakeBridge();
            fake.Friends.Add(Friend("Bo", "offline"));
            fake.Friends.Add(Friend("Gu"));
            var screen = Start(fake);
            Assert.Equal(new[] { "heading/offline", "friend.open:Bo", "friend.open:Gu" }, screen.Entries.Select(i => i.Id));
            Assert.True(screen.Entries[1].Focused);
            Assert.Equal("2 Discord friends", screen.Subtitle);
        }

        [Fact]
        public void FriendKeepsFocusWhenTheirStatusMovesThemToAnotherGroup()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = new FakeBridge();
                fake.Friends.Add(Friend("Ana", "online"));
                fake.Friends.Add(Friend("Bo", "online"));
                fake.Friends.Add(Friend("Cy", "offline"));
                var screen = Start(fake);
                Press(screen, PadButton.Down);
                Assert.Equal("Bo", screen.PreviewItem.Label);
                fake.Friends[1] = Friend("Bo", "offline");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(new[] { "heading/online", "friend.open:Ana", "heading/offline", "friend.open:Bo", "friend.open:Cy" },
                    screen.Entries.Select(i => i.Id));
                Assert.True(screen.Entries[3].Focused);
                Assert.Equal(Words.Say("NagiCoreTextOnline0", 1), screen.Entries[0].Label);
                Assert.Equal(Words.Say("NagiCoreTextOffline0", 2), screen.Entries[2].Label);

                fake.Friends.RemoveAt(0);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal("heading/offline", screen.Entries[0].Id);
                Assert.Contains(screen.Entries, i => i.Focused && !i.IsHeading);
            });
        }

        [Fact]
        public void SendIsSeparateAndRefusalKeepsTheDraft()
        {
            var fake = WithFriend();
            var screen = Start(fake);
            Press(screen, PadButton.A);
            Press(screen, PadButton.X);
            Assert.Empty(screen.Draft);
            fake.Keyboard = (p, c, text) => new string('x', 2001);
            Press(screen, PadButton.X);
            Assert.DoesNotContain(screen.Details, i => i.Id == "send");
            fake.Keyboard = (p, c, text) => "synthetic";
            Press(screen, PadButton.X);
            Assert.DoesNotContain("msg.send", fake.Commands);
            fake.Refuse = true;
            Press(screen, PadButton.A);
            Assert.Equal("synthetic", screen.Draft);
            Assert.Equal("synthetic", fake.ComposeText);
            screen.Handle(NagiAction.Confirm, false);
            Assert.Single(fake.Commands, c => c == "msg.send");
            fake.Refuse = false;
            fake.Effect = c => fake.ComposeText = "";
            Press(screen, PadButton.A);
            Assert.Empty(screen.Draft);
        }

        [Theory]
        [InlineData("attachment")]
        [InlineData("edit")]
        [InlineData("target")]
        [InlineData("account")]
        [InlineData("draft")]
        [InlineData("record")]
        [InlineData("permission")]
        [InlineData("busy")]
        public async Task SendingRejectsUnsafeOrChangedState(string condition)
        {
            var fake = new FakeBridge();
            var bridge = new DiscordAccess(true, false, fake);
            var session = bridge.Session;
            var target = fake.OpenConversation;
            switch (condition)
            {
                case "attachment": fake.HasComposeAttachments = true; break;
                case "edit": fake.ComposeMode = "Edit"; break;
                case "target": fake.OpenConversation = "@me/other"; break;
                case "account": fake.DesktopAccount = "another"; break;
                case "draft": fake.ComposeText = "foreign"; break;
                case "record": fake.RecordingVoice = true; break;
                case "permission": fake.CanSend = false; break;
                case "busy": fake.Busy = true; break;
            }
            Assert.Equal(DiscordResult.Failed, await bridge.Execute("msg.send", session, target, "private"));
            Assert.Empty(fake.Commands);
            Assert.Equal(condition == "draft" ? "foreign" : "", fake.ComposeText);
        }

        private static FakeBridge WithServers()
        {
            var fake = new FakeBridge
            {
                Servers = new object[]
                {
                    new { Id = "11", Name = "Games", OpenCommand = "guild.open:11" },
                    new { Id = "22", Name = "Games", OpenCommand = "guild.open:22" }
                }
            };
            fake.Effect = command =>
            {
                if (command.StartsWith("guild.open:")) fake.OpenGuildId = command.Substring("guild.open:".Length);
            };
            return fake;
        }

        private static object Channel(string guild, string name) =>
            new { GuildId = guild, Name = name, Kind = "text", Id = "1", OpenCommand = "ch.open:" + guild + "/1" };

        private static DiscordScreen OpenChannelList(FakeBridge fake)
        {
            fake.Channels = new[] { Channel("11", "general") };
            fake.OpenTitle = "general";
            fake.Effect = command =>
            {
                if (command == "guild.open:11") fake.OpenGuildId = "11";
                if (command == "ch.open:11/1") fake.OpenConversation = "11/1";
            };
            var screen = Start(fake);
            screen.Destinations[2].Pick.Execute(null);
            Press(screen, PadButton.A);
            return screen;
        }

        private sealed class UpdatingEmbed : Observable
        {
            private string description;
            public string Description { get => description; set => Set(ref description, value); }
        }

        [Fact]
        public void BotDmDisplaysEmbedTextWithoutAPlaceholderOrExtraFocusStops()
        {
            var fake = WithFriend();
            fake.Messages = new object[]
            {
                new { Id = "1", Author = "Bot", Text = "", Embeds = new[] {
                    new { AuthorName = "Owner", AuthorIconUrl = "https://cdn.discordapp.com/avatars/11/owner.webp",
                        Description = "testing DM", Color = "#ef4727" } } },
                new { Id = "2", Author = "Bot", Text = "Intro", Embeds = new object[] {
                    new { Title = "Event", Description = "First line\nSecond line", Color = "invalid", AuthorIconUrl = "file:///private" },
                    new { Provider = "Nagi", Title = "Details" } } },
                new { Id = "3", Text = " ", Embeds = new[] { new { ImageUrl = "https://example.com/photo" } } },
                new { Id = "4", Text = "File", Attachments = new[] { new object() }, Embeds = new[] { new { Description = "Note" } } }
            };
            var screen = Start(fake);
            Press(screen, PadButton.A);
            var messages = screen.Details.Where(i => i.IsMessage).ToArray();
            Assert.Equal(4, messages.Length);
            Assert.False(messages[0].HasDetail);
            var first = Assert.Single(messages[0].Embeds);
            Assert.Equal("Owner", first.Author);
            Assert.Equal("testing DM", first.Description);
            Assert.Equal("#ef4727", first.Accent);
            Assert.Equal("https://cdn.discordapp.com/avatars/11/owner.png?size=256", first.Icon);
            Assert.Equal("Intro", messages[1].Detail);
            Assert.Equal(new[] { "Event", "Details" }, messages[1].Embeds.Select(e => e.Title));
            Assert.Equal("First line\nSecond line", messages[1].Embeds[0].Description);
            Assert.Null(messages[1].Embeds[0].Accent);
            Assert.Null(messages[1].Embeds[0].Icon);
            Assert.Equal("Nagi", messages[1].Embeds[1].Author);
            Assert.False(messages[2].HasEmbeds);
            Assert.Equal(Words.Say("NagiCoreTextDiscordMedia"), messages[2].Detail);
            Assert.Contains(Words.Say("NagiCoreTextDiscordMedia"), messages[3].Detail);
            Assert.Equal("Note", Assert.Single(messages[3].Embeds).Description);
        }

        [Fact]
        public void AnimatedPreviewsSupportDiscordProxiesAndSignedAttachments()
        {
            const string preview = "https://images-ext-1.discordapp.net/external/abc/example.org/pic.png?width=200";
            const string file = "https://cdn.discordapp.com/attachments/1/2/loop.gif?ex=abc&is=def";
            var fake = WithFriend();
            fake.Messages = new object[]
            {
                new { Id = "1", Embeds = new[] { new { Gifv = true, ImageUrl = preview } } },
                new { Id = "2", Attachments = new[] { new { Url = file } } },
                new { Id = "3", Text = "Look", Embeds = new[] { new { Url = file } },
                    Attachments = new[] { new { Url = file }, new { Url = "file:///other.gif" } } },
                new { Id = "4", Embeds = new[] { new { ImageUrl = "https://example.org/image.gif" } } }
            };
            var screen = Start(fake);
            Press(screen, PadButton.A);
            var messages = screen.Details.Where(i => i.IsMessage).ToArray();
            Assert.Equal(preview + "&animated=true", Assert.Single(messages[0].Embeds).PreviewUrl);
            Assert.False(messages[0].HasDetail);
            var attachment = Assert.Single(messages[1].Embeds);
            Assert.Equal(file, attachment.PreviewUrl);
            Assert.False(attachment.HasText);
            Assert.False(messages[1].HasDetail);
            Assert.Equal(file, Assert.Single(messages[2].Embeds).PreviewUrl);
            Assert.StartsWith("Look", messages[2].Detail);
            Assert.Contains(Words.Say("NagiCoreTextDiscordMedia"), messages[2].Detail);
            Assert.False(messages[3].HasEmbeds);
            Assert.Equal(Words.Say("NagiCoreTextDiscordMedia"), messages[3].Detail);
        }

        private sealed class PendingGif : Observable
        {
            private string imageUrl;
            public bool Gifv => true;
            public string ImageUrl { get => imageUrl; set => Set(ref imageUrl, value); }
        }

        [Fact]
        public void SignedPhotosKeepTheirCaptionAndMissingGifsUpdateOnArrival()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                const string photo = "https://cdn.discordapp.com/attachments/1/2/a.jpg?ex=abcd&is=ef&hm=012";
                const string poster = "https://images-ext-2.discordapp.net/external/abc/example.org/still.png";
                var pending = new PendingGif();
                var fake = WithFriend();
                fake.Messages = new object[]
                {
                    new { Id = "1", Text = "Mouvement à l’entrée", Attachments = new[] { new { Type = "image", Url = photo } } },
                    new { Id = "2", Embeds = new[] { pending } },
                    new { Id = "3", Embeds = new[] { new { Title = "Note", ThumbnailUrl = poster } } },
                    new { Id = "4", Attachments = new[] { new { Type = "image", Url = "https://example.org/private.jpg" } } }
                };
                var screen = Start(fake);
                Press(screen, PadButton.A);
                var messages = screen.Details.Where(i => i.IsMessage).ToArray();
                Assert.Equal("Mouvement à l’entrée", messages[0].Detail);
                var jpeg = Assert.Single(messages[0].Embeds);
                Assert.Equal(photo, jpeg.PreviewUrl);
                Assert.False(jpeg.IsGif);
                Assert.True(jpeg.HasPreview);
                var empty = Assert.Single(messages[1].Embeds);
                Assert.True(empty.IsGif);
                Assert.True(empty.HasPreview);
                Assert.Null(empty.PreviewUrl);
                Assert.False(messages[1].HasDetail);
                Assert.Equal(poster, Assert.Single(messages[2].Embeds).PreviewUrl);
                Assert.False(messages[3].HasEmbeds);

                pending.ImageUrl = poster;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var updated = Assert.Single(screen.Details.Single(i => i.Id == "msg/2").Embeds);
                Assert.Equal(poster + "?animated=true", updated.PreviewUrl);
            });
        }

        [Fact]
        public void LateEmbedTextReplacesThePlaceholderAndSurvivesAChannelRefresh()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithServers();
                var screen = OpenChannelList(fake);
                var embed = new UpdatingEmbed();
                fake.Messages = new object[] { new { Id = "1", ChannelId = "1", Embeds = new[] { embed } } };
                Press(screen, PadButton.A);
                Assert.Equal(Words.Say("NagiCoreTextDiscordMedia"), screen.Details[0].Detail);
                embed.Description = "First";
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal("First", Assert.Single(screen.Details[0].Embeds).Description);
                Assert.False(screen.Details[0].HasDetail);
                embed.Description = "Updated";
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal("Updated", Assert.Single(screen.Details[0].Embeds).Description);
                Press(screen, PadButton.B);
                embed.Description = "New";
                fake.Delay = true;
                Press(screen, PadButton.A);
                Assert.Equal("Updated", Assert.Single(Assert.Single(screen.Recent).Embeds).Description);
                await FinishLoad(fake, screen);
                Assert.Equal("New", Assert.Single(screen.Details[0].Embeds).Description);
                Assert.Null(screen.Recent);
            });
        }

        [Fact]
        public void CachedChannelMessagesAreScrollableAndRefreshAtTheReadingPosition()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithServers();
                var screen = OpenChannelList(fake);
                fake.Messages = Enumerable.Range(1, 55)
                    .Select(n => new { Id = n.ToString(), ChannelId = "1", Author = "Kim", Text = "Post " + n }).ToArray();
                Press(screen, PadButton.A);
                Press(screen, PadButton.B);
                fake.Delay = true;
                fake.OpenTitle = "unrelated";
                fake.Messages = Array.Empty<object>();
                Press(screen, PadButton.A);

                Assert.True(screen.HasDetails);
                Assert.Equal("Games  /  general", screen.Title);
                Assert.Equal(50, screen.Details.Count);
                Assert.Equal("Post 6", screen.Details.First().Detail);
                Assert.True(screen.Details.Last().Focused);
                Assert.All(screen.Details, row => { Assert.True(row.IsMessage); Assert.Null(row.Pick); });
                Press(screen, PadButton.Up);
                Press(screen, PadButton.X);
                Press(screen, PadButton.A);
                Assert.False(screen.Writable);
                Assert.Equal("ch.open:11/1", fake.Commands.Last());
                Assert.Equal("msg/54", screen.Details.Single(i => i.Focused).Id);

                fake.OpenTitle = "general";
                fake.Messages = new object[]
                {
                    new { Id = "53", ChannelId = "2", Text = "wrong channel" },
                    new { Id = "54", ChannelId = "1", Text = "Edited" },
                    new { Id = "56", ChannelId = "1", Text = "New" }
                };
                await FinishLoad(fake, screen);
                Assert.Null(screen.Recent);
                Assert.Equal(new[] { "Edited", "New" }, screen.Details.Where(i => i.IsMessage).Select(i => i.Detail));
                Assert.Equal("msg/54", screen.Details.Single(i => i.Focused).Id);
                Assert.True(screen.Writable);
                Press(screen, PadButton.B);
                Press(screen, PadButton.A);
                Assert.Equal(new[] { "Edited", "New" }, screen.Recent.Select(i => i.Detail));
                Press(screen, PadButton.B);
                fake.Signal("LastResult");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Null(screen.Recent);
                Assert.Null(screen.Loading);
                Assert.False(screen.HasDetails);
                Assert.Empty(screen.Details);
                Assert.True(screen.Entries.Single().Focused);
            });
        }

        [Fact]
        public void CachedChannelRejectsAnotherDestinationAndClearsOnAccountChange()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithServers();
                var screen = OpenChannelList(fake);
                fake.Messages = new object[] { new { Id = "7", ChannelId = "1", Text = "Original" } };
                Press(screen, PadButton.A);
                Press(screen, PadButton.B);
                fake.Delay = true;
                Press(screen, PadButton.A);
                Assert.Equal("Original", Assert.Single(screen.Details).Detail);
                fake.OpenConversation = "22/1";
                await FinishLoad(fake, screen);
                Assert.Empty(screen.Details);
                Assert.False(screen.Writable);
                Assert.True(screen.Entries.Single().Focused);
                Press(screen, PadButton.A);
                Assert.Null(screen.Recent);
                await FinishLoad(fake, screen);
                Press(screen, PadButton.B);
                Press(screen, PadButton.A);
                Assert.NotNull(screen.Recent);
                fake.DesktopAccount = "another";
                fake.Signal("DesktopAccount");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Empty(screen.Details);
                Assert.Null(screen.Recent);
                fake.Signal("LastResult");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Empty(screen.Details);
            });
        }

        [Fact]
        public void ReopenServerShowsItsOwnReadOnlyChannelsUntilTheyRefresh()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithServers();
                fake.Channels = new object[]
                {
                    new { GuildId = "11", Name = "Text", IsCategory = true, OpenCommand = "category.toggle:11/c" },
                    Channel("11", "general"),
                    new { GuildId = "11", Name = "Lobby", IsVoice = true, OpenCommand = "voice.join:11/2" }
                };
                var screen = Start(fake);
                screen.Destinations[2].Pick.Execute(null);
                Press(screen, PadButton.A);
                Press(screen, PadButton.B);
                fake.Delay = true;
                fake.Channels = new[] { Channel("22", "other") };
                screen.Entries[1].Pick.Execute(null);
                Assert.True(screen.LoadingList);
                Assert.Empty(screen.Entries);
                await FinishLoad(fake, screen);
                Press(screen, PadButton.B);
                screen.Entries[0].Pick.Execute(null);
                Assert.Equal("Games", screen.ListTitle);
                Assert.True(screen.RefreshingList);
                Assert.False(screen.LoadingList);
                Assert.True(screen.Entries[0].IsGroup);
                Assert.True(screen.Entries[1].IsChannel);
                Assert.True(screen.Entries[2].IsVoice);
                Assert.Equal("general", screen.PreviewItem.Label);
                Assert.All(screen.Entries, item => Assert.Null(item.Pick));
                Press(screen, PadButton.A);
                Assert.Equal("guild.open:11", fake.Commands.Last());
                fake.Channels = new[] { Channel("11", "renamed") };
                await FinishLoad(fake, screen);
                Assert.False(screen.RefreshingList);
                Assert.Equal("renamed", Assert.Single(screen.Entries).Label);
                Assert.True(screen.PreviewItem.HasAction);
                Press(screen, PadButton.B);
                screen.Entries[1].Pick.Execute(null);
                Assert.Equal("other", Assert.Single(screen.Entries).Label);
                Press(screen, PadButton.B);
                Assert.Null(screen.Loading);
                Assert.Equal("guild.open:22", screen.Entries.Single(i => i.Focused).Id);
                fake.Signal("LastResult");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Null(screen.ListTitle);
                Assert.Equal(2, screen.Entries.Count);
            });
        }

        [Fact]
        public void WrongGuildCannotReplaceCachedChannelsAndSwitchingProfileClearsThem()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithServers();
                fake.Channels = new[] { Channel("11", "general") };
                var screen = Start(fake);
                screen.Destinations[2].Pick.Execute(null);
                Press(screen, PadButton.A);
                Press(screen, PadButton.B);
                fake.Channels = new[] { Channel("22", "wrong") };
                Press(screen, PadButton.A);
                Assert.Equal(new[] { "retry", "ch.open:11/1" }, screen.Entries.Select(i => i.Id));
                Assert.Null(screen.Entries[1].Pick);
                fake.Channels = new[] { Channel("11", "live") };
                Press(screen, PadButton.A);
                Assert.Equal("live", Assert.Single(screen.Entries).Label);
                screen.Configure("second", true);
                screen.Enter();
                screen.Destinations[2].Pick.Execute(null);
                fake.Delay = true;
                Press(screen, PadButton.A);
                Assert.True(screen.LoadingList);
                Assert.Empty(screen.Entries);
                await FinishLoad(fake, screen);
            });
        }

        [Fact]
        public void ReadOnlyChannelShowsTextAndMediaAndReturnsToServer()
        {
            var fake = new FakeBridge
            {
                Servers = new object[] { new { Name = "Friday", Id = "g", OpenCommand = "guild.open:g" } },
                Channels = new object[] { new { Name = "general", Kind = "text", Id = "c", OpenCommand = "ch.open:g/c" } },
                Messages = new object[] { new { Id = "1", Text = "Hello", Author = "Sam" }, new { Id = "2", Text = "" } },
                CanSend = false
            };
            fake.Effect = c =>
            {
                if (c == "guild.open:g") fake.OpenGuildId = "g";
                if (c == "ch.open:g/c") fake.OpenConversation = "g/c";
            };
            var screen = Start(fake);
            screen.Destinations[2].Pick.Execute(null);
            Press(screen, PadButton.A);
            Press(screen, PadButton.A);
            Assert.Equal("Hello", screen.Details[0].Detail);
            Assert.Equal("Media or attachment", screen.Details[1].Detail);
            Press(screen, PadButton.X);
            Assert.False(screen.Editing);
            Press(screen, PadButton.B);
            Press(screen, PadButton.B);
            Assert.Equal("Friday", screen.Entries.Single(i => i.Focused).Label);
        }

        [Fact]
        public void VoiceRoomNeedsTwoPressesAndSwitchingAndLeavingRequireConsent()
        {
            var fake = new FakeBridge
            {
                Servers = new object[] { new { Name = "Games", Id = "g", OpenCommand = "guild.open:g" } },
                Channels = new object[] { new { Name = "Room", IsVoice = true, Id = "v", OpenCommand = "voice.join:g/v" } }
            };
            fake.Effect = c => { if (c == "guild.open:g") fake.OpenGuildId = "g"; };
            var screen = Start(fake);
            screen.Destinations[2].Pick.Execute(null);
            Press(screen, PadButton.A);
            Press(screen, PadButton.A);
            Assert.DoesNotContain("voice.join:g/v", fake.Commands);
            Press(screen, PadButton.A);
            Assert.Equal("voice.join:g/v", fake.Commands.Last());
            fake.InVoice = true;
            screen.VoiceAction("voice.leave");
            screen.VoiceAction("voice.join:g/v");
            Assert.Single(fake.Commands, c => c.StartsWith("voice."));
            screen.VoiceAction("voice.mute");
            Assert.Equal("voice.mute:on", fake.Commands.Last());
            fake.Muted = true;
            screen.VoiceAction("voice.mute");
            Assert.Equal("voice.mute:off", fake.Commands.Last());
            screen.Close();
            Assert.DoesNotContain("voice.leave", fake.Commands);
        }

        [Fact]
        public void PagingMovesOneRowIntoTheNewResultsInEitherDirection()
        {
            var fake = WithFriend();
            fake.FriendsTopDone = fake.FriendsDone = false;
            fake.Effect = command =>
            {
                if (command == "friends.more")
                {
                    fake.Friends.Add(Friend("Alex"));
                    fake.Friends.Add(Friend("Taylor"));
                }
                if (command == "friends.above")
                {
                    fake.Friends.Insert(0, Friend("Casey"));
                    fake.Friends.Insert(0, Friend("Jo"));
                }
            };
            var screen = Start(fake);
            Press(screen, PadButton.Down);
            Press(screen, PadButton.A);
            Assert.Equal("Alex", screen.PreviewItem.Label);
            Press(screen, PadButton.Up);
            Press(screen, PadButton.Up);
            Press(screen, PadButton.A);
            Assert.Equal("Casey", screen.PreviewItem.Label);
            Assert.Equal(new[] { "friends.list:all", "friends.more", "friends.above" }, fake.Commands);
        }

        [Fact]
        public void PagingAndChangesRetainIdentityAndDoNotOpenAnythingOnFocus()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithFriend();
                fake.FriendsDone = false;
                var screen = Start(fake);
                Assert.Equal("Sam", screen.PreviewItem.Label);
                fake.Friends.Insert(0, Friend("Alex"));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal("Sam", screen.PreviewItem.Label);
                Press(screen, PadButton.Down);
                Assert.Single(fake.Commands);
                Press(screen, PadButton.A);
                Assert.Equal("friends.more", fake.Commands.Last());
                fake.Friends.Clear();
                fake.FriendsDone = true;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Empty(screen.Entries);
                Assert.Contains(screen.Destinations, i => i.Focused);
                Assert.NotEmpty(screen.Notice);
            });
        }

        [Fact]
        public void RefusedDesktopFolderShowsKnownMembersInOrderAndOnlyOpensOnSelection()
        {
            var fake = WithFriend();
            fake.Servers = new object[]
            {
                new { Name = "Games", IsFolder = true, Expanded = false, OpenCommand = "folder.toggle:7",
                    GuildIds = new[] { "12", "11", "12", "bad" },
                    Preview = new[] { new { Id = "12", Name = "Lobby" } } }
            };
            fake.Channels = new object[] { new { Name = "General", Id = "1", Kind = "text", OpenCommand = "ch.open:12/1" } };
            fake.Effect = c => { if (c == "guild.open:12") fake.OpenGuildId = "12"; };
            var screen = Start(fake);
            screen.Destinations[2].Pick.Execute(null);
            fake.Refuse = true;
            Press(screen, PadButton.A);
            Assert.Null(screen.Notice);
            Assert.Equal("NagiCoreTextDiscordCollapse", screen.Entries[0].ActionKey);
            Assert.Equal(new[] { "Games", "Lobby", "Server 2" }, screen.Entries.Select(i => i.Label));
            Assert.True(screen.Entries[1].InFolder);
            Assert.Equal("folder.toggle:7", fake.Commands.Last());
            Press(screen, PadButton.A);
            Assert.Single(screen.Entries);
            Assert.Single(fake.Commands, c => c.StartsWith("folder.toggle:"));
            screen.Entries[0].Pick.Execute(null);
            fake.Refuse = false;
            Press(screen, PadButton.Down);
            Press(screen, PadButton.A);
            Assert.Equal("guild.open:12", fake.Commands.Last());
            Assert.Equal("Lobby", screen.ListTitle);
            Press(screen, PadButton.B);
            Assert.True(screen.Entries[1].Focused);
        }

        [Fact]
        public void FoldersAndCategoriesOnlyToggleAndUnsupportedChannelsStayUnavailable()
        {
            var fake = new FakeBridge
            {
                Servers = new object[]
                {
                    new { Name = "Folder", IsFolder = true, OpenCommand = "folder.toggle:f" },
                    new { Name = "Games", Id = "g", OpenCommand = "guild.open:g" }
                },
                Channels = new object[]
                {
                    new { Name = "Category", IsCategory = true, OpenCommand = "category.toggle:g/c" },
                    new { Name = "Forum", Id = "f", Kind = "forum", OpenCommand = "ch.open:g/f" }
                }
            };
            fake.Effect = c => { if (c == "guild.open:g") fake.OpenGuildId = "g"; };
            var screen = Start(fake);
            screen.Destinations[2].Pick.Execute(null);
            Assert.Equal("Games", screen.PreviewItem.Label);
            Press(screen, PadButton.Up);
            Press(screen, PadButton.A);
            Assert.Equal("folder.toggle:f", fake.Commands.Last());
            Press(screen, PadButton.Down);
            Press(screen, PadButton.A);
            Press(screen, PadButton.A);
            Assert.Equal("category.toggle:g/c", fake.Commands.Last());
            Press(screen, PadButton.Down);
            Press(screen, PadButton.A);
            Assert.DoesNotContain("ch.open:g/f", fake.Commands);
            Press(screen, PadButton.Left);
            Assert.True(screen.Destinations[2].Focused);
        }

        [Fact]
        public void ReadingPositionSurvivesPagingAndIncomingCalls()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = WithFriend();
                fake.Messages = new object[] { new { Id = "2", Text = "Latest", Author = "Sam" } };
                fake.HistoryDone = false;
                var screen = Start(fake);
                Press(screen, PadButton.A);
                Assert.Equal("edit", screen.Details.Single(d => d.Focused).Id);
                screen.Details[0].Pick.Execute(null);
                Assert.Equal("msgs.older", fake.Commands.Last());
                screen.Details[1].Pick.Execute(null);
                fake.Messages = new object[] { new { Id = "1", Text = "Earlier" }, fake.Messages[0], new { Id = "3", Text = "Later" } };
                fake.HistoryDone = true;
                fake.HasIncomingCall = fake.Ringing = true;
                fake.Signal("HistoryDone");
                fake.Signal("HasIncomingCall");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal("msg/2", screen.Details.Single(d => d.Focused).Id);
                Assert.DoesNotContain("voice.answer", fake.Commands);
                screen.Destinations.Single(i => i.Id == "decline").Pick.Execute(null);
                Assert.Equal("voice.dismiss", fake.Commands.Last());
                screen.Destinations.Single(i => i.Id == "answer").Pick.Execute(null);
                Assert.Equal("voice.answer", fake.Commands.Last());
            });
        }

        [Fact]
        public void DeclineIsOnlyOfferedWhileTheCallRings()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = new FakeBridge { HasIncomingCall = true, Ringing = true, IncomingCallName = "Sam" };
                var screen = Start(fake);
                var answer = screen.Destinations.Single(i => i.Id == "answer");
                Assert.Equal(Words.Say("NagiCoreTextDiscordAnswer"), answer.Label);
                Assert.Equal("Sam", answer.Detail);
                screen.Destinations.Single(i => i.Id == "decline").Pick.Execute(null);
                Assert.Equal("voice.dismiss", fake.Commands.Last());
                Assert.Equal("decline", screen.Destinations.Single(i => i.Focused).Id);

                fake.Commands.Clear();
                fake.Ringing = false;
                screen.VoiceAction("voice.dismiss", "incoming");
                Assert.Empty(fake.Commands);
                fake.Signal("Ringing");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.DoesNotContain(screen.Destinations, i => i.Id == "decline");
                Assert.Equal("Friends", screen.Destinations.Single(i => i.Focused).Id);
                var join = screen.Destinations.Single(i => i.Id == "answer");
                Assert.Equal(Words.Say("NagiCoreTextDiscordJoinCall"), join.Label);
                join.Pick.Execute(null);
                Assert.Equal(new[] { "voice.answer" }, fake.Commands);
            });
        }

        [Theory]
        [InlineData("call", "NagiCoreTextDiscordIncoming")]
        [InlineData("videocall", "NagiCoreTextDiscordIncomingVideo")]
        public void CallAlertOpensDiscordOnAnswerWithoutJoining(string kind, string line)
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var fake = new FakeBridge { HasIncomingCall = true, Ringing = true };
                fake.Dms = new object[] { new { Id = "123", Name = "Sam", Status = "online", AvatarUrl = "https://cdn.discordapp.com/avatars/22/dm.png" } };
                var screen = Start(fake);
                screen.Close();
                fake.Commands.Clear();
                var visits = 0;
                screen.CanShowFriends = () => true;
                screen.ShowFriends = () => visits++;
                PopUp card = null;
                screen.MessageAlert += alert => card = alert;
                fake.LastNotification = new { Kind = kind, Key = "@me/123", Who = "Sam" };
                fake.NotificationSeq++;
                fake.Signal("NotificationSeq");
                Assert.True(card.IsDiscord);
                Assert.Equal("Sam", card.Title);
                Assert.Equal(Words.Say(line), card.Line);
                Assert.Equal(PadButton.L3, card.Button);
                Assert.Equal("https://cdn.discordapp.com/avatars/22/dm.png?size=256", card.Face.AvatarUrl);
                Assert.Equal(FriendRing.Online, card.Face.Ring);

                card.Act();
                Assert.Equal(1, visits);
                Assert.True(screen.Open);
                Assert.Equal("answer", screen.Destinations.Single(i => i.Focused).Id);
                Assert.True(string.IsNullOrEmpty(screen.Notice));
                Assert.Empty(fake.Commands);
                Press(screen, PadButton.A);
                Assert.Equal(new[] { "voice.answer" }, fake.Commands);

                screen.Close();
                fake.Ringing = false;
                card.Act();
                Assert.False(screen.Open);
                fake.Ringing = true;
                screen.Configure("second", true);
                card.Act();
                Assert.Equal(1, visits);
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void CallAlertKeepsADraftAndHandlesAnUnknownCaller()
        {
            WallpaperTests.OnDispatcher(() =>
            {
                var fake = WithFriend();
                fake.HasIncomingCall = fake.Ringing = true;
                var screen = Start(fake);
                var visits = 0;
                screen.CanShowFriends = () => true;
                screen.ShowFriends = () => visits++;
                PopUp card = null;
                screen.MessageAlert += alert => card = alert;
                fake.LastNotification = new { Kind = "call" };
                fake.NotificationSeq++;
                fake.Signal("NotificationSeq");
                Assert.Equal(Words.Say("NagiCoreTextDiscordSettingLabel"), card.Title);
                Assert.Null(card.Face.AvatarUrl);
                Press(screen, PadButton.A);
                fake.Keyboard = (p, c, text) => "unsent";
                Press(screen, PadButton.X);
                card.Act();
                Assert.Equal("unsent", screen.Draft);
                Assert.Equal(0, visits);
                return Task.CompletedTask;
            });
        }

        [Fact]
        public void CallAlertLeavesWhenTheRingingStops()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var fake = new FakeBridge { HasIncomingCall = true, Ringing = true };
                var screen = Start(fake);
                screen.Close();
                var host = new Button { Name = PopUps.HostName, Focusable = false };
                var window = new Window
                {
                    Content = host, ShowActivated = false, ShowInTaskbar = false, Width = 320, Height = 140,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                try
                {
                    window.Show();
                    var popUps = new PopUps(window.Dispatcher, new MotionPublisher(new ResourceDictionary()), () => true);
                    popUps.Attach(window);
                    screen.MessageAlert += card => popUps.Show(card);
                    screen.CallEnded += () => popUps.Dismiss(DiscordScreen.CallAlertKey);
                    fake.LastNotification = new { Kind = "call", Key = "@me/123", Who = "Sam" };
                    fake.NotificationSeq++;
                    fake.Signal("NotificationSeq");
                    Assert.Equal("Sam", Assert.IsType<PopUp>(host.Content).Title);
                    popUps.Show(new PopUp("steam", null, "Steam", "Hello"));

                    fake.HasIncomingCall = fake.Ringing = false;
                    fake.Signal("Ringing");
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.Equal("Steam", Assert.IsType<PopUp>(host.Content).Title);

                    fake.Ringing = true;
                    fake.NotificationSeq++;
                    fake.Signal("NotificationSeq");
                    fake.Ringing = false;
                    fake.Signal("Ringing");
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    popUps.Dismiss("steam");
                    Assert.Null(host.Content);
                    popUps.Clear();
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void DirectMessageCallAndOtherDeviceNeedAnExplicitAction()
        {
            var fake = WithFriend();
            fake.Dms = new object[] { new { Name = "Sam", Id = "123", OpenCommand = "dm.open:123" } };
            fake.Effect = c => { if (c == "dm.open:123") fake.OpenConversation = "@me/123"; };
            var screen = Start(fake);
            screen.Destinations[1].Pick.Execute(null);
            Press(screen, PadButton.A);
            screen.Details.Single(d => d.Id == "call").Pick.Execute(null);
            Assert.Equal("voice.call", fake.Commands.Last());
            fake.InVoiceElsewhere = true;
            screen.VoiceAction("voice.joinhere");
            Assert.DoesNotContain("voice.joinhere", fake.Commands);
            screen.Close();
            var accepted = Start(fake, true);
            accepted.VoiceAction("voice.joinhere");
            Assert.Equal("voice.joinhere", fake.Commands.Last());
            fake.InVoiceElsewhere = false;
            fake.InVoice = true;
            fake.Refuse = true;
            accepted.VoiceAction("voice.deafen");
            Assert.NotEmpty(accepted.Notice);
            Assert.False(fake.Deafened);
            fake.Refuse = false;
            accepted.VoiceAction("voice.leave");
            Assert.Single(fake.Commands, c => c == "voice.leave");
        }

        [Fact]
        public void OnlyExplicitSendTransfersPrivateTextAndTheCommandOmitsIt()
        {
            var fake = WithFriend();
            var screen = Start(fake);
            Press(screen, PadButton.A);
            fake.Keyboard = (p, c, text) => "private-discord-test-391";
            Press(screen, PadButton.X);
            Assert.Empty(fake.ComposeText);
            Press(screen, PadButton.A);
            Assert.Equal("msg.send", fake.Commands.Last());
            Assert.DoesNotContain(fake.Commands, c => c.Contains("private-discord-test-391"));
            screen.Configure("other", false);
            Assert.Empty(screen.Draft);
            Assert.Empty(screen.Details);
            Assert.Empty(screen.Account);
        }

        [Fact]
        public void MissingBridgeAllowsTurningOffOnly()
        {
            var row = SettingsCatalog.Build(new Palette[0]).SelectMany(g => g.Rows).Single(r => r.LabelKey == "NagiCoreTextDiscordSetting");
            new DiscordAccess(false, false, null).Configure(row);
            row.Refresh(new NagiSettings());
            Assert.False(row.IsEnabled);
            row.Refresh(new NagiSettings { ShowDiscord = true });
            Assert.True(row.IsEnabled);
            Assert.Equal(false, row.Activated());
            Assert.Equal(false, row.DefaultValue);
        }

        [Fact]
        public void RequiresAnActiveUnambiguousAccount()
        {
            var fake = new FakeBridge();
            var access = new DiscordAccess(true, false, fake);
            Assert.NotEmpty(access.Session);
            fake.AccountMismatch = true;
            Assert.Empty(access.Session);
            fake.AccountMismatch = false;
            fake.DesktopAccount = "";
            Assert.Empty(access.Session);
            fake.DataSource = "web";
            fake.WebAccount = "player";
            Assert.Empty(access.Session);
            fake.LoggedIn = true;
            Assert.NotEmpty(access.Session);
            fake.WebBlocked = true;
            Assert.Empty(access.Session);
        }

        [Fact]
        public void DiscoveryChecksAvailabilityBeforeAccess()
        {
            Assert.Equal(DiscordAvailability.Missing, new DiscordAccess(false, false, null).Availability);
            Assert.Equal(DiscordAvailability.Disabled, new DiscordAccess(true, true, new FakeBridge()).Availability);
            Assert.Equal(DiscordAvailability.NotLoaded, new DiscordAccess(true, false, null).Availability);
            Assert.Equal(DiscordAvailability.Incompatible, new DiscordAccess(true, false, new { Bridge = new object() }).Availability);
            Assert.True(new DiscordAccess(true, false, new FakeBridge()).Ready);
        }
    }
}
