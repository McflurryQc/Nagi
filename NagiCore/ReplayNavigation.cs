using System;
using System.Linq;

namespace Nagi.Core
{
    internal enum ReplayView { Landing, Stats, Picker, Story }
    internal enum ReplayPart { Opening, Totals, Favorite, Rankings, Calendar, Habits, Achievements, Captures, Summary }
    internal enum ReplayFocus { Period, Play, Stats, Peak, Streak, Unlocks }

    internal sealed class ReplayNavigation
    {
        internal ReplayView View;
        internal ReplayView PickerOwner;
        internal ReplayFocus Focus = ReplayFocus.Play;
        internal ReplayPeriod[] Periods = Array.Empty<ReplayPeriod>();
        internal int Selected, Draft;
        internal bool YearFocus;
        internal ReplayPart[] Chapters;
        internal int Chapter;
        internal bool HasPlay, HasUnlocks, HasCaptures;
        internal ReplayPeriod Period => Periods[Selected];
        internal bool Last => Chapter == Chapters.Length - 1;

        internal static bool Routes(bool inActivity, bool open, NagiAction action) =>
            inActivity && (open || action == NagiAction.GameMenu);

        internal void Load(ReplayHistory history, ReplayPeriod? restore)
        {
            Periods = history.Periods().ToArray();
            Selected = Array.FindIndex(Periods, p => p.Equals(restore ?? new ReplayPeriod(history.Now.Year)));
            if (Selected < 0) Selected = Math.Max(0, Array.FindLastIndex(Periods, p => p.Month == 0));
        }

        internal void Ready(bool play, bool unlocks, bool captures)
        {
            HasPlay = play;
            HasUnlocks = unlocks;
            HasCaptures = captures;
            if (!play) Focus = ReplayFocus.Period;
            else if (!unlocks && Focus == ReplayFocus.Unlocks) Focus = ReplayFocus.Streak;
        }

        internal void Step(int delta)
        {
            if (Selected + delta >= 0 && Selected + delta < Periods.Length) Selected += delta;
        }

        internal void Year(int delta)
        {
            int index = Array.FindIndex(Periods, p => p.Year == Periods[Draft].Year + delta && p.Month == 0);
            if (index >= 0) Draft = index;
        }

        internal void Move(int x, int y)
        {
            if (View == ReplayView.Picker)
            {
                if (YearFocus)
                {
                    if (x != 0) Year(x);
                    if (y > 0) YearFocus = false;
                    return;
                }
                var first = Array.FindIndex(Periods, p => p.Year == Periods[Draft].Year);
                var last = Array.FindLastIndex(Periods, p => p.Year == Periods[Draft].Year);
                if (Draft == first)
                {
                    if (y < 0) YearFocus = true;
                    if (y > 0) Draft = Math.Min(last, first + 1);
                    if (x != 0) Year(x);
                }
                else if (y < 0) Draft = Math.Max(first, Draft - 3);
                else if (y > 0) Draft = Math.Min(last, Draft + 3);
                else Draft = Math.Max(first + 1, Math.Min(last, Draft + x));
                return;
            }
            if (!HasPlay || View != ReplayView.Landing) return;
            if (Focus == ReplayFocus.Period)
            {
                if (y > 0) Focus = ReplayFocus.Play;
            }
            else if (Focus <= ReplayFocus.Stats)
            {
                if (x != 0) Focus = x > 0 ? ReplayFocus.Stats : ReplayFocus.Play;
                if (y < 0) Focus = ReplayFocus.Period;
                if (y > 0) Focus = ReplayFocus.Peak;
            }
            else if (y < 0 && Focus == ReplayFocus.Peak) Focus = ReplayFocus.Play;
            else Focus = (ReplayFocus)Math.Max((int)ReplayFocus.Peak,
                Math.Min((int)(HasUnlocks ? ReplayFocus.Unlocks : ReplayFocus.Streak), (int)Focus + x + y));
        }

        internal void Confirm()
        {
            if (View == ReplayView.Picker)
            {
                if (YearFocus) { YearFocus = false; return; }
                Selected = Draft;
                View = PickerOwner;
            }
            else if (View == ReplayView.Story)
            {
                if (Last) Back();
                else Chapter++;
            }
            else if (Focus == ReplayFocus.Period || View == ReplayView.Stats)
            {
                PickerOwner = View;
                View = ReplayView.Picker;
                Draft = Selected;
                YearFocus = false;
            }
            else if (Focus == ReplayFocus.Stats) View = ReplayView.Stats;
            else if (HasPlay)
            {
                Chapters = Enum.GetValues(typeof(ReplayPart)).Cast<ReplayPart>()
                    .Where(p => (p != ReplayPart.Achievements || HasUnlocks) && (p != ReplayPart.Captures || HasCaptures)).ToArray();
                var start = Focus == ReplayFocus.Peak ? ReplayPart.Calendar : Focus == ReplayFocus.Streak ? ReplayPart.Habits
                    : Focus == ReplayFocus.Unlocks ? ReplayPart.Achievements : ReplayPart.Opening;
                Chapter = Array.IndexOf(Chapters, start);
                View = ReplayView.Story;
            }
        }

        internal void Back()
        {
            if (View == ReplayView.Stats) Focus = HasPlay ? ReplayFocus.Stats : ReplayFocus.Period;
            View = View == ReplayView.Picker ? PickerOwner : ReplayView.Landing;
        }
    }
}
