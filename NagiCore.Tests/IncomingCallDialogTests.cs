using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class IncomingCallDialogTests
    {
        public sealed class CallBridge : Observable, ICommand
        {
            public object Bridge => this;
            public ICommand Run => this;
            public int NotificationSeq { get; private set; }
            public object LastNotification { get; private set; }
            public string DataSource => "desktop";
            public string DesktopAccount { get; set; } = "me";
            public string WebAccount => "";
            public bool UsingDesktop => true;
            public bool LoggedIn => false;
            public bool AccountMismatch => false;
            public bool WebBlocked => false;
            public bool Busy { get; set; }
            public string Pending => "";
            public string LastCommand { get; set; }
            public string LastResult { get; set; }
            public ObservableCollection<object> Friends { get; } = new ObservableCollection<object>();
            public object[] Dms { get; set; } = new object[0];
            public object[] Servers => new object[0];
            public object[] Channels => new object[0];
            public object[] Messages => new object[0];
            public string OpenGuildId => "";
            public string OpenConversation => "";
            public string ComposeText { get; set; } = "";
            public string ComposeMode => "None";
            public int ComposeLimit => 2000;
            public bool HasComposeAttachments => false;
            public bool RecordingVoice => false;
            public bool CanType => true;
            public bool CanSend => true;
            public bool InVoice { get; set; }
            public bool InVoiceElsewhere { get; set; }
            public bool Muted => false;
            public bool Deafened => false;
            public object Voice => null;
            public ObservableCollection<object> VoiceUsers { get; } = new ObservableCollection<object>();
            public bool HasIncomingCall { get; set; }
            public bool HasIncomingVideoCall { get; set; }
            public bool Ringing { get; set; }
            public string IncomingCallId { get; set; } = "";
            public string IncomingCallName { get; set; } = "";
            public string IncomingCallAvatar => "";
            public bool CallsHere => false;
            public bool Refuse, KeepsRinging;
            public int Polls;
            public Task RefreshLightAsync()
            {
                Polls++;
                return Task.CompletedTask;
            }
            public readonly List<string> Commands = new List<string>();
            public event EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object parameter) => true;

            public void Execute(object parameter)
            {
                LastCommand = (string)parameter;
                Commands.Add(LastCommand);
                LastResult = Refuse ? "refused" : "ok";
                if (!Refuse && !KeepsRinging) Ringing = false;
                Notify("LastResult");
            }

            public void Ring(string id, string name, bool video = false)
            {
                HasIncomingCall = Ringing = true;
                HasIncomingVideoCall = video;
                IncomingCallId = id;
                IncomingCallName = name;
                Notify("Ringing");
            }

            public void Tell(string kind, string key)
            {
                LastNotification = new { Kind = kind, Key = key, Who = "Sam", Text = "Hello", Where = "", ImageUrl = "", AuthorId = "" };
                NotificationSeq++;
                Notify("NotificationSeq");
            }

            public void Stop()
            {
                HasIncomingCall = Ringing = false;
                Notify("Ringing");
            }
        }

        private sealed class Stage : IDisposable
        {
            public readonly CallBridge Bridge = new CallBridge();
            public readonly LiveState Live = new LiveState();
            public readonly DiscordScreen Discord;
            public readonly IncomingCallDialog Dialog;
            public readonly ContentControl Host = new ContentControl { Name = IncomingCallDialog.HostName, Focusable = true };
            public readonly Button Under = new Button { Content = "Cover" };
            public readonly MotionPublisher Motion = new MotionPublisher(new ResourceDictionary());
            public UIElement Returned;
            public readonly Window Window;
            public readonly List<string> Questions = new List<string>();
            public TimeSpan Now = TimeSpan.FromMinutes(1);
            public bool Wanted = true, CanShow = true, Consent = true, GameBehind;
            public int Closings;

            public Stage()
            {
                Discord = new DiscordScreen(new DiscordAccess(true, false, Bridge), (p, c, text) => null, (question, action) =>
                {
                    Questions.Add(question);
                    return Consent;
                });
                Discord.Configure("first", true);
                Dialog = new IncomingCallDialog(Live, Motion, Discord, () => Wanted, () => CanShow, () => GameBehind, () => Now);
                Dialog.Closed += previous =>
                {
                    Closings++;
                    Returned = previous;
                };
                Window = new Window
                {
                    Content = new Grid { Children = { Under, Host } }, ShowActivated = false, ShowInTaskbar = false, Width = 640, Height = 480,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                Window.Show();
                Dialog.Attach(Window);
            }

            public IncomingCallModel Model => (IncomingCallModel)Host.Content;
            public void PassGuard() => Now += IncomingCallDialog.Guard;
            public bool Press(PadButton button, InputKind kind = InputKind.Press) =>
                Dialog.Handle(new NagiInput(button, ButtonGrammar.ActionFor(button), kind, InputSource.Controller));
            public void Dispose() { Bridge.Stop(); Dialog.Check(); Window.Close(); }
        }

        private static async Task Settle()
        {
            // Command results come back through the thread pool.
            await Task.Delay(80);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }

        private static void Run(Func<Stage, Task> test) => WallpaperTests.OnDispatcher(async () =>
        {
            using (var stage = new Stage()) await test(stage);
        });

        [Theory]
        [InlineData(false, "NagiCoreTextDiscordCalling")]
        [InlineData(true, "NagiCoreTextDiscordCallingVideo")]
        public void ShowsWhoIsCallingAndAnswersOnce(bool video, string line) => Run(async stage =>
        {
            stage.Bridge.Dms = new object[] { new { Id = "123", Name = "Sam", Status = "online", AvatarUrl = "https://cdn.discordapp.com/avatars/22/dm.png" } };
            Assert.False(stage.Press(PadButton.A));
            stage.Bridge.Ring("123", "Sam", video);
            await Settle();
            Assert.True(stage.Dialog.IsOpen);
            Assert.Equal(Visibility.Visible, stage.Live.IncomingCallVisibility);
            Assert.Equal("Sam", stage.Model.Title);
            Assert.Equal(Words.Say(line), stage.Model.Line);
            Assert.Equal("https://cdn.discordapp.com/avatars/22/dm.png?size=256", stage.Model.Face.AvatarUrl);
            Assert.Equal(FriendRing.Online, stage.Model.Face.Ring);
            Assert.True(stage.Model.AnswerFocused);
            stage.PassGuard();
            Assert.True(stage.Press(PadButton.A));
            stage.Press(PadButton.A);
            await Settle();
            Assert.Equal(new[] { "voice.answer" }, stage.Bridge.Commands);
            Assert.False(stage.Dialog.IsOpen);
            Assert.Equal(Visibility.Collapsed, stage.Live.IncomingCallVisibility);
            Assert.Equal(1, stage.Closings);
            Assert.False(stage.Discord.Open);
        });

        [Fact]
        public void DeclineIsBesideAnswerAndWorksByButtonAndClick() => Run(async stage =>
        {
            stage.Bridge.Ring("123", "Sam");
            await Settle();
            stage.PassGuard();
            stage.Press(PadButton.Right);
            Assert.True(stage.Model.DeclineFocused);
            stage.Press(PadButton.Left);
            Assert.True(stage.Model.AnswerFocused);
            stage.Press(PadButton.Right);
            stage.Press(PadButton.A);
            await Settle();
            Assert.Equal(new[] { "voice.dismiss" }, stage.Bridge.Commands);
            Assert.False(stage.Dialog.IsOpen);

            stage.Bridge.Stop();
            await Settle();
            stage.Bridge.Ring("123", "Sam");
            await Settle();
            stage.PassGuard();
            stage.Model.Decline.Execute(null);
            await Settle();
            Assert.Equal(new[] { "voice.dismiss", "voice.dismiss" }, stage.Bridge.Commands);
        });

        [Fact]
        public void EarlyAndHeldPressesAreTakenButDoNothing() => Run(async stage =>
        {
            stage.Bridge.Ring("123", "Sam");
            await Settle();
            foreach (var button in new[] { PadButton.Right, PadButton.A, PadButton.B, PadButton.Guide, PadButton.Start })
                Assert.True(stage.Press(button));
            stage.Model.Answer.Execute(null);
            Assert.True(stage.Model.AnswerFocused);
            stage.PassGuard();
            Assert.True(stage.Press(PadButton.A, InputKind.Repeat));
            Assert.True(stage.Press(PadButton.A, InputKind.Release));
            await Settle();
            Assert.True(stage.Dialog.IsOpen);
            Assert.Empty(stage.Bridge.Commands);
        });

        [Fact]
        public void StaysOnTopWhileItRings() => Run(async stage =>
        {
            stage.Bridge.Ring("123", "Sam");
            await Settle();
            stage.PassGuard();
            foreach (var button in new[] { PadButton.B, PadButton.Guide, PadButton.Start, PadButton.View, PadButton.Y })
                Assert.True(stage.Press(button));
            stage.Dialog.Check();
            Assert.True(stage.Dialog.IsOpen);
            Assert.Empty(stage.Bridge.Commands);
            stage.Bridge.Ring("456", "Alex");
            await Settle();
            Assert.Equal("Alex", stage.Model.Title);
        });

        [Fact]
        public void GuideGoesBackToTheGameAndLeavesTheDialogUp() => Run(async stage =>
        {
            stage.GameBehind = true;
            stage.Bridge.Ring("123", "Sam");
            await Settle();
            Assert.False(stage.Press(PadButton.Guide));
            Assert.False(stage.Press(PadButton.Guide, InputKind.Release));
            Assert.False(stage.Dialog.Owns(PadButton.Guide));
            Assert.True(stage.Press(PadButton.B));
            stage.CanShow = false;
            stage.Dialog.Check();
            Assert.True(stage.Dialog.IsOpen);
            Assert.Equal(0, stage.Closings);
        });

        [Fact]
        public void ReturnsWhenAReplyDidNotStopTheRinging() => Run(async stage =>
        {
            stage.Bridge.KeepsRinging = true;
            stage.Bridge.Ring("123", "Sam");
            await Settle();
            stage.PassGuard();
            stage.Press(PadButton.A);
            await Settle();
            stage.Dialog.Check();
            Assert.False(stage.Dialog.IsOpen);
            stage.Now += IncomingCallDialog.ReplySettles;
            stage.Dialog.Check();
            Assert.True(stage.Dialog.IsOpen);
        });

        [Fact]
        public void LooksForTheCallAtOnceDuringAGame() => Run(async stage =>
        {
            stage.Bridge.Tell("message", "@me/123");
            stage.Discord.LookForCall();
            Assert.Equal(0, stage.Bridge.Polls);
            stage.Discord.ChecksSlowly = () => true;
            stage.Bridge.Tell("message", "g/1");
            Assert.Equal(0, stage.Bridge.Polls);
            stage.Bridge.Tell("message", "@me/123");
            Assert.Equal(1, stage.Bridge.Polls);
            stage.Discord.LookForCall();
            Assert.Equal(1, stage.Bridge.Polls);
            await Task.Delay(1300);
            Assert.Equal(2, stage.Bridge.Polls);
            stage.Discord.ChecksSlowly = () => false;
        });

        [Fact]
        public void LeavesWithTheCallTheSessionAndTheSetting() => Run(async stage =>
        {
            stage.Bridge.Ring("123", "Sam");
            await Settle();
            stage.Bridge.Stop();
            await Settle();
            Assert.False(stage.Dialog.IsOpen);
            stage.Bridge.Ring("123", "Sam");
            await Settle();
            stage.Wanted = false;
            stage.Dialog.Check();
            Assert.False(stage.Dialog.IsOpen);
            stage.Wanted = true;
            stage.Dialog.Check();
            Assert.True(stage.Dialog.IsOpen);
            stage.Discord.Configure("second", false);
            Assert.False(stage.Dialog.IsOpen);
            Assert.Empty(stage.Bridge.Commands);
        });

        [Fact]
        public void WaitsWhileSomethingElseNeedsThePlayer() => Run(async stage =>
        {
            stage.CanShow = false;
            stage.Bridge.Ring("123", "Sam");
            await Settle();
            Assert.False(stage.Dialog.IsOpen);
            stage.CanShow = true;
            stage.Dialog.Check();
            Assert.True(stage.Dialog.IsOpen);
            stage.CanShow = false;
            stage.Dialog.Check();
            Assert.True(stage.Dialog.IsOpen);
        });

        [Fact]
        public void AFailureOffersTheChoiceAgain() => Run(async stage =>
        {
            stage.Bridge.Refuse = true;
            stage.Bridge.Ring("", "");
            await Settle();
            Assert.Equal(Words.Say("NagiCoreTextDiscordSettingLabel"), stage.Model.Title);
            Assert.Null(stage.Model.Face.AvatarUrl);
            stage.PassGuard();
            stage.Press(PadButton.A);
            await Settle();
            Assert.True(stage.Dialog.IsOpen);
            Assert.True(stage.Model.Ready);
            Assert.Equal(Words.Say("NagiCoreTextDiscordFailed"), stage.Model.Line);
            Assert.True(stage.Dialog.CanLeave);
            stage.Press(PadButton.B);
            Assert.False(stage.Dialog.IsOpen);
            stage.Now += IncomingCallDialog.ReplySettles;
            stage.Dialog.Check();
            Assert.False(stage.Dialog.IsOpen);
            stage.Bridge.Stop();
            await Settle();
            stage.Bridge.Ring("", "");
            await Settle();
            Assert.False(stage.Dialog.CanLeave);
            stage.PassGuard();
            stage.Press(PadButton.A);
            await Settle();
            stage.Bridge.Refuse = false;
            stage.Press(PadButton.A);
            await Settle();
            Assert.Equal(new[] { "voice.answer", "voice.answer", "voice.answer" }, stage.Bridge.Commands);
            Assert.False(stage.Dialog.IsOpen);
        });

        [Fact]
        public void AnswerWaitsForABusyBridgeAndStopsIfTheCallEnds() => Run(async stage =>
        {
            stage.Bridge.Busy = true;
            stage.Bridge.Ring("", "Sam");
            await Settle();
            stage.PassGuard();
            stage.Press(PadButton.A);
            Assert.Equal(Words.Say("NagiCoreTextDiscordConnecting"), stage.Model.Line);
            Assert.False(stage.Model.Ready);
            stage.Press(PadButton.B);
            Assert.True(stage.Dialog.IsOpen);
            // The bridge fills in the ID once its DM list has loaded.
            stage.Bridge.IncomingCallId = "123";
            stage.Bridge.Busy = false;
            await Task.Delay(200);
            Assert.Equal(new[] { "voice.answer" }, stage.Bridge.Commands);

            stage.Bridge.Stop();
            await Settle();
            stage.Bridge.Busy = true;
            stage.Bridge.Ring("123", "Sam");
            await Settle();
            stage.PassGuard();
            stage.Press(PadButton.A);
            stage.Bridge.Stop();
            stage.Bridge.Busy = false;
            await Task.Delay(200);
            Assert.Single(stage.Bridge.Commands);
            Assert.False(stage.Dialog.IsOpen);
        });

        [Fact]
        public void StayingInTheCurrentCallKeepsTheDialog() => Run(async stage =>
        {
            stage.Bridge.InVoice = true;
            stage.Consent = false;
            stage.Bridge.Ring("123", "Sam");
            await Settle();
            stage.PassGuard();
            stage.Press(PadButton.A);
            await Settle();
            Assert.Equal(new[] { "NagiCoreTextDiscordSwitch" }, stage.Questions);
            Assert.Empty(stage.Bridge.Commands);
            Assert.True(stage.Model.Ready);
            Assert.Equal(Words.Say("NagiCoreTextDiscordCalling"), stage.Model.Line);
        });

        [Fact]
        public void ClosingHandsBackTheElementThatHadTheFocus() => Run(async stage =>
        {
            Keyboard.Focus(stage.Under);
            Assert.True(stage.Under.IsKeyboardFocused);
            stage.Bridge.Ring("123", "Sam");
            await Settle();
            Assert.True(stage.Host.IsKeyboardFocused);
            stage.Bridge.Stop();
            await Settle();
            Assert.Same(stage.Under, stage.Returned);
        });

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ReducedMotionFadesWithoutRising(bool reduced)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var resources = Resources();
                using (var stage = new Stage())
                {
                    stage.Motion.Apply(new NagiSettings { Motion = reduced ? MotionStyle.Reduced : MotionStyle.Fluid });
                    stage.Window.Resources.MergedDictionaries.Add(resources);
                    stage.Host.ContentTemplate = (DataTemplate)resources["NagiIncomingCallTemplate"];
                    stage.Bridge.Ring("123", "Sam");
                    var faded = false;
                    var rose = false;
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    while (clock.ElapsedMilliseconds < 1000 && !(faded && rose))
                    {
                        await Task.Delay(5);
                        if (!stage.Dialog.IsOpen) continue;
                        var card = VisualTree.Named<Border>(stage.Host, IncomingCallDialog.CardName);
                        faded |= card.Opacity < 1;
                        rose |= card.RenderTransform.Value.OffsetY > 0;
                    }
                    Assert.True(stage.Dialog.IsOpen);
                    Assert.True(faded);
                    Assert.Equal(!reduced, rose);
                }
            });
        }

        [Fact]
        public void PerformanceModeReplacesGlassWithASolidSurface()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var resources = Resources();
                resources["NagiSurfaceBrush"] = Brushes.SlateGray;
                resources["NagiScrimSoftBrush"] = Brushes.Black;
                using (var stage = new Stage())
                {
                    stage.Window.Resources.MergedDictionaries.Add(resources);
                    ((Grid)stage.Window.Content).Children.Insert(0, new Grid { Name = "NagiBackdrop", Background = Brushes.Blue });
                    stage.Host.ContentTemplate = (DataTemplate)resources["NagiIncomingCallTemplate"];
                    var glass = new GlassSurfaces(stage.Window.Dispatcher, stage.Motion, null);
                    // Modal glass takes its picture from the surfaces already on the page.
                    ((Grid)stage.Window.Content).Children.Insert(1, new Border { Tag = GlassSurfaces.GlassTag, Width = 80, Height = 60 });
                    stage.Bridge.Ring("123", "Sam");
                    await Settle();
                    var card = VisualTree.Named<Border>(stage.Host, IncomingCallDialog.CardName);
                    Assert.IsType<DrawingBrush>(card.Background);
                    glass.Enabled = false;
                    Assert.IsNotType<DrawingBrush>(card.Background);
                }
            });
        }

        [Fact]
        public void ACallReplacesTheMessageDiscordSendsJustBeforeIt() => Run(async stage =>
        {
            var alerts = new List<string>();
            var calls = new List<string>();
            stage.Discord.CallGrace = TimeSpan.FromMilliseconds(300);
            stage.Discord.MessageAlert += alert => alerts.Add(alert.Key);
            stage.Discord.CallStarted += (key, sentAsMessage) => calls.Add(key + " " + sentAsMessage);

            stage.Bridge.Tell("message", "@me/123");
            stage.Bridge.Tell("message", "@me/456");
            stage.Bridge.Ring("123", "Sam");
            stage.Bridge.Tell("call", "@me/123");
            await Settle();
            Assert.Empty(alerts);
            Assert.True(stage.Dialog.IsOpen);
            // Declining before the wait is over must not bring the message back.
            stage.Bridge.Stop();
            await Task.Delay(500);
            Assert.Equal(new[] { "discord:@me/456" }, alerts);
            Assert.Equal(new[] { "@me/123 False" }, calls);

            stage.Bridge.Tell("message", "@me/123");
            stage.Bridge.Tell("videocall", "@me/123");
            stage.Bridge.Tell("call", null);
            Assert.Equal(new[] { "@me/123 False", "@me/123 True", " False" }, calls);
        });

        [Fact]
        public void AMessageDuringTheRingWaitsInTheUnreadBadge() => Run(async stage =>
        {
            var alerts = 0;
            stage.Discord.MessageAlert += alert => alerts++;
            stage.Bridge.Ring("123", "Sam");
            await Settle();
            stage.Bridge.Tell("message", "@me/123");
            Assert.Equal(0, alerts);
            stage.Bridge.Tell("message", "@me/456");
            Assert.Equal(1, alerts);
            stage.Bridge.Stop();
            await Settle();
            stage.Bridge.Tell("message", "@me/123");
            Assert.Equal(2, alerts);
        });

        [Fact]
        public void HintsOfferBOnlyAfterAFailure()
        {
            string Hints(HintPlace place) => string.Join("|", HintSets.For(place, ButtonStyle.Xbox).Select(h => h.Key + " " + h.Label));
            Assert.Equal("A Select", Hints(HintPlace.IncomingCall));
            Assert.Equal("A Select|B Not now", Hints(HintPlace.IncomingCallFailed));
        }

        [Fact]
        public void TemplateUsesNagiGlassAndShowsOneFocusedButton()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var resources = Resources();
                using (var stage = new Stage())
                {
                    stage.Window.Resources.MergedDictionaries.Add(resources);
                    stage.Host.ContentTemplate = (DataTemplate)resources["NagiIncomingCallTemplate"];
                    stage.Bridge.Ring("123", "Sam");
                    await Settle();
                    Assert.Single(VisualTree.Descendants(stage.Host).OfType<Border>(), b => Equals(b.Tag, GlassSurfaces.ModalTag) && b.Name == IncomingCallDialog.CardName);
                    var answer = VisualTree.Named<Button>(stage.Host, "NagiIncomingCallAnswer");
                    var decline = VisualTree.Named<Button>(stage.Host, "NagiIncomingCallDecline");
                    Assert.Equal(Visibility.Visible, ((Border)answer.Template.FindName("Ring", answer)).Visibility);
                    Assert.Equal(Visibility.Collapsed, ((Border)decline.Template.FindName("Ring", decline)).Visibility);
                    Assert.Equal(answer.ActualWidth, decline.ActualWidth, 1);
                    stage.PassGuard();
                    stage.Press(PadButton.Right);
                    Assert.Equal(Visibility.Collapsed, ((Border)answer.Template.FindName("Ring", answer)).Visibility);
                    Assert.Equal(Visibility.Visible, ((Border)decline.Template.FindName("Ring", decline)).Visibility);
                }
            });
        }

        internal static ResourceDictionary Resources()
        {
            var theme = ThemeXamlTests.ThemeFolder();
            var main = XDocument.Load(Path.Combine(theme, "Views", "Main.xaml")).Root;
            var constants = XDocument.Load(Path.Combine(theme, "Constants.xaml")).Root;
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var keys = new[]
            {
                "NagiGlassStyle", "NagiDialogGlassStyle", "NagiHintsPanel", "NagiHintTemplate", "NagiDialogButtonTemplate", "NagiDialogButtonStyle",
                "NagiPadDialogButtonStyle", "NagiQuickSurfaceBrush", "NagiQuickEdgeBrush", "NagiHeadingText", "NagiBodyText", "NagiTextHeading",
                "NagiTextBody", "NagiFriendFaceTemplate", "NagiCornerRadius", "NagiIncomingCallTemplate"
            };
            var dictionary = new XElement(main.Name, new XAttribute(XNamespace.Xmlns + "x", x),
                new XAttribute(XNamespace.Xmlns + "sys", main.GetNamespaceOfPrefix("sys").NamespaceName),
                main.Elements().Concat(constants.Elements()).Where(e => keys.Contains((string)e.Attribute(x + "Key"))));
            return (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
        }
    }
}
