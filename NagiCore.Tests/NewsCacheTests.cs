using System;
using System.IO;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class NewsCacheTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "nagi-news-" + Guid.NewGuid().ToString("N"));
        private static readonly DateTime SavedAt = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void PostsAndReaderBlocksSurviveRestartAndStayWithTheirGame()
        {
            const string picture = "https://example.test/picture.jpg";
            const string header = "https://example.test/header.jpg";
            var post = new NewsPost("post-id", "Mise à jour", "https://example.test/post", SavedAt.ToLocalTime(),
                NewsKind.PatchNotes, new[] { new NewsBlock(NewsBlockKind.Heading, "Résumé"), new NewsBlock(NewsBlockKind.Video, pictureUrl: picture) },
                picture, "Nouveau contenu", header);
            var cache = new NewsCache(folder, () => SavedAt);
            cache.Keep(10, new NewsRead(NewsState.Posts, new[] { post }));
            cache.Keep(20, new NewsRead(NewsState.Empty));

            var reopened = new NewsCache(folder, () => SavedAt.AddHours(23));
            Assert.True(reopened.TryGet(10, out var saved, out var fresh));
            Assert.True(fresh);
            Assert.Equal(NewsState.Posts, saved.State);
            var restored = Assert.Single(saved.Posts);
            Assert.Equal(post.Id, restored.Id);
            Assert.Equal(post.Title, restored.Title);
            Assert.Equal(post.Url, restored.Url);
            Assert.Equal(post.Date, restored.Date);
            Assert.Equal(post.Kind, restored.Kind);
            Assert.Equal(post.PictureUrl, restored.PictureUrl);
            Assert.Equal(post.Summary, restored.Summary);
            Assert.Equal(post.HeaderUrl, restored.HeaderUrl);
            Assert.Collection(restored.Blocks,
                heading =>
                {
                    Assert.Equal(NewsBlockKind.Heading, heading.Kind);
                    Assert.Equal("Résumé", heading.Text);
                },
                video =>
                {
                    Assert.Equal(NewsBlockKind.Video, video.Kind);
                    Assert.Equal(picture, video.PictureUrl);
                });
            Assert.True(reopened.TryGet(20, out var empty, out var emptyFresh));
            Assert.True(emptyFresh);
            Assert.Equal(NewsState.Empty, empty.State);
            Assert.Empty(empty.Posts);
            Assert.False(reopened.TryGet(30, out _, out _));
        }

        [Fact]
        public void UnreadableDataIsAMissAndCanBeReplaced()
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "10.json"), "{");
            var cache = new NewsCache(folder, () => SavedAt);

            Assert.False(cache.TryGet(10, out _, out _));
            cache.Keep(10, new NewsRead(NewsState.Empty));

            var reopened = new NewsCache(folder, () => SavedAt);
            Assert.True(reopened.TryGet(10, out var saved, out var fresh));
            Assert.True(fresh);
            Assert.Equal(NewsState.Empty, saved.State);
        }

        public void Dispose()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
