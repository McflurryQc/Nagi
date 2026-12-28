using System.Linq;
using System.Windows;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class AutomaticHintTests
    {
        [Theory]
        [InlineData("DualSense Wireless Controller", null, ButtonStyle.PlayStation)]
        [InlineData("Wireless Controller", @"\\?\HID#VID_054C&PID_09CC", ButtonStyle.PlayStation)]
        [InlineData("Pro Controller", @"\\?\hid#vid_057e&pid_2009", ButtonStyle.Nintendo)]
        [InlineData("Nintendo Switch Pro Controller", null, ButtonStyle.Nintendo)]
        [InlineData("Xbox 360 Controller", null, ButtonStyle.Xbox)]
        [InlineData(null, null, ButtonStyle.Xbox)]
        public void ControllerFamilyFollowsTheReportedDevice(string name, string path, ButtonStyle style)
        {
            Assert.Equal(style, InputPrompts.ControllerStyle(name, path));
        }

        [Fact]
        public void AutomaticUpdatesPublishedPromptsAndKeepsAnActiveHold()
        {
            var resources = new ResourceDictionary();
            var bar = new HintBar(resources, new LiveState());
            bar.Show(HintPlace.Library);
            bar.SetHoldProgress(PadButton.View, 0.5);
            bar.ObserveInput(null);

            var hints = Assert.IsType<HintList>(resources["NagiHints"]);
            var view = hints.OfType<Hint>().Single(item => item.HoldButton == PadButton.View);
            Assert.Equal("V", view.Key);
            Assert.NotNull(view.HoldDash);
            Assert.Equal("V", resources["NagiKeyView"]);

            bar.ObserveInput(ButtonStyle.PlayStation);
            Assert.Equal("✕", resources["NagiKeyA"]);
            bar.ObserveInput(ButtonStyle.Nintendo);
            Assert.Equal("ZL", resources["NagiKeyLT"]);
            bar.Apply(new NagiSettings { ButtonStyle = ButtonStyle.Xbox });
            bar.ObserveInput(null);
            Assert.Equal("A", resources["NagiKeyA"]);
            bar.Apply(new NagiSettings());
            Assert.Equal("M", resources["NagiKeyX"]);
        }

        [Fact]
        public void ChangingInputReplacesOnlyTheCurrentSetOfButtonLabels()
        {
            var theme = new ResourceDictionary { ["NagiKeyA"] = "A" };
            var resources = new ResourceDictionary();
            resources.MergedDictionaries.Add(theme);
            var bar = new HintBar(resources, new LiveState());

            foreach (var style in new ButtonStyle?[] { null, ButtonStyle.Nintendo, ButtonStyle.PlayStation, null, ButtonStyle.Xbox })
            {
                bar.ObserveInput(style);
                Assert.Same(theme, resources.MergedDictionaries.First());
                Assert.Equal(2, resources.MergedDictionaries.Count);
                foreach (var button in ButtonLabels.Published)
                    Assert.Equal(ButtonLabels.For(button, style), resources["NagiKey" + button]);
                Assert.Equal(style.HasValue ? ButtonLabels.For(PadButton.R3, style) : Words.Say("NagiCoreTextCtrlV"),
                    resources["NagiKeyKeyboardPaste"]);
            }
        }

        [Fact]
        public void SectionSwitchesKeepFooterPresentersAndReplaceAllPrompts()
        {
            var resources = new ResourceDictionary();
            var bar = new HintBar(resources, new LiveState());
            var footer = Assert.IsType<HintList>(resources["NagiHints"]);
            footer.CollectionChanged += (s, e) =>
                Assert.NotEqual(System.Collections.Specialized.NotifyCollectionChangedAction.Reset, e.Action);

            foreach (var place in new[] { HintPlace.HomeShelf, HintPlace.Library, HintPlace.Trophies, HintPlace.None, HintPlace.HomeShelf })
            {
                bar.Show(place);
                Assert.Equal(HintSets.For(place, ButtonStyle.Xbox).Select(h => new { h.Key, h.SecondKey, h.LabelKey, h.HoldButton }),
                    footer.Cast<Hint>().Select(h => new { h.Key, h.SecondKey, h.LabelKey, h.HoldButton }));
            }
        }

        [Fact]
        public void KeyboardCapsMatchTheRoutesTheyAdvertise()
        {
            var buttons = new[] { PadButton.X, PadButton.Y, PadButton.LB, PadButton.RB, PadButton.View, PadButton.R3 };
            foreach (var button in buttons)
            {
                var key = (System.Windows.Input.Key)System.Enum.Parse(typeof(System.Windows.Input.Key), ButtonLabels.For(button, null));
                Assert.Equal(button, ButtonGrammar.FromKey(key, System.Windows.Input.ModifierKeys.None));
            }
        }
    }

    public class HintTests
    {
        [Fact]
        public void PlayStationShowsItsShapesForTheFaceButtons()
        {
            var faces = new[] { PadButton.A, PadButton.B, PadButton.X, PadButton.Y };

            Assert.Equal(new[] { "✕", "◯", "▢", "△" }, faces.Select(b => ButtonLabels.For(b, ButtonStyle.PlayStation)));
            Assert.Equal(new[] { "A", "B", "X", "Y" }, faces.Select(b => ButtonLabels.For(b, ButtonStyle.Xbox)));
        }

        [Theory]
        [InlineData(PadButton.LB, "LB", "L1", "L")]
        [InlineData(PadButton.RT, "RT", "R2", "ZR")]
        [InlineData(PadButton.View, "⧉", "⧉", "−")]
        [InlineData(PadButton.Start, "≡", "≡", "+")]
        [InlineData(PadButton.A, "A", "✕", "A")]
        [InlineData(PadButton.R3, "RS", "R3", "RS")]
        public void EachStyleNamesItsButtons(PadButton button, string xbox, string playStation, string nintendo)
        {
            Assert.Equal(xbox, ButtonLabels.For(button, ButtonStyle.Xbox));
            Assert.Equal(playStation, ButtonLabels.For(button, ButtonStyle.PlayStation));
            Assert.Equal(nintendo, ButtonLabels.For(button, ButtonStyle.Nintendo));
        }

        [Fact]
        public void EveryPublishedButtonHasALabelInEveryStyle()
        {
            foreach (var style in new[] { ButtonStyle.Xbox, ButtonStyle.PlayStation, ButtonStyle.Nintendo })
            {
                Assert.All(ButtonLabels.Published, b => Assert.False(string.IsNullOrEmpty(ButtonLabels.For(b, style))));
            }
        }

        [Fact]
        public void PlaynitesPromptKeysNameEveryPublishedButton()
        {
            Assert.Equal("ButtonPromptA", ButtonLabels.PlaynitePromptKey(PadButton.A));
            Assert.Equal("ButtonPromptBack", ButtonLabels.PlaynitePromptKey(PadButton.View));
            Assert.Equal("ButtonPromptStart", ButtonLabels.PlaynitePromptKey(PadButton.Start));
            Assert.Equal("ButtonPromptLS", ButtonLabels.PlaynitePromptKey(PadButton.L3));
            Assert.Equal("ButtonPromptRS", ButtonLabels.PlaynitePromptKey(PadButton.R3));
        }

        [Fact]
        public void TheTopBarHintsSelectAndBackInTheChosenStyle()
        {
            var hints = HintSets.For(HintPlace.TopBar, ButtonStyle.PlayStation);

            Assert.Equal(new[] { "✕ Select", "◯ Back" }, hints.Select(h => h.Key + " " + h.Label));
        }

        [Theory]
        [InlineData(HintPlace.Library, "A Open", "X Search", "Y Game settings", "LB RB Tabs", "LS Filters / hold for quick filters", "⧉ Home / hold to sort")]
        [InlineData(HintPlace.LibraryEmpty, "X Search", "LB RB Tabs", "LS Filters / hold for quick filters", "⧉ Home / hold to sort")]
        [InlineData(HintPlace.Friends, "A Open", "X Message", "⧉ Home")]
        [InlineData(HintPlace.Trophies, "A Open", "⧉ Home / hold to sort")]
        [InlineData(HintPlace.AchievementsPage, "A Details", "X Game page", "⧉ Show", "B Back")]
        [InlineData(HintPlace.AchievementsPageHidden, "A Details", "X Game page", "Y Reveal", "⧉ Show", "B Back")]
        [InlineData(HintPlace.StoreWishlistEmpty, "X Search", "LB RB Tabs", "⧉ Home")]
        [InlineData(HintPlace.StoreAlert, "A Open", "X Search", "Y Set price alert", "LB RB Tabs", "⧉ Home")]
        [InlineData(HintPlace.Store, "A Open", "X Search", "Y Steam store", "LB RB Tabs", "⧉ Home")]
        [InlineData(HintPlace.Activity, "A Open", "⧉ Home")]
        [InlineData(HintPlace.ActivityEmpty, "⧉ Home")]
        public void SectionHintsFollowTheLayout(HintPlace place, params string[] expected)
        {
            Assert.Equal(expected, HintSets.For(place, ButtonStyle.Xbox)
                .Select(h => (h.Key + " " + h.SecondKey).Trim() + " " + h.Label));
        }

        [Theory]
        [InlineData(HintPlace.Activity, "A Open", "X Nagi Replay", "⧉ Home")]
        [InlineData(HintPlace.ActivityEmpty, "X Nagi Replay", "⧉ Home")]
        public void ActivityOffersReplayWhenAvailable(HintPlace place, params string[] expected)
        {
            Assert.Equal(expected, HintSets.For(place, ButtonStyle.Xbox, action: "NagiCoreTextReplay")
                .Select(h => (h.Key + " " + h.SecondKey).Trim() + " " + h.Label));
        }

        [Theory]
        [InlineData(true, false, "A Play", "X Details", "Y Game settings", "LB RB Shelves", "⧉ Library")]
        [InlineData(true, true, "A Resume", "X Details", "Y Game settings", "LB RB Shelves", "⧉ Library")]
        [InlineData(false, false, "A Install", "X Details", "Y Game settings", "LB RB Shelves", "⧉ Library")]
        public void HomeShelfHintsFollowTheSelectedGame(bool installed, bool running, params string[] expected)
        {
            var game = new HomeGame(new Playnite.SDK.Models.Game { IsInstalled = installed, IsRunning = running }, _ => null);
            var hints = HintSets.For(HintPlace.HomeShelf, ButtonStyle.Xbox, action: game.MainActionKey);

            Assert.Equal(expected, hints.Select(h => (h.Key + " " + h.SecondKey).Trim() + " " + h.Label));
        }

        [Fact]
        public void EmptyHomeShelfOffersShelvesAndLibrary()
        {
            var hints = HintSets.For(HintPlace.HomeShelf, ButtonStyle.Xbox);

            Assert.Equal(new[] { "LB RB Shelves", "⧉ Library" }, hints.Select(h => (h.Key + " " + h.SecondKey).Trim() + " " + h.Label));
        }

        [Fact]
        public void EmptyLibraryHintsUseTheChosenButtonStyle()
        {
            var filter = HintSets.For(HintPlace.LibraryEmpty, ButtonStyle.PlayStation).Single(h => h.Label == "Tabs");
            Assert.Equal("L1", filter.Key);
            Assert.Equal("R1", filter.SecondKey);
        }

        [Fact]
        public void KeyboardHintsShareOneFilterHintAndStayWithinFivePlusView()
        {
            var hints = HintSets.For(HintPlace.Library, null);
            Assert.Contains(hints, hint => hint.Key == "Home" && hint.SecondKey == "P" && hint.Label == "Filters");
            Assert.True(hints.Count <= 6);
            Assert.True(HintSets.For(HintPlace.Library, ButtonStyle.Xbox).Count <= 6);
        }

        [Theory]
        [InlineData("NagiCoreTextPlay", "Play")]
        [InlineData("NagiCoreTextInstall", "Install")]
        [InlineData("NagiCoreTextResume", "Resume")]
        public void LibraryEnterHintNamesTheGameAction(string action, string expected)
        {
            var keyboard = HintSets.For(HintPlace.Library, null, action: action);
            Assert.Equal(expected, keyboard.First().Label);
            Assert.Equal("Open", HintSets.For(HintPlace.Library, ButtonStyle.Xbox, action: action).First().Label);
        }

        [Theory]
        [InlineData(HintPlace.Library, MotionStyle.Fluid, 0.5)]
        [InlineData(HintPlace.LibraryEmpty, MotionStyle.Reduced, 1.0)]
        public void HoldProgressOnlyAffectsTheLibraryViewHint(HintPlace place, MotionStyle motion, double visibleFraction)
        {
            var resources = new ResourceDictionary();
            var bar = new HintBar(resources, new LiveState());
            bar.Apply(new NagiSettings { ButtonStyle = ButtonStyle.Nintendo, Motion = motion });
            bar.Show(place);
            var hints = (HintList)resources["NagiHints"];
            var view = hints.OfType<Hint>().Single(hint => hint.HoldButton == PadButton.View);
            Assert.Equal("−", view.Key);
            Assert.Null(view.HoldDash);

            bar.SetHoldProgress(PadButton.View, 0.5);
            Assert.Equal(visibleFraction, view.HoldDash[0] / view.HoldDash[1], 6);
            Assert.All(hints.OfType<Hint>().Where(hint => hint != view), hint => Assert.Null(hint.HoldDash));

            bar.SetHoldProgress(PadButton.View, 0);
            Assert.Null(view.HoldDash);
            bar.Show(HintPlace.HomeShelf, nextAction: "Play");
            bar.SetHoldProgress(PadButton.View, 0.5);
            Assert.All(hints.OfType<Hint>(), hint => Assert.Null(hint.HoldDash));
        }

        [Theory]
        [InlineData(HintPlace.GamePage)]
        [InlineData(HintPlace.GamePageShot)]
        [InlineData(HintPlace.GamePageAbout)]
        [InlineData(HintPlace.GamePageTrophies)]
        [InlineData(HintPlace.GamePageTrophiesHidden)]
        [InlineData(HintPlace.GamePageTimeline)]
        [InlineData(HintPlace.GamePageTimelineTrophy)]
        [InlineData(HintPlace.GamePageTimelineTrophies)]
        [InlineData(HintPlace.GamePageTimelineCapture)]
        [InlineData(HintPlace.GamePageCapture)]
        [InlineData(HintPlace.HomeShelf)]
        [InlineData(HintPlace.HomeActions)]
        public void TrailerAudioHintUsesRightStickOnHomeAndAcrossGameInformationTabs(HintPlace place)
        {
            const string unmute = "NagiCoreTextUnmuteTrailer";
            const string mute = "NagiCoreTextMuteTrailer";
            var resources = new ResourceDictionary();
            var bar = new HintBar(resources, new LiveState());
            var hints = (HintList)resources["NagiHints"];

            bar.Show(place, trailerAudio: unmute);
            Assert.Equal(ButtonLabels.For(PadButton.R3, ButtonStyle.Xbox),
                hints.OfType<Hint>().Single(hint => hint.LabelKey == unmute).Key);
            if (place == HintPlace.GamePageTrophies || place == HintPlace.GamePageTrophiesHidden)
                Assert.Contains(hints.OfType<Hint>(), hint => hint.Key == ButtonLabels.For(PadButton.View, ButtonStyle.Xbox)
                    && hint.LabelKey == "NagiCoreTextShow");

            bar.ObserveInput(null);
            bar.Show(place, trailerAudio: mute);
            Assert.DoesNotContain(hints.OfType<Hint>(), hint => hint.LabelKey == unmute);
            Assert.Equal("J", hints.OfType<Hint>().Single(hint => hint.LabelKey == mute).Key);

            bar.Show(place);
            Assert.DoesNotContain(hints.OfType<Hint>(), hint => hint.LabelKey == unmute || hint.LabelKey == mute);
            bar.Show(HintPlace.CaptureViewer, trailerAudio: unmute);
            Assert.DoesNotContain(hints.OfType<Hint>(), hint => hint.LabelKey == unmute);
        }

        [Fact]
        public void FooterHintsStayHiddenAcrossFocusAndInputChangesAndReturnForTheCurrentScreen()
        {
            var resources = new ResourceDictionary();
            var live = new LiveState();
            var bar = new HintBar(resources, live);
            var hints = (HintList)resources["NagiHints"];
            bar.Show(HintPlace.Library);
            Assert.NotEmpty(hints);

            bar.Apply(new NagiSettings { ShowButtonHints = false });
            Assert.Empty(hints);
            Assert.Equal(Visibility.Collapsed, resources["NagiFooterHintsVisibility"]);
            Assert.Equal(new GridLength(0), resources["NagiFooterRowHeight"]);
            Assert.Equal(GridLength.Auto, resources["NagiLibraryFooterRowHeight"]);
            bar.Show(HintPlace.None);
            Assert.Equal(Visibility.Collapsed, live.PlayniteHintsVisibility);
            bar.Show(HintPlace.Friends);
            bar.ObserveInput(null);
            Assert.Empty(hints);
            Assert.Equal("Enter", resources["NagiKeyA"]);

            bar.Apply(new NagiSettings());
            Assert.Equal(Visibility.Visible, resources["NagiFooterHintsVisibility"]);
            Assert.Equal(new GridLength(80), resources["NagiFooterRowHeight"]);
            Assert.Equal(new GridLength(80), resources["NagiLibraryFooterRowHeight"]);
            Assert.Contains(hints.OfType<Hint>(), hint => hint.Key == "M" && hint.Label == "Message");
            Assert.Equal(Visibility.Collapsed, live.PlayniteHintsVisibility);
            bar.Show(HintPlace.None);
            Assert.Equal(Visibility.Visible, live.PlayniteHintsVisibility);
        }

        [Fact]
        public void PickerWithItsOwnShortcutsHidesAndRestoresTheUnderlyingFooter()
        {
            var resources = new ResourceDictionary();
            var live = new LiveState();
            var bar = new HintBar(resources, live);
            var hints = (HintList)resources["NagiHints"];
            bar.Show(HintPlace.HomeShelf, nextAction: "NagiCoreTextPlay");
            Assert.Contains(hints.OfType<Hint>(), hint => hint.Label == "Details");
            bar.ShowModal(HintPlace.None, true);
            bar.ObserveInput(null);
            Assert.Empty(hints);
            Assert.Equal(Visibility.Collapsed, live.PlayniteHintsVisibility);
            bar.ShowModal(HintPlace.GameMenu, true);
            bar.ShowModal(HintPlace.None, false);
            Assert.Equal(new[] { "Select", "Close" }, hints.OfType<Hint>().Select(h => h.Label));
            bar.ShowModal(HintPlace.GameMenu, false);
            Assert.Contains(hints.OfType<Hint>(), hint => hint.Label == "Details");
        }

        [Fact]
        public void NoHintsAppearOutsideNagiPlaces() => Assert.Empty(HintSets.For(HintPlace.None, ButtonStyle.Xbox));

        [Fact]
        public void ReturningToGameHintsKeepsTheQuickMenusLastPromptsAvailableForItsExit()
        {
            var resources = new ResourceDictionary();
            var bar = new HintBar(resources, new LiveState());
            bar.ShowQuickMenu(HintPlace.QuickConfirm);
            var menu = Assert.IsType<HintList>(resources["NagiQuickMenuHints"]);
            var lastPrompts = menu.OfType<Hint>().ToArray();
            Assert.NotEmpty(lastPrompts);

            bar.Show(HintPlace.Library);

            Assert.Equal(lastPrompts, menu.OfType<Hint>().ToArray());
            var screen = Assert.IsType<HintList>(resources["NagiHints"]);
            Assert.Contains(screen.OfType<Hint>(), hint => hint.HoldButton == PadButton.View);
        }

        [Fact]
        public void SettingsAndTheScreenBehindItKeepTheirOwnPromptsDuringTheTransition()
        {
            var resources = new ResourceDictionary();
            var bar = new HintBar(resources, new LiveState());
            bar.Show(HintPlace.Library);
            var screen = Assert.IsType<HintList>(resources["NagiHints"]);
            var library = screen.OfType<Hint>().ToArray();

            bar.ShowSettings(HintPlace.SettingsGroups, false, null);
            var settings = Assert.IsType<HintList>(resources["NagiSettingsHints"]);
            var closing = settings.OfType<Hint>().ToArray();
            Assert.NotEmpty(closing);
            Assert.Equal(library, screen.OfType<Hint>().ToArray());

            bar.Show(HintPlace.HomeActions);
            Assert.Equal(closing, settings.OfType<Hint>().ToArray());
        }
    }
}
