using System;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    [Collection("Words")]
    public class SessionTests : IDisposable
    {
        public void Dispose() => Words.Use("en");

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
        [InlineData("en", 6720UL, 5, 7, "Played 1 h 52 · 2 achievements unlocked")]
        [InlineData("en", 2220UL, 5, 6, "Played 37 min · 1 achievement unlocked")]
        [InlineData("en", 2220UL, 5, 5, "Played 37 min")]
        [InlineData("fr", 6720UL, 5, 7, "1 h 52 de jeu · 2 succès débloqués")]
        [InlineData("fr", 2220UL, 5, 6, "37 min de jeu · 1 succès débloqué")]
        [InlineData("fr", 2220UL, 5, 5, "37 min de jeu")]
        public void SummaryAddsWhatTheSessionUnlocked(string language, ulong seconds, int before, int after, string text)
        {
            Words.Use(language);
            Assert.Equal(text, SessionText.Summary(seconds, before, after));
        }

        [Fact]
        public void SummaryShowsTheLengthAloneWhenACountIsUnknown()
        {
            Assert.Equal("Played 1 h 52", SessionText.Summary(6720, null, 7));
            Assert.Equal("Played 1 h 52", SessionText.Summary(6720, 5, null));
        }

        [Fact]
        public void CancelledShortAndSwitchedOffSessionsGetNoSummary()
        {
            Assert.Equal("the start was cancelled", GameSession.Skip(true, 4000, true));
            Assert.Equal("it lasted 40 s", GameSession.Skip(false, 40, true));
            Assert.Equal("Session summary is off", GameSession.Skip(false, 1200, false));
            Assert.Null(GameSession.Skip(false, 60, true));
        }

        [Fact]
        public void ThePopUpNamesTheGameAndTakesNoButton()
        {
            var id = Guid.NewGuid();
            var session = new GameSession(id, "Elden Ring", 5) { ElapsedSeconds = 6720 };

            var popUp = SessionSummary.PopUpFor(session, null, 7);

            Assert.Equal("session:" + id, popUp.Key);
            Assert.Equal("Elden Ring", popUp.Title);
            Assert.Equal("Played 1 h 52 · 2 achievements unlocked", popUp.Line);
            Assert.False(popUp.HasAction);
            Assert.Null(popUp.Face);
            Assert.Null(popUp.Picture);
        }
    }
}
