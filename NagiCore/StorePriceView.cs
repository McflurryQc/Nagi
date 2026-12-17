using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Nagi.Core
{
    public sealed class PriceTile
    {
        public string Label { get; set; }
        public string Price { get; set; }
        public string Percent { get; set; }
        public bool HasPercent => Percent != null;
        public string Note { get; set; }
        public bool HasNote => Note != null;
    }

    // The price check as the store page and All prices show it: the verdict beside Steam's price, then tiles for other
    // shops, keyshops and the lowest ever, each with "-N%" when below Steam's price in the same currency.
    public sealed class StorePriceView
    {
        public PriceVerdict Verdict { get; private set; }
        public string VerdictKind => Verdict.ToString();
        public string VerdictText { get; private set; }
        public string VerdictDetail { get; private set; }
        public bool HasVerdict => Verdict != PriceVerdict.None;
        public List<PriceTile> Tiles { get; } = new List<PriceTile>();
        public string Credit { get; private set; }
        public string GgDealsUrl { get; private set; }

        public static StorePriceView Build(PriceCheck check, StoreGame game, StoreCurrency currency, bool keyshops)
        {
            if (check == null || game == null) return null;
            var same = check.SameCurrency(currency);
            var steam = game.PriceCents > 0 ? game.PriceCents / 100m : 0m;
            var view = new StorePriceView
            {
                Verdict = check.VerdictFor(game.PriceCents, currency),
                Credit = Words.Say(check.Source == PriceSource.GgDeals ? "NagiCoreTextPricesFromGGDeals" : "NagiCoreTextPricesFromCheapShark"),
                GgDealsUrl = check.Source == PriceSource.GgDeals ? check.Url : null
            };
            view.VerdictText = PriceVerdicts.LabelKey(view.Verdict) == null ? null : Words.Say(PriceVerdicts.LabelKey(view.Verdict));
            if (view.Verdict == PriceVerdict.CheaperElsewhere) view.VerdictDetail = Format(check.BestRetail.Value, check.Currency, game.Price, same);
            if (view.Verdict == PriceVerdict.WaitForSale) view.VerdictDetail = Words.Say("NagiCoreTextLowest0", Format(check.LowRetail.Value, check.Currency, game.Price, same));

            PriceTile Tile(string label, decimal? amount)
            {
                if (amount == null) return null;
                var percent = same ? PriceVerdicts.PercentLess(steam, amount.Value) : 0;
                return new PriceTile
                {
                    Label = Words.Say(label),
                    Price = Format(amount.Value, check.Currency, game.Price, same),
                    Percent = percent > 0 ? "-" + percent + "%" : null
                };
            }

            var tiles = new List<PriceTile> { Tile("NagiCoreTextOtherShops", check.BestRetail) };
            if (keyshops) tiles.Add(Tile("NagiCoreTextKeyshops", check.BestKeyshop));
            var lowest = Tile("NagiCoreTextLowestEver", check.LowRetail);
            if (lowest != null && keyshops && check.LowKeyshop.HasValue)
            {
                lowest.Note = Words.Say("NagiCoreTextKeyshops0", Format(check.LowKeyshop.Value, check.Currency, game.Price, same));
            }

            tiles.Add(lowest);
            view.Tiles.AddRange(tiles.Where(t => t != null));
            return view.Tiles.Count == 0 && !view.HasVerdict ? null : view;
        }

        // In Steam's own currency the amount is written the way Steam writes its price ("C$ 8.77", "8,77€", "¥ 1,700");
        // in another currency it carries its code ("19.99 USD").
        public static string Format(decimal amount, string code, string steamPrice, bool sameCurrency)
        {
            if (sameCurrency && steamPrice != null)
            {
                var written = LikeSteam(amount, steamPrice);
                if (written != null) return written;
            }

            return amount.ToString("N2", Words.Culture) + " " + code;
        }

        private static readonly Regex Number = new Regex(@"\d(?:[\d.,\s  ']*\d)?", RegexOptions.Compiled);
        private static readonly Regex Cents = new Regex(@"[.,]\d{2}$", RegexOptions.Compiled);

        private static readonly Regex NoCents = new Regex(@"[.,]00(?=\D*$)", RegexOptions.Compiled);

        // A round amount written like Steam's price, without ".00": "C$ 13", "13â‚¬".
        public static string LikeSteamWhole(decimal amount, string steamPrice)
        {
            var written = LikeSteam(amount, steamPrice);
            return written == null ? null : NoCents.Replace(written, "");
        }

        public static string LikeSteam(decimal amount, string steamPrice)
        {
            var match = Number.Match(steamPrice);
            if (!match.Success) return null;
            var number = match.Value;
            var cents = Cents.Match(number);
            var decimalMark = cents.Success ? number[cents.Index] : (char?)null;
            var whole = cents.Success ? number.Substring(0, cents.Index) : number;
            var groupMark = whole.FirstOrDefault(c => !char.IsDigit(c));
            var rounded = decimalMark == null ? Math.Round(amount, 0, MidpointRounding.AwayFromZero) : Math.Round(amount, 2, MidpointRounding.AwayFromZero);
            var digits = Math.Truncate(rounded).ToString("0", CultureInfo.InvariantCulture);
            var grouped = new StringBuilder();
            for (var i = 0; i < digits.Length; i++)
            {
                if (i > 0 && (digits.Length - i) % 3 == 0 && groupMark != default(char)) grouped.Append(groupMark);
                grouped.Append(digits[i]);
            }

            if (decimalMark != null)
            {
                var fraction = (int)((rounded - Math.Truncate(rounded)) * 100);
                grouped.Append(decimalMark.Value).Append(fraction.ToString("00", CultureInfo.InvariantCulture));
            }

            return steamPrice.Substring(0, match.Index) + grouped + steamPrice.Substring(match.Index + match.Length);
        }
    }
}
