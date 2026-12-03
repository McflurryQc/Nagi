using System;
using System.Globalization;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class QuickMenuTests
    {
        private static readonly int[] WithGame = { 2, 2, 5 };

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
