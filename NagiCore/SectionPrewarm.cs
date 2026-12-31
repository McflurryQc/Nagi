using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    public sealed class SectionPrewarm
    {
        private readonly List<NagiScreen> remaining;

        // Hub refreshes whenever it opens, and Home and Library stay laid out while hidden.
        public SectionPrewarm(IEnumerable<NagiScreen> visibleSections, NagiScreen? current = null)
        {
            remaining = visibleSections.Where(screen => screen != NagiScreen.Hub && screen != NagiScreen.Home
                && screen != NagiScreen.Library && screen != current).ToList();
        }

        public bool HasNext => remaining.Count > 0;

        public NagiScreen? TakeNext()
        {
            if (!HasNext) return null;
            var next = remaining[0];
            remaining.RemoveAt(0);
            return next;
        }

        public void Skip(NagiScreen screen) => remaining.Remove(screen);

        public void Stop() => remaining.Clear();
    }
}
