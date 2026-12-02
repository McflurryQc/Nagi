using System;
using System.Collections.Generic;
using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class FocusTests
    {
        private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid(), D = Guid.NewGuid();

        [Fact]
        public void TheKeptGameStaysSelectedWhereverItMoved()
        {
            Assert.Equal(0, HomeShelves.IndexToKeep(new List<Guid> { C, A, B }, C, 2));
        }

        [Fact]
        public void AGameThatLeftTheShelfGivesWayToItsNeighbour()
        {
            Assert.Equal(1, HomeShelves.IndexToKeep(new List<Guid> { A, B, C }, D, 1));
            Assert.Equal(2, HomeShelves.IndexToKeep(new List<Guid> { A, B, C }, D, 7));
        }

        [Fact]
        public void AnEmptyShelfHasNothingToSelect()
        {
            Assert.Equal(-1, HomeShelves.IndexToKeep(new List<Guid>(), A, 0));
        }

        private sealed class Entry
        {
            public Entry(Guid id) => Id = id;

            public Guid Id { get; }
        }

        [Fact]
        public void LibraryReturnsToTheRememberedGame()
        {
            var items = new List<object> { new Entry(A), new Entry(B), new Entry(C) };

            Assert.Same(items[1], LibraryFocus.Pick(items, B));
        }

        [Fact]
        public void AFilteredOutGameSendsFocusToTheFirstGame()
        {
            var items = new List<object> { new Entry(A), new Entry(C) };

            Assert.Same(items[0], LibraryFocus.Pick(items, B));
            Assert.Null(LibraryFocus.Pick(new List<object>(), B));
        }
    }
}
