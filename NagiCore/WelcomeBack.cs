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
        internal int PatchCount { get; private set; }
        internal ulong PlayedSeconds { get; private set; }
        internal int Sessions { get; private set; }
        internal int TrophyTotal { get; private set; }
        internal int TrophyUnlocked { get; private set; }
        internal BeatCard Beat { get; private set; }
        internal bool HasDetails => StartUtc.HasValue || Patch != null;

        internal static WelcomeBack From(DateTime now, DateTime? lastPlayed, bool running,
            IEnumerable<PlaySession> sessions, IEnumerable<Trophy> trophies, IEnumerable<Capture> captures, ulong playtime = 0)
        {
            if (running) return null;
            now = now.ToUniversalTime();
            DateTime? start = null;
            var count = 0;
            var end = lastPlayed.GetValueOrDefault() == default ? DateTime.MinValue : lastPlayed.Value.ToUniversalTime();
            foreach (var session in sessions ?? Array.Empty<PlaySession>())
            {
                if (session.Start == default || session.Seconds == 0) continue;
                var from = session.Start.ToUniversalTime();
                if (session.Seconds > (ulong)((DateTime.MaxValue.Ticks - from.Ticks) / TimeSpan.TicksPerSecond)) continue;
                var until = from.AddSeconds(session.Seconds);
                count++;
                if (until < end) continue;
                start = from;
                end = until;
            }
            if (end == DateTime.MinValue || (now - end).TotalDays < 30) return null;

            var all = (trophies ?? Array.Empty<Trophy>()).ToList();
            var result = new WelcomeBack(end, now)
            {
                StartUtc = start,
                PlayedSeconds = playtime,
                Sessions = count,
                TrophyTotal = all.Count,
                TrophyUnlocked = all.Count(t => t.Unlocked)
            };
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
            var patches = posts?.Where(p => p.Kind == NewsKind.PatchNotes && p.Date != default &&
                    !string.IsNullOrWhiteSpace(p.Title) && p.Date.ToUniversalTime() > EndUtc &&
                    p.Date.ToUniversalTime() <= utcNow &&
                    (precise || p.Date.ToLocalTime().Date > local.Date))
                .OrderByDescending(p => p.Date.ToUniversalTime()).ToList();
            Patch = patches?.FirstOrDefault();
            PatchCount = patches?.Count ?? 0;
            Notify(nameof(HasPatch));
            Notify(nameof(PatchCountLabel));
            Notify(nameof(HasPatchCount));
            Notify(nameof(Summary));
            Notify(nameof(PatchLabel));
            Notify(nameof(PatchTitle));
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
        // The HowLongToBeat card is read apart from the sessions, so it can arrive after the recap.
        internal void UpdateBeat(BeatCard beat)
        {
            Beat = beat?.Next == null ? null : beat;
            Notify(nameof(HasBeat));
            Notify(nameof(BeatFill));
            Notify(nameof(BeatNext));
            Notify(nameof(HasProgress));
        }

        public string DaysAwayLabel => Words.Say("NagiCoreTextDaysAway");
        public string DaysAwayText => DaysAway.ToString("N0", Words.Culture);
        public string LastPlayedText => Words.Say("NagiCoreTextLastPlayed0", Date);

        public string ProgressLabel => Words.Say("NagiCoreTextYourProgress");
        public bool HasPlaytime => PlayedSeconds > 0;
        public string Playtime => HasPlaytime ? MetaText.Duration(PlayedSeconds) : null;
        public string PlaytimeDetail => Sessions > 0
            ? Words.Count(Sessions, "NagiCoreText0Session", "NagiCoreText0Sessions") : null;
        public bool HasTrophies => TrophyTotal > 0;
        public string TrophyLabel => Words.Say("NagiCoreTextAchievements");
        public string TrophyText => HasTrophies ? TrophyUnlocked.ToString("N0", Words.Culture) + " / " + TrophyTotal.ToString("N0", Words.Culture) : null;
        public double TrophyFill => HasTrophies ? (double)TrophyUnlocked / TrophyTotal : 0;
        public bool HasBeat => Beat != null;
        public string BeatLabel => Words.Say("NagiCoreTextHowLongToBeat");
        public double BeatFill => Beat?.Fill ?? 0;
        public string BeatNext => Beat?.Next;
        public bool HasProgress => HasPlaytime || HasTrophies || HasBeat;

        public string PatchCountLabel => HasPatchCount
            ? Words.Count(PatchCount, "NagiCoreText0Update", "NagiCoreText0Updates") : null;
        public bool HasPatchCount => PatchCount > 1;

        // The banner: "47 days away · November 10" over Welcome back, then one line of what the recap holds.
        public string AwayLine => Words.Count(DaysAway, "NagiCoreText0DayAway", "NagiCoreText0DaysAway") + " · " + Date;
        public string Summary => string.Join(" · ", new[]
        {
            Duration == null ? null : Words.Say("NagiCoreTextLastSession0", Duration),
            HasUnlocks ? UnlockLabel : null,
            HasPlaytime ? Words.Say("NagiCoreText0InTotal", Playtime) : null,
            HasTrophies ? TrophyLabel + " " + TrophyText : null,
            PatchCountLabel ?? PatchLabel
        }.Where(part => part != null));
    }
}
