using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Xunit;

namespace Nagi.Core.Tests
{
    [Collection("Words")]
    public class ChatScreenTests : IDisposable
    {
        private readonly List<ChatKey> keys = ChatKeyboard.Build();

        public void Dispose() => Words.Use("en");

        private int At(string text) => keys.FindIndex(k => k.Text == text);

        private int Of(ChatKeyKind kind) => keys.FindIndex(k => k.Kind == kind);

        private int Step(int from, NagiAction action) => ChatKeyboard.Step(keys, from, action);

        [Fact]
        public void TheKeyboardHasFourRowsOfTenAndALastRowAsWide()
        {
            for (var row = 0; row < 4; row++) Assert.Equal(10, keys.Count(k => k.Row == row));
            Assert.Equal(10, keys.Where(k => k.Row == 4).Sum(k => k.Span));
            Assert.Equal(new[] { ChatKeyKind.Caps, ChatKeyKind.Text, ChatKeyKind.Space, ChatKeyKind.Erase, ChatKeyKind.Send },
                keys.Where(k => k.Row == 4).Select(k => k.Kind));
        }

        [Fact]
        public void MovesStayOnTheKeyboardUntilItsLeftOrTopEdge()
        {
            Assert.Equal(ChatKeyboard.LeaveLeft, Step(At("q"), NagiAction.MoveLeft));
            Assert.Equal(ChatKeyboard.LeaveLeft, Step(Of(ChatKeyKind.Caps), NagiAction.MoveLeft));
            Assert.Equal(ChatKeyboard.LeaveUp, Step(At("5"), NagiAction.MoveUp));
            Assert.Equal(At("p"), Step(At("p"), NagiAction.MoveRight));
            Assert.Equal(Of(ChatKeyKind.Send), Step(Of(ChatKeyKind.Send), NagiAction.MoveRight));
            Assert.Equal(Of(ChatKeyKind.Send), Step(Of(ChatKeyKind.Send), NagiAction.MoveDown));
        }

        [Fact]
        public void MovesBetweenRowsLandOnTheKeyUnderTheMiddle()
        {
            Assert.Equal(At("z"), Step(At("a"), NagiAction.MoveDown));
            Assert.Equal(Of(ChatKeyKind.Caps), Step(At("x"), NagiAction.MoveDown));
            Assert.Equal(At("!"), Step(At("c"), NagiAction.MoveDown));
            Assert.Equal(Of(ChatKeyKind.Space), Step(At("b"), NagiAction.MoveDown));
            Assert.Equal(At("n"), Step(Of(ChatKeyKind.Space), NagiAction.MoveUp));
            Assert.Equal(At("?"), Step(Of(ChatKeyKind.Send), NagiAction.MoveUp));
            Assert.Equal(At("!"), Step(Of(ChatKeyKind.Caps), NagiAction.MoveRight));
            Assert.Equal(Of(ChatKeyKind.Caps), Step(At("!"), NagiAction.MoveLeft));
        }

        [Theory]
        [InlineData(Key.A)]
        [InlineData(Key.Space)]
        [InlineData(Key.Enter)]
        [InlineData(Key.Back)]
        [InlineData(Key.X)]
        [InlineData(Key.Y)]
        [InlineData(Key.F)]
        public void KeysThatTypeAreNoButtonsWhileTyping(Key key)
        {
            Assert.Equal(PadButton.None, ButtonGrammar.FromKeyWhileTyping(key, ModifierKeys.None));
        }

        [Theory]
        [InlineData(Key.Escape)]
        [InlineData(Key.Up)]
        [InlineData(Key.Left)]
        [InlineData(Key.PageUp)]
        [InlineData(Key.PageDown)]
        [InlineData(Key.Tab)]
        public void NavigationKeysStayButtonsWhileTyping(Key key)
        {
            var button = ButtonGrammar.FromKeyWhileTyping(key, ModifierKeys.None);

            Assert.NotEqual(PadButton.None, button);
            Assert.Equal(ButtonGrammar.FromKey(key, ModifierKeys.None), button);
        }

        [Fact]
        public void MessageTimesSayTodayYesterdayOrTheDate()
        {
            var now = new DateTime(2026, 12, 4, 15, 0, 0, DateTimeKind.Local);
            var today = new DateTime(2026, 12, 4, 9, 5, 0, DateTimeKind.Local).ToUniversalTime();
            var yesterday = today.AddDays(-1);
            var earlier = new DateTime(2026, 11, 20, 9, 5, 0, DateTimeKind.Local).ToUniversalTime();

            Words.Use("en");
            Assert.Equal("9:05 AM", ChatText.When(today, now));
            Assert.Equal("Yesterday · 9:05 AM", ChatText.When(yesterday, now));
            Assert.Equal("November 20 · 9:05 AM", ChatText.When(earlier, now));

            Words.Use("fr");
            Assert.Equal("Hier · " + today.ToLocalTime().ToString("t", Words.Culture), ChatText.When(yesterday, now));
            Assert.StartsWith("20 novembre · ", ChatText.When(earlier, now));
        }

        [Fact]
        public void APopUpChangesInPlaceOnlyForTheSameKey()
        {
            var onScreen = new PopUp("1:message", null, "A", "hi", PadButton.L3, "Reply");

            Assert.True(PopUps.ChangesInPlace(onScreen, new PopUp("1:message", null, "A", "again")));
            Assert.False(PopUps.ChangesInPlace(onScreen, new PopUp("2:message", null, "B", "hi")));
            Assert.False(PopUps.ChangesInPlace(null, new PopUp("1:message", null, "A", "hi")));
        }

        [Fact]
        public void APopUpTakesOnlyItsOwnButton()
        {
            var message = new PopUp("1:message", null, "A", "hi", PadButton.L3, "Reply");
            var online = new PopUp("1:Online", null, "A", "Is online");

            Assert.True(PopUps.TakesButton(message, PadButton.L3));
            Assert.False(PopUps.TakesButton(message, PadButton.A));
            Assert.False(PopUps.TakesButton(online, PadButton.L3));
            Assert.False(PopUps.TakesButton(online, PadButton.None));
            Assert.False(PopUps.TakesButton(null, PadButton.L3));
        }

        [Fact]
        public void MessagePopUpsAreOnByDefaultAndComeAfterTheGameSwitch()
        {
            Assert.True(new NagiSettings().FriendMessagePopUps);
            var friends = SettingsCatalog.Build(new Palette[0]).Single(g => g.Name == "Friends").Rows.Select(r => r.Label).ToList();

            Assert.Equal(friends.IndexOf("Friend starts a game") + 1, friends.IndexOf("Friend sends a message"));
        }
    }
}
