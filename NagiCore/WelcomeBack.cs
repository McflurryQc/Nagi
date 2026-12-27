using System;
using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    public sealed class WelcomeBack : Observable
    {
        private WelcomeBack(DateTime end, DateTime now)
        {
            EndUtc = end;
            DaysAway = (now - end).Days;
        }

        internal DateTime EndUtc { get; }
        internal int DaysAway { get; }
        internal DateTime? StartUtc { get; private set; }
        internal Trophy[] Unlocks { get; private set; } = Array.Empty<Trophy>();
        public CaptureItem Preview { get; private set; }
        internal NewsPost Patch { get; private set; }
        internal bool HasDetails => StartUtc.HasValue || Patch != null;

        internal static WelcomeBack From(DateTime now, DateTime? lastPlayed, bool running,
            IEnumerable<PlaySession> sessions, IEnumerable<Trophy> trophies, IEnumerable<Capture> captures)
        {
            if (running) return null;
            now = now.ToUniversalTime();
            DateTime? start = null;
            var end = lastPlayed.GetValueOrDefault() == default ? DateTime.MinValue : lastPlayed.Value.ToUniversalTime();
            foreach (var session in sessions ?? Array.Empty<PlaySession>())
            {
                if (session.Start == default || session.Seconds == 0) continue;
                var from = session.Start.ToUniversalTime();
                if (session.Seconds > (ulong)((DateTime.MaxValue.Ticks - from.Ticks) / TimeSpan.TicksPerSecond)) continue;
                var until = from.AddSeconds(session.Seconds);
                if (until < end) continue;
                start = from;
                end = until;
            }
            if (end == DateTime.MinValue || (now - end).TotalDays < 30) return null;

            var result = new WelcomeBack(end, now) { StartUtc = start };
            if (!start.HasValue) return result;
            bool During(DateTime at) => at >= start.Value && at <= end;
            result.Unlocks = (trophies ?? Array.Empty<Trophy>())
                .Where(t => t.Unlocked && t.UnlockedAt.HasValue && During(t.UnlockedAt.Value.ToUniversalTime()))
                .OrderByDescending(t => t.UnlockedAt.Value.ToUniversalTime()).ToArray();
            var latest = captures?.Where(c => During(c.Taken.ToUniversalTime()))
                .OrderByDescending(c => c.Taken.ToUniversalTime()).FirstOrDefault();
            if (latest != null) result.Preview = new CaptureItem(latest, now.ToLocalTime());
            return result;
        }

        internal void UpdateNews(IEnumerable<NewsPost> posts, DateTime now)
        {
            var local = EndUtc.ToLocalTime();
            var utcNow = now.ToUniversalTime();
            bool precise = StartUtc.HasValue || local.TimeOfDay != TimeSpan.Zero;
            Patch = posts?.Where(p => p.Kind == NewsKind.PatchNotes && p.Date != default &&
                    !string.IsNullOrWhiteSpace(p.Title) && p.Date.ToUniversalTime() > EndUtc &&
                    p.Date.ToUniversalTime() <= utcNow &&
                    (precise || p.Date.ToLocalTime().Date > local.Date))
                .OrderByDescending(p => p.Date.ToUniversalTime()).FirstOrDefault();
            Notify(nameof(HasPatch));
            Notify(nameof(PatchLabel));
            Notify(nameof(PatchTitle));
            Notify(nameof(Headline));
            Notify(nameof(Detail));
        }

        public string Title => Words.Say("NagiCoreTextWelcomeBack");
        public string Date => Dates.Day(EndUtc.ToLocalTime(), DateTime.Now);
        public string Away => Words.Say("NagiCoreTextLastPlayed0", Words.Say("NagiCoreText0DaysAgo", DaysAway));
        public bool DurationKnown => StartUtc.HasValue;
        public string Duration => StartUtc.HasValue ? MetaText.Duration((ulong)(EndUtc - StartUtc.Value).TotalSeconds) : null;
        public string SessionLabel => Words.Say(StartUtc.HasValue ? "NagiCoreTextRecapSession" : "NagiCoreTextLastPlayed");

        // "Tuesday, November 10" over "8:12 PM – 10:26 PM · 2 h 14 min", as in the recap mockup.
        public string SessionDay => StartUtc.HasValue ? Dates.WeekdayAndDate(StartUtc.Value.ToLocalTime(), false) : Date;
        public string SessionTimes
        {
            get
            {
                if (!StartUtc.HasValue) return null;
                var start = StartUtc.Value.ToLocalTime();
                var end = EndUtc.ToLocalTime();
                var until = start.Date == end.Date ? Dates.Time(end) : Dates.DayAndTime(end, DateTime.Now);
                return Dates.Time(start) + " – " + until + " · " + Duration;
            }
        }
        public bool HasUnlocks => Unlocks.Length > 0;
        public string UnlockLabel => Words.Count(Unlocks.Length, "NagiCoreTextUnlocked0Achievement", "NagiCoreTextUnlocked0Achievements");
        public IEnumerable<string> Names => Unlocks.Take(2).Select(t => t.Name);
        public bool HasPatch => Patch != null;
        public string SinceLabel => Words.Say("NagiCoreTextSinceYouLastPlayed");
        public string PatchLabel => HasPatch ? Words.Say("NagiCoreTextPatchNotes") + " · " + Dates.Day(Patch.Date.ToLocalTime(), DateTime.Now) : null;
        public string PatchTitle => Patch?.Title;
        public string Headline => Duration ?? PatchLabel;
        public string Detail => HasUnlocks ? UnlockLabel + " · " + Unlocks[0].Name
            : Preview?.KindText ?? PatchTitle ?? Away;
    }
}
