using System.Linq;
using Xunit;

namespace Nagi.Core.Tests
{
    public class PriceCheckTests
    {
        private static readonly StoreCurrency Canada = StoreCurrencies.For("CA", null);

        [Theory]
        [InlineData(9.99, 9.99, 9.89, PriceVerdict.HistoricalLow)]
        [InlineData(29.99, 24.99, 19.99, PriceVerdict.CheaperElsewhere)]
        [InlineData(59.99, 59.99, 19.99, PriceVerdict.WaitForSale)]
        [InlineData(20.00, 19.00, 10.00, PriceVerdict.CheaperElsewhere)]
        [InlineData(20.00, 19.01, 10.00, PriceVerdict.WaitForSale)]
        [InlineData(10.20, null, 10.00, PriceVerdict.HistoricalLow)]
        [InlineData(10.21, null, 10.00, PriceVerdict.GoodPrice)]
        [InlineData(11.50, null, 10.00, PriceVerdict.GoodPrice)]
        [InlineData(11.51, null, 10.00, PriceVerdict.WaitForSale)]
        public void TheFirstRuleThatAppliesGivesTheVerdict(double steam, double? elsewhere, double? low, PriceVerdict expected)
        {
            Assert.Equal(expected, PriceVerdicts.Decide((decimal)steam, (decimal?)elsewhere, (decimal?)low));
        }

        [Fact]
        public void OnlySteamsPriceKnownGivesNoVerdict()
        {
            Assert.Equal(PriceVerdict.None, PriceVerdicts.Decide(19.99m, null, null));
            Assert.Equal(PriceVerdict.None, PriceVerdicts.Decide(19.99m, 19.99m, null));
        }

        [Fact]
        public void PercentLessIsWholeAndOnlyWhenCheaper()
        {
            Assert.Equal(28, PriceVerdicts.PercentLess(32.09m, 23.26m));
            Assert.Equal(40, PriceVerdicts.PercentLess(40m, 24m));
            Assert.Equal(0, PriceVerdicts.PercentLess(20m, 20m));
            Assert.Equal(0, PriceVerdicts.PercentLess(20m, 25m));
        }

        [Fact]
        public void EveryStoreCountryHasAGgDealsRegion()
        {
            var regions = new[] { "au", "be", "br", "ca", "ch", "de", "es", "fi", "fr", "gb", "ie", "it", "nl", "no", "pl", "us", "eu" };
            Assert.All(StoreCurrencies.All, c => Assert.Contains(PriceVerdicts.GgDealsRegion(c.Country), regions));
            Assert.Equal("eu", PriceVerdicts.GgDealsRegion("AT"));
            Assert.Equal("eu", PriceVerdicts.GgDealsRegion("PT"));
            Assert.Equal("pl", PriceVerdicts.GgDealsRegion("PL"));
            Assert.Equal("us", PriceVerdicts.GgDealsRegion("PH"));
            Assert.Equal("us", PriceVerdicts.GgDealsRegion(null));
        }

        [Fact]
        public void NoVerdictAcrossCurrencies()
        {
            var dollars = new PriceCheck { Currency = "USD", BestRetail = 5m, LowRetail = 4m };
            var canadian = new PriceCheck { Currency = "CAD", BestRetail = 5m, LowRetail = 4m };

            Assert.Equal(PriceVerdict.None, dollars.VerdictFor(2999, Canada));
            Assert.Equal(PriceVerdict.CheaperElsewhere, canadian.VerdictFor(2999, Canada));
            Assert.False(PriceVerdicts.IsHistoricalLow(400, dollars, Canada));
            Assert.True(PriceVerdicts.IsHistoricalLow(400, canadian, Canada));
        }

        [Fact]
        public void AWishlistTileIsAtItsLowWithinTwoPercent()
        {
            var check = new PriceCheck { Currency = "CAD", LowRetail = 10m };

            Assert.True(PriceVerdicts.IsHistoricalLow(1020, check, Canada));
            Assert.False(PriceVerdicts.IsHistoricalLow(1021, check, Canada));
            Assert.False(PriceVerdicts.IsHistoricalLow(1000, null, Canada));
            Assert.False(PriceVerdicts.IsHistoricalLow(1000, new PriceCheck { Currency = "CAD", BestRetail = 5m }, Canada));
        }

        [Fact]
        public void EveryVerdictHasWords()
        {
            var verdicts = new[] { PriceVerdict.CheaperElsewhere, PriceVerdict.HistoricalLow, PriceVerdict.GoodPrice, PriceVerdict.WaitForSale };
            Assert.Equal(4, verdicts.Select(PriceVerdicts.English).Distinct().Count());
            Assert.Null(PriceVerdicts.English(PriceVerdict.None));
        }
    }
}
