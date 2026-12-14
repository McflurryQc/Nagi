using System;

namespace Nagi.Core
{
    internal sealed class IdleCountdown
    {
        private TimeSpan? eligibleSince;

        public void Reset() => eligibleSince = null;

        public bool IsDue(TimeSpan now, TimeSpan delay, bool eligible)
        {
            if (!eligible || delay == TimeSpan.Zero)
            {
                Reset();
                return false;
            }

            if (eligibleSince == null) eligibleSince = now;
            return now - eligibleSince.Value >= delay;
        }
    }
}
