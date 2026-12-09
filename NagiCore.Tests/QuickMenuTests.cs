using System;
using System.Globalization;
using System.Linq;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class QuickMenuTests
    {
        private static readonly int[] WithGame = { 2, 2, 5 };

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
        public void ExitStreamLeadsThePowerRowOnlyWhileStreaming()
        {
            var exit = new QuickItem(QuickAction.ExitStream, "Exit stream", null, item => { });
            var always = new[] { new QuickItem(QuickAction.Sleep, "Sleep", null, item => { }), new QuickItem(QuickAction.ExitPlaynite, "Exit Playnite", null, item => { }) };
            Assert.Same(always, QuickMenuText.PowerRow(exit, always, false));
            var streaming = QuickMenuText.PowerRow(exit, always, true);
            Assert.Equal(new[] { QuickAction.ExitStream, QuickAction.Sleep, QuickAction.ExitPlaynite }, System.Linq.Enumerable.Select(streaming, item => item.Action));
        }

        [Theory]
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
