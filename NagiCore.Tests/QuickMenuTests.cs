using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Nagi.Core;
using Playnite.SDK;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class QuickMenuTests
    {
        private static readonly int[] WithGame = { 2, 2, 5 };

        [Theory]
        [InlineData(MotionStyle.Fluid, NagiScreen.Home, true, 195, 155)]
        [InlineData(MotionStyle.Calm, NagiScreen.Home, true, 312, 248)]
        [InlineData(MotionStyle.Snappy, NagiScreen.Home, true, 107, 85)]
        [InlineData(MotionStyle.Reduced, NagiScreen.Store, false, 110, 95)]
        [InlineData(MotionStyle.Snappy, NagiScreen.Friends, true, 107, 85)]
        [InlineData(MotionStyle.Snappy, NagiScreen.Store, true, 107, 85)]
        [InlineData(MotionStyle.Snappy, NagiScreen.Activity, true, 107, 85)]
        public void OpeningAndClosingFollowTheSlideDuration(MotionStyle style, NagiScreen section, bool slides, int openMs, int closeMs)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var template = (ControlTemplate)XamlReader.Parse(
                    "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ContentControl'>" +
                    "<Border Name='" + QuickMenu.PanelName + "'/></ControlTemplate>");
                var host = new ContentControl { Name = QuickMenu.HostName, Template = template };
                var window = new Window
                {
                    Content = host, Width = 320, Height = 240, ShowActivated = false, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                var motion = new MotionPublisher(window.Resources);
                motion.Apply(new NagiSettings { Motion = style });
                var games = new MethodStub<IItemCollection<Game>>("GetEnumerator", () => Enumerable.Empty<Game>().GetEnumerator()).Object;
                var database = new MethodStub<IGameDatabaseAPI>("get_Games", () => games).Object;
                var api = new MethodStub<IPlayniteAPI>("get_Database", () => database).Object;
                var durations = new List<TimeSpan>();
                var live = new LiveState
                {
                    FriendsVisibility = section == NagiScreen.Friends ? Visibility.Visible : Visibility.Collapsed,
                    StoreVisibility = section == NagiScreen.Store ? Visibility.Visible : Visibility.Collapsed,
                    ActivityVisibility = section == NagiScreen.Activity ? Visibility.Visible : Visibility.Collapsed
                };
                var menu = new QuickMenu(api, live, motion, new RunningGames(), null, () => true, follow: durations.Add);
                try
                {
                    window.Show();
                    window.UpdateLayout();
                    Assert.True(menu.Attach(window, null));
                    var panel = VisualTree.Named<Border>(host, QuickMenu.PanelName);
                    Assert.NotNull(panel);
                    Assert.True(menu.Handle(new NagiInput(PadButton.Guide, NagiAction.QuickMenu, InputKind.Press, InputSource.Controller)));
                    Assert.True(menu.IsOpen);
                    var duration = motion.Profile.QuickMenu.TimeSpan;
                    Assert.Equal(TimeSpan.FromMilliseconds(openMs), duration);
                    Assert.Equal(TimeSpan.FromMilliseconds(closeMs), motion.Profile.QuickMenuExit.TimeSpan);
                    Assert.Equal(slides ? new[] { duration } : Array.Empty<TimeSpan>(), durations);
                    Assert.True(menu.Handle(new NagiInput(PadButton.B, NagiAction.Back, InputKind.Press, InputSource.Controller)));
                    Assert.False(menu.IsOpen);
                    Assert.Equal(slides ? new[] { duration, motion.Profile.QuickMenuExit.TimeSpan } : Array.Empty<TimeSpan>(), durations);
                    for (var i = 0; i < 30 && live.QuickMenuVisibility == Visibility.Visible; i++) await Task.Delay(25);
                    Assert.Equal(Visibility.Hidden, live.QuickMenuVisibility);
                }
                finally { window.Close(); }
            });
        }

        private sealed class MethodStub<T> : RealProxy
        {
            private readonly string method;
            private readonly Func<object> result;

            public MethodStub(string method, Func<object> result) : base(typeof(T))
            {
                this.method = method;
                this.result = result;
            }

            public T Object => (T)GetTransparentProxy();

            public override IMessage Invoke(IMessage message)
            {
                var call = (IMethodCallMessage)message;
                Assert.Equal(method, call.MethodName);
                return new ReturnMessage(result(), null, 0, call.LogicalCallContext, call);
            }
        }

        private static QuickItem Item(QuickAction action) => new QuickItem(action, action.ToString(), null, _ => { });

        private static QuickMenuModel Panel()
        {
            return new QuickMenuModel
            {
                ProfileItem = Item(QuickAction.SwitchProfile), EditProfileItem = Item(QuickAction.EditProfile),
                ReturnItem = Item(QuickAction.ReturnToGame), CloseItem = Item(QuickAction.CloseGame),
                MusicItem = Item(QuickAction.Music), VolumeItem = Item(QuickAction.Volume), OutputItem = Item(QuickAction.Output),
                TopTiles = new[] { Item(QuickAction.Themes), Item(QuickAction.UpdateLibrary) },
                Tiles = new[] { Item(QuickAction.NagiSettings), Item(QuickAction.PlayniteSettings) },
                Power = new[] { Item(QuickAction.Sleep), Item(QuickAction.Restart) }
            };
        }

        [Fact]
        public void DiscordVoiceUpdatesKeepFocusAndRemovalFallsThroughToTheNextRow()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var host = new ContentControl
                {
                    Name = QuickMenu.HostName,
                    Template = (ControlTemplate)XamlReader.Parse(
                        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ContentControl'>" +
                        "<Grid Name='" + QuickMenu.GridName + "'><Border Name='" + QuickMenu.PanelName + "'/></Grid></ControlTemplate>")
                };
                var window = new Window { Content = host, ShowInTaskbar = false, ShowActivated = false, Left = -10000, Top = -10000 };
                var motion = new MotionPublisher(window.Resources);
                motion.Apply(new NagiSettings());
                var games = new MethodStub<IItemCollection<Game>>("GetEnumerator", () => Enumerable.Empty<Game>().GetEnumerator()).Object;
                var database = new MethodStub<IGameDatabaseAPI>("get_Games", () => games).Object;
                var api = new MethodStub<IPlayniteAPI>("get_Database", () => database).Object;
                var menu = new QuickMenu(api, new LiveState(), motion, new RunningGames(), null, () => true);
                var fake = new DiscordTests.FakeBridge();
                var discord = new DiscordScreen(new DiscordAccess(true, false, fake), null, (q, a) => false);
                menu.UseDiscord(discord);
                discord.Configure("first", true);
                void Press(PadButton button) => menu.Handle(new NagiInput(button, ButtonGrammar.ActionFor(button), InputKind.Press, InputSource.Controller));
                try
                {
                    window.Show();
                    window.UpdateLayout();
                    Assert.True(menu.Attach(window, null));
                    Press(PadButton.Start);
                    var model = (QuickMenuModel)host.Content;
                    Assert.False(model.HasVoice);
                    fake.InVoice = true;
                    fake.Signal("InVoice");
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    Assert.True(model.HasVoice);
                    Assert.True(model.Tiles[0].IsFocused);
                    for (var i = 0; i < 6 && !model.VoiceItems[0].IsFocused; i++) Press(PadButton.Up);
                    Assert.True(model.VoiceItems[0].IsFocused);
                    Press(PadButton.A);
                    Assert.Equal("voice.mute:on", fake.Commands.Last());
                    fake.Muted = true;
                    fake.Signal("Muted");
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    Assert.True(model.VoiceItems[0].IsFocused);
                    Assert.Equal("Unmute", model.VoiceItems[0].Label);
                    Press(PadButton.Right);
                    Press(PadButton.Right);
                    Press(PadButton.A);
                    Assert.DoesNotContain("voice.leave", fake.Commands);
                    Assert.True(model.VoiceItems[2].IsFocused);
                    fake.InVoice = false;
                    fake.Signal("InVoice");
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    Assert.False(model.HasVoice);
                    Assert.True(model.Sound.Available ? model.VolumeItem.IsFocused : model.TopTiles[0].IsFocused);
                    Press(PadButton.B);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void DiscordFollowsRunningGameEvenWithoutAnAudioOutput()
        {
            var panel = Panel();
            panel.RunningName = "Game";
            panel.VoiceItems = new[] { Item(QuickAction.DiscordMute), Item(QuickAction.DiscordDeafen), Item(QuickAction.DiscordLeave) };
            var rows = panel.Rows(true);
            var start = QuickGrid.Start(rows, null, true);
            var row = start.Item1;
            var column = start.Item2;
            Assert.Equal(QuickAction.ReturnToGame, rows[row][column].Action);
            QuickGrid.Step(rows.Select(r => r.Count).ToList(), ref row, ref column, 1, 0);
            Assert.Equal(QuickAction.DiscordMute, rows[row][column].Action);
            Assert.Equal(panel.VoiceItems, rows[row]);
            Assert.DoesNotContain(panel.Rows(false).SelectMany(r => r), item => item.Action == QuickAction.DiscordMute);
        }

        [Theory]
        [InlineData(true, QuickAction.ReturnToGame)]
        [InlineData(false, QuickAction.NagiSettings)]
        public void ExpandedPanelOpensOnTheGameOrNagiSettings(bool running, QuickAction expected)
        {
            var panel = Panel();
            panel.RunningName = running ? "Game" : null;
            panel.HasProfile = true;
            panel.Sound.Show(new AudioState(), null);
            var rows = panel.Rows(true);
            var focus = QuickGrid.Start(rows, null, running);
            Assert.Equal(expected, rows[focus.Item1][focus.Item2].Action);
            Assert.Equal(new[] { QuickAction.Volume, QuickAction.Output, QuickAction.Music, QuickAction.Themes, QuickAction.NagiSettings,
                QuickAction.Sleep }, rows.Skip(running ? 2 : 1).Select(r => r[0].Action));
        }

        [Theory]
        [InlineData(QuickAction.EditProfile, 0, 1)]
        [InlineData(QuickAction.Themes, 1, 0)]
        [InlineData(QuickAction.SwitchProfile, 0, 0)]
        public void ReturningFromAChildRestoresItsItemByAction(QuickAction action, int row, int column)
        {
            var panel = Panel();
            panel.HasProfile = true;
            Assert.Equal(Tuple.Create(row, column), QuickGrid.Start(panel.Rows(true), action, false));
            panel.HasProfile = false;
            Assert.DoesNotContain(panel.Rows(true).SelectMany(r => r), item => item.Action == QuickAction.EditProfile);
            if (action == QuickAction.EditProfile)
                Assert.Equal(Tuple.Create(1, 0), QuickGrid.Start(panel.Rows(true), action, false));
        }

        [Fact]
        public void OriginalTemplateOnlyFocusesItemsItDraws()
        {
            var panel = Panel();
            panel.HasProfile = true;
            panel.Sound.Show(new AudioState(), null);
            Assert.Equal(new[] { QuickAction.SwitchProfile, QuickAction.Volume, QuickAction.Output, QuickAction.NagiSettings,
                QuickAction.PlayniteSettings, QuickAction.Sleep, QuickAction.Restart }, panel.Rows(false).SelectMany(r => r).Select(i => i.Action));
        }

        [Fact]
        public void VerticalMovesSkipEmptyRowsAndClampTheColumn()
        {
            var rows = new[] { 2, 0, 0, 1, 0 };
            int row = 0, column = 1;
            QuickGrid.Step(rows, ref row, ref column, 1, 0);
            Assert.Equal(3, row);
            Assert.Equal(0, column);
            QuickGrid.Step(rows, ref row, ref column, 1, 0);
            Assert.Equal(3, row);
            QuickGrid.Step(rows, ref row, ref column, -1, 0);
            Assert.Equal(0, row);
        }

        [Fact]
        public void DownKeepsTheColumnWhereItFits()
        {
            int row = 1, column = 1;
            QuickGrid.Step(WithGame, ref row, ref column, 1, 0);
            Assert.Equal(2, row);
            Assert.Equal(1, column);
        }

        [Fact]
        public void UpToAShorterRowTakesItsLastItem()
        {
            int row = 2, column = 4;
            QuickGrid.Step(WithGame, ref row, ref column, -1, 0);
            Assert.Equal(1, row);
            Assert.Equal(1, column);
        }

        [Fact]
        public void MovesStopAtTheEdges()
        {
            int row = 0, column = 0;
            QuickGrid.Step(WithGame, ref row, ref column, -1, 0);
            QuickGrid.Step(WithGame, ref row, ref column, 0, -1);
            Assert.Equal(0, row);
            Assert.Equal(0, column);

            row = 2;
            column = 4;
            QuickGrid.Step(WithGame, ref row, ref column, 1, 0);
            QuickGrid.Step(WithGame, ref row, ref column, 0, 1);
            Assert.Equal(2, row);
            Assert.Equal(4, column);
        }

        [Theory]
        [InlineData(QuickAction.Sleep, true)]
        [InlineData(QuickAction.Hibernate, true)]
        [InlineData(QuickAction.Restart, true)]
        [InlineData(QuickAction.ShutDown, true)]
        [InlineData(QuickAction.CloseGame, true)]
        [InlineData(QuickAction.ReturnToGame, false)]
        [InlineData(QuickAction.DesktopMode, false)]
        [InlineData(QuickAction.ExitPlaynite, false)]
        [InlineData(QuickAction.NagiSettings, false)]
        public void PowerAndCloseGameAskFirst(QuickAction action, bool asks) => Assert.Equal(asks, QuickMenuText.NeedsConfirm(action));

        [Fact]
        public void ExitStreamAsksFirstOnlyWhileAGameRuns()
        {
            Assert.False(QuickMenuText.NeedsConfirm(QuickAction.ExitStream));
            Assert.True(QuickMenuText.NeedsConfirm(QuickAction.ExitStream, true));
            Assert.False(QuickMenuText.NeedsConfirm(QuickAction.ExitPlaynite, true));
        }

        [Fact]
        public void TheStreamStripSitsBetweenTheHeaderAndTheRunningGame()
        {
            var panel = Panel();
            panel.HasProfile = true;
            panel.RunningName = "Game";
            panel.StreamItem = Item(QuickAction.ExitStream);
            panel.StreamLine = "Streaming to TV";
            var rows = panel.Rows(true);
            Assert.Equal(new[] { QuickAction.SwitchProfile, QuickAction.ExitStream, QuickAction.ReturnToGame }, rows.Take(3).Select(r => r[0].Action));
            Assert.Equal(new[] { QuickAction.Sleep, QuickAction.Restart }, rows.Last().Select(i => i.Action));
            var focus = QuickGrid.Start(rows, null, true);
            Assert.Equal(QuickAction.ReturnToGame, rows[focus.Item1][focus.Item2].Action);

            Assert.DoesNotContain(panel.Rows(false).SelectMany(r => r), item => item.Action == QuickAction.ExitStream);
            panel.StreamLine = null;
            Assert.False(panel.HasStream);
            Assert.DoesNotContain(panel.Rows(true).SelectMany(r => r), item => item.Action == QuickAction.ExitStream);
        }

        [Fact]
        public void TheStreamLineNamesTheDeviceWhenKnown()
        {
            Assert.Null(QuickMenuText.StreamLine(false, "Living room TV"));
            Assert.Equal("Streaming to Living room TV", QuickMenuText.StreamLine(true, "Living room TV"));
            Assert.Equal("Streaming", QuickMenuText.StreamLine(true, null));
        }

        [Fact]
        public void ExitStreamLeadsThePowerRowOnlyWhileStreaming()
        {
            var exit = new QuickItem(QuickAction.ExitStream, "Exit stream", null, item => { });
            var always = new[] { new QuickItem(QuickAction.Sleep, "Sleep", null, item => { }), new QuickItem(QuickAction.ExitPlaynite, "Exit Playnite", null, item => { }) };
            Assert.Same(always, QuickMenuText.PowerRow(exit, always, false, true));
            var streaming = QuickMenuText.PowerRow(exit, always, true, true);
            Assert.Equal(new[] { QuickAction.ExitStream, QuickAction.Sleep, QuickAction.ExitPlaynite }, System.Linq.Enumerable.Select(streaming, item => item.Action));
        }

        [Fact]
        public void HibernateFollowsSleepOnlyWhenWindowsAllowsIt()
        {
            var exit = new QuickItem(QuickAction.ExitStream, "Exit stream", null, item => { });
            var always = new[]
            {
                new QuickItem(QuickAction.Sleep, "Sleep", null, item => { }),
                new QuickItem(QuickAction.Hibernate, "Hibernate", null, item => { }),
                new QuickItem(QuickAction.Restart, "Restart", null, item => { })
            };
            Assert.Equal(new[] { QuickAction.Sleep, QuickAction.Hibernate, QuickAction.Restart },
                System.Linq.Enumerable.Select(QuickMenuText.PowerRow(exit, always, false, true), item => item.Action));
            Assert.Equal(new[] { QuickAction.Sleep, QuickAction.Restart },
                System.Linq.Enumerable.Select(QuickMenuText.PowerRow(exit, always, false, false), item => item.Action));
            Assert.Equal(new[] { QuickAction.ExitStream, QuickAction.Sleep, QuickAction.Restart },
                System.Linq.Enumerable.Select(QuickMenuText.PowerRow(exit, always, true, false), item => item.Action));
        }

        [Theory]
        [InlineData(CloseResult.NotStreaming, "Not streaming")]
        [InlineData(CloseResult.TokenRejected, "rejected the token")]
        [InlineData(CloseResult.NotAllowed, "not allowed to close apps")]
        [InlineData(CloseResult.CertificateRejected, "certificate changed")]
        [InlineData(CloseResult.TimedOut, "did not answer in time")]
        [InlineData(CloseResult.InvalidResponse, "did not close the app")]
        [InlineData(CloseResult.Unavailable, "could not be reached")]
        public void SaysWhyTheStreamDidNotEnd(CloseResult result, string reason)
        {
            Words.Use("en");
            Assert.Contains(reason, QuickMenuText.CloseReason(result));
        }

        [Fact]
        public void TheDateIsInNagisLanguageWhateverWindowsUses()
        {
            var before = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                Assert.Equal("Thu December 3", QuickMenuText.DateText(new DateTime(2026, 12, 3)));
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
            }
        }

        [Theory]
        [InlineData("Keven Dupont", "keven", "Keven Dupont")]
        [InlineData(null, "keven", "Keven")]
        [InlineData("  ", " élise ", "Élise")]
        [InlineData(null, "", "")]
        public void TheNameIsTheDisplayNameElseTheUserNameWithACapital(string displayName, string userName, string expected)
        {
            Assert.Equal(expected, QuickMenuText.PlayerName(displayName, userName));
        }
    }
}
