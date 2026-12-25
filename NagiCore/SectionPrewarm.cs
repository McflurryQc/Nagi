using System.Collections.Generic;
using System.Linq;

namespace Nagi.Core
{
    public sealed class SectionPrewarm
    {
        private readonly Queue<NagiScreen> remaining;

        public SectionPrewarm(IEnumerable<NagiScreen> visibleSections)
        {
            remaining = new Queue<NagiScreen>(visibleSections.Where(screen => screen != NagiScreen.Hub && screen != NagiScreen.Home && screen != NagiScreen.Library));
        }

        public bool HasNext => remaining.Count > 0;

        public NagiScreen? TakeNext() => HasNext ? remaining.Dequeue() : (NagiScreen?)null;

        public void Stop() => remaining.Clear();
    }
}
