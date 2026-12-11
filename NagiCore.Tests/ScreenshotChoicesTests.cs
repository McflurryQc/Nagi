using System;
using System.IO;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class ScreenshotChoicesTests : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "nagi-shot-choices-" + Guid.NewGuid());

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("-5")]
        [InlineData("+5")]
        [InlineData("0")]
        [InlineData("4.2")]
        [InlineData("game/42")]
        [InlineData("2147483648")]
        public void RejectsInvalidIds(string input) => Assert.Null(ScreenshotChoice.Pin(ScreenshotSource.Steam, input));

        [Fact]
        public void SavesReloadsAndClearsEachGameIndependently()
        {
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            var choices = new ScreenshotChoices(folder);
            Assert.Same(ScreenshotChoice.Automatic, choices.Get(first));
            Assert.True(choices.Save(first, ScreenshotChoice.Pin(ScreenshotSource.Igdb, " 0042 ")));
            Assert.True(choices.Save(second, ScreenshotChoice.Hidden));

            var reopened = new ScreenshotChoices(folder);
            Assert.Equal(ScreenshotSource.Igdb, reopened.Get(first).Source);
            Assert.Equal(42, reopened.Get(first).Id);
            Assert.Same(ScreenshotChoice.Hidden, reopened.Get(second));
            Assert.True(reopened.Save(first, ScreenshotChoice.Automatic));
            Assert.Same(ScreenshotChoice.Automatic, new ScreenshotChoices(folder).Get(first));
            Assert.Same(ScreenshotChoice.Hidden, new ScreenshotChoices(folder).Get(second));
        }

        [Fact]
        public void BadEntryFallsBackWithoutAffectingOtherGames()
        {
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "screenshot-sources.json"),
                $"{{\"{first}\":[],\"{second}\":\"steam:42\"}}");

            var choices = new ScreenshotChoices(folder);
            Assert.Same(ScreenshotChoice.Automatic, choices.Get(first));
            Assert.Equal(42, choices.Get(second).Id);
        }

        public void Dispose()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
