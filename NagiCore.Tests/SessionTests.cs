using System.Linq;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class SessionTests
    {
        [Theory]
        [InlineData(6720UL, "1 h 52")]
        [InlineData(3900UL, "1 h 05")]
        [InlineData(2220UL, "37 min")]
        [InlineData(65UL, "1 min")]
        [InlineData(36000UL, "10 h 00")]
        public void LengthReadsHoursAndMinutes(ulong seconds, string text)
        {
            Assert.Equal(text, SessionText.Length(seconds));
        }

        [Theory]
        [InlineData(234000UL, "65 h")]
        [InlineData(237599UL, "65 h")]
        [InlineData(2700UL, "45 min")]
        [InlineData(30UL, "1 min")]
        public void TotalRoundsDownToHours(ulong seconds, string text)
        {
            Assert.Equal(text, SessionText.Total(seconds));
        }

        [Fact]
        public void TrophiesCountWhatTheSessionUnlocked()
        {
            Assert.Equal("+2", SessionText.Trophies(5, 7));
            Assert.Equal("None", SessionText.Trophies(5, 5));
            Assert.Null(SessionText.Trophies(null, 7));
            Assert.Null(SessionText.Trophies(5, null));
        }

        [Theory]
        [InlineData(SessionOrigin.Home, "Back to Home")]
        [InlineData(SessionOrigin.Library, "Back to Library")]
        [InlineData(SessionOrigin.GamePage, "Back to the game page")]
        public void MainActionNamesWhereThePlayerGoes(SessionOrigin origin, string label)
        {
            Assert.Equal(label, SessionText.MainLabel(origin));
        }

        [Theory]
        [InlineData(ButtonStyle.Xbox, "A", "B")]
        [InlineData(ButtonStyle.PlayStation, "✕", "◯")]
        public void HintsNameTheFocusedButtonAndClose(ButtonStyle style, string a, string b)
        {
            var home = HintSets.For(HintPlace.SessionCard, style, false, "Back to Home");
            var again = HintSets.For(HintPlace.SessionCard, style, false, SessionText.PlayAgainLabel);

            Assert.Equal(new[] { a + " Back to Home", b + " Close" }, home.Select(h => h.Key + " " + h.Label));
            Assert.Equal(new[] { a + " Play again", b + " Close" }, again.Select(h => h.Key + " " + h.Label));
        }

        [Fact]
        public void CancelledAndShortSessionsGetNoCard()
        {
            Assert.Equal("the start was cancelled", GameSession.Skip(true, 4000));
            Assert.Equal("it lasted 40 s", GameSession.Skip(false, 40));
            Assert.Null(GameSession.Skip(false, 60));
        }

        [Fact]
        public void TotalIsNeverLessThanTheSession()
        {
            Assert.Equal(234000UL, GameSession.Total(234000, 6720));
            Assert.Equal(6720UL, GameSession.Total(0, 6720));
        }
    }
}
