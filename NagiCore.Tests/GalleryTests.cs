using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class GalleryTests
    {
        private readonly CaptureGame first = new CaptureGame { Id = Guid.NewGuid(), Name = "First" };
        private readonly CaptureGame second = new CaptureGame { Id = Guid.NewGuid(), Name = "Second" };
        private readonly DateTime day = new DateTime(2026, 12, 25);
        private GalleryFile File(int i) => new GalleryFile(i % 2 == 0 ? first : second,
            new Capture(i.ToString(), i % 3 == 0 ? CaptureKind.Clip : CaptureKind.Screenshot,
                day.AddMinutes(3 - i)), false);

        [Fact]
        public void MidnightStartsANewRowAndShortDaysClampTheColumn()
        {
            var model = new GalleryModel();
            model.Replace(Enumerable.Range(0, 6).Select(File).ToList());
            Assert.True(model.Heading(1));
            Assert.False(model.Move(0, -1));
            model.Select(3);
            model.Move(0, 1);
            Assert.Equal(5, model.Index);
            model.Move(0, -1);
            Assert.Equal(1, model.Index);
        }

        [Fact]
        public void CombinedFiltersAndRefreshRetainTheFileOrNearestSurvivor()
        {
            var model = new GalleryModel();
            var all = Enumerable.Range(0, 13).Select(File).ToList();
            model.Replace(all);
            model.Filter(2, first.Id, true);
            Assert.Equal(new[] { "12", "6", "0" }, model.Files.Select(f => f.Media.Path));
            model.Select(1);
            model.Filter(0, null, false);
            Assert.Equal(6, model.Index);
            all.RemoveAt(6);
            model.Replace(all);
            Assert.Equal("7", model.Current.Media.Path);
            model.Replace(new List<GalleryFile>());
            Assert.Null(model.Current);
            Assert.False(model.Move(0, -1));
        }

        [Fact]
        public void EqualTimesHaveStablePaths()
        {
            var model = new GalleryModel();
            model.Replace(new[] { "b", "a" }.Select(p => new GalleryFile(first,
                new Capture(p, CaptureKind.Screenshot, day), true)).ToList());
            Assert.Equal("a", model.Current.Media.Path);
            model.Filter(2, first.Id, false);
            Assert.Empty(model.Files);
            Assert.True(model.Filtered);
        }

        [Fact]
        public void TenThousandCapturesKeepTheSelectedTileInABoundedWindow()
        {
            var model = new GalleryModel();
            model.Replace(Enumerable.Range(0, 10000).Select(File).ToList());
            for (int i = 0; i < 10000; i++)
            {
                model.Select(i);
                var start = model.Start(model.FirstRow);
                var end = model.Start(model.FirstRow + GalleryModel.BufferedRows);
                Assert.True(i < model.Start(model.FirstRow + GalleryModel.PageRows));
                Assert.InRange(i, start, end - 1);
                Assert.InRange(end - start, 1, 12);
            }
            model.Select(0);
            Assert.Equal(0, model.FirstRow);
        }

        [Theory]
        [InlineData(7, 16, 900, "‹ 8 / 16 ›")]
        [InlineData(0, 25, 900, "1 / 25 ›")]
        [InlineData(24, 25, 900, "‹ 25 / 25")]
        [InlineData(7, 16, 2000, null)]
        [InlineData(0, 1, 900, null)]
        public void PositionAppearsOnlyForOverflow(int at, int total, int width, string label) =>
            Assert.Equal(label, LibraryScreen.PresetPosition(at, total, 2000, width));

        [Fact]
        public void LazyViewerUsesFilteredOrderAndKeepsOnlyTheCurrentItem()
        {
            var files = Enumerable.Range(0, 10000).Select(File).ToList();
            var items = new GalleryItems(files, day);
            Assert.Same(items[0], items[0]);
            Assert.Equal("Second", items[9999].OwnerName);
            var viewer = new CaptureViewerModel();
            viewer.Open(items, 9999, "Second");
            Assert.True(viewer.Step(-1));
            Assert.Equal("First", viewer.GameName);
            viewer.Close();
            Assert.Null(viewer.Shown);
        }

        [Fact]
        public void EmptyAndFilteredHintsMatchActions()
        {
            Assert.Contains(HintSets.For(HintPlace.Gallery, ButtonStyle.Xbox), h => h.Label == "View");
            Assert.DoesNotContain(HintSets.For(HintPlace.GalleryEmpty, ButtonStyle.Xbox), h => h.Label == "View");
            Assert.Contains(HintSets.For(HintPlace.GalleryClear, ButtonStyle.Xbox), h => h.Label == "Clear filters");
        }
    }
}
