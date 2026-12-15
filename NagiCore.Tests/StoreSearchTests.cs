using System;
using Xunit;

namespace Nagi.Core.Tests
{
    public class StoreSearchTests
    {
        [Fact]
        public void SteamIsAskedOnceTypingPausesForHalfASecond()
        {
            var pause = new StoreSearchPause();
            var at = new DateTime(2026, 12, 4, 21, 0, 0);
            Assert.False(pause.Due(at));
            pause.Typed(at);
            pause.Typed(at.AddMilliseconds(300));
            Assert.False(pause.Due(at.AddMilliseconds(700)));
            Assert.True(pause.Due(at.AddMilliseconds(800)));
            Assert.False(pause.Due(at.AddMilliseconds(900)));
        }

        [Fact]
        public void AnAnswerForOlderTextIsDropped()
        {
            var pause = new StoreSearchPause();
            var hades = pause.Ask();
            var hadesTwo = pause.Ask();
            Assert.False(pause.Latest(hades));
            Assert.True(pause.Latest(hadesTwo));
        }

        [Fact]
        public void EditingInvalidatesAnAnswerBeforeTheNextRequestStarts()
        {
            var pause = new StoreSearchPause();
            var request = pause.Ask();
            var edit = new DateTime(2026, 12, 4, 21, 0, 0);

            pause.Typed(edit);

            Assert.False(pause.Latest(request));
            Assert.False(pause.Due(edit));
            Assert.True(pause.Due(edit.Add(StoreSearchPause.Pause)));
            Assert.True(pause.Latest(pause.Ask()));
        }

        [Fact]
        public void TheSearchKeyboardEndsOnSearch()
        {
            Assert.Equal("Search", ChatKeyboard.Build("Search")[ChatKeyboard.Build("Search").Count - 1].Label);
            Assert.Equal("Send", ChatKeyboard.Build()[ChatKeyboard.Build().Count - 1].Label);
        }
    }
}
