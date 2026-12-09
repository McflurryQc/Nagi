using System.Threading.Tasks;
using System.Windows.Media;
using Xunit;

namespace Nagi.Core.Tests
{
    public class FriendTileArtTests
    {
        [Fact]
        public async Task RebuiltTilesShareThePendingLibraryPictureAndThenReceiveItImmediately()
        {
            var library = new TaskCompletionSource<ImageSource>();
            var requests = 0;
            var art = new FriendTileArt(id =>
            {
                requests++;
                return library.Task;
            }, id => throw new Xunit.Sdk.XunitException("A library picture should skip the header"));

            var first = art.Get(42);
            var rebuilt = art.Get(42);
            Assert.False(first.IsCompleted);
            var picture = new DrawingImage();
            picture.Freeze();
            library.SetResult(picture);
            Assert.Same(picture, await first);
            Assert.Same(picture, await rebuilt);
            var cached = art.Get(42);
            Assert.True(cached.IsCompleted);
            Assert.Same(picture, await cached);
            Assert.Equal(1, requests);
        }

        [Fact]
        public async Task MissingBackgroundFallsBackToTheHeaderAndOnlySuccessIsCachedPerApp()
        {
            var requests = new System.Collections.Generic.List<string>();
            ImageSource header = null;
            var art = new FriendTileArt(id =>
            {
                requests.Add("library " + id);
                return Task.FromResult<ImageSource>(null);
            }, id =>
            {
                requests.Add("header " + id);
                return Task.FromResult(header);
            });

            Assert.Null(await art.Get(42));
            header = new DrawingImage();
            Assert.Same(header, await art.Get(42));
            Assert.Same(header, await art.Get(42));
            header = new DrawingImage();
            Assert.Same(header, await art.Get(43));
            Assert.Equal(new[] { "library 42", "header 42", "library 42", "header 42", "library 43", "header 43" }, requests);
        }
    }
}
