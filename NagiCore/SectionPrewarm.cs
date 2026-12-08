using System.Collections.Generic;

namespace Nagi.Core
{
    public sealed class SectionPrewarm
    {
        private readonly Queue<NagiScreen> remaining = new Queue<NagiScreen>(new[]
        {
            NagiScreen.Friends, NagiScreen.Trophies, NagiScreen.Store, NagiScreen.Activity
        });

        public bool HasNext => remaining.Count > 0;

        public NagiScreen? TakeNext() => HasNext ? remaining.Dequeue() : (NagiScreen?)null;

        public void Stop() => remaining.Clear();
    }
}
