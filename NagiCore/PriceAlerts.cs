using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    internal sealed class PriceTarget
    {
        public int AppId { get; set; }
        public string Country { get; set; }
        public string Currency { get; set; }
        public decimal Amount { get; set; }
        public long Revision { get; set; }
        public string MatchedSource { get; set; }
        public bool Pending { get; set; }

        internal bool Matches(StoreCurrency region) => Country == region.Country && Currency == region.Code;
        internal PriceTarget Copy() => (PriceTarget)MemberwiseClone();

        internal PriceTarget Edit(StoreCurrency region, decimal amount) =>
            Matches(region) && amount == Amount ? Copy() : new PriceTarget
            {
                AppId = AppId, Country = region.Country, Currency = region.Code, Amount = amount, Revision = Revision + 1
            };

        internal PriceOffer Observe(IEnumerable<PriceOffer> results, StoreCurrency region, bool keys, DateTime now)
        {
            if (!Matches(region)) return null;
            var current = results.Where(o => o.Eligible(region, keys, now)).OrderBy(o => o.Amount).ThenBy(o => o.Kind).ToList();
            var best = current.FirstOrDefault();
            if (best != null && best.Amount <= Amount)
            {
                if (MatchedSource == null) Pending = true;
                MatchedSource = best.Source;
                return best;
            }

            // Losing a source during an outage is not evidence of a price increase.
            if (current.Any(o => o.Source == MatchedSource))
            {
                MatchedSource = null;
                Pending = false;
            }
            return null;
        }
    }

    internal static class AlertMoney
    {
        internal static int Digits(string code)
        {
            switch (code)
            {
                case "JPY": case "KRW": case "CLP": case "VND": return 0;
                case "KWD": return 3;
                default: return 2;
            }
        }

        internal static decimal Step(string code) => Digits(code) == 0 ? 1m : Digits(code) == 3 ? .001m : .01m;

        internal static bool Valid(decimal value, string code) =>
            value > 0 && value <= long.MaxValue / 1000m && decimal.Round(value, Digits(code)) == value;

        internal static bool Read(string text, string code, out decimal value)
        {
            value = 0;
            var input = text?.Trim().Replace(',', '.');
            if (string.IsNullOrEmpty(input) || input.EndsWith(".", StringComparison.Ordinal)) return false;
            var point = input.IndexOf('.');
            return (point < 0 || input.Length - point - 1 <= Digits(code))
                && decimal.TryParse(input, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
                && Valid(value, code);
        }

        internal static string Format(decimal value, string code)
        {
            var number = value.ToString("F" + Digits(code), Words.Culture);
            if (Words.Language == "zh" && code == "CNY") return "¥" + number;
            if (Words.Language == "ru") return number + "\u00a0" + (code == "RUB" ? "₽" : code);
            if (Words.Language == "fr") return number + " " + (code == "CAD" ? "$ CA" : code);
            if (Words.Language == "es" || Words.Language == "de") return number + "\u00a0" + (code == "EUR" ? "\u20ac" : code);
            if (Words.Language == "pt") return (code == "BRL" ? "R$" : code) + "\u00a0" + number;
            switch (code)
            {
                case "CAD": return "C$" + number;
                case "USD": return "US$" + number;
                case "EUR": return "€" + number;
                case "GBP": return "£" + number;
                case "JPY": return "¥" + number;
                default: return number + " " + code;
            }
        }
    }

    internal enum AlertShop { Steam, Official, Keyshop }

    internal sealed class PriceOffer
    {
        internal AlertShop Kind;
        internal string Source;
        internal string Currency;
        internal string Country;
        internal decimal Amount;
        internal DateTime Until;
        internal bool Free;

        internal bool Eligible(StoreCurrency region, bool keys, DateTime now) =>
            Country == region.Country && Currency == region.Code && Until > now && !string.IsNullOrWhiteSpace(Source)
            && (Amount > 0 || Amount == 0 && Free && Kind == AlertShop.Steam) && (keys || Kind != AlertShop.Keyshop);

        internal string Label => Kind == AlertShop.Keyshop ? Words.Say("NagiCoreTextAlertKeyshop", Source.Substring(4)) : Source;
    }

    internal sealed class PriceTargetFile
    {
        private sealed class Data
        {
            public int Version { get; set; } = 1;
            public Dictionary<string, List<PriceTarget>> Accounts { get; set; } = new Dictionary<string, List<PriceTarget>>();
        }

        private static readonly object Gate = new object();
        private readonly string path;
        private readonly string account;

        internal PriceTargetFile(string folder, ulong steamId)
        {
            if (steamId == 0) throw new ArgumentOutOfRangeException(nameof(steamId));
            path = Path.Combine(folder, "wishlist-price-alerts.json");
            account = steamId.ToString(CultureInfo.InvariantCulture);
        }

        // A file Nagi cannot understand is kept aside as .bad and alerts start over, so players can set them again.
        // Failing to read the disk still throws, and the caller retries.
        private Data Read()
        {
            if (!File.Exists(path)) return new Data();
            var text = File.ReadAllText(path);
            try
            {
                var data = new JavaScriptSerializer().Deserialize<Data>(text);
                if (data?.Version == 1 && data.Accounts != null) return data;
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException) { }
            var aside = path + ".bad";
            if (File.Exists(aside)) File.Delete(aside);
            File.Move(path, aside);
            NagiLog.Info("Wishlist alerts: the alerts file could not be read; it was kept as " + Path.GetFileName(aside) + " and alerts start over");
            return new Data();
        }

        internal Dictionary<int, PriceTarget> Load()
        {
            lock (Gate)
            {
                var targets = new Dictionary<int, PriceTarget>();
                if (Read().Accounts.TryGetValue(account, out var entries) && entries != null)
                    foreach (var entry in entries)
                        if (entry != null && entry.AppId > 0 && StoreCurrencies.All.Any(entry.Matches)
                            && AlertMoney.Valid(entry.Amount, entry.Currency)) targets[entry.AppId] = entry;
                return targets;
            }
        }

        internal void Save(IEnumerable<PriceTarget> targets)
        {
            lock (Gate)
            {
                var data = Read();
                data.Accounts[account] = targets.ToList();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var temp = path + ".tmp";
                try
                {
                    File.WriteAllText(temp, new JavaScriptSerializer().Serialize(data));
                    if (File.Exists(path)) File.Replace(temp, path, null);
                    else File.Move(temp, path);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
        }
    }
}
