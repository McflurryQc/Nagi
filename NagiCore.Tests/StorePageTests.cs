using Xunit;

namespace Nagi.Core.Tests
{
    public class StorePageTests
    {
        [Fact]
        public void TheMainButtonFollowsTheGame()
        {
            Assert.Equal(StoreMainButton.Play, StorePageText.Main(new StoreGame { Price = "$9.99" }, true));
            Assert.Equal(StoreMainButton.GetItFree, StorePageText.Main(new StoreGame { IsFree = true }, false));
            Assert.Equal(StoreMainButton.GetItFree, StorePageText.Main(new StoreGame { IsFree = true, FreeToKeep = true, Discount = 100 }, false));
            Assert.Equal(StoreMainButton.ViewInSteam, StorePageText.Main(new StoreGame { Release = "Coming soon" }, false));
            Assert.Equal(StoreMainButton.BuyInSteam, StorePageText.Main(new StoreGame { Price = "$19.99" }, false));
            Assert.Equal("Buy in Steam", StorePageText.English(StoreMainButton.BuyInSteam));
        }

        [Fact]
        public void ReviewsUseSteamsWords()
        {
            Assert.Null(StorePageText.ReviewWords(100, 9));
            Assert.Equal("Overwhelmingly positive", StorePageText.ReviewWords(96, 12000));
            Assert.Equal("Very positive", StorePageText.ReviewWords(94, 3000));
            Assert.Equal("Positive", StorePageText.ReviewWords(85, 20));
            Assert.Equal("Mostly positive", StorePageText.ReviewWords(72, 800));
            Assert.Equal("Mixed", StorePageText.ReviewWords(55, 800));
            Assert.Equal("Mostly negative", StorePageText.ReviewWords(30, 800));
            Assert.Equal("Overwhelmingly negative", StorePageText.ReviewWords(10, 800));
            Assert.Equal("Very positive · 94%", StorePageText.Reviews(94, 3000));
        }

        [Fact]
        public void FactsLeaveOutWhatSteamDoesntGive()
        {
            Assert.Equal("Oct 26, 2018  ·  Action, Adventure  ·  Rockstar Games",
                StorePageText.Facts("Oct 26, 2018", new[] { "Action", "Adventure" }, "Rockstar Games"));
            Assert.Equal("Oct 26, 2018", StorePageText.Facts("Oct 26, 2018", new string[0], null));
        }
    }
}
