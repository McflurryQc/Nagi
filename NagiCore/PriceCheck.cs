using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nagi.Core
{
    public enum PriceVerdict { None, CheaperElsewhere, HistoricalLow, GoodPrice, WaitForSale }

    public enum PriceSource { GgDeals, CheapShark }

    // What a price source knows about one game, in its own currency. Keyshop prices come only from GG.deals.
    public sealed class PriceCheck
    {
        public PriceSource Source { get; set; }
        public string Currency { get; set; }
        public decimal? BestRetail { get; set; }
        public decimal? LowRetail { get; set; }
        public decimal? BestKeyshop { get; set; }
        public decimal? LowKeyshop { get; set; }
        public string Url { get; set; }

        public bool HasPrices => BestRetail.HasValue || LowRetail.HasValue || BestKeyshop.HasValue || LowKeyshop.HasValue;

        public bool SameCurrency(StoreCurrency currency) => currency != null && string.Equals(Currency, currency.Code, StringComparison.OrdinalIgnoreCase);

        public PriceVerdict VerdictFor(long steamCents, StoreCurrency currency) =>
            steamCents > 0 && SameCurrency(currency) ? PriceVerdicts.Decide(steamCents / 100m, BestRetail, LowRetail) : PriceVerdict.None;
    }

    public static class PriceVerdicts
    {
        // s: Steam's price now, r: the lowest official price elsewhere now, h: the historical official low.
        public static PriceVerdict Decide(decimal s, decimal? r, decimal? h)
        {
            if (s <= 0) return PriceVerdict.None;
            if (r > 0 && r.Value <= 0.95m * s) return PriceVerdict.CheaperElsewhere;
            if (!(h > 0)) return PriceVerdict.None;
            if (s <= 1.02m * h.Value) return PriceVerdict.HistoricalLow;
            if (s <= 1.15m * h.Value) return PriceVerdict.GoodPrice;
            return PriceVerdict.WaitForSale;
        }

        public static bool IsHistoricalLow(long steamCents, PriceCheck check, StoreCurrency currency) =>
            check != null && steamCents > 0 && check.SameCurrency(currency) && check.LowRetail > 0 && steamCents / 100m <= 1.02m * check.LowRetail.Value;

        public static int PercentLess(decimal steam, decimal other)
        {
            if (steam <= 0 || other < 0 || other >= steam) return 0;
            return (int)Math.Round((steam - other) * 100 / steam, MidpointRounding.AwayFromZero);
        }

        public static string English(PriceVerdict verdict) => Words.English(LabelKey(verdict));

        internal static string LabelKey(PriceVerdict verdict)
        {
            switch (verdict)
            {
                case PriceVerdict.CheaperElsewhere: return "NagiCoreTextCheaperElsewhere";
                case PriceVerdict.HistoricalLow: return "NagiCoreTextHistoricalLow";
                case PriceVerdict.GoodPrice: return "NagiCoreTextGoodPrice";
                case PriceVerdict.WaitForSale: return "NagiCoreTextWaitForASale";
                default: return null;
            }
        }

        private static readonly HashSet<string> OwnRegions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AU", "BE", "BR", "CA", "CH", "DE", "ES", "FI", "FR", "GB", "IE", "IT", "NL", "NO", "PL", "US"
        };

        private static readonly HashSet<string> EuroRegion = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "AT", "PT" };

        public static string GgDealsRegion(string country)
        {
            if (country != null && OwnRegions.Contains(country)) return country.ToLowerInvariant();
            return country != null && EuroRegion.Contains(country) ? "eu" : "us";
        }

        public static decimal? Amount(object value)
        {
            if (value == null) return null;
            return decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) && amount >= 0
                ? amount
                : (decimal?)null;
        }
    }
}
