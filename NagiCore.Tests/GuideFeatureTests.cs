using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using Xunit;
using static Nagi.Core.PadButton;

namespace Nagi.Core.Tests
{
    public class GuideFeatureTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "NagiGuide", Guid.NewGuid().ToString("N"));
        private readonly SettingsStore store;
        private readonly GuideEditor editor;

        public GuideFeatureTests()
        {
            Directory.CreateDirectory(folder);
            store = new SettingsStore(Path.Combine(folder, "profile.json"));
            store.Load();
            editor = new GuideEditor(store, "Player", null);
        }

        public void Dispose() => Directory.Delete(folder, true);

        private void Press(params PadButton[] keys)
        {
            foreach (var key in keys) editor.Press(key);
        }

        [Fact]
        public void GuideLeavesCleanlyAndWaitsForDiscardWhenEdited()
        {
            var exits = 0;
            Assert.False(editor.ConfirmGuideExit(() => exits++));
            Press(Down, A);
            var changed = editor.Shown.Encode();
            Assert.True(editor.ConfirmGuideExit(() => exits++));
            Press(A);
            Assert.Equal(0, exits);
            Assert.Equal(changed, editor.Shown.Encode());
            Assert.True(editor.ConfirmGuideExit(() => exits++));
            Press(Right, A);
            Assert.True(editor.Closed);
            Assert.Equal(1, exits);
            Assert.NotEqual(changed, new GuideDraft(store).Layout.Encode());
        }

        [Fact]
        public void MovingAndResizingNeverMoveSessionAndUndoIsExact()
        {
            var original = editor.Shown.Encode();
            Press(A, X, Y);
            Assert.Equal(original, editor.Shown.Encode());
            Press(Down, Down, A, Y);
            var resized = editor.Shown;
            Assert.True(resized.Cards[2].Enabled);
            Assert.Equal(GuideSize.Large, resized.Cards[2].Size);
            Press(X, Up, Up);
            Assert.Equal(GuideSection.Achievements, editor.Shown.Cards[1].Id);
            Press(B);
            Assert.Equal(resized.Encode(), editor.Shown.Encode());
            Press(X, Down, A);
            Assert.Equal(GuideSection.Achievements, editor.Shown.Cards[3].Id);
            Press(B, A);
            Assert.False(editor.Closed);
            Press(B, Right, A);
            Assert.True(editor.Closed);
            Assert.Equal(original, new GuideDraft(store).Layout.Encode());
        }

        [Fact]
        public void ReplacingCustomKeepsFocusOnTheMovedSection()
        {
            Press(Down, A, RB, Up, Up, Up, A, LB);
            Press(Down, X, Down, A);
            Assert.True(editor.Confirming);
            Press(Right, A);
            Assert.Equal(GuideSection.Audio, editor.Shown.Cards[2].Id);
            Assert.True(editor.Shown.Cards[2].Enabled);
            Press(A);
            Assert.False(editor.Shown.Cards[2].Enabled);
        }

        [Fact]
        public void PreviewCancelAndSavePreserveTheDisabledSwitch()
        {
            Press(RB, Down, Down);
            Assert.Equal(5, editor.Shown.Cards.Count(c => c.Enabled));
            Assert.Equal(GuidePreset.Compact, store.Current.GuidePreset);
            Press(B);
            Assert.Equal(2, editor.Shown.Cards.Count(c => c.Enabled));
            Press(Down, Down, A, Down, Down, Left, Down, Right, Right, Right);
            Assert.True(editor.Shown.Left);
            Assert.Equal(40, editor.Shown.Width);
            Press(X, Down, Left, Left, Left, Left, Left, Left);
            Assert.Equal(35, editor.Shown.Width);
            Assert.Equal(60, editor.Shown.Opacity);
            Press(Down, A);
            Assert.True(editor.Closed);
            store.Load();
            Assert.False(store.Current.InGameGuide);
            Assert.Equal(editor.Shown.Encode(), new GuideDraft(store).Layout.Encode());
        }

        [Theory]
        [InlineData(PauseState.None, "Playing")]
        [InlineData(PauseState.Muted, "Muted")]
        [InlineData(PauseState.Paused, "Paused")]
        public void UnknownElapsedTimeAndMissingArtworkKeepTheSessionReadable(PauseState state, string status)
        {
            var panel = new GuidePanel(GuideLayout.Template(GuidePreset.Compact), "P", false, null);
            panel.Session("Title", QuickMenuText.RunningStatus(state, null), null);
            Assert.Equal("Title", panel.Rows[0].Label);
            Assert.Equal(status, panel.Rows[0].Detail);
            Assert.Null(panel.Rows[0].Picture);
            Assert.Equal("resume", panel.Rows[1].Id);
            Assert.True(panel.Rows[1].Primary);
        }

        [Theory]
        [InlineData(25, true)]
        [InlineData(30, true)]
        [InlineData(35, false)]
        [InlineData(40, false)]
        public void NarrowGuideStacksLongValuesAndKeepsOneVisibleSelection(int width, bool stacked)
        {
            var layout = new GuideLayout(GuideLayout.Template(GuidePreset.Expanded).Cards, width: width, opacity: 60);
            var panel = GuidePanel.Example(layout, "Player", GuideSection.Discord, false, null, null);

            Assert.Equal(0.6, panel.Shade);
            Assert.Equal(System.Windows.Visibility.Collapsed, panel.HintVisibility);
            Assert.Equal("Discord", panel.Rows.Single(row => row.Selected).Id);
            Assert.False(panel.Rows.Single(row => row.Primary).Selected);
            foreach (var id in new[] { "Discord", "media", "Achievements", "Performance" })
                Assert.Equal(stacked, panel.Rows.Single(row => row.Id == id).StackValue);
            Assert.Equal(0.68, panel.Rows.Single(row => row.Id == "volume").Fill);
        }

        [Fact]
        public void PreviewHasNoCommandsAndHonorsHiddenHints()
        {
            var panel = GuidePanel.Example(GuideLayout.Template(GuidePreset.Expanded), "P", GuideSection.Discord, false, null, null);
            Assert.Empty(panel.Hints);
            Assert.Equal("Discord", panel.Rows.Single(r => r.Selected).Id);
            Assert.All(panel.Rows, r =>
            {
                Assert.Null(r.Click);
                Assert.Null(r.Previous);
                Assert.Null(r.Next);
            });
        }

        private GuideTarget Target() => new GuideTarget
        {
            Profile = store.FilePath, Game = Guid.NewGuid(), Elapsed = TimeSpan.FromMinutes(10),
            Window = new IntPtr(91), ProcessId = 43, InputIsolated = true, Borderless = true
        };

        private void Configure(params GuideSection[] sections)
        {
            var layout = new GuideLayout(sections.Select(id => new GuideCard(id, true, GuideSize.Medium)));
            store.Update(s => { s.GuidePreset = GuidePreset.Custom; s.CustomGuide = layout.Encode(); s.ShowDiscord = true; });
        }

        [Fact]
        public void UnavailableSourcesAndStoppedSamplingCannotAffectTheNextVisit()
        {
            Configure(GuideSection.Discord, GuideSection.Achievements, GuideSection.Performance,
                GuideSection.Messages, GuideSection.Captures);
            var target = Target();
            int reads = 0;
            target.FrameMilliseconds = () => { reads++; return 20; };
            GuidePanel panel = null;
            var visit = new GuideVisit(target, "Title", "Player", null, store, null, null, null, null,
                p => panel = p, () => true, () => { }, () => target, 1080);
            visit.Tick();
            Assert.Equal(new[] { "game", "resume", "home", "Performance" }, panel.Rows.Select(r => r.Id));
            Assert.Null(panel.Rows[0].Picture);
            Assert.Contains("50", panel.Rows.Last().Value);
            visit.Dispose();
            visit.Tick();
            Assert.Equal(1, reads);
        }

        [Fact]
        public void HomeIsAnExplicitDestinationAndBackStillResumes()
        {
            Configure(GuideSection.Session);
            var target = Target();
            foreach (var key in new[] { B, Guide, A })
            {
                int returns = 0;
                using (var visit = new GuideVisit(target, "Title", "Player", null, store, null, null, null, null,
                    p => { }, () => true, () => returns++, () => target, 1080))
                {
                    visit.Tick();
                    visit.Input(Right, false);
                    visit.Input(key, false);
                    Assert.Equal(1, returns);
                    Assert.Equal(key == A, visit.GoingHome);
                }
            }
        }

        private Capture MakeCapture(string name)
        {
            var path = Path.Combine(folder, name);
            File.WriteAllText(path, "capture");
            return new Capture(path, CaptureKind.Screenshot, DateTime.Now);
        }

        private static ImageSource Tile()
        {
            var tile = new DrawingImage();
            tile.Freeze();
            return tile;
        }

        [Fact]
        public async Task ReopeningGuideShowsTheCachedTileOnTheFirstFrameWithoutReloading()
        {
            Configure(GuideSection.Captures);
            var target = Target();
            var shot = MakeCapture("shot.png");
            var now = DateTime.UtcNow;
            int reads = 0, decodes = 0;
            using (var cache = new GuideCaptures(target.Game, store.FilePath, 0,
                () => { reads++; return new[] { shot }; }, () => now,
                c => { decodes++; return Task.FromResult(Tile()); }))
            {
                await cache.Refresh();
                var tile = cache.Thumbnail;
                Assert.NotNull(tile);
                for (var i = 0; i < 3; i++)
                {
                    GuidePanel panel = null;
                    using (var visit = new GuideVisit(target, "Title", "Player", null, store, null, null, null, null,
                        p => panel = p, () => true, () => { }, () => target, 1080, cache))
                    {
                        visit.Tick();
                        Assert.Same(tile, Assert.Single(panel.Sections).Badge);
                    }
                }
                Assert.Equal(1, reads);
                now = now.AddSeconds(4);
                await cache.Refresh();
                Assert.Equal(2, reads);
                Assert.Equal(1, decodes);
                File.AppendAllText(shot.Path, "replaced");
                now = now.AddSeconds(4);
                await cache.Refresh();
                Assert.Equal(2, decodes);
                Assert.NotSame(tile, cache.Thumbnail);
            }
        }

        [Fact]
        public async Task CaptureRefreshKeepsTheOldTileUntilTheNewOneIsReadyAndDropsDeletedFiles()
        {
            Configure(GuideSection.Captures);
            var target = Target();
            var old = MakeCapture("old.png");
            var recent = MakeCapture("recent.png");
            var shots = new[] { old };
            var now = DateTime.UtcNow;
            var ready = new TaskCompletionSource<ImageSource>();
            GuidePanel panel = null;
            using (var cache = new GuideCaptures(target.Game, store.FilePath, 0, () => shots, () => now,
                c => c == recent ? ready.Task : Task.FromResult(Tile())))
            using (var visit = new GuideVisit(target, "Title", "Player", null, store, null, null, null, null,
                p => panel = p, () => true, () => { }, () => target, 1080, cache))
            {
                await cache.Refresh();
                shots = new[] { recent, old };
                now = now.AddSeconds(4);
                var pending = cache.Refresh();
                visit.Tick();
                Assert.Same(pending, cache.Refresh());
                Assert.Same(old, cache.Latest);
                Assert.Same(cache.Thumbnail, Assert.Single(panel.Sections).Badge);
                var tile = Tile();
                ready.SetResult(tile);
                await pending;
                visit.Tick();
                Assert.Same(tile, Assert.Single(panel.Sections).Badge);
                Assert.True(panel.Resume.Selected);
                File.Delete(recent.Path);
                now = now.AddSeconds(4);
                await cache.Refresh();
                Assert.Same(old, cache.Latest);
                File.Delete(old.Path);
                now = now.AddSeconds(4);
                await cache.Refresh();
                visit.Tick();
                Assert.Empty(panel.Sections);
                Assert.Null(cache.Thumbnail);
            }
        }

        [Fact]
        public async Task AClosedCaptureSessionCannotPublishAnotherAccountsThumbnail()
        {
            var target = Target();
            var shot = MakeCapture("late.png");
            var decoding = new TaskCompletionSource<bool>();
            var result = new TaskCompletionSource<ImageSource>();
            var cache = new GuideCaptures(target.Game, store.FilePath, 42, () => new[] { shot },
                decode: c => { decoding.SetResult(true); return result.Task; });
            Assert.False(cache.Matches(Guid.NewGuid(), store.FilePath, 42));
            Assert.False(cache.Matches(target.Game, "other", 42));
            Assert.False(cache.Matches(target.Game, store.FilePath, 0));
            Assert.False(cache.Matches(target.Game, store.FilePath, 43));
            var pending = cache.Refresh();
            await decoding.Task;
            cache.Dispose();
            result.SetResult(Tile());
            await pending;
            Assert.False(cache.Matches(target.Game, store.FilePath, 42));
            Assert.Null(cache.Latest);
            Assert.Null(cache.Thumbnail);
        }

        [Fact]
        public async Task PreloadedGoalAndIconAreAvailableOnTheFirstFrameOfEveryVisit()
        {
            Configure(GuideSection.Achievements);
            var target = Target();
            var item = new Trophy { Name = "Summit", Icon = "summit.png" };
            var data = new TrophySet(target.Game, "Title", new[] { item });
            Assert.True(new GuideGoals(store.FilePath, target.Game).Toggle(data, item));
            var reads = 0;
            var decodes = 0;
            using (var cache = new GuideAchievements(target.Game, store.FilePath, id => { reads++; return Task.FromResult(data); },
                decode: path => { decodes++; var icon = new DrawingImage(); icon.Freeze(); return icon; }))
            {
                await cache.Refresh();
                Assert.NotNull(cache.Icon);
                for (var i = 0; i < 3; i++)
                {
                    GuidePanel panel = null;
                    using (var visit = new GuideVisit(target, "Title", "Player", null, store, null, cache, null, null,
                        p => panel = p, () => true, () => { }, () => target, 1080))
                    {
                        visit.Tick();
                        var row = Assert.Single(panel.Sections);
                        Assert.Equal("Summit", row.Detail);
                        Assert.Same(cache.Icon, row.Badge);
                        Assert.Equal("0 / 1", row.Value);
                    }
                }
                Assert.Equal(1, reads);
                Assert.Equal(1, decodes);
                Assert.False(cache.Matches(Guid.NewGuid(), store.FilePath));
                Assert.False(cache.Matches(target.Game, "another.json"));
            }
        }

        [Fact]
        public async Task GuideKeepsTheOldProgressDuringRefreshThenClearsAnUnlockedGoal()
        {
            var id = Guid.NewGuid();
            var locked = new Trophy { Name = "Summit" };
            var first = new TrophySet(id, "Title", new[] { locked });
            var updated = new TrophySet(id, "Title", new[] { new Trophy { Name = "Summit", Unlocked = true } });
            var now = DateTime.UtcNow;
            var result = new TaskCompletionSource<TrophySet>();
            var reads = 0;
            using (var cache = new GuideAchievements(id, store.FilePath,
                game => ++reads == 1 ? Task.FromResult(first) : result.Task, () => now))
            {
                await cache.Refresh();
                Assert.True(cache.Toggle(locked));
                now = now.AddSeconds(11);
                var refresh = cache.Refresh();
                Assert.Same(refresh, cache.Refresh());
                Assert.Same(first, cache.Set);
                Assert.Same(locked, cache.Goal);
                result.SetResult(updated);
                await refresh;
                Assert.Equal(2, reads);
                Assert.Same(updated, cache.Set);
                Assert.Null(cache.Goal);
                Assert.Null(new GuideGoals(store.FilePath, id).Current(first));
            }
        }

        [Fact]
        public async Task GuideShowsCompletedPreloadWithoutWaitingForTheNextMediaTick()
        {
            Configure(GuideSection.Achievements);
            var target = Target();
            var result = new TaskCompletionSource<TrophySet>();
            GuidePanel panel = null;
            using (var cache = new GuideAchievements(target.Game, store.FilePath, id => result.Task))
            using (var visit = new GuideVisit(target, "Title", "Player", null, store, null, cache, null, null,
                p => panel = p, () => true, () => { }, () => target, 1080))
            {
                var pending = cache.Refresh();
                visit.Tick();
                Assert.Empty(panel.Sections);
                result.SetResult(new TrophySet(target.Game, "Title", new[] { new Trophy { Name = "Goal" } }));
                await pending;
                visit.Tick();
                Assert.Equal("Achievements", Assert.Single(panel.Sections).Id);
                Assert.True(panel.Resume.Selected);
                visit.Input(Down, false);
                visit.Input(A, false);
                visit.Input(A, false);
                Assert.Equal("Goal", cache.Goal.Name);
                visit.Input(B, false);
                Assert.Equal("Goal", Assert.Single(panel.Sections).Detail);
            }
        }

        [Fact]
        public async Task LateAchievementReadCannotRestoreAClosedSession()
        {
            var id = Guid.NewGuid();
            var ready = new TaskCompletionSource<bool>();
            var result = new TaskCompletionSource<TrophySet>();
            var cache = new GuideAchievements(id, store.FilePath, game =>
            {
                ready.SetResult(true);
                return result.Task;
            });
            var load = cache.Refresh();
            await ready.Task;
            cache.Dispose();
            result.SetResult(new TrophySet(id, "Title", new[] { new Trophy { Name = "Summit" } }));
            await load;
            Assert.False(cache.Matches(id, store.FilePath));
            Assert.Null(cache.Set);
        }

        [Fact]
        public void SessionPillsShareOneRowAndRememberTheLastColumn()
        {
            Configure(GuideSection.Performance);
            var target = Target();
            target.FrameMilliseconds = () => 20;
            GuidePanel panel = null;
            using (var visit = new GuideVisit(target, "Title", "Player", null, store, null, null, null, null,
                p => panel = p, () => true, () => { }, () => target, 1080))
            {
                visit.Tick();
                Assert.True(panel.Resume.Selected);
                Assert.Equal("Performance", panel.Sections.Single().Id);
                visit.Input(Down, false);
                Assert.True(panel.Sections.Single().Selected);
                visit.Input(Up, false);
                Assert.True(panel.Resume.Selected);
                visit.Input(Right, false);
                Assert.True(panel.Home.Selected);
                visit.Input(Down, false);
                Assert.True(panel.Sections.Single().Selected);
                visit.Input(Up, false);
                Assert.True(panel.Home.Selected);
                visit.Input(Left, false);
                Assert.True(panel.Resume.Selected);
                Assert.Single(panel.Rows, r => r.Selected);
            }
        }

        [Fact]
        public void LiveGuideShowsPlayingAndCanReturnWithoutAPause()
        {
            Configure(GuideSection.Session);
            var target = Target();
            target.Live = true;
            target.InputIsolated = false;
            GuidePanel panel = null;
            int returns = 0;
            using (var visit = new GuideVisit(target, "Title", "Player", null, store, null, null, null, null,
                p => panel = p, () => true, () => returns++, () => target, 1080))
            {
                visit.Tick();
                Assert.Equal(QuickMenuText.RunningStatus(PauseState.None, target.Elapsed), panel.Game.Detail);
                Assert.True(panel.Resume.Selected);
                visit.Input(Right, false);
                visit.Input(A, false);
                Assert.True(visit.GoingHome);
                Assert.Equal(1, returns);
            }
        }

        [Fact]
        public void OldPauseExceptionsAreDroppedOnTheNextSave()
        {
            var path = Path.Combine(folder, "old.json");
            File.WriteAllText(path, "{\"PauseOnGuide\":true,\"GuidePauseExceptions\":\"" + Guid.NewGuid().ToString("N") + "\"}");
            var old = new SettingsStore(path);
            Assert.True(old.Current.PauseOnGuide);
            old.Update(s => s.Corners = 12);
            Assert.DoesNotContain("GuidePauseExceptions", File.ReadAllText(path));
        }

        [Fact]
        public void VoiceNeverJoinsAndRequiresConfirmationWithCancelFirst()
        {
            Configure(GuideSection.Discord);
            var fake = new DiscordTests.FakeBridge
            {
                InVoice = true, Voice = new { ChannelText = "Lobby", ChannelPath = "/channels/1/2" }
            };
            var discord = new DiscordScreen(new DiscordAccess(true, false, fake), (p, c, text) => null, (q, a) => false);
            discord.Configure("test", true);
            var target = Target();
            GuidePanel panel = null;
            using (var visit = new GuideVisit(target, "Title", "Player", null, store, null, null, discord, null,
                p => panel = p, () => true, () => { }, () => target, 1080))
            {
                visit.Tick();
                Assert.Contains(panel.Rows, r => r.Id == "Discord");
                visit.Input(Down, false);
                visit.Input(Left, false);
                visit.Input(A, false);
                Assert.Equal("cancel", panel.Rows.Single(r => r.Selected).Id);
                Assert.Null(panel.Game);
                Assert.Equal(new[] { "cancel", "leave" }, panel.Sections.Select(r => r.Id));
                visit.Input(B, false);
                Assert.Equal("Discord", panel.Rows.Single(r => r.Selected).Id);
                Assert.DoesNotContain(fake.Commands, c => c.StartsWith("voice."));
                fake.Refuse = true;
                visit.Input(Right, false);
                visit.Input(A, false);
                Assert.Equal("voice.mute:on", fake.Commands.Last());
                Assert.Equal(Words.Say("NagiCoreTextDiscordFailed"), discord.VoiceNotice);
                store.Update(s => s.ShowDiscord = false);
                visit.Input(Up, false);
                Assert.DoesNotContain(panel.Rows, r => r.Id == "Discord");
            }
            discord.Configure(null, false);
        }

        [Fact]
        public void MessagesRequireVisibleFriendsAndTheSameOnlineAccount()
        {
            Assert.True(GuideVisit.CanReadMessages(true, true, 1, 1));
            Assert.False(GuideVisit.CanReadMessages(true, true, 0, 0));
            Assert.False(GuideVisit.CanReadMessages(true, true, 1, 2));
            Assert.False(GuideVisit.CanReadMessages(false, true, 1, 1));
            Assert.False(GuideVisit.CanReadMessages(true, false, 1, 1));
        }

        [Fact]
        public void TransportCannotReachAReplacementPlayerOrClosedVisit()
        {
            var session = new object();
            var track = new MediaTrack { Session = session };
            Assert.Null(GuidePanel.AvailableTrack(track));
            Assert.Null(GuidePanel.AvailableTrack(null));
            track.Title = "Example";
            Assert.Same(track, GuidePanel.AvailableTrack(track));
            Assert.True(WindowsMediaSession.CanControl(session, track, () => true));
            Assert.False(WindowsMediaSession.CanControl(null, track, () => true));
            Assert.False(WindowsMediaSession.CanControl(new object(), track, () => true));
            Assert.False(WindowsMediaSession.CanControl(session, track, () => false));
            Assert.Equal(Transport.Previous, GuideVisit.Command(0));
            Assert.Equal(Transport.Toggle, GuideVisit.Command(1));
            Assert.Equal(Transport.Next, GuideVisit.Command(2));
        }

        [Fact]
        public void ApplyingAndResettingLayoutsRequiresConfirmation()
        {
            Press(LB, Down);
            Assert.Equal(4, editor.Shown.Cards.Count(c => c.Enabled));
            Press(A, Down, Down, Down, Down, Down, Down, Down);
            Press(A, B);
            Assert.Equal(4, editor.Shown.Cards.Count(c => c.Enabled));
            Press(A, Right, A);
            Assert.Equal(2, editor.Shown.Cards.Count(c => c.Enabled));
            Press(RB, Down, A, LB);
            Assert.False(editor.Shown.Cards[1].Enabled);
            Press(Down, Up, A);
            Assert.False(editor.Shown.Cards[1].Enabled);
        }

        [Fact]
        public void IdenticalSettingsStillCloseTheOldProfileDraft()
        {
            int switched = 0;
            store.ProfileChanging += () => switched++;
            store.SwitchTo(Path.Combine(folder, "two.json"));
            Assert.Equal(1, switched);
            Press(Down, A, Down, Down, Down, Down, Down, Down, A);
            Assert.False(editor.Closed);
            Assert.Equal(GuidePreset.Compact, store.Current.GuidePreset);
        }

        [Fact]
        public void NoDataProducesNoReadingsAndStaleFramesExpire()
        {
            var metrics = new GuideMetrics();
            metrics.Update(null, null, null, null);
            Assert.Empty(metrics.SystemReadings);
            Assert.Null(metrics.Fps);
            metrics.Update(42, 6.5, 75, 20);
            Assert.Equal(50, metrics.Fps);
            metrics.Update(null, null, null, 10);
            Assert.Equal(100, metrics.Fps);
            Assert.Equal(2, metrics.Graph.Count);
            for (int i = 0; i < 3; i++) metrics.Update(30, null, null, null);
            Assert.Null(metrics.Fps);
            Assert.Null(metrics.Graph);
            Assert.DoesNotContain("GPU", metrics.SystemReadings);
        }

        [Fact]
        public void GoalsArePrivateToGameAndProfileAndRemovedOnUnlock()
        {
            var id = Guid.NewGuid();
            var visible = new Trophy { ProviderId = "summit", Name = "Goal" };
            var hidden = new Trophy { Name = "Secret", Hidden = true };
            var set = new TrophySet(id, "Game", new[] { visible, hidden });
            var goals = new GuideGoals(store.FilePath, id);
            Assert.False(goals.Toggle(set, hidden));
            Assert.True(goals.Toggle(set, visible));
            visible.Name = "Sommet";
            Assert.Same(visible, new GuideGoals(store.FilePath, id).Current(set));
            Assert.Null(new GuideGoals(store.FilePath, Guid.NewGuid()).Current(set));
            Assert.Null(new GuideGoals(Path.Combine(folder, "other.json"), id).Current(set));
            visible.Unlocked = true;
            Assert.Null(goals.Current(set));
            Assert.False(goals.Toggle(set, visible));
            visible.Unlocked = false;
            Assert.Null(new GuideGoals(store.FilePath, id).Current(set));
        }

        [Fact]
        public void FailedVolumeWritesNeverUnmuteOrPretendToSucceed()
        {
            var sound = new QuickSound();
            sound.Show(new AudioState { Id = "a", Volume = 100 }, new[] { new AudioOutput("a", "A") });
            Assert.False(QuickVolume.Adjust(sound, 1, _ => throw new Exception(), _ => throw new Exception()));
            sound.Show(new AudioState { Id = "a", Volume = 0, Muted = true }, new[] { new AudioOutput("b", "B") });
            Assert.Null(QuickVolume.Output(sound, 1));
            Assert.True(QuickVolume.Adjust(sound, 1, _ => false, _ => throw new Exception()));
            Assert.True(sound.Muted);
            Assert.Equal(0, sound.Volume);
            sound.Show(null, null);
            Assert.False(QuickVolume.Adjust(sound, 1, _ => throw new Exception(), _ => throw new Exception()));
        }
    }
}
