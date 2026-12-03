using Nagi.Core;
using Xunit;

namespace Nagi.Core.Tests
{
    public class LetterRailTests
    {
        [Theory]
        [InlineData("Hollow Knight", "H")]
        [InlineData("  zelda", "Z")]
        [InlineData("Ōkami", "O")]
        [InlineData("Écho", "E")]
        [InlineData("007 First Light", "#")]
        [InlineData("[PROTOTYPE]", "#")]
        [InlineData("大神", "#")]
        [InlineData("", "#")]
        [InlineData(null, "#")]
        public void LetterOfANameIsItsBareFirstLetter(string name, string expected) => Assert.Equal(expected, LetterRail.LetterOf(name));

        [Fact]
        public void LettersFollowTheListOrderOnce()
        {
            var names = new[] { "007 First Light", "Alan Wake", "Anno", "Ōkami", "Outer Wilds", "Zelda" };

            Assert.Equal(new[] { "#", "A", "O", "Z" }, LetterRail.Letters(names));
        }

        [Fact]
        public void FirstWithFindsTheFirstGameOfALetter()
        {
            var names = new[] { "Zelda", "Stray", "Silksong", "Celeste" };

            Assert.Equal(1, LetterRail.FirstWith(names, "S"));
            Assert.Equal(-1, LetterRail.FirstWith(names, "Q"));
        }
    }
}
