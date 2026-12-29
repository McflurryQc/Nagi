using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Xunit;

namespace Nagi.Core.Tests
{
    public class BoundPicturesTests
    {
        private static BitmapSource Image()
        {
            var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Gray8, null, new byte[1], 1);
            image.Freeze();
            return image;
        }

        private static void Publish() =>
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        [Fact]
        public void StoreSharesPendingDecodesAndReloadsEvictedPostersOnRebind()
        {
            var reads = new List<string>();
            var pictures = new BoundPictures(1, key =>
            {
                reads.Add(key);
                return Task.FromResult(Image());
            });
            StoreTile Tile(string url) => new StoreTile(new StoreGame { Picture = url }, false) { Posters = pictures };
            var first = Tile("poster");
            var duplicate = Tile("poster");
            var other = Tile("Poster");
            int changes = 0;
            first.PropertyChanged += (s, e) => changes++;
            duplicate.PropertyChanged += (s, e) => changes++;

            Assert.Empty(reads);
            Assert.Null(first.Picture);
            Assert.Null(duplicate.Picture);
            Assert.Null(first.Picture);
            Publish();
            Assert.Equal(2, changes);
            var original = first.Picture;
            Assert.NotNull(original);
            Assert.Same(original, duplicate.Picture);
            Assert.Null(other.Picture);
            Publish();
            Assert.NotSame(original, other.Picture);
            Assert.Same(original, first.PagePicture);
            Assert.Null(first.Picture);
            Publish();
            Assert.NotNull(first.Picture);
            Assert.NotSame(original, first.Picture);
            Assert.Equal(new[] { "poster", "Poster", "poster" }, reads);
        }

        [Fact]
        public void AchievementRowsLoadOnlyOnReadAndRevisitAfterEviction()
        {
            var reads = new List<string>();
            var covers = new BoundPictures(1, path =>
            {
                reads.Add(path);
                return Task.FromResult(Image());
            });
            var game = new TrophySet(Guid.NewGuid(), "Test", new[] { new Trophy() });
            TrophyGameRow Row(string path) => new TrophyGameRow(game, path, DateTime.Now) { Covers = covers };
            var first = Row("one");
            var second = Row("two");
            Assert.Null(Row(null).Cover);
            Assert.Empty(reads);
            Assert.Null(first.Cover);
            Publish();
            Assert.NotNull(first.Cover);
            Assert.Single(reads);
            Assert.Null(second.Cover);
            Publish();
            Assert.NotNull(second.Cover);
            Assert.Null(first.Cover);
            Publish();
            Assert.NotNull(first.Cover);
            Assert.Equal(new[] { "one", "two", "one" }, reads);
        }

        [Fact]
        public void MissingIconDoesNotLoopAndCanRecoverOnRebind()
        {
            int calls = 0;
            var trophy = new Trophy { Icon = "local" };
            var tile = new TrophyTile(new TrophySet(Guid.NewGuid(), "Test", new[] { trophy }), trophy)
            {
                Icons = new BoundPictures(1, path => Task.FromResult(++calls == 1 ? null : Image()))
            };
            var changes = new List<string>();
            tile.PropertyChanged += (s, e) => changes.Add(e.PropertyName);
            Assert.False(tile.HasIcon);
            Publish();
            Assert.Empty(changes);
            Assert.Null(tile.Icon);
            Publish();
            Assert.True(tile.HasIcon);
            Assert.NotNull(tile.Icon);
            Assert.Equal(2, calls);
            Assert.Equal(new[] { "Icon", "HasIcon" }, changes);
        }
    }
}
