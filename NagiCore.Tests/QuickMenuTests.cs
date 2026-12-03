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
        public void DateFollowsTheCulture()
        {
            var day = new DateTime(2026, 12, 2);
            Assert.Equal("Wed December 2", QuickMenuText.DateText(day, CultureInfo.GetCultureInfo("en-US")));
            Assert.Equal("mer. 2 décembre", QuickMenuText.DateText(day, CultureInfo.GetCultureInfo("fr-FR")));
        }
    }
}
