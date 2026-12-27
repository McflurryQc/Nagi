using System;
using System.Globalization;

namespace Nagi.Core
{
    // One way to write a date on every screen: "December 10", with the year only when it isn't this year,
    // and "December 10 · 10:31 AM" when the time matters.
    public static class Dates
    {
        // Steam's store answers in English (Nagi asks for l=english), as "Oct 26, 2018" or "26 Oct, 2018".
        private static readonly string[] SteamFormats =
        {
            "MMM d, yyyy", "d MMM, yyyy", "MMMM d, yyyy", "d MMMM, yyyy", "d MMM yyyy", "d MMMM yyyy"
        };

        public static string Day(DateTime date, DateTime now) =>
            date.ToString(Words.Say(date.Year == now.Year ? "NagiCoreTextMonthAndDay" : "NagiCoreTextFullDate"), Words.Culture);

        internal static string WeekdayAndDate(DateTime date, bool abbreviated)
        {
            var weekday = date.ToString(abbreviated ? "ddd" : "dddd", Words.Culture);
            if (Words.Language == "zh") return Day(date, date) + " " + weekday;
            if (abbreviated) return weekday + " " + date.ToString(Words.Culture.DateTimeFormat.MonthDayPattern, Words.Culture);
            return weekday + (Words.Language == "fr" ? " " : ", ") + Day(date, date);
        }

        // Nagi Core sets this to Windows' own culture so every time follows the player's 12 or 24-hour choice; without
        // it (tests, Nagi Core inactive) times follow Playnite's language.
        internal static Func<CultureInfo> TimeCulture;

        public static string Time(DateTime date) => Clock(date, TimeCulture?.Invoke() ?? Words.Culture);

        public static string Clock(DateTime date, CultureInfo culture) => date.ToString(culture.DateTimeFormat.ShortTimePattern, culture);

        public static string WithTime(string day, DateTime date) => Words.Say("NagiCoreTextDateAndTime", day, Time(date));

        public static string DayAndTime(DateTime date, DateTime now) => WithTime(Day(date, now), date);

        // A date Steam wrote is rewritten in Nagi's form; anything else ("Q1 2027", "Coming soon") stays as Steam wrote it.
        public static string Steam(string text, DateTime now) =>
            DateTime.TryParseExact(text?.Trim(), SteamFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? Day(date, now) : text;
    }
}
