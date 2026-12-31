using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class ProfileTests : IDisposable
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 3, 18, 0, 0);

        private readonly string folder = Path.Combine(Path.GetTempPath(), "NagiProfileTests", Guid.NewGuid().ToString("N"));
        private readonly List<string> errors = new List<string>();

        public void Dispose()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [Fact]
        public void PersonalListsRoundTripAndStaySeparate()
        {
            var store = NewStore();
            var one = new ProfileRecord { Id = Guid.NewGuid(), Name = "One" };
            var two = new ProfileRecord { Id = Guid.NewGuid(), Name = "Two" };
            store.Profiles.AddRange(new[] { one, two });
            store.SignedInId = one.Id;
            var game = Guid.NewGuid();
            var list = Guid.NewGuid();
            Assert.True(PersonalGames.Edit(store, one, data =>
            {
                Assert.True(data.ToggleFavorite(game));
                data.Lists.Add(new GameCollection { Id = list, Name = "Weekend", Icon = 123, Members = new List<Guid> { game, game } });
            }));
            Assert.Equal(game, Assert.Single(one.Favorites));
            var loaded = NewStore();
            loaded.Load(Now);
            var saved = loaded.Find(one.Id).Personal;
            Assert.Equal(game, Assert.Single(saved.Members(Guid.Empty)));
            Assert.Equal(game, Assert.Single(saved.Members(list)));
            Assert.Equal(14, saved.Lists[0].Icon);
            Assert.Empty(loaded.Find(two.Id).Personal.Lists);
            foreach (var name in new[] { "  ", " weekEND ", "Favorites", " favoris ", "favoritos", "Favoriten", "Избранное", "收藏夹" })
                Assert.False(saved.Valid(name, Guid.Empty));
            Assert.True(saved.Valid("Pinned", Guid.Empty));
            Assert.True(saved.Valid("Weekend", list));
            Assert.DoesNotContain("Pins", File.ReadAllText(store.FilePath));
            store.SignedInId = two.Id;
            Assert.False(PersonalGames.Edit(store, one, d => d.ToggleFavorite(game)));
            Assert.Empty(two.Favorites);
        }

        [Fact]
        public void ReservedNamesAreCheckedWhenEditingButSurviveLoadingAndRename()
        {
            var store = NewStore();
            var owner = store.Add("Player", AvatarChoice.Color(0), Now);
            var labels = Words.InEveryLanguage("NagiCoreTextFavorites").ToList();
            Assert.Equal(7, labels.Count);
            foreach (var label in labels)
                Assert.False(owner.Personal.Valid(" " + label.ToUpperInvariant() + " ", Guid.Empty));

            var game = Guid.NewGuid();
            var manual = new GameCollection { Id = Guid.NewGuid(), Name = "Favoriten", Members = { game } };
            var smart = new GameCollection { Id = Guid.NewGuid(), Name = "Favoritos", Smart = SmartDefinition.Template(1) };
            owner.Personal.Lists.AddRange(new[] { manual, smart, new GameCollection { Id = Guid.NewGuid(), Name = " favoriten " } });
            Assert.True(store.Save());
            Assert.Equal(ProfilesLoad.Loaded, store.Load(Now));
            var data = store.Find(owner.Id).Personal;
            Assert.Equal(2, data.Lists.Count);
            Assert.True(data.Valid("Weekend", manual.Id));
            data.Lists[0].Name = "Weekend";
            Assert.True(store.Save());
            Assert.Equal(ProfilesLoad.Loaded, store.Load(Now));
            data = store.Find(owner.Id).Personal;
            Assert.Equal(game, Assert.Single(data.Members(manual.Id)));
            Assert.Equal("Weekend", data.Lists[0].Name);
            Assert.Equal(smart.Id, data.Lists[1].Id);
            Assert.NotNull(data.Lists[1].Definition);
        }

        [Fact]
        public void EarlierPinsJoinTheEndOfFavoritesOnce()
        {
            var store = NewStore();
            Directory.CreateDirectory(folder);
            Guid b = Guid.NewGuid(), c = Guid.NewGuid(), a = Guid.NewGuid();
            File.WriteAllText(store.FilePath, "{\"Profiles\":[{\"Id\":\"" + Guid.NewGuid() + "\",\"Name\":\"Player\",\"Favorites\":[\"" + b +
                "\"],\"Personal\":{\"Pins\":[\"" + c + "\",\"" + b + "\",\"" + a + "\"],\"Lists\":[]}}]}");
            store.Load(Now);
            var owner = Assert.Single(store.Profiles);
            Assert.Equal(new[] { b, c, a }, owner.Favorites);
            Assert.Equal(new[] { c, b, a }, owner.Personal.TakeLegacyPins());
            Assert.Empty(owner.Personal.TakeLegacyPins());
            Assert.True(store.Save());
            var again = NewStore();
            again.Load(Now);
            Assert.Equal(new[] { b, c, a }, Assert.Single(again.Profiles).Favorites);
            Assert.Empty(again.Profiles[0].Personal.TakeLegacyPins());
        }

        [Fact]
        public void FavoritesOrderFollowsPlayniteFlags()
        {
            Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid(), d = Guid.NewGuid();
            Assert.Equal(new[] { c, a, d }, ProfileFavorites.Reconcile(new[] { c, b, a }, new[] { a, d, c, d }));
            Assert.Equal(new[] { b, a }, ProfileFavorites.Reconcile(new Guid[0], new[] { b, a }));
            Assert.Empty(ProfileFavorites.Reconcile(new[] { a }, new Guid[0]));
        }

        [Fact]
        public void LegacyProfileAndFailedWritesPreserveOwnership()
        {
            var store = NewStore();
            Directory.CreateDirectory(folder);
            File.WriteAllText(store.FilePath, "{\"Profiles\":[{\"Id\":\"" + Guid.NewGuid() + "\",\"Name\":\"Player\"}]}");
            store.Load(Now);
            var owner = Assert.Single(store.Profiles);
            store.SignedInId = owner.Id;
            Assert.Empty(owner.Favorites);
            File.Delete(store.FilePath);
            Directory.CreateDirectory(store.FilePath);
            Assert.Empty(owner.Personal.RecapDismissals);
            Assert.False(PersonalGames.Edit(store, owner, d => d.RecapDismissals[Guid.NewGuid().ToString()] = Now.Ticks));
            Assert.Empty(owner.Personal.RecapDismissals);
            Assert.False(PersonalGames.Edit(store, owner, d => d.ToggleFavorite(Guid.NewGuid())));
            Assert.Empty(owner.Favorites);
        }

        [Fact]
        public void RecapDismissalSurvivesCollectionEditsAndRestartForOneProfileOnly()
        {
            var store = NewStore();
            var game = Guid.NewGuid();
            var at = DateTime.UtcNow.AddDays(-45);
            var one = new ProfileRecord { Id = Guid.NewGuid(), Name = "One" };
            var two = new ProfileRecord { Id = Guid.NewGuid(), Name = "Two" };
            store.Profiles.AddRange(new[] { one, two });
            store.SignedInId = one.Id;
            Assert.True(PersonalGames.Edit(store, one, d => d.RecapDismissals[game.ToString()] = at.Ticks));
            Assert.True(PersonalGames.Edit(store, one, d => d.ToggleFavorite(game)));
            var loaded = NewStore();
            Assert.Equal(ProfilesLoad.Loaded, loaded.Load(Now));
            var data = loaded.SignedIn.Personal;
            Assert.True(data.Dismissed(game, at));
            Assert.True(data.Dismissed(game, at.AddDays(-1)));
            Assert.False(data.Dismissed(game, at.AddDays(1)));
            Assert.False(data.Dismissed(Guid.NewGuid(), at));
            Assert.False(loaded.Find(two.Id).Personal.Dismissed(game, at));
        }

        private ProfileStore NewStore() => new ProfileStore(folder, (message, error) => errors.Add(message));

        [Theory]
        [InlineData("", "Type a name")]
        [InlineData("   ", "Type a name")]
        [InlineData("A name far longer than twenty", "Up to 20 characters")]
        [InlineData("keven", "Keven is already a profile")]
        [InlineData("  KEVEN ", "Keven is already a profile")]
        [InlineData("Kev  en", null)]
        [InlineData("keven  gauthier", "Keven Gauthier is already a profile")]
        [InlineData("Mia", null)]
        [InlineData("  Mia  ", null)]
        public void NamesAreShortAndUnique(string typed, string problem)
        {
            Assert.Equal(problem, ProfileRules.NameProblem(typed, new[] { "Keven", "Keven Gauthier" }));
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void SetupStartsAtFiveMinutesAndKeepsTheChosenDelay(bool additional, bool turnOff)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var current = new SettingsStore(Path.Combine(folder, "current.json"));
                var target = additional ? new SettingsStore(Path.Combine(folder, "new.json")) : current;
                var wizard = new WizardPreferences(new LiveState(), current, draft =>
                    additional ? target.SaveNewProfile(draft) : target.SaveFirstRunPreferences(draft));
                var host = new ContentControl { Name = "NagiWizardPreferencesHost" };
                var window = new Window { Content = host, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                try
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    wizard.Attach(window);
                    Assert.True(wizard.Open(additional ? new ProfileDraft().Settings : null));
                    WizardPreferencesModel Page() => Assert.IsType<WizardPreferencesModel>(host.Content);
                    SettingRow Delay() => Page().Rows.Single(row => row.LabelKey == "NagiCoreTextIdleScreenAfter");
                    Assert.Equal("5 minutes", Delay().ValueText);
                    if (turnOff) Delay().PreviousValue.Execute(null);
                    Page().Finish.Execute(null);
                    Page().Back.Execute(null);
                    Assert.Equal(turnOff ? "Off" : "5 minutes", Delay().ValueText);
                    Assert.Equal(IdleDelay.Off, current.Current.IdleScreenAfter);
                    for (var page = 0; page < 4; page++) Page().Finish.Execute(null);
                    Assert.False(wizard.IsOpen);
                    target.Load();
                    Assert.Equal(turnOff ? IdleDelay.Off : IdleDelay.FiveMinutes, target.Current.IdleScreenAfter);
                    if (additional) Assert.Equal(IdleDelay.Off, current.Current.IdleScreenAfter);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void WizardChangesArtStyleThroughTheFirstSettingsRow()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var store = new SettingsStore(Path.Combine(folder, "settings.json"));
                var draft = new NagiSettings();
                NagiSettings saved = null;
                var wizard = new WizardPreferences(new LiveState(), store, settings =>
                {
                    saved = settings;
                    return true;
                });
                var host = new ContentControl { Name = "NagiWizardPreferencesHost", Focusable = true };
                var window = new Window { Content = host, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                try
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    wizard.Attach(window);
                    Assert.True(wizard.Open(draft));
                    var model = Assert.IsType<WizardPreferencesModel>(host.Content);
                    var art = model.Rows[0];
                    Assert.True(art.IsFocused);
                    Assert.Equal("Framed", art.ValueText);

                    art.NextValue.Execute(null);
                    Assert.True(draft.FullScreenGameArt);
                    Assert.False(draft.HideGameArt);
                    Assert.True(art.IsFocused);
                    Assert.Equal("Full screen", art.ValueText);

                    wizard.Hide();
                    Assert.True(wizard.Open(draft));
                    Assert.Equal("Full screen", art.ValueText);
                    model = Assert.IsType<WizardPreferencesModel>(host.Content);
                    var motion = model.Rows[1];
                    var initial = motion.ValueText;
                    motion.NextValue.Execute(null);
                    Assert.NotEqual(initial, motion.ValueText);
                    motion.PreviousValue.Execute(null);
                    Assert.Equal(initial, motion.ValueText);
                    Assert.True(motion.IsFocused);
                    for (var step = 1; step <= 8; step++)
                        Assert.Equal(Enumerable.Range(1, 8).Select(i => i == step), WizardSteps.At(step));

                    var expected = new[]
                    {
                        "GameArt Motion PerformanceMode IdleScreenAfter",
                        "HomeLayout DefaultShelf CoverSize SectionLabels AutoplayTrailerPreviews",
                        "HubShow HubStartup InGameGuide",
                        "ShowButtonHint ButtonStyle InterfaceSounds StartUpSound GameMusic"
                    };
                    for (var page = 0; page < 4; page++)
                    {
                        model = Assert.IsType<WizardPreferencesModel>(host.Content);
                        Assert.Equal(expected[page].Split(' ').Select(key => "NagiCoreText" + key), model.Rows.Select(r => r.LabelKey));
                        Assert.Equal(Words.Say(WizardPreferencesModel.Titles[page]), model.Title);
                        Assert.True(model.WizardSteps[4 + page]);
                        foreach (var row in model.Rows)
                            wizard.Handle(new NagiInput(PadButton.Down, NagiAction.MoveDown, InputKind.Press, InputSource.Controller));
                        Assert.True(model.FinishFocused);
                        void Press(PadButton button) =>
                            wizard.Handle(new NagiInput(button, ButtonGrammar.ActionFor(button), InputKind.Press, InputSource.Controller));
                        Press(PadButton.Left);
                        Assert.True(model.BackFocused);
                        Assert.False(model.FinishFocused);
                        Assert.Equal("NagiCoreTextSelect", wizard.HintAction);
                        Assert.Equal(new[] { "A Select", "B Back" }, HintSets.For(HintPlace.WizardPreferences, ButtonStyle.Xbox, false,
                            wizard.HintAction).Select(h => h.Key + " " + h.Label));
                        if (page == 1)
                        {
                            Press(PadButton.A);
                            Assert.True(Assert.IsType<WizardPreferencesModel>(host.Content).WizardSteps[4]);
                            Assert.Null(saved);
                            Press(PadButton.A);
                            model = Assert.IsType<WizardPreferencesModel>(host.Content);
                            foreach (var row in model.Rows) Press(PadButton.Down);
                            Press(PadButton.Left);
                        }
                        Press(PadButton.Right);
                        Assert.True(model.FinishFocused);
                        Assert.False(model.BackFocused);
                        Assert.Equal(page == 3 ? "NagiCoreTextFinishSetup" : "NagiCoreTextNext", wizard.HintAction);
                        Assert.Equal(new[] { "A", "B" }, HintSets.For(HintPlace.WizardPreferences, ButtonStyle.Xbox, false,
                            wizard.HintAction).Select(h => h.Key));
                        wizard.Handle(new NagiInput(PadButton.A, NagiAction.Confirm, InputKind.Press, InputSource.Controller));
                        if (page == 0)
                        {
                            wizard.Handle(new NagiInput(PadButton.B, NagiAction.Back, InputKind.Press, InputSource.Controller));
                            var previous = Assert.IsType<WizardPreferencesModel>(host.Content);
                            Assert.True(previous.FinishFocused);
                            previous.Finish.Execute(null);
                        }
                    }
                    Assert.Same(draft, saved);
                }
                finally { window.Close(); }
            });
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void FirstProfileStartsInPerformanceModeOnALowEndPc(bool lowEnd, bool performance)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var store = new SettingsStore(Path.Combine(folder, "settings.json"));
                NagiSettings saved = null;
                var wizard = new WizardPreferences(new LiveState(), store, settings =>
                {
                    saved = settings;
                    return true;
                }, () => lowEnd);
                var host = new ContentControl { Name = "NagiWizardPreferencesHost", Focusable = true };
                var window = new Window { Content = host, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                try
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    wizard.Attach(window);

                    var preview = wizard.FirstLook();
                    Assert.Equal(performance, preview.PerformanceMode);
                    Assert.False(store.Current.PerformanceMode);
                    wizard.Preview += look => preview = look;
                    Assert.True(wizard.Open());
                    Assert.IsType<WizardPreferencesModel>(host.Content).Rows[0].NextValue.Execute(null);
                    wizard.Hide();
                    Assert.True(store.SaveAppearance("nord", "file:lake.png"));
                    Assert.True(wizard.Open());
                    var model = Assert.IsType<WizardPreferencesModel>(host.Content);
                    Assert.Equal(lowEnd, model.Note != null);
                    model.Rows[2].Pick.Execute(null);
                    Assert.Null(model.Note);
                    Assert.Equal(!performance, preview.PerformanceMode);
                    Assert.False(store.Current.PerformanceMode);
                    model.Rows[2].Pick.Execute(null);
                    Assert.Equal(performance, preview.PerformanceMode);
                    for (var page = 0; page < 4; page++)
                        Assert.IsType<WizardPreferencesModel>(host.Content).Finish.Execute(null);
                    Assert.Equal(performance, saved.PerformanceMode);
                    Assert.True(saved.FullScreenGameArt);
                    Assert.Equal("file:lake.png", saved.Wallpaper);

                    // Another profile's draft is its own: the PC check never changes it.
                    store.Current.Accent = "red";
                    store.Current.Corners = 0;
                    var other = new NagiSettings { ShowButtonHints = false };
                    Assert.True(wizard.Open(other));
                    Assert.False(preview.PerformanceMode);
                    Assert.True(preview.ShowButtonHints);
                    Assert.Equal(other.Accent, preview.Accent);
                    Assert.Equal(other.Corners, preview.Corners);
                    Assert.Null(Assert.IsType<WizardPreferencesModel>(host.Content).Note);
                    Assert.False(other.PerformanceMode);
                    Assert.IsType<WizardPreferencesModel>(host.Content).Rows[0].NextValue.Execute(null);
                    wizard.Hide();
                    Assert.True(wizard.Open(new NagiSettings()));
                    Assert.Equal("Framed", Assert.IsType<WizardPreferencesModel>(host.Content).Rows[0].ValueText);
                    Assert.False(store.Current.FullScreenGameArt);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void SetupDrawsTheLayoutAndOffersOnlyShownStartSections()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var store = new SettingsStore(Path.Combine(folder, "settings.json"));
                var draft = new ProfileDraft().Settings;
                var wizard = new WizardPreferences(new LiveState(), store, settings => true,
                    missingSections: () => new[] { NagiScreen.Trophies });
                var host = new ContentControl { Name = "NagiWizardPreferencesHost", Focusable = true };
                var window = new Window { Content = host, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                try
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    wizard.Attach(window);
                    Assert.True(wizard.Open(draft));
                    WizardPreferencesModel Page() => Assert.IsType<WizardPreferencesModel>(host.Content);
                    Assert.All(Page().Rows, row => Assert.Null(row.Diagram));
                    Page().Finish.Execute(null);

                    var layout = Page().Rows[0];
                    Assert.Equal("BottomShelf", layout.Diagram);
                    layout.NextValue.Execute(null);
                    Assert.Equal(HomeLayout.TopShelf, draft.HomeLayout);
                    Assert.Equal("TopShelf", layout.Diagram);
                    Assert.All(Page().Rows.Skip(1), row => Assert.Null(row.Diagram));
                    Page().Finish.Execute(null);

                    var show = Page().Rows[0];
                    var start = Page().Rows[1];
                    IEnumerable<HubStart> Offered() => start.Options.Select(o => (HubStart)o.Value);
                    Assert.True(show.IsOn);
                    Assert.Contains(HubStart.Hub, Offered());
                    Assert.DoesNotContain(HubStart.Trophies, Offered());
                    Assert.Contains(HubStart.Last, Offered());
                    Assert.Equal(HubStart.Hub, draft.StartupSection);
                    Assert.Equal("Hub", start.ValueText);

                    wizard.Handle(new NagiInput(PadButton.A, NagiAction.Confirm, InputKind.Press, InputSource.Controller));
                    Assert.False(draft.ShowHubSection);
                    Assert.DoesNotContain(HubStart.Hub, Offered());
                    Assert.Equal("Home", start.ValueText);

                    show.Pick.Execute(null);
                    Assert.True(draft.ShowHubSection);
                    Assert.Contains(HubStart.Hub, Offered());
                    Assert.Equal("Hub", start.ValueText);
                    start.NextValue.Execute(null);
                    Assert.Equal(HubStart.Library, draft.StartupSection);

                    show.Pick.Execute(null);
                    Assert.False(draft.ShowHubSection);
                    Assert.Equal("Library", start.ValueText);

                    var guide = Page().Rows[2];
                    Assert.False(guide.IsOn);
                    guide.Pick.Execute(null);
                    Assert.True(draft.InGameGuide);
                    Assert.True(draft.PauseOnGuide);
                }
                finally { window.Close(); }
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SetupSavesTheHomeHubGuideAndMusicChoices(bool additional)
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var current = new SettingsStore(Path.Combine(folder, "current.json"));
                var target = additional ? new SettingsStore(Path.Combine(folder, "new.json")) : current;
                var wizard = new WizardPreferences(new LiveState(), current, draft =>
                    additional ? target.SaveNewProfile(draft) : target.SaveFirstRunPreferences(draft));
                var host = new ContentControl { Name = "NagiWizardPreferencesHost", Focusable = true };
                var window = new Window { Content = host, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                try
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    wizard.Attach(window);
                    Assert.True(wizard.Open(additional ? new ProfileDraft().Settings : null));
                    WizardPreferencesModel Page() => Assert.IsType<WizardPreferencesModel>(host.Content);
                    SettingRow Row(string key) => Page().Rows.Single(row => row.LabelKey == key);
                    Page().Finish.Execute(null);
                    Row("NagiCoreTextHomeLayout").NextValue.Execute(null);
                    Row("NagiCoreTextHomeLayout").NextValue.Execute(null);
                    Page().Finish.Execute(null);
                    Row("NagiCoreTextHubStartup").NextValue.Execute(null);
                    Row("NagiCoreTextHubShow").Pick.Execute(null);
                    Row("NagiCoreTextInGameGuide").Pick.Execute(null);
                    Page().Finish.Execute(null);
                    Row("NagiCoreTextGameMusic").Pick.Execute(null);

                    // A setting changed elsewhere while setup is open survives first launch's save.
                    if (!additional) Assert.True(current.SaveAppearance("nord", "file:lake.png"));
                    Page().Finish.Execute(null);
                    Assert.False(wizard.IsOpen);

                    target.Load();
                    Assert.Equal(HomeLayout.VerticalGrid, target.Current.HomeLayout);
                    Assert.False(target.Current.ShowHubSection);
                    Assert.Equal(HubStart.Library, target.Current.StartupSection);
                    Assert.True(target.Current.InGameGuide);
                    Assert.False(target.Current.GameMusic);
                    if (!additional) Assert.Equal("file:lake.png", target.Current.Wallpaper);
                }
                finally { window.Close(); }
            });
        }

        [Theory]
        [InlineData(2, false, false)]
        [InlineData(1, false, true)]
        [InlineData(0, false, true)]
        [InlineData(2, true, true)]
        public void LowEndPcDrawsWithoutFullAcceleration(int tier, bool software, bool lowEnd)
        {
            Assert.Equal(lowEnd, LowEndPc.Detected(tier, software));
        }

        [Theory]
        [InlineData(new long[] { 512L << 20 }, true)]                 // integrated graphics only
        [InlineData(new long[] { 16L << 30 }, false)]                 // a discrete GPU
        [InlineData(new long[] { 512L << 20, 8L << 30 }, false)]      // a hybrid laptop counts as capable
        [InlineData(new long[] { 2L << 30 }, false)]                  // exactly 2 GB is enough
        public void LowEndPcHasNoAdapterWithTwoGigabytesOfItsOwnMemory(long[] memory, bool lowEnd)
        {
            Assert.Equal(lowEnd, LowEndPc.Detected(2, false, memory));
        }

        [Fact]
        public void UnreadableVideoMemoryLeavesTheDecisionToAcceleration()
        {
            Assert.False(LowEndPc.Detected(2, false, null));
            Assert.True(LowEndPc.Detected(0, false, null));
        }

        [Fact]
        public void VideoMemoryIsReadInEveryFormDriversWriteIt()
        {
            Assert.Equal(16L << 30, LowEndPc.MemorySize(16L << 30));
            Assert.Equal(3L << 30, LowEndPc.MemorySize(unchecked((int)(3L << 30))));
            Assert.Equal(512L << 20, LowEndPc.MemorySize(BitConverter.GetBytes((uint)(512 << 20))));
            Assert.Equal(8L << 30, LowEndPc.MemorySize(BitConverter.GetBytes(8L << 30)));
            Assert.Null(LowEndPc.MemorySize(null));
            Assert.Null(LowEndPc.MemorySize("x"));
        }

        [Fact]
        public void SteamAvatarStaysWithItsProfileAndRequiresTheSameLinkedAccount()
        {
            const ulong steamId = 76561198000000000UL;
            const string avatarUrl = "https://avatars.steamstatic.com/0123456789abcdef0123456789abcdef01234567_full.jpg";
            var store = NewStore();
            var first = store.Add("Ari", AvatarChoice.Color(0), Now);
            var second = store.Add("Mia", AvatarChoice.Color(1), Now);
            first.SteamAvatarAccount = steamId;
            first.SteamAvatarUrl = avatarUrl;
            store.SignedInId = second.Id;
            Assert.True(store.Save());

            var reloaded = NewStore();
            Assert.Equal(ProfilesLoad.Loaded, reloaded.Load(Now));
            Assert.Equal(second.Id, reloaded.SignedInId);
            var inactive = reloaded.Find(first.Id);
            Assert.Equal(avatarUrl, inactive.SteamAvatarFor(steamId, true));
            Assert.Null(inactive.SteamAvatarFor(steamId, false));
            Assert.Null(inactive.SteamAvatarFor(0, true));
            Assert.Null(inactive.SteamAvatarFor(steamId + 1, true));
            Assert.Null(reloaded.SignedIn.SteamAvatarFor(steamId, true));
            Assert.Equal(AvatarChoice.Color(0).ToString(), inactive.Avatar);
        }

        [Fact]
        public void AtMostEightProfiles()
        {
            Assert.True(ProfileRules.CanAdd(7));
            Assert.False(ProfileRules.CanAdd(8));
        }

        [Fact]
        public void DirectEditorOpensTheSignedInNameAndBackClosesIt()
        {
            var store = NewStore();
            store.Load(Now);
            store.Add("Ari", AvatarChoice.Color(0), Now);
            store.SignedInId = store.Add("Mia", AvatarChoice.Color(2), Now).Id;
            Assert.True(store.Save());

            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var keeper = new ProfileKeeper(null, folder, Path.Combine(folder, "settings.json"));
                    keeper.Begin();
                    var screen = new ProfilesScreen(null, new LiveState(), new MotionPublisher(new ResourceDictionary()), keeper);
                    var host = new ContentControl { Name = ProfilesScreen.HostName };
                    var window = new Window { Content = host, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                    window.Show();
                    Assert.True(screen.Attach(window));
                    var model = (ProfilesModel)host.Content;
                    screen.OpenEditor();
                    Assert.True(screen.IsOpen);
                    Assert.Equal(ProfileStep.Name, model.Step);
                    Assert.Equal("Mia", model.NameField.Label);
                    Assert.True(model.NameField.IsFocused);

                    var closed = false;
                    screen.Closed += () => closed = true;
                    screen.Handle(new NagiInput(PadButton.B, NagiAction.Back, InputKind.Press, InputSource.Controller));
                    Assert.True(closed);
                    Assert.False(screen.IsOpen);
                    window.Close();
                }
                catch (Exception e) { failure = e; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(failure);
        }

        [Fact]
        public void DeleteShortcutConfirmsOnlyForAnotherProfile()
        {
            var store = NewStore();
            var ari = store.Add("Ari", AvatarChoice.Color(0), Now);
            var mia = store.Add("Mia", AvatarChoice.Color(2), Now);
            store.SignedInId = ari.Id;
            Assert.True(store.Save());

            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                    var keeper = new ProfileKeeper(null, folder, Path.Combine(folder, "settings.json"));
                    keeper.Begin();
                    var loaded = new List<Guid>();
                    var screen = new ProfilesScreen(null, new LiveState(), new MotionPublisher(new ResourceDictionary()), keeper)
                    {
                        LoadBackdrop = id =>
                        {
                            loaded.Add(id);
                            return Task.FromResult<ProfileBackdropScene>(null);
                        }
                    };
                    var host = new ContentControl { Name = ProfilesScreen.HostName };
                    var window = new Window { Content = host, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                    window.Show();
                    try
                    {
                        Assert.True(screen.Attach(window));
                        var model = (ProfilesModel)host.Content;
                        void Press(PadButton button, InputSource source = InputSource.Controller) =>
                            screen.Handle(new NagiInput(button, ButtonGrammar.ActionFor(button), InputKind.Press, source));

                        screen.OpenForSwitch();
                        Press(PadButton.B);
                        screen.Close();
                        Assert.True(screen.IsOpen);
                        Assert.Equal(ProfileStep.Picker, model.Step);
                        Assert.Equal(ari.Id, Assert.Single(model.Tiles, tile => tile.IsFocused).Profile.Id);

                        Press(PadButton.X);
                        Assert.Equal(HintPlace.ProfileName, screen.HintPlace);
                        Press(PadButton.Y);
                        Assert.False(model.Confirming);
                        Press(PadButton.B);

                        Press(PadButton.Right);
                        Press(PadButton.X);
                        Assert.Equal(HintPlace.ProfileNameWithDelete, screen.HintPlace);
                        Press(PadButton.A);
                        Assert.Equal(ProfileStep.Avatar, model.Step);
                        Press(PadButton.B);
                        Press(PadButton.Y);
                        Assert.True(model.Confirming);
                        Assert.Equal(Visibility.Collapsed, model.NameVisibility);
                        WaitFor(() => loaded.Contains(mia.Id));
                        Assert.Contains("Mia", model.ConfirmTitle);
                        Assert.True(model.Cancel.IsFocused);
                        Press(PadButton.A);
                        Assert.False(model.Confirming);
                        Assert.Equal(Visibility.Visible, model.NameVisibility);
                        Assert.Equal(ProfileStep.Name, model.Step);
                        Assert.NotNull(keeper.Store.Find(mia.Id));

                        Press(ButtonGrammar.FromKey(System.Windows.Input.Key.F, System.Windows.Input.ModifierKeys.None), InputSource.Keyboard);
                        Assert.True(model.Cancel.IsFocused);
                        Press(PadButton.Right);
                        Press(PadButton.A);
                        Assert.Equal(ProfileStep.Picker, model.Step);
                        Assert.Equal(ari.Id, Assert.Single(model.Tiles, tile => tile.IsFocused).Profile.Id);
                        Assert.Null(keeper.Store.Find(mia.Id));

                        var previews = new List<NagiSettings>();
                        screen.PreviewAdditional = previews.Add;
                        Press(PadButton.Right);
                        Press(PadButton.A);
                        Assert.Equal(ProfileStep.Name, model.Step);
                        Assert.Equal("", Assert.Single(previews).Wallpaper);
                        Press(PadButton.B);
                        Assert.Equal(ProfileStep.Picker, model.Step);
                        Assert.Null(previews.Last());
                        Assert.Equal(ari.Id, keeper.Store.SignedInId);
                        Assert.Single(keeper.Store.Profiles);
                    }
                    finally { window.Close(); }
                }
                catch (Exception e) { failure = e; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(failure);
        }

        [Fact]
        public void AvatarPageButtonsAreReachableFromTheLastRow()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var keeper = new ProfileKeeper(null, folder, Path.Combine(folder, "settings.json"));
                keeper.Begin();
                Directory.CreateDirectory(keeper.Store.AvatarsFolder);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(8, 8, 96, 96, PixelFormats.Gray8, null, new byte[64], 8)));
                var picture = Path.Combine(keeper.Store.AvatarsFolder, "0.png");
                using (var stream = File.Create(picture)) encoder.Save(stream);
                for (var i = 1; i < 12; i++)
                    File.Copy(picture, Path.Combine(keeper.Store.AvatarsFolder, i + ".png"));
                var screen = new ProfilesScreen(null, new LiveState(), new MotionPublisher(new ResourceDictionary()), keeper);
                var host = new ContentControl { Name = ProfilesScreen.HostName };
                var window = new Window { Content = host, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                try
                {
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    Assert.True(screen.Attach(window));
                    Assert.True(screen.OpenFirstSetup());
                    var model = (ProfilesModel)host.Content;
                    void Press(PadButton button) =>
                        screen.Handle(new NagiInput(button, ButtonGrammar.ActionFor(button), InputKind.Press, InputSource.Controller));
                    Press(PadButton.A);
                    var first = model.AvatarPageLabel;
                    Assert.NotNull(first);
                    for (var i = 0; i < 3; i++) Press(PadButton.Down);
                    Assert.True(model.PreviousAvatars.IsFocused);
                    Press(PadButton.Right);
                    Assert.True(model.NextAvatars.IsFocused);
                    Press(PadButton.A);
                    Assert.NotEqual(first, model.AvatarPageLabel);
                    Assert.True(model.Avatars[0].IsFocused);
                    Press(PadButton.Down);
                    Press(PadButton.A);
                    Assert.Equal(first, model.AvatarPageLabel);
                    Press(PadButton.B);
                    Assert.Equal(ProfileStep.Name, model.Step);
                }
                finally { window.Close(); }
            });
        }

        [Fact]
        public void ControllerCanReachImportAndSaveAnInitial()
        {
            var settings = Path.Combine(folder, "settings.json");
            var keeper = new ProfileKeeper(null, folder, settings);
            keeper.Begin();
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var screen = new ProfilesScreen(null, new LiveState(), new MotionPublisher(new ResourceDictionary()), keeper);
                    var host = new ContentControl { Name = ProfilesScreen.HostName };
                    var window = new Window { Content = host, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                    window.Show();
                    try
                    {
                        Assert.True(screen.Attach(window));
                        Assert.True(screen.OpenFirstSetup());
                        var model = (ProfilesModel)host.Content;
                        screen.Handle(new NagiInput(PadButton.A, NagiAction.Confirm, InputKind.Press, InputSource.Controller));
                        Assert.Equal(ProfileStep.Avatar, model.Step);
                        Assert.Equal(AvatarChoice.Colors, model.Avatars.Count);
                        Assert.True(model.Avatars[0].IsFocused);

                        screen.Handle(new NagiInput(PadButton.Up, NagiAction.MoveUp, InputKind.Press, InputSource.Controller));
                        Assert.True(model.ImportPicture.IsFocused);
                        screen.Handle(new NagiInput(PadButton.Down, NagiAction.MoveDown, InputKind.Press, InputSource.Controller));
                        screen.Handle(new NagiInput(PadButton.Down, NagiAction.MoveDown, InputKind.Press, InputSource.Controller));
                        var chosen = model.Avatars[ProfilesScreen.AvatarColumns];
                        Assert.True(chosen.IsFocused);
                        Assert.False(model.ImportPicture.IsFocused);

                        screen.Handle(new NagiInput(PadButton.A, NagiAction.Confirm, InputKind.Press, InputSource.Controller));
                        var reloaded = NewStore();
                        Assert.Equal(ProfilesLoad.Loaded, reloaded.Load(Now));
                        Assert.Equal(chosen.Choice.ToString(), reloaded.SignedIn.Avatar);
                        Assert.True(reloaded.SignedIn.NeedsAppearanceSetup);
                    }
                    finally { window.Close(); }
                }
                catch (Exception e) { failure = e; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(failure);
        }

        [Fact]
        public void PickerKeepsTheLatestBackgroundWhenAnEarlierWallpaperFinishesLate()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                    var first = new ContentControl { Name = "NagiProfileBackdropA", Opacity = 0 };
                    var second = new ContentControl { Name = "NagiProfileBackdropB", Opacity = 0 };
                    var grid = new Grid { Name = "NagiProfilesLook" };
                    grid.Children.Add(first);
                    grid.Children.Add(second);
                    var label = new TextBlock();
                    label.SetResourceReference(TextBlock.ForegroundProperty, "NagiInkBrush");
                    grid.Children.Add(label);
                    var host = new ContentControl { Content = grid };
                    host.Resources["NagiInkBrush"] = Brushes.Black;
                    host.Resources["NagiQuickSurfaceBrush"] = new SolidColorBrush(Colors.Black) { Opacity = 0.06 };
                    host.Resources["NagiProfileShadeFadeShape"] = new LinearGradientBrush(Colors.Transparent, Colors.Black, 90);
                    host.ApplyTemplate();
                    host.Measure(new Size(800, 450));
                    host.Arrange(new Rect(0, 0, 800, 450));
                    var resources = new ResourceDictionary();
                    var motion = new MotionPublisher(resources);
                    motion.Apply(new NagiSettings { Motion = MotionStyle.Snappy });
                    var oldId = Guid.NewGuid();
                    var newId = Guid.NewGuid();
                    var oldLoad = new TaskCompletionSource<ProfileBackdropScene>();
                    var newLoad = new TaskCompletionSource<ProfileBackdropScene>();
                    var loadStarted = new List<Guid>();
                    var preview = new ProfileBackdropPreview(host, motion, id =>
                    {
                        loadStarted.Add(id);
                        return id == oldId ? oldLoad.Task : newLoad.Task;
                    });
                    var oldScene = new ProfileBackdropScene(Palette.Parse("old",
                        "{\"Colors\":{\"Background\":\"#ABCDEF\",\"Ink\":\"#101010\"}}", null), null, WallpaperVeil.Normal);
                    var newScene = new ProfileBackdropScene(Palette.Parse("new",
                        "{\"Colors\":{\"Background\":\"#123456\",\"Ink\":\"#FFFFFF\"}}", null), null, WallpaperVeil.Normal, "#FF9900");

                    preview.Select(oldId);
                    WaitFor(() => loadStarted.Contains(oldId));
                    preview.Select(newId);
                    WaitFor(() => loadStarted.Contains(newId));
                    newLoad.SetResult(newScene);
                    WaitFor(() => first.Content == newScene);
                    oldLoad.SetResult(oldScene);
                    WaitFor(() => first.Opacity == 1 && ((SolidColorBrush)label.Foreground).Color.R == 255);
                    Assert.Same(newScene, first.Content);
                    Assert.Null(second.Content);
                    var accent = ((SolidColorBrush)grid.Resources["NagiAccentBrush"]).Color;
                    Assert.Equal(new byte[] { 255, 153, 0 }, new[] { accent.R, accent.G, accent.B });
                    Assert.Same(Brushes.Black, host.Resources["NagiInkBrush"]);
                    var shade = ((GradientBrush)newScene.Shade).GradientStops[1].Color;
                    Assert.Equal(new byte[] { 255, 0x12, 0x34, 0x56 }, new[] { shade.A, shade.R, shade.G, shade.B });
                    var quickSurface = (SolidColorBrush)grid.Resources["NagiQuickSurfaceBrush"];
                    Assert.Equal(0.06, quickSurface.Opacity);
                    Assert.Equal(255, quickSurface.Color.R);

                    var frozenInk = ((SolidColorBrush)grid.Resources["NagiInkBrush"]).CloneCurrentValue();
                    frozenInk.Freeze();
                    grid.Resources["NagiInkBrush"] = frozenInk;
                    motion.Apply(new NagiSettings { Motion = MotionStyle.Calm });
                    preview.Select(oldId);
                    WaitFor(() => second.Content == oldScene && second.Opacity > 0.2);
                    Assert.InRange(((SolidColorBrush)label.Foreground).Color.R, (byte)17, (byte)254);
                    WaitFor(() => second.Content == oldScene && first.Content == null &&
                        ((SolidColorBrush)label.Foreground).Color.R == 16);
                    var ink = ((SolidColorBrush)label.Foreground).Color;
                    Assert.Equal(new byte[] { 16, 16, 16 }, new[] { ink.R, ink.G, ink.B });
                    var oldShade = ((GradientBrush)oldScene.Shade).GradientStops[1].Color;
                    Assert.Equal(new byte[] { 0xAB, 0xCD, 0xEF }, new[] { oldShade.R, oldShade.G, oldShade.B });
                    Assert.NotSame(frozenInk, grid.Resources["NagiInkBrush"]);
                    Assert.Equal(255, frozenInk.Color.R);
                    Assert.Null(first.Content);
                    preview.Reset();
                    Assert.Null(second.Content);
                    Assert.Equal(0, second.Opacity);
                    Assert.Equal(Colors.Black, ((SolidColorBrush)label.Foreground).Color);
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(failure);
        }

        private static void WaitFor(Func<bool> ready)
        {
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (!ready() && DateTime.UtcNow < deadline)
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(5);
            }
            Assert.True(ready());
        }

        [Fact]
        public void GamerpicsComeFromTheLocalSeleneTheme()
        {
            Assert.Empty(AvatarArt.Gamerpics(folder));
            var installed = Path.Combine(folder, "Themes", "Fullscreen", "Selene_a98e0027-fa6a-4f5e-a087-bad8d69f2443", "Avatars");
            Directory.CreateDirectory(installed);
            foreach (var name in new[] { "00001-00002.jpg", "00001-00001.jpg", "local.gif", "local.png" })
                File.WriteAllText(Path.Combine(installed, name), "");
            Assert.Equal(new[] { "00001-00001.jpg", "00001-00002.jpg" },
                AvatarArt.Gamerpics(folder).Select(Path.GetFileName));
        }

        [Fact]
        public void ImportedAvatarSurvivesRemovalOfTheSourceAndInvalidImagesAreRejected()
        {
            Directory.CreateDirectory(folder);
            var source = Path.Combine(folder, "photo.png");
            var avatars = NewStore().AvatarsFolder;
            File.WriteAllText(source, "This is not an image.");
            Assert.Null(AvatarArt.Import(source, avatars));
            Assert.False(Directory.Exists(avatars));

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(40, 80, 96, 96, PixelFormats.Gray8, null, new byte[40 * 80], 40)));
            using (var file = File.Create(source))
                encoder.Save(file);
            var choice = AvatarArt.Import(source, avatars);
            Assert.True(choice.HasValue);
            File.Delete(source);
            var result = new ProfileKeeper(null, folder, null).ViewOf("Mia", choice.Value).Picture as BitmapSource;
            Assert.NotNull(result);
            Assert.Equal(result.PixelWidth, result.PixelHeight);
        }

        [Fact]
        public void TheSignedInAndTheLastProfileStay()
        {
            var keven = Guid.NewGuid();
            var mia = Guid.NewGuid();

            Assert.True(ProfileRules.CanRemove(mia, keven, 2));
            Assert.False(ProfileRules.CanRemove(keven, keven, 2));
            Assert.False(ProfileRules.CanRemove(mia, Guid.Empty, 1));
        }

        [Fact]
        public void FirstNameIsCutToTwentyCharacters()
        {
            Assert.Equal("Keven", ProfileRules.FirstName(" Keven "));
            Assert.Equal("Player", ProfileRules.FirstName(""));
            Assert.Equal("Someone With A Very", ProfileRules.FirstName("Someone With A Very Long Display Name"));
        }

        [Theory]
        [InlineData("color:3", 3, null)]
        [InlineData("color:12", 7, null)]
        [InlineData("picture:mia.png", 0, "mia.png")]
        [InlineData("picture:", 0, null)]
        [InlineData(null, 0, null)]
        [InlineData("nonsense", 0, null)]
        public void AvatarsParse(string text, int color, string picture)
        {
            var avatar = AvatarChoice.Parse(text);

            Assert.Equal(color, avatar.ColorIndex);
            Assert.Equal(picture, avatar.Picture);
        }

        [Fact]
        public void LastPlayedLine()
        {
            Assert.Equal("Hades II · 2 h ago", ProfileText.LastPlayed("Hades II", Now.AddHours(-2), Now));
            Assert.Equal("Stardew Valley · yesterday", ProfileText.LastPlayed("Stardew Valley", Now.AddDays(-1), Now));
            Assert.Equal("Not played yet", ProfileText.LastPlayed(null, Now, Now));
            Assert.Equal("Not played yet", ProfileText.LastPlayed("Hades II", null, Now));
        }

        [Theory]
        [InlineData(ButtonStyle.Xbox, "A", "B", "X", "Y")]
        [InlineData(ButtonStyle.PlayStation, "✕", "◯", "▢", "△")]
        public void ProfileHints(ButtonStyle style, string a, string b, string x, string y)
        {
            string Read(HintPlace place) => string.Join(" · ", HintSets.For(place, style).Select(h => h.Key + " " + h.Label));

            Assert.Equal(a + " Sign in · " + x + " Edit", Read(HintPlace.WhoIsPlaying));
            Assert.Equal(a + " Add profile", Read(HintPlace.WhoIsPlayingAdd));
            Assert.Equal(a + " Select · " + b + " Back", Read(HintPlace.ProfileName));
            Assert.Equal(a + " Select · " + y + " Remove · " + b + " Back", Read(HintPlace.ProfileNameWithDelete));
            Assert.Equal(a + " Select · " + b + " Back", Read(HintPlace.ProfileAvatar));
            Assert.Equal(a + " Switch profile · " + b + " Close", Read(HintPlace.QuickMenuProfile));
        }

        [Fact]
        public void OnlyDifferingFavoriteFlagsFlip()
        {
            var hollow = Guid.NewGuid();
            var zelda = Guid.NewGuid();
            var hades = Guid.NewGuid();
            var flags = new Dictionary<Guid, bool> { [hollow] = true, [zelda] = false, [hades] = true };

            var flip = ProfileFavorites.ToFlip(flags, new HashSet<Guid> { hollow, zelda, Guid.NewGuid() });

            Assert.Equal(new[] { zelda, hades }, flip);
        }

        [Fact]
        public void NagisOwnWritesAreNotFollowed()
        {
            var hollow = Guid.NewGuid();
            var favorites = new List<Guid> { hollow };

            Assert.False(ProfileFavorites.Follow(favorites, hollow, true));
            Assert.True(ProfileFavorites.Follow(favorites, hollow, false));
            Assert.True(ProfileFavorites.Follow(favorites, Guid.NewGuid(), true));
        }

        [Fact]
        public void MissingFileMeansNoProfiles()
        {
            var store = NewStore();

            Assert.Equal(ProfilesLoad.Missing, store.Load(Now));
            Assert.Empty(store.Profiles);
        }

        [Fact]
        public void ProfilesRoundTrip()
        {
            var store = NewStore();
            store.Load(Now);
            var game = Guid.NewGuid();
            var keven = store.Add("Keven", AvatarChoice.Color(0), Now);
            keven.Favorites.Add(game);
            keven.LastGameId = game;
            keven.LastPlayedAt = Now.AddHours(-2);
            var mia = store.Add("Mia", AvatarChoice.OfPicture(@"C:\x\mia.png"), Now);
            store.SignedInId = mia.Id;
            Assert.True(store.Save());

            var again = NewStore();
            Assert.Equal(ProfilesLoad.Loaded, again.Load(Now));
            Assert.Equal(new[] { "Keven", "Mia" }, again.Profiles.Select(p => p.Name));
            Assert.Equal(mia.Id, again.SignedInId);
            Assert.Equal(new[] { game }, again.Profiles[0].Favorites);
            Assert.Equal(game, again.Profiles[0].LastGameId);
            Assert.Equal(Now.AddHours(-2), again.Profiles[0].LastPlayedAt);
            Assert.Equal("picture:mia.png", again.Profiles[1].Avatar);
            Assert.Empty(errors);
        }

        [Fact]
        public void DamagedFileIsSetAside()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, ProfileStore.FileName), "{ not json");
            var store = NewStore();

            Assert.Equal(ProfilesLoad.Damaged, store.Load(Now));
            Assert.Empty(store.Profiles);
            Assert.False(File.Exists(store.FilePath));
            Assert.True(File.Exists(Path.Combine(folder, "profiles.json.unreadable-20261203-180000")));
            Assert.True(store.Save());
        }

        [Fact]
        public void UnchangedProfilesNeedNoWriteAndAStaleFileIsRepaired()
        {
            var store = NewStore();
            store.SignedInId = store.Add("Ari", AvatarChoice.Color(0), Now).Id;
            Assert.True(store.Save());
            var content = File.ReadAllText(store.FilePath);
            var loaded = NewStore();
            Assert.Equal(ProfilesLoad.Loaded, loaded.Load(Now));
            using (File.OpenRead(store.FilePath)) Assert.True(loaded.Save());
            Assert.False(File.Exists(store.FilePath + ".tmp"));
            File.WriteAllText(store.FilePath, "{}");
            Assert.True(loaded.Save());
            Assert.Equal(content, File.ReadAllText(store.FilePath));
            Assert.Empty(errors);
        }

        [Theory]
        [InlineData(32)]
        [InlineData(33)]
        [InlineData(1175)]
        public void TransientReplacementFailureRetriesWithoutDeletingTheOldProfile(int code)
        {
            Directory.CreateDirectory(folder);
            var path = NewStore().FilePath;
            File.WriteAllText(path, "old");
            var calls = 0;
            ProfileFile.Write(path, "new", (source, target, backup) =>
            {
                Assert.Equal("old", File.ReadAllText(target));
                Assert.Equal("new", File.ReadAllText(source));
                if (++calls == 1) throw new IOException("busy", unchecked((int)0x80070000) | code);
                File.Replace(source, target, backup);
            });
            Assert.Equal(2, calls);
            Assert.Equal("new", File.ReadAllText(path));
            Assert.False(File.Exists(path + ".tmp"));
        }

        [Theory]
        [InlineData(1175, 3)]
        [InlineData(112, 1)] // Disk full.
        public void PersistentReplacementFailuresStopWithTheOriginalFileIntact(int code, int attempts)
        {
            Directory.CreateDirectory(folder);
            var path = NewStore().FilePath;
            File.WriteAllText(path, "old");
            var calls = 0;
            Assert.Throws<IOException>(() => ProfileFile.Write(path, "new", (source, target, backup) =>
            {
                calls++;
                throw new IOException("failure", unchecked((int)0x80070000) | code);
            }));
            Assert.Equal(attempts, calls);
            Assert.Equal("old", File.ReadAllText(path));
        }

        [Fact]
        public void LockedProfileKeepsTheOldSelectionAndCanBeSavedAfterRelease()
        {
            var store = NewStore();
            var first = store.Add("Ari", AvatarChoice.Color(0), Now);
            var second = store.Add("Mia", AvatarChoice.Color(1), Now);
            store.SignedInId = first.Id;
            Assert.True(store.Save());
            store.SignedInId = second.Id;
            using (File.OpenRead(store.FilePath)) Assert.False(store.Save());
            Assert.Single(errors);
            var loaded = NewStore();
            Assert.Equal(ProfilesLoad.Loaded, loaded.Load(Now));
            Assert.Equal(first.Id, loaded.SignedInId);
            Assert.True(store.Save());
            Assert.Equal(ProfilesLoad.Loaded, loaded.Load(Now));
            Assert.Equal(second.Id, loaded.SignedInId);
        }

        [Fact]
        public void RemovingSavesThePickerBeforeDeletingTheProfileFolder()
        {
            var store = NewStore();
            var ari = store.Add("Ari", AvatarChoice.Color(0), Now);
            var mia = store.Add("Mia", AvatarChoice.Color(2), Now);
            store.SignedInId = ari.Id;
            Assert.True(store.Save());
            var settings = store.SettingsPath(mia.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(settings));
            File.WriteAllText(settings, "{}");

            Assert.False(store.Remove(ari.Id));
            var blockedTempFile = store.FilePath + ".tmp";
            Directory.CreateDirectory(blockedTempFile);
            Assert.False(store.Remove(mia.Id));
            Assert.Equal(new[] { ari, mia }, store.Profiles);
            Assert.True(File.Exists(settings));

            Directory.Delete(blockedTempFile);
            Assert.True(store.Remove(mia.Id));
            Assert.False(Directory.Exists(Path.GetDirectoryName(settings)));
            var restarted = NewStore();
            Assert.Equal(ProfilesLoad.Loaded, restarted.Load(Now));
            Assert.Equal(ari.Id, Assert.Single(restarted.Profiles).Id);
            Assert.Equal(ari.Id, restarted.SignedInId);
        }

        [Fact]
        public void AdditionalProfileDraftSurvivesFailedWritesAndCommitsOnce()
        {
            var store = NewStore();
            var alex = store.Add("Alex", AvatarChoice.Color(0), Now);
            store.SignedInId = alex.Id;
            Assert.True(store.Save());
            var draft = new ProfileDraft();
            draft.Profile.Name = "Mia";
            draft.Profile.Avatar = "color:2";
            draft.Profile.Created = Now;
            var path = store.SettingsPath(draft.Profile.Id);
            Assert.Empty(draft.Profile.Favorites);
            Assert.Equal(new NagiSettings().Palette, draft.Settings.Palette);
            Assert.False(File.Exists(path));
            Assert.Single(store.Profiles);

            draft.Settings.ButtonStyle = ButtonStyle.PlayStation;
            draft.Settings.IdleScreenAfter = IdleDelay.TenMinutes;
            draft.Settings.Palette = "nord";
            draft.Settings.Wallpaper = "file:lake.png";
            Directory.CreateDirectory(path + ".tmp");
            Assert.False(store.AddCompleted(draft));
            Assert.Single(store.Profiles);
            Assert.False(File.Exists(path));
            Directory.Delete(path + ".tmp");

            Directory.CreateDirectory(store.FilePath + ".tmp");
            Assert.False(store.AddCompleted(draft));
            Assert.Single(store.Profiles);
            Assert.False(File.Exists(path));
            Directory.Delete(store.FilePath + ".tmp");

            Assert.True(store.AddCompleted(draft));
            Assert.False(store.AddCompleted(draft));
            var restarted = NewStore();
            Assert.Equal(ProfilesLoad.Loaded, restarted.Load(Now));
            Assert.Equal(alex.Id, restarted.SignedInId);
            Assert.Equal(2, restarted.Profiles.Count);
            Assert.Empty(restarted.Find(draft.Profile.Id).Favorites);
            var settings = new SettingsStore(path);
            settings.Load();
            Assert.Equal("nord", settings.Current.Palette);
            Assert.Equal("file:lake.png", settings.Current.Wallpaper);
            Assert.Equal(ButtonStyle.PlayStation, settings.Current.ButtonStyle);
            Assert.Equal(IdleDelay.TenMinutes, settings.Current.IdleScreenAfter);
            Assert.False(File.Exists(store.SettingsPath(alex.Id)));
        }

        [Fact]
        public void FreshProfileSetupStaysPendingAcrossRestarts()
        {
            var settingPath = Path.Combine(folder, "settings.json");
            var first = new ProfileKeeper(null, folder, settingPath);
            first.Begin();
            Assert.True(first.NeedsFirstSetup);
            var id = first.SignedIn.Id;

            var restarted = new ProfileKeeper(null, folder, settingPath);
            restarted.Begin();
            Assert.True(restarted.NeedsFirstSetup);
            Assert.Equal(id, restarted.SignedIn.Id);
            Assert.Single(restarted.Store.Profiles);
        }

        [Fact]
        public void FinishingFirstProfilePersistsTheNameAndAvatarTogether()
        {
            var store = NewStore();
            var first = store.Add("Player", AvatarChoice.Color(0), Now);
            store.SignedInId = first.Id;
            first.NeedsSetup = true;
            Assert.True(store.Save());

            var blockedTempFile = store.FilePath + ".tmp";
            Directory.CreateDirectory(blockedTempFile);
            Assert.False(store.CompleteSetup(first, "Mia", AvatarChoice.Color(3)));
            Assert.True(first.NeedsSetup);
            Assert.Equal("Player", first.Name);
            Assert.Equal("color:0", first.Avatar);

            Directory.Delete(blockedTempFile);
            Assert.True(store.CompleteSetup(first, "  Mia  ", AvatarChoice.Color(3)));
            var restarted = NewStore();
            Assert.Equal(ProfilesLoad.Loaded, restarted.Load(Now));
            Assert.Single(restarted.Profiles);
            Assert.Equal(first.Id, restarted.SignedIn.Id);
            Assert.False(restarted.SignedIn.NeedsSetup);
            Assert.True(restarted.SignedIn.NeedsAppearanceSetup);
            Assert.Equal("Mia", restarted.SignedIn.Name);
            Assert.Equal("color:3", restarted.SignedIn.Avatar);

            Assert.True(restarted.CompleteAppearanceSetup());
            var finished = NewStore();
            Assert.Equal(ProfilesLoad.Loaded, finished.Load(Now));
            Assert.False(finished.SignedIn.NeedsAppearanceSetup);
            Assert.True(finished.SignedIn.NeedsPreferencesSetup);

            Directory.CreateDirectory(blockedTempFile);
            Assert.False(finished.CompletePreferencesSetup());
            Assert.True(finished.SignedIn.NeedsPreferencesSetup);
            Directory.Delete(blockedTempFile);
            Assert.True(finished.CompletePreferencesSetup());
            Assert.Equal(ProfilesLoad.Loaded, finished.Load(Now));
            Assert.False(finished.SignedIn.NeedsPreferencesSetup);
        }

        [Fact]
        public void ExistingProfileWithoutSetupFlagSkipsTheWizard()
        {
            var id = Guid.NewGuid();
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, ProfileStore.FileName),
                $"{{\"SignedInId\":\"{id}\",\"Profiles\":[{{\"Id\":\"{id}\",\"Name\":\"Mia\",\"Avatar\":\"color:3\"}}]}}");
            var keeper = new ProfileKeeper(null, folder, Path.Combine(folder, "settings.json"));
            keeper.Begin();

            Assert.Equal(id, keeper.SignedIn.Id);
            Assert.False(keeper.NeedsFirstSetup);
            Assert.False(keeper.SignedIn.NeedsAppearanceSetup);
            Assert.False(keeper.SignedIn.NeedsPreferencesSetup);
        }
    }
}
