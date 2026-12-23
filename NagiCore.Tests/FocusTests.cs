using System;
using System.Collections.Generic;
using System.Windows.Controls;
using System.Windows.Threading;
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
        public void LibraryUsesTheSelectedIndexOnlyWhileItStillMatchesTheGame()
        {
            var entries = new[] { new Entry(A), new Entry(B), new Entry(C) };
            Assert.Equal(1, LibraryFocus.FindIndex(entries, B, 1));
            Array.Reverse(entries);
            Assert.Equal(2, LibraryFocus.FindIndex(entries, A, 0));
            Assert.Same(entries[0], LibraryFocus.Pick(entries, C, 7));
            Assert.Equal(-1, LibraryFocus.FindIndex(entries, D, 1));
            Assert.Same(entries[0], LibraryFocus.Pick(entries, D, 1));
        }

        [Fact]
        public void AFilteredOutGameSendsFocusToTheFirstGame()
        {
            var items = new List<object> { new Entry(A), new Entry(C) };

            Assert.Same(items[0], LibraryFocus.Pick(items, B));
            Assert.Null(LibraryFocus.Pick(new List<object>(), B));
        }

        [Fact]
        public void QueuedLibraryRestoreLeavesSelectionAloneWhenDetailsReopens()
        {
            WallpaperTests.OnDispatcher(async () =>
            {
                var list = new ListBox { Items = { new Entry(A), new Entry(B) }, SelectedIndex = 1 };
                var showing = true;
                var focus = new LibraryFocus(list, () => showing);
                focus.Restore();
                showing = false;
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.Equal(1, list.SelectedIndex);
            });
        }
    }
}
