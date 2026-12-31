using System;
using System.Linq;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class CollectionManagerTests
    {
        [Theory]
        [InlineData(0, 7, PadButton.RB, 6)]
        [InlineData(5, 8, PadButton.RB, 7)]
        [InlineData(7, 8, PadButton.LB, 1)]
        [InlineData(0, 8, PadButton.LB, 0)]
        [InlineData(6, 7, PadButton.RB, 6)]
        [InlineData(1, 8, PadButton.Down, 4)]
        [InlineData(2, 8, PadButton.Right, 2)]
        public void PreviewPagesRespectTheGrid(int at, int count, PadButton button, int expected)
        {
            Assert.Equal(expected, CollectionManager.PreviewPosition(at, count, button));
        }

        [Fact]
        public void ControllerKeepsLastPartialRowInTheVisibleWindow()
        {
            var order = new CollectionOrder(19, 2);
            for (int i = 0; i < 12; i++)
            {
                order.Step(PadButton.Down);
                Assert.InRange(order.At - order.First, 0, 5);
            }
            Assert.Equal(18, order.At);
            Assert.Equal(15, order.First);
            order.Step(PadButton.Up);
            Assert.Equal(15, order.At);
        }

        [Fact]
        public void SelectingAnUpperTileAfterScrollingKeepsItsButtonAndGameAligned()
        {
            var order = new CollectionOrder(19, 7);
            Assert.Equal(3, order.First);
            order.Select(4);
            Assert.Equal(3, order.First);
            Assert.Equal(1, order.At - order.First);
            order.Begin();
            order.Select(18);
            order.Cancel();
            Assert.Equal(4, order.At);
            Assert.InRange(order.At - order.First, 0, 5);
            order.Step(PadButton.Up);
            Assert.Equal(0, order.First);
        }

        [Fact]
        public void DragPreviewsTheSameOrderAsConfirmationAndCancelRestoresFocus()
        {
            var ids = Enumerable.Range(0, 7).Select(_ => Guid.NewGuid()).ToList();
            var order = new CollectionOrder(ids.Count, 2);
            order.Begin();
            order.Step(PadButton.Right);
            order.Step(PadButton.Down);
            Assert.Equal(6, order.At);
            Assert.Equal(2, order.Source(6));
            var preview = Enumerable.Range(0, ids.Count).Select(i => ids[order.Source(i)]).ToList();
            var saved = ids.ToList();
            PersonalGames.Move(saved, ids, order.Start, order.At);
            Assert.Equal(preview, saved);
            order.Cancel();
            Assert.False(order.Moving);
            Assert.Equal(2, order.At);
            Assert.Equal(6, order.Source(6));
        }

        [Fact]
        public void MoveTowardBeginningAndFallbackAfterRemoval()
        {
            var order = new CollectionOrder(4, 3);
            order.Begin();
            order.Step(PadButton.Left);
            order.Step(PadButton.Left);
            Assert.Equal(new[] { 0, 3, 1, 2 }, Enumerable.Range(0, 4).Select(order.Source));
            Assert.Equal(2, new CollectionOrder(3, 3).At);
            var empty = new CollectionOrder(0, 3);
            empty.Begin();
            Assert.False(empty.Moving);
            Assert.Equal(0, empty.At);
        }

        [Fact]
        public void DraftIsIsolatedAndRenamingPreservesManualOrder()
        {
            var games = new PersonalGames();
            var item = new GameCollection { Name = "Game night", Id = Guid.NewGuid() };
            item.Members.AddRange(new[] { Guid.NewGuid(), Guid.NewGuid() });
            games.Lists.Add(item);
            var draft = item.Copy();
            draft.Name = "Weekend";
            draft.Icon = 7;
            Assert.NotSame(item.Members, draft.Members);
            Assert.Equal("Game night", item.Name);
            Assert.Equal(0, item.Icon);
            Assert.Equal(item.Id, draft.Id);
            Assert.True(games.Valid("Game night", draft.Id));
            Assert.False(games.Valid(" Game night ", Guid.Empty));
            Assert.True(games.Valid(draft.Name, draft.Id));
            Assert.Equal(item.Members, draft.Members);
        }

        [Fact]
        public void UnfavoriteAndDeleteDoNotRemoveOtherMemberships()
        {
            var data = new PersonalGames();
            var game = Guid.NewGuid();
            var shared = new GameCollection { Id = Guid.NewGuid() };
            shared.Members.Add(game);
            data.Lists.Add(shared);
            var second = shared.Copy();
            second.Id = Guid.NewGuid();
            data.Lists.Add(second);
            Assert.True(data.ToggleFavorite(game));
            data.Members(second.Id).Remove(game);
            Assert.Equal(game, Assert.Single(data.Members(Guid.Empty)));
            data.Lists.RemoveAll(c => c.Id == second.Id);
            Assert.False(data.ToggleFavorite(game));
            Assert.Empty(data.Favorites);
            Assert.Equal(game, Assert.Single(data.Members(shared.Id)));
        }
    }
}
