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
            Assert.Equal("Buy on Steam", StorePageText.English(StoreMainButton.BuyInSteam));
        }

        [Fact]
        public void APageOpenedFromActivityShowsPricesWhenTheOfferArrives()
        {
            var game = new StoreGame { AppId = 100, Name = "Friend's game" };
            var page = new StorePageModel(new StoreTile(game, false), showOffer: false);

            Assert.Equal(game.Name, page.Name);
            Assert.Null(page.Price);
            Assert.Equal(StoreMainButton.ViewInSteam, StorePageText.Main(page.Game, false));

            var offer = new StoreGame { AppId = game.AppId, Name = game.Name, Price = "$9.99", OldPrice = "$19.99", Discount = 50 };
            page.SetOffer(offer);

            Assert.Same(offer, page.Game);
            Assert.Equal("$9.99", page.Price);
            Assert.Equal("$19.99", page.OldPrice);
            Assert.Equal("-50%", page.Discount);
            Assert.Equal(StoreMainButton.BuyInSteam, StorePageText.Main(page.Game, false));
        }

        [Fact]
        public void OwningDlcReplacesItsOfferWithoutTurningItIntoAPlayableGame()
        {
            var game = new StoreGame { Price = "$19.99", OldPrice = "$29.99", Discount = 33 };
            var tile = new StoreTile(game, false);
            var page = new StorePageModel(tile) { SaleEnds = "Sale ends tomorrow" };

            page.SetDlcOwned(true);

            Assert.True(tile.HasOwnershipBadge);
            Assert.Equal("Owned", tile.OwnershipText);
            Assert.Null(tile.PriceText);
            Assert.Equal("Owned", page.Price);
            Assert.Null(page.SaleEnds);
            Assert.False(page.HasOldPrice);
            Assert.False(page.HasDiscount);
            Assert.Equal(StoreMainButton.ViewInSteam, StorePageText.Main(game, false, page.DlcOwned));

            page.SetDlcOwned(false);

            Assert.False(tile.HasOwnershipBadge);
            Assert.Equal("$19.99", page.Price);
            Assert.Equal("Sale ends tomorrow", page.SaleEnds);
            Assert.True(page.HasOldPrice);
            Assert.True(page.HasDiscount);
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
            Assert.Equal("Oct 26, 2018 · Action, Adventure · Rockstar Games",
                StorePageText.Facts("Oct 26, 2018", new[] { "Action", "Adventure" }, "Rockstar Games"));
            Assert.Equal("Oct 26, 2018", StorePageText.Facts("Oct 26, 2018", new string[0], null));
        }

        [Fact]
        public void StoreDetailsPreferTheFirstUsableHighlightedTrailer()
        {
            const string json = @"{""12"":{""data"":{""movies"":[
                {""hls_h264"":""https://video.akamai.steamstatic.com/first.m3u8"",""thumbnail"":""https://shared.steamstatic.com/first.jpg""},
                {""highlight"":true,""hls_h264"":""https://unrelated.example/video.m3u8""},
                {""highlight"":true,""hls_h264"":""https://video.akamai.steamstatic.com/featured.m3u8?t=12"",""thumbnail"":""https://shared.steamstatic.com/featured.jpg?t=12""},
                {""highlight"":true,""hls_h264"":""https://video.akamai.steamstatic.com/another.m3u8""}
            ]}}}";

            var details = StoreDetails.Parse(json, 12);
            Assert.Equal("https://video.akamai.steamstatic.com/featured.m3u8?t=12", details.Trailer.AbsoluteUri);
            Assert.Equal("https://shared.steamstatic.com/featured.jpg?t=12", details.TrailerThumbnail.AbsoluteUri);
        }

        [Fact]
        public void StoreDetailsAcceptAnOlderSteamMp4WithoutUsingAMicrotrailer()
        {
            const string json = @"{""12"":{""data"":{""movies"":[
                {""webm"":{""max"":""https://video.akamai.steamstatic.com/trailer.webm""}},
                {""mp4"":{""480"":""http://video.akamai.steamstatic.com/legacy.mp4""}}
            ]}}}";

            Assert.Equal("https://video.akamai.steamstatic.com/legacy.mp4", StoreDetails.Parse(json, 12).Trailer.AbsoluteUri);
            Assert.Null(StoreDetails.Parse(json, 12).TrailerThumbnail);
            Assert.Null(StoreDetails.Parse(@"{""12"":{""data"":{}}}", 12).Trailer);
            Assert.Null(StoreDetails.Parse(@"{""12"":{""data"":{""movies"":[{""microtrailer"":""https://video.akamai.steamstatic.com/microtrailer.mp4""}]}}}", 12).Trailer);
        }
    }
}
