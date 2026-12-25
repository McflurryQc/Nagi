using System;
using System.Collections.Generic;
using System.Linq;
using Nagi.Core;
using Playnite.SDK.Models;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class CollectionPickerTests
    {
        private readonly Guid steam = Guid.NewGuid();
        private readonly Guid pc = Guid.NewGuid();

        private CollectionPicker Open(IEnumerable<Game> games, params Guid[] existing) =>
            new CollectionPicker(games, existing, new Dictionary<Guid, string> { [steam] = "Steam" },
                new Dictionary<Guid, string> { [pc] = "PC" });

        [Fact]
        public void SearchAndFiltersKeepUserOrderAndIgnoreHiddenOrExistingGames()
        {
            var first = new Game("Zelda");
            var second = new Game("Celeste")
            {
                IsInstalled = true, SourceId = steam, PlatformIds = new List<Guid> { Guid.NewGuid(), pc }
            };
            var duplicate = new Game("Celeste") { SourceId = steam };
            var hidden = new Game("Hidden") { Hidden = true };
            var picker = Open(new[] { first, second, duplicate, hidden }, duplicate.Id);
            Assert.Equal("Steam", Assert.Single(picker.Sources));
            Assert.Equal("PC", Assert.Single(picker.Platforms));
            Assert.Equal(3, picker.Results.Count);
            picker.Toggle(duplicate.Id);
            picker.Toggle(hidden.Id);
            Assert.Empty(picker.Pending);
            picker.Toggle(first.Id);
            picker.Query = " CEL ";
            picker.Installed = true;
            picker.Source = "Steam";
            picker.Platform = "PC";
            picker.Apply();
            Assert.Same(second, Assert.Single(picker.Results));
            picker.Toggle(second.Id);
            picker.Source = "Other";
            picker.Apply();
            Assert.Null(picker.Current);
            picker.Clear();
            Assert.Equal(new[] { first.Id, second.Id }, picker.Pending);
            picker.Sort = CollectionPicker.Order.Reverse;
            picker.Apply();
            Assert.Same(first, picker.Current);
            picker.Toggle(first.Id);
            picker.Toggle(first.Id);
            Assert.Equal(new[] { second.Id, first.Id }, picker.Pending);
        }

        [Fact]
        public void ConfirmChecksLiveGamesAndLeavesDraftIntactForRetry()
        {
            var games = Enumerable.Range(0, 5).Select(n => new Game(n.ToString())).ToArray();
            var picker = Open(games);
            var order = new[] { 3, 2, 0, 1, 4 };
            foreach (var i in order) picker.Toggle(games[i].Id);
            var members = new List<Guid> { games[3].Id };
            var live = games.Skip(1).ToDictionary(g => g.Id);
            games[1].Hidden = true;
            picker.Refresh(live.Values);
            var actual = picker.Available(members, id => live.TryGetValue(id, out var game) ? game : null);
            Assert.Equal(new[] { games[2].Id, games[4].Id }, actual);
            Assert.Equal(order.Select(i => games[i].Id), picker.Pending);
            Assert.Single(members);
            PersonalGames.Append(members, actual);
            Assert.Empty(picker.Available(members, picker.Find));
        }

        [Fact]
        public void CancellingAfterCreationLeavesAnEmptyCollection()
        {
            var game = new Game("Celeste");
            var list = new GameCollection { Id = Guid.NewGuid(), Name = "Game night" };
            var picker = Open(new[] { game }, list.Members.ToArray());
            picker.Toggle(game.Id);
            Assert.Empty(list.Members);
            Assert.Empty(Open(new[] { game }, list.Members.ToArray()).Pending);
        }

        [Fact]
        public void LargeLibraryNeverNeedsMoreThanEightCoversAndSearchResetsTheWindow()
        {
            var games = Enumerable.Range(0, 10000).Select(i => new Game("Game " + i.ToString("D5"))).ToArray();
            var picker = Open(games);
            for (int i = 0; i < games.Length; i += 4)
            {
                picker.Select(i);
                Assert.InRange(picker.Index - picker.First, 0, 7);
                Assert.InRange(picker.VisibleCount, 1, 8);
            }
            picker.Query = "09999";
            picker.Apply();
            Assert.Equal(0, picker.First);
            Assert.Same(games.Last(), picker.Current);
            picker.Refresh(games.Take(10));
            Assert.Null(picker.Current);
            Assert.Equal(0, picker.VisibleCount);
        }
    }
}
