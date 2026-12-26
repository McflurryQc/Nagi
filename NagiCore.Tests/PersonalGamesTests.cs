using System;
using System.Collections.Generic;
using System.Linq;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public class PersonalGamesTests
    {
        [Fact]
        public void MovingVisibleGamesLeavesUnseenSlotsAndOtherMembershipsAlone()
        {
            var a = new Game("A");
            var b = new Game("B");
            var hidden = new Game("Hidden") { Hidden = true };
            var missing = Guid.NewGuid();
            var games = new[] { a, hidden, b }.ToDictionary(g => g.Id);
            var data = new PersonalGames();
            var first = new GameCollection { Id = Guid.NewGuid() };
            var second = new GameCollection { Id = Guid.NewGuid() };
            data.Lists.AddRange(new[] { first, second });
            PersonalGames.Append(first.Members, new[] { a.Id, hidden.Id, missing, b.Id, b.Id });
            second.Members.Add(a.Id);
            var visible = data.Resolve(first.Id, id => games.ContainsKey(id) ? games[id] : null);
            PersonalGames.Move(first.Members, visible.Select(g => g.Id).ToList(), 1, 0);
            Assert.Equal(new[] { b.Id, hidden.Id, missing, a.Id }, first.Members);
            data.Lists.Remove(first);
            Assert.Equal(a.Id, Assert.Single(second.Members));
        }

        [Fact]
        public void ShelfHoldIsExclusiveAndCancellable()
        {
            var seen = new List<NagiAction>();
            bool active = true;
            var tracker = new ButtonTracker(i => { seen.Add(i.Action); return true; }) { CanSwitchShelves = () => active };
            foreach (int ms in new[] { 599, 600, 1200 })
            {
                tracker.Down(PadButton.Y, InputSource.Keyboard, 0);
                tracker.Down(PadButton.Y, InputSource.Keyboard, 80);
                tracker.Tick(ms);
                tracker.Up(PadButton.Y, InputSource.Keyboard, ms);
            }
            tracker.Down(PadButton.Y, InputSource.Controller, 0);
            active = false;
            tracker.Tick(200);
            tracker.Up(PadButton.Y, InputSource.Controller, 650);
            active = true;
            tracker.Down(PadButton.Y, InputSource.Controller, 0);
            tracker.Forget();
            tracker.Tick(900);
            Assert.Equal(new[] { NagiAction.Search, NagiAction.SwitchShelves, NagiAction.SwitchShelves }, seen);
        }

        [Fact]
        public void MatchingPinsLeadAndUnpinRestoresOriginalSort()
        {
            var games = new List<Game> { new Game("B"), new Game("A"), new Game("D") };
            var data = new PersonalGames();
            data.Toggle(Guid.NewGuid());
            data.Toggle(games[1].Id);
            Assert.Equal("ABD", string.Concat(data.Promote(games).Select(g => g.Name)));
            Assert.False(games[1].Favorite);
            data.Toggle(games[1].Id);
            Assert.Equal("BAD", string.Concat(data.Promote(games).Select(g => g.Name)));
        }
    }
}
